using Accounting.Api.Hubs;
using Accounting.Application.Features.Sales;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/sales-returns")]
[Authorize]
public sealed class SalesReturnsController(
    ISalesReturnService salesReturnService,
    IHubContext<LanSyncHub> hubContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SalesReturnListResponse>> GetList(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] Guid? salesInvoiceId = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        SalesReturnFilterRequest filter = new(fromDate, toDate, customerId, salesInvoiceId, search, page, pageSize);
        return Ok(await salesReturnService.GetListAsync(filter, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SalesReturnDetailDto>> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return Ok(await salesReturnService.GetByIdAsync(id, cancellationToken));
    }

    [HttpGet("from-sales/{salesInvoiceId:guid}")]
    public async Task<ActionResult<ReturnableSalesInfoDto>> GetReturnableFromSales(
        Guid salesInvoiceId,
        CancellationToken cancellationToken = default)
    {
        return Ok(await salesReturnService.GetReturnableFromSalesAsync(salesInvoiceId, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<SalesReturnDetailDto>> Create(
        [FromBody] CreateSalesReturnRequest request,
        CancellationToken cancellationToken = default)
    {
        SalesReturnCompletionResult result = await salesReturnService.CreateAsync(request, cancellationToken);
        if (result.UpdatedStocks.Count > 0)
        {
            await hubContext.Clients.All.SendAsync("OnStockChanged", result.UpdatedStocks, cancellationToken);
        }

        return CreatedAtAction(nameof(GetById), new { id = result.ReturnDocument.Id }, result.ReturnDocument);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ProductStockDto> updatedStocks = await salesReturnService.DeleteAsync(id, cancellationToken);
        if (updatedStocks.Count > 0)
        {
            await hubContext.Clients.All.SendAsync("OnStockChanged", updatedStocks, cancellationToken);
        }

        return NoContent();
    }
}
