using Dapper;
using Erp.WebApi.Models;
using Microsoft.Data.SqlClient;

namespace Erp.WebApi.Repositories;

public enum WebhookProcessResult
{
    Processed,
    DuplicateIgnored,
    InvalidStateOrNotFound
}

public interface IPurchaseOrderRepository
{
    Task<PurchaseOrderEntity?> GetByNumberAsync(string poNumber);
    Task<bool> CreateDraftAsync(CreatePurchaseOrderRequest request);
    Task<bool> LockForApprovalAsync(string poNumber);
    Task<WebhookProcessResult> ApplyApprovalResultIdempotentlyAsync(ApprovalWebhookRequest webhook);
}

public sealed class PurchaseOrderRepository(IDbConnectionFactory connectionFactory) : IPurchaseOrderRepository
{
    public async Task<PurchaseOrderEntity?> GetByNumberAsync(string poNumber)
    {
        const string sql = """
            SELECT PO_Id, PO_Number, SkuCode, Quantity, TotalAmount, Status, UpdatedAt
            FROM dbo.ERP_PurchaseOrders
            WHERE PO_Number = @PoNumber;
            """;

        using var conn = connectionFactory.CreateConnection();
        return await conn.QuerySingleOrDefaultAsync<PurchaseOrderEntity>(sql, new { PoNumber = poNumber });
    }

    public async Task<bool> CreateDraftAsync(CreatePurchaseOrderRequest request)
    {
        const string sql = """
            INSERT INTO dbo.ERP_PurchaseOrders (PO_Number, SkuCode, Quantity, TotalAmount, Status)
            VALUES (@PO_Number, @SkuCode, @Quantity, @TotalAmount, 0);
            """;

        using var conn = connectionFactory.CreateConnection();
        try
        {
            var rows = await conn.ExecuteAsync(sql, request);
            return rows == 1;
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            return false; // PO_Number 重複
        }
    }

    public async Task<bool> LockForApprovalAsync(string poNumber)
    {
        // 僅允許處於 Draft (0) 狀態的單據轉為 PendingApproval (1)，防止重複送簽
        const string sql = """
            UPDATE dbo.ERP_PurchaseOrders
            SET Status = 1,
                UpdatedAt = SYSUTCDATETIME()
            WHERE PO_Number = @PoNumber
              AND Status = 0;
            """;

        using var conn = connectionFactory.CreateConnection();
        var rows = await conn.ExecuteAsync(sql, new { PoNumber = poNumber });
        return rows == 1;
    }

    public async Task<WebhookProcessResult> ApplyApprovalResultIdempotentlyAsync(ApprovalWebhookRequest webhook)
    {
        const string insertEventSql = """
            INSERT INTO dbo.SYS_ProcessedEvents (EventId, ConsumerName)
            VALUES (@EventId, 'ErpPurchaseOrderConsumer');
            """;

        const string updatePoSql = """
            UPDATE dbo.ERP_PurchaseOrders
            SET Status = @NewStatus,
                UpdatedAt = SYSUTCDATETIME()
            WHERE PO_Number = @BusinessKey
              AND Status = 1; -- 必須處於 PendingApproval 狀態才允許核准或駁回
            """;

        byte targetStatus = webhook.Decision.Equals("Approved", StringComparison.OrdinalIgnoreCase)
            ? (byte)PurchaseOrderStatus.Approved
            : (byte)PurchaseOrderStatus.Rejected;

        using var conn = connectionFactory.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();

        try
        {
            // 1. 寫入冪等去重表（若 EventId 已存在將觸發主鍵衝突例外）
            await conn.ExecuteAsync(insertEventSql, new { webhook.EventId }, transaction: tx);

            // 2. 更新採購單最終狀態
            var updatedRows = await conn.ExecuteAsync(updatePoSql, new
            {
                NewStatus = targetStatus,
                webhook.BusinessKey
            }, transaction: tx);

            if (updatedRows == 0)
            {
                tx.Rollback();
                return WebhookProcessResult.InvalidStateOrNotFound;
            }

            tx.Commit();
            return WebhookProcessResult.Processed;
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            // 捕捉重複投遞事件，安全回滾並回傳冪等成功
            tx.Rollback();
            return WebhookProcessResult.DuplicateIgnored;
        }
    }
}
