using Accounting.Api.Hubs;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/purchase-returns")]
[Authorize]
public sealed class PurchaseReturnsController(
    IPurchaseReturnService purchaseReturnService,
    IHubContext<LanSyncHub> hubContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PurchaseReturnListResponse>> GetList(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? supplierId = null,
        [FromQuery] Guid? purchaseInvoiceId = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        PurchaseReturnFilterRequest filter = new(fromDate, toDate, supplierId, purchaseInvoiceId, search, page, pageSize);
        return Ok(await purchaseReturnService.GetListAsync(filter, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PurchaseReturnDetailDto>> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return Ok(await purchaseReturnService.GetByIdAsync(id, cancellationToken));
    }

    [HttpGet("from-purchase/{purchaseInvoiceId:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<ReturnablePurchaseInfoDto>> GetReturnableFromPurchase(
        Guid purchaseInvoiceId,
        CancellationToken cancellationToken = default)
    {
        return Ok(await purchaseReturnService.GetReturnableFromPurchaseAsync(purchaseInvoiceId, cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PurchaseReturnDetailDto>> Create(
        [FromBody] CreatePurchaseReturnRequest request,
        CancellationToken cancellationToken = default)
    {
        PurchaseReturnCompletionResult result = await purchaseReturnService.CreateAsync(request, cancellationToken);
        if (result.UpdatedStocks.Count > 0)
        {
            await hubContext.Clients.All.SendAsync("StockUpdated", result.UpdatedStocks, cancellationToken);
        }

        return CreatedAtAction(nameof(GetById), new { id = result.ReturnDocument.Id }, result.ReturnDocument);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PurchaseStockUpdateDto> updatedStocks = await purchaseReturnService.DeleteAsync(id, cancellationToken);
        if (updatedStocks.Count > 0)
        {
            await hubContext.Clients.All.SendAsync("StockUpdated", updatedStocks, cancellationToken);
        }

        return NoContent();
    }
}
