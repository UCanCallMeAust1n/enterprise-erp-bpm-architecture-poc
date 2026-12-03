using Erp.WebApi.Models;
using Erp.WebApi.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace Erp.WebApi.Controllers;

[ApiController]
[Route("api/purchase-orders")]
public sealed class PurchaseOrdersController(
    IPurchaseOrderRepository poRepository,
    IHttpClientFactory httpClientFactory) : ControllerBase
{
    [HttpGet("{poNumber}")]
    public async Task<IActionResult> GetByNumber(string poNumber)
    {
        var po = await poRepository.GetByNumberAsync(poNumber);
        return po is null ? NotFound(new { Message = $"Purchase order '{poNumber}' not found." }) : Ok(po);
    }

    [HttpPost]
    public async Task<IActionResult> CreateDraft([FromBody] CreatePurchaseOrderRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.PO_Number) || request.Quantity <= 0 || request.TotalAmount < 0)
        {
            return BadRequest(new { Message = "Invalid purchase order parameters." });
        }

        var created = await poRepository.CreateDraftAsync(request);
        if (!created)
        {
            return Conflict(new { Message = $"Purchase order '{request.PO_Number}' already exists." });
        }

        var po = await poRepository.GetByNumberAsync(request.PO_Number);
        return CreatedAtAction(nameof(GetByNumber), new { poNumber = request.PO_Number }, po);
    }

    [HttpPost("{poNumber}/submit")]
    public async Task<IActionResult> SubmitForApproval(string poNumber)
    {
        var po = await poRepository.GetByNumberAsync(poNumber);
        if (po is null)
        {
            return NotFound(new { Message = $"Purchase order '{poNumber}' not found." });
        }

        // 1. 鎖定 ERP 單據狀態為 PendingApproval (1)
        var locked = await poRepository.LockForApprovalAsync(poNumber);
        if (!locked)
        {
            return Conflict(new { Message = $"Purchase order '{poNumber}' is already submitted or closed (Current Status: {po.Status})." });
        }

        // 2. 透過 RESTful API 啟動 BPM 流程並傳遞不可變快照
        var bpmClient = httpClientFactory.CreateClient("BpmClient");
        var snapshotPayload = new StartBpmWorkflowRequest(
            ProcessCode: "PO_APPROVAL_V1",
            BusinessKey: po.PO_Number,
            FormSnapshot: new
            {
                po.PO_Number,
                po.SkuCode,
                po.Quantity,
                po.TotalAmount,
                SubmittedAtUtc = DateTime.UtcNow
            });

        try
        {
            var response = await bpmClient.PostAsJsonAsync("/api/workflows/start", snapshotPayload);
            if (!response.IsSuccessStatusCode)
            {
                return StatusCode(502, new { Message = "ERP order locked, but BPM service rejected workflow initiation." });
            }

            var bpmResult = await response.Content.ReadFromJsonAsync<StartBpmWorkflowResponse>();
            return Ok(new
            {
                Message = "Purchase order locked and submitted to BPM.",
                PO_Number = poNumber,
                Status = nameof(PurchaseOrderStatus.PendingApproval),
                BpmWorkflow = bpmResult
            });
        }
        catch (HttpRequestException)
        {
            return StatusCode(503, new
            {
                Message = "ERP order locked as PendingApproval, but BPM service is currently unreachable.",
                PO_Number = poNumber
            });
        }
    }
}
