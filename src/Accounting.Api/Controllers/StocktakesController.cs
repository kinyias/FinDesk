using Accounting.Api.Hubs;
using Accounting.Application.Features.Inventory;
using Accounting.Application.Security;
using Accounting.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/stocktakes")]
[Authorize]
public sealed class StocktakesController(
    IStocktakeService stocktakeService,
    IHubContext<LanSyncHub> hubContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<StocktakeListResponse>> GetList(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] InvoiceStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        StocktakeFilterRequest filter = new(fromDate, toDate, status, search, page, pageSize);
        return Ok(await stocktakeService.GetListAsync(filter, cancellationToken));
    }

    [HttpPost("preview-state")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<IReadOnlyList<StocktakePreviewStateItemDto>>> PreviewState(
        [FromBody] StocktakePreviewStateRequest request,
        CancellationToken cancellationToken = default)
    {
        return Ok(await stocktakeService.PreviewStateAtDateAsync(request, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StocktakeDetailDto>> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return Ok(await stocktakeService.GetByIdAsync(id, cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<StocktakeDetailDto>> CreateDraft(
        [FromBody] SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        StocktakeDetailDto created = await stocktakeService.CreateDraftAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<StocktakeDetailDto>> UpdateDraft(
        Guid id,
        [FromBody] SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        return Ok(await stocktakeService.UpdateDraftAsync(id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<StocktakeStockUpdateDto> updatedStocks = await stocktakeService.DeleteAsync(id, cancellationToken);
        await BroadcastStockUpdatedAsync(updatedStocks, cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/complete")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<StocktakeDetailDto>> Complete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        StocktakeCompletionResult result = await stocktakeService.CompleteAsync(id, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return Ok(result.Voucher);
    }

    [HttpPost("complete")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<StocktakeDetailDto>> CreateAndComplete(
        [FromBody] SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        StocktakeCompletionResult result = await stocktakeService.CreateAndCompleteAsync(request, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = result.Voucher.Id }, result.Voucher);
    }

    [HttpPost("{id:guid}/save-and-complete")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<StocktakeDetailDto>> UpdateAndComplete(
        Guid id,
        [FromBody] SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        StocktakeCompletionResult result = await stocktakeService.UpdateAndCompleteAsync(id, request, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return Ok(result.Voucher);
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<StocktakeDetailDto>> Cancel(
        Guid id,
        [FromBody] CancelStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        StocktakeCompletionResult result = await stocktakeService.CancelAsync(id, request, cancellationToken);
        await BroadcastStockUpdatedAsync(result.UpdatedStocks, cancellationToken);
        return Ok(result.Voucher);
    }

    private Task BroadcastStockUpdatedAsync(
        IReadOnlyList<StocktakeStockUpdateDto> updatedStocks,
        CancellationToken cancellationToken) =>
        updatedStocks.Count > 0
            ? hubContext.Clients.All.SendAsync("StockUpdated", updatedStocks, cancellationToken)
            : Task.CompletedTask;
}
