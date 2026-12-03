using Bpm.WebApi.Domain;
using Bpm.WebApi.Models;
using Bpm.WebApi.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace Bpm.WebApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class WorkflowsController(IWorkflowRepository repository) : ControllerBase
{
    [HttpGet("{instanceId:guid}")]
    public async Task<IActionResult> GetById(Guid instanceId)
    {
        var entity = await repository.GetByIdAsync(instanceId);
        return entity is null ? NotFound(new { Message = $"Workflow '{instanceId}' not found." }) : Ok(MapResponse(entity));
    }

    [HttpPost("start")]
    public async Task<IActionResult> StartWorkflow([FromBody] StartWorkflowRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ProcessCode) || string.IsNullOrWhiteSpace(request.BusinessKey))
        {
            return BadRequest(new { Message = "ProcessCode and BusinessKey are required." });
        }

        var created = await repository.StartWorkflowAsync(request);
        return CreatedAtAction(nameof(GetById), new { instanceId = created.InstanceId }, MapResponse(created));
    }

    [HttpPost("{instanceId:guid}/approve")]
    public Task<IActionResult> Approve(Guid instanceId) => HandleTriggerAsync(instanceId, WorkflowTrigger.Approve);

    [HttpPost("{instanceId:guid}/reject")]
    public Task<IActionResult> Reject(Guid instanceId) => HandleTriggerAsync(instanceId, WorkflowTrigger.Reject);

    [HttpPost("{instanceId:guid}/recall")]
    public Task<IActionResult> Recall(Guid instanceId) => HandleTriggerAsync(instanceId, WorkflowTrigger.Recall);

    private async Task<IActionResult> HandleTriggerAsync(Guid instanceId, WorkflowTrigger trigger)
    {
        var (success, errorMessage, updated) = await repository.ExecuteActionAsync(instanceId, trigger);
        if (!success)
        {
            return UnprocessableEntity(new { Message = errorMessage });
        }

        return Ok(new
        {
            Message = $"Workflow action '{trigger}' executed.",
            Workflow = MapResponse(updated!)
        });
    }

    private static WorkflowResponse MapResponse(ProcessInstanceEntity e) =>
        new(e.InstanceId, e.ProcessCode, e.BusinessKey, e.CurrentStep, e.Status.ToString(), e.FormSnapshotJson, e.UpdatedAt);
}
