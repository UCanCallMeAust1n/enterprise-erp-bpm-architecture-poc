using Erp.WebApi.Models;
using Erp.WebApi.Repositories;

namespace Erp.WebApi.Services;

public enum DeductStatus
{
    Success,
    NotFound,
    InsufficientStock,
    ConcurrencyConflict
}

public sealed record DeductResult(DeductStatus Status, int RetryAttempts, InventoryResponse? Data = null);

public interface IInventoryService
{
    Task<InventoryResponse?> GetInventoryAsync(string skuCode);
    Task<DeductResult> DeductStockWithRetryAsync(string skuCode, int quantity, int maxRetries = 3);
}

public sealed class InventoryService(IInventoryRepository repository) : IInventoryService
{
    public async Task<InventoryResponse?> GetInventoryAsync(string skuCode)
    {
        var entity = await repository.GetBySkuAsync(skuCode);
        return entity is null ? null : MapToResponse(entity);
    }

    public async Task<DeductResult> DeductStockWithRetryAsync(string skuCode, int quantity, int maxRetries = 3)
    {
        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            var current = await repository.GetBySkuAsync(skuCode);
            if (current is null)
            {
                return new DeductResult(DeductStatus.NotFound, attempt);
            }

            // 前置業務檢查：庫存已不足時直接結束，避免無意義重試
            if (current.AvailableQty < quantity)
            {
                return new DeductResult(DeductStatus.InsufficientStock, attempt);
            }

            // 執行 Dapper 樂觀鎖更新
            bool updated = await repository.TryDeductStockAsync(skuCode, quantity, current.RowVer);
            if (updated)
            {
                var latest = await repository.GetBySkuAsync(skuCode);
                return new DeductResult(DeductStatus.Success, attempt, latest is null ? null : MapToResponse(latest));
            }

            // AffectedRows == 0：發生併發版本衝突，執行隨機指數退避（Jitter）後重試
            if (attempt < maxRetries)
            {
                int delayMs = (int)(Math.Pow(2, attempt) * 10) + Random.Shared.Next(1, 15);
                await Task.Delay(delayMs);
            }
        }

        return new DeductResult(DeductStatus.ConcurrencyConflict, maxRetries);
    }

    private static InventoryResponse MapToResponse(InventoryEntity e) =>
        new(e.SkuCode, e.ProductName, e.AvailableQty, Convert.ToBase64String(e.RowVer), e.UpdatedAt);
}
