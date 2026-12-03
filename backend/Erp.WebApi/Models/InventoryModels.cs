namespace Erp.WebApi.Models;

public sealed class InventoryEntity
{
    public string SkuCode { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public int AvailableQty { get; init; }
    public byte[] RowVer { get; init; } = [];
    public DateTime UpdatedAt { get; init; }
}

public sealed record DeductInventoryRequest(int Quantity);

public sealed record InventoryResponse(
    string SkuCode,
    string ProductName,
    int AvailableQty,
    string RowVersionBase64,
    DateTime UpdatedAt);
