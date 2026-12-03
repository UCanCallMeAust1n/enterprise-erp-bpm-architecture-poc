using Erp.WebApi.Models;
using Erp.WebApi.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace Erp.WebApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class WebhooksController(IPurchaseOrderRepository poRepository) : ControllerBase
{
    [HttpPost("approval-result")]
    public async Task<IActionResult> ReceiveApprovalResult([FromBody] ApprovalWebhookRequest request)
    {
        if (request.EventId == Guid.Empty || string.IsNullOrWhiteSpace(request.BusinessKey))
        {
            return BadRequest(new { Message = "EventId and BusinessKey are required." });
        }

        var result = await poRepository.ApplyApprovalResultIdempotentlyAsync(request);

        return result switch
        {
            WebhookProcessResult.Processed => Ok(new
            {
                Message = "Approval decision applied to ERP purchase order.",
                request.EventId,
                request.BusinessKey,
                request.Decision
            }),
            WebhookProcessResult.DuplicateIgnored => Ok(new
            {
                Message = "Duplicate event ignored idempotently.",
                request.EventId
            }),
            WebhookProcessResult.InvalidStateOrNotFound => UnprocessableEntity(new
            {
                Message = $"Purchase order '{request.BusinessKey}' not found or not in PendingApproval state."
            }),
            _ => StatusCode(500)
        };
    }
}
