using System.Text.Json;
using Bpm.WebApi.Domain;
using Bpm.WebApi.Models;
using Dapper;

namespace Bpm.WebApi.Repositories;

public interface IWorkflowRepository
{
    Task<ProcessInstanceEntity?> GetByIdAsync(Guid instanceId);
    Task<ProcessInstanceEntity> StartWorkflowAsync(StartWorkflowRequest request);
    Task<(bool Success, string? ErrorMessage, ProcessInstanceEntity? Updated)> ExecuteActionAsync(
        Guid instanceId,
        WorkflowTrigger trigger);
}

public sealed class WorkflowRepository(IDbConnectionFactory connectionFactory) : IWorkflowRepository
{
    public async Task<ProcessInstanceEntity?> GetByIdAsync(Guid instanceId)
    {
        const string sql = """
            SELECT InstanceId, ProcessCode, BusinessKey, FormSnapshotJson,
                   CurrentStep, Status, RowVer, CreatedAt, UpdatedAt
            FROM dbo.BPM_ProcessInstances
            WHERE InstanceId = @InstanceId;
            """;

        using var conn = connectionFactory.CreateConnection();
        return await conn.QuerySingleOrDefaultAsync<ProcessInstanceEntity>(sql, new { InstanceId = instanceId });
    }

    public async Task<ProcessInstanceEntity> StartWorkflowAsync(StartWorkflowRequest request)
    {
        var instanceId = Guid.NewGuid();
        var snapshotJson = request.FormSnapshot.ValueKind == JsonValueKind.Undefined
            ? "{}"
            : request.FormSnapshot.GetRawText();

        const string sql = """
            INSERT INTO dbo.BPM_ProcessInstances
                (InstanceId, ProcessCode, BusinessKey, FormSnapshotJson, CurrentStep, Status)
            VALUES
                (@InstanceId, @ProcessCode, @BusinessKey, @FormSnapshotJson, 1, 1);
            """;

        using var conn = connectionFactory.CreateConnection();
        await conn.ExecuteAsync(sql, new
        {
            InstanceId = instanceId,
            request.ProcessCode,
            request.BusinessKey,
            FormSnapshotJson = snapshotJson
        });

        return (await GetByIdAsync(instanceId))!;
    }

    public async Task<(bool Success, string? ErrorMessage, ProcessInstanceEntity? Updated)> ExecuteActionAsync(
        Guid instanceId,
        WorkflowTrigger trigger)
    {
        const string updateWorkflowSql = """
            UPDATE dbo.BPM_ProcessInstances
            SET Status = @NewStatus,
                CurrentStep = @NewStep,
                UpdatedAt = SYSUTCDATETIME()
            WHERE InstanceId = @InstanceId
              AND RowVer = @RowVer;
            """;

        const string insertOutboxSql = """
            INSERT INTO dbo.SYS_OutboxMessages
                (EventId, AggregateId, EventType, PayloadJson)
            VALUES
                (@EventId, @AggregateId, @EventType, @PayloadJson);
            """;

        using var conn = connectionFactory.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();

        try
        {
            var current = await conn.QuerySingleOrDefaultAsync<ProcessInstanceEntity>(
                """
                SELECT InstanceId, ProcessCode, BusinessKey, FormSnapshotJson,
                       CurrentStep, Status, RowVer, CreatedAt, UpdatedAt
                FROM dbo.BPM_ProcessInstances
                WHERE InstanceId = @InstanceId;
                """,
                new { InstanceId = instanceId },
                transaction: tx);

            if (current is null)
            {
                tx.Rollback();
                return (false, $"Workflow '{instanceId}' not found.", null);
            }

            // 1. 透過純領域狀態機驗證轉移合法性
            var (nextStatus, nextStep, isTerminal) = WorkflowStateMachine.EvaluateTransition(current, trigger);

            // 2. 樂觀鎖更新流程實例狀態
            var affected = await conn.ExecuteAsync(updateWorkflowSql, new
            {
                NewStatus = (byte)nextStatus,
                NewStep = nextStep,
                InstanceId = instanceId,
                current.RowVer
            }, transaction: tx);

            if (affected == 0)
            {
                tx.Rollback();
                return (false, "Concurrent modification detected on workflow instance.", null);
            }

            // 3. 若到達終態，於同一本地交易寫入 Outbox 訊息（保證跨服務最終一致性）
            if (isTerminal)
            {
                var eventId = Guid.NewGuid();
                var decision = nextStatus == WorkflowStatus.Approved ? "Approved" : "Rejected";
                var payload = JsonSerializer.Serialize(new ApprovalWebhookPayload(
                    EventId: eventId,
                    BusinessKey: current.BusinessKey,
                    Decision: decision));

                await conn.ExecuteAsync(insertOutboxSql, new
                {
                    EventId = eventId,
                    AggregateId = current.BusinessKey,
                    EventType = "PurchaseOrderApprovalCompleted",
                    PayloadJson = payload
                }, transaction: tx);
            }

            tx.Commit();
            var updated = await GetByIdAsync(instanceId);
            return (true, null, updated);
        }
        catch (InvalidOperationException ex)
        {
            tx.Rollback();
            return (false, ex.Message, null);
        }
    }
}
