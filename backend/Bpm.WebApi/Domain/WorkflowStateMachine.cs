using Bpm.WebApi.Models;

namespace Bpm.WebApi.Domain;

public enum WorkflowTrigger
{
    Approve,
    Reject,
    Recall
}

public static class WorkflowStateMachine
{
    public static (WorkflowStatus NextStatus, int NextStep, bool IsTerminalDecision) EvaluateTransition(
        ProcessInstanceEntity current,
        WorkflowTrigger trigger)
    {
        if (current.Status != WorkflowStatus.Running)
        {
            throw new InvalidOperationException(
                $"Illegal transition: Workflow '{current.InstanceId}' is already in terminal state '{current.Status}'.");
        }

        return trigger switch
        {
            // 示範兩關簽核模型：第 1 關核准推進至第 2 關；第 2 關核准進入最終 Approved 並觸發 Outbox
            WorkflowTrigger.Approve when current.CurrentStep == 1 => (WorkflowStatus.Running, 2, false),
            WorkflowTrigger.Approve when current.CurrentStep >= 2 => (WorkflowStatus.Approved, current.CurrentStep, true),

            // 任何關卡駁回皆直接進入終態 Rejected 並觸發 Outbox 通知 ERP 解鎖/作廢
            WorkflowTrigger.Reject => (WorkflowStatus.Rejected, current.CurrentStep, true),

            // 抽單（Recall）防護：僅允許第 1 關尚未簽核前執行抽單
            WorkflowTrigger.Recall when current.CurrentStep == 1 => (WorkflowStatus.Recalled, current.CurrentStep, true),
            WorkflowTrigger.Recall => throw new InvalidOperationException(
                $"Recall denied: Workflow '{current.InstanceId}' has already progressed to step {current.CurrentStep}."),

            _ => throw new ArgumentOutOfRangeException(nameof(trigger), trigger, "Unsupported workflow trigger.")
        };
    }
}
