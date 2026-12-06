using Accounting.Api.Hubs;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Security;
using Accounting.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/purchase-invoices")]
[Authorize]
public sealed class PurchaseInvoicesController(
    IPurchaseInvoiceService purchaseInvoiceService,
    IHubContext<LanSyncHub> hubContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PurchaseInvoiceListResponse>> GetList(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? supplierId = null,
        [FromQuery] InvoiceStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        PurchaseInvoiceFilterRequest filter = new(fromDate, toDate, supplierId, status, search, page, pageSize);
        return Ok(await purchaseInvoiceService.GetListAsync(filter, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PurchaseInvoiceDetailDto>> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return Ok(await purchaseInvoiceService.GetByIdAsync(id, cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PurchaseInvoiceDetailDto>> CreateDraft(
        [FromBody] SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        PurchaseInvoiceDetailDto created = await purchaseInvoiceService.CreateDraftAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PurchaseInvoiceDetailDto>> UpdateDraft(
        Guid id,
        [FromBody] SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        return Ok(await purchaseInvoiceService.UpdateDraftAsync(id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PurchaseStockUpdateDto> updatedStocks = await purchaseInvoiceService.DeleteAsync(id, cancellationToken);
        await BroadcastStockUpdatedAsync(updatedStocks, cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/complete")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PurchaseInvoiceDetailDto>> Complete(
        Guid id,
        [FromBody] CompletePurchaseInvoiceRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        PurchaseInvoiceCompletionResult result = await purchaseInvoiceService.CompleteAsync(id, request, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return Ok(result.Invoice);
    }

    [HttpPost("complete")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PurchaseInvoiceDetailDto>> CreateAndComplete(
        [FromBody] SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        PurchaseInvoiceCompletionResult result = await purchaseInvoiceService.CreateAndCompleteAsync(request, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = result.Invoice.Id }, result.Invoice);
    }

    [HttpPost("{id:guid}/save-and-complete")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PurchaseInvoiceDetailDto>> UpdateAndComplete(
        Guid id,
        [FromBody] SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        PurchaseInvoiceCompletionResult result = await purchaseInvoiceService.UpdateAndCompleteAsync(id, request, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return Ok(result.Invoice);
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PurchaseInvoiceDetailDto>> Cancel(
        Guid id,
        [FromBody] CancelPurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        PurchaseInvoiceCompletionResult result = await purchaseInvoiceService.CancelAsync(id, request, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return Ok(result.Invoice);
    }

    private Task BroadcastStockUpdatedAsync(
        IReadOnlyList<PurchaseStockUpdateDto> updatedStocks,
        CancellationToken cancellationToken) =>
        updatedStocks.Count > 0
            ? hubContext.Clients.All.SendAsync("StockUpdated", updatedStocks, cancellationToken)
            : Task.CompletedTask;
}
