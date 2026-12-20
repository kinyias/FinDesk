using Accounting.Api.Hubs;
using Accounting.Application.Features.Sales;
using Accounting.Application.Security;
using Accounting.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/sales-invoices")]
[Authorize]
public sealed class SalesInvoicesController(
    ISalesInvoiceService salesInvoiceService,
    IHubContext<LanSyncHub> hubContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SalesInvoiceListResponse>> GetList(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] InvoiceStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceFilterRequest filter = new(fromDate, toDate, customerId, status, search, page, pageSize);
        return Ok(await salesInvoiceService.GetListAsync(filter, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SalesInvoiceDetailDto>> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return Ok(await salesInvoiceService.GetByIdAsync(id, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<SalesInvoiceDetailDto>> CreateDraft(
        [FromBody] SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceCompletionResult result = await salesInvoiceService.CreateDraftAsync(request, cancellationToken);
        await BroadcastSalesEventsAsync(result, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = result.Invoice.Id }, result.Invoice);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<SalesInvoiceDetailDto>> UpdateDraft(
        Guid id,
        [FromBody] SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceCompletionResult result = await salesInvoiceService.UpdateDraftAsync(id, request, cancellationToken);
        await BroadcastSalesEventsAsync(result, cancellationToken);
        return Ok(result.Invoice);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ProductStockDto> updatedStocks = await salesInvoiceService.DeleteAsync(id, cancellationToken);
        if (updatedStocks.Count > 0)
        {
            await hubContext.Clients.All.SendAsync("OnStockChanged", updatedStocks, cancellationToken);
        }
        return NoContent();
    }

    [HttpPost("{id:guid}/complete")]
    public async Task<ActionResult<SalesInvoiceDetailDto>> Complete(
        Guid id,
        [FromBody] CompleteSalesInvoiceRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceCompletionResult result = await salesInvoiceService.CompleteAsync(id, request, cancellationToken);
        await BroadcastSalesEventsAsync(result, cancellationToken);
        return Ok(result.Invoice);
    }

    [HttpPost("complete")]
    public async Task<ActionResult<SalesInvoiceDetailDto>> CreateAndComplete(
        [FromBody] SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceCompletionResult result = await salesInvoiceService.CreateAndCompleteAsync(request, cancellationToken);
        await BroadcastSalesEventsAsync(result, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = result.Invoice.Id }, result.Invoice);
    }

    [HttpPost("{id:guid}/save-and-complete")]
    public async Task<ActionResult<SalesInvoiceDetailDto>> UpdateAndComplete(
        Guid id,
        [FromBody] SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceCompletionResult result = await salesInvoiceService.UpdateAndCompleteAsync(id, request, cancellationToken);
        await BroadcastSalesEventsAsync(result, cancellationToken);
        return Ok(result.Invoice);
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<SalesInvoiceDetailDto>> Cancel(
        Guid id,
        [FromBody] CancelSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceCompletionResult result = await salesInvoiceService.CancelAsync(id, request, cancellationToken);
        await BroadcastSalesEventsAsync(result, cancellationToken);
        return Ok(result.Invoice);
    }

    [HttpPatch("{id:guid}/customer-info")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<SalesInvoiceDetailDto>> UpdateCustomerInfo(
        Guid id,
        [FromBody] UpdateSalesInvoiceCustomerInfoRequest request,
        CancellationToken cancellationToken = default)
    {
        SalesInvoiceDetailDto updated = await salesInvoiceService.UpdateCustomerInfoAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    private async Task BroadcastSalesEventsAsync(
        SalesInvoiceCompletionResult result,
        CancellationToken cancellationToken)
    {
        if (result.UpdatedStocks.Count > 0)
        {
            await hubContext.Clients.All.SendAsync("OnStockChanged", result.UpdatedStocks, cancellationToken);
        }

        if (result.CreatedEvent is not null)
        {
            await hubContext.Clients.All.SendAsync("OnSalesInvoiceCreated", result.CreatedEvent, cancellationToken);
        }
    }
}
