using Dapper;
using Erp.WebApi.Models;

namespace Erp.WebApi.Repositories;

public interface IInventoryRepository
{
    Task<InventoryEntity?> GetBySkuAsync(string skuCode);
    Task<bool> TryDeductStockAsync(string skuCode, int quantity, byte[] rowVer);
}

public sealed class InventoryRepository(IDbConnectionFactory connectionFactory) : IInventoryRepository
{
    public async Task<InventoryEntity?> GetBySkuAsync(string skuCode)
    {
        const string sql = """
            SELECT SkuCode, ProductName, AvailableQty, RowVer, UpdatedAt
            FROM dbo.ERP_Inventories
            WHERE SkuCode = @SkuCode;
            """;

        using var conn = connectionFactory.CreateConnection();
        return await conn.QuerySingleOrDefaultAsync<InventoryEntity>(sql, new { SkuCode = skuCode });
    }

    public async Task<bool> TryDeductStockAsync(string skuCode, int quantity, byte[] rowVer)
    {
        // 同時驗證 RowVer（樂觀鎖版本比對）與 AvailableQty >= @Quantity（防止扣成負數）
        const string sql = """
            UPDATE dbo.ERP_Inventories
            SET AvailableQty = AvailableQty - @Quantity,
                UpdatedAt = SYSUTCDATETIME()
            WHERE SkuCode = @SkuCode
              AND RowVer = @RowVer
              AND AvailableQty >= @Quantity;
            """;

        using var conn = connectionFactory.CreateConnection();
        var affectedRows = await conn.ExecuteAsync(sql, new
        {
            SkuCode = skuCode,
            Quantity = quantity,
            RowVer = rowVer
        });

        return affectedRows == 1;
    }
}
