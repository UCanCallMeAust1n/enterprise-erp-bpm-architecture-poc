namespace Erp.WebApi.Models;

public enum PurchaseOrderStatus : byte
{
    Draft = 0,
    PendingApproval = 1,
    Approved = 2,
    Rejected = 3
}

public sealed class PurchaseOrderEntity
{
    public Guid PO_Id { get; init; }
    public string PO_Number { get; init; } = string.Empty;
    public string SkuCode { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public decimal TotalAmount { get; init; }
    public PurchaseOrderStatus Status { get; init; }
    public DateTime UpdatedAt { get; init; }
}

public sealed record CreatePurchaseOrderRequest(
    string PO_Number,
    string SkuCode,
    int Quantity,
    decimal TotalAmount);

public sealed record ApprovalWebhookRequest(
    Guid EventId,
    string BusinessKey,
    string Decision); // "Approved" or "Rejected"

public sealed record StartBpmWorkflowRequest(
    string ProcessCode,
    string BusinessKey,
    object FormSnapshot);

public sealed record StartBpmWorkflowResponse(
    Guid InstanceId,
    string BusinessKey,
    string Status);
