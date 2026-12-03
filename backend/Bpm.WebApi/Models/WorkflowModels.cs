using System.Text.Json;

namespace Bpm.WebApi.Models;

public enum WorkflowStatus : byte
{
    Running = 1,
    Approved = 2,
    Rejected = 3,
    Recalled = 4
}

public sealed class ProcessInstanceEntity
{
    public Guid InstanceId { get; init; }
    public string ProcessCode { get; init; } = string.Empty;
    public string BusinessKey { get; init; } = string.Empty;
    public string FormSnapshotJson { get; init; } = string.Empty;
    public int CurrentStep { get; init; }
    public WorkflowStatus Status { get; init; }
    public byte[] RowVer { get; init; } = [];
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

public sealed class OutboxMessageEntity
{
    public Guid EventId { get; init; }
    public string AggregateId { get; init; } = string.Empty;
    public string EventType { get; init; } = string.Empty;
    public string PayloadJson { get; init; } = string.Empty;
    public int RetryCount { get; init; }
}

public sealed record StartWorkflowRequest(
    string ProcessCode,
    string BusinessKey,
    JsonElement FormSnapshot);

public sealed record WorkflowActionRequest(
    string OperatorId,
    string? Comment);

public sealed record WorkflowResponse(
    Guid InstanceId,
    string ProcessCode,
    string BusinessKey,
    int CurrentStep,
    string Status,
    string FormSnapshotJson,
    DateTime UpdatedAt);

public sealed record ApprovalWebhookPayload(
    Guid EventId,
    string BusinessKey,
    string Decision);
