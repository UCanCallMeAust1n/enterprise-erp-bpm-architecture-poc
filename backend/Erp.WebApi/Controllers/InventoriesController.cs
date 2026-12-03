using Erp.WebApi.Models;
using Erp.WebApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace Erp.WebApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class InventoriesController(IInventoryService inventoryService) : ControllerBase
{
    [HttpGet("{skuCode}")]
    public async Task<IActionResult> GetBySku(string skuCode)
    {
        var result = await inventoryService.GetInventoryAsync(skuCode);
        return result is null ? NotFound(new { Message = "SKU '" + skuCode + "' not found." }) : Ok(result);
    }

    [HttpPost("{skuCode}/reset")]
    public async Task<IActionResult> ResetStock(string skuCode, [FromQuery] int quantity = 10)
    {
        var result = await inventoryService.ResetInventoryAsync(skuCode, quantity);
        return result is null ? NotFound(new { Message = "SKU '" + skuCode + "' not found." }) : Ok(result);
    }

    [HttpPost("{skuCode}/deduct")]
    public async Task<IActionResult> DeductStock(string skuCode, [FromBody] DeductInventoryRequest request)
    {
        if (request.Quantity <= 0)
        {
            return BadRequest(new { Message = "Quantity must be greater than zero." });
        }

        var result = await inventoryService.DeductStockWithRetryAsync(skuCode, request.Quantity);

        return result.Status switch
        {
            DeductStatus.Success => Ok(new
            {
                Message = "Stock deducted successfully.",
                result.RetryAttempts,
                Inventory = result.Data
            }),
            DeductStatus.NotFound => NotFound(new { Message = "SKU '" + skuCode + "' not found." }),
            DeductStatus.InsufficientStock => UnprocessableEntity(new
            {
                Message = "Insufficient stock available.",
                result.RetryAttempts
            }),
            DeductStatus.ConcurrencyConflict => Conflict(new
            {
                Message = "High concurrency conflict detected after max retries.",
                result.RetryAttempts
            }),
            _ => StatusCode(500)
        };
    }
}
