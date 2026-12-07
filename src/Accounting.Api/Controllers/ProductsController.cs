using System.Globalization;
using Accounting.Api.Hubs;
using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Inventory;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/products")]
[Authorize]
public sealed class ProductsController(
    IProductReadService productReadService,
    IProductService productService,
    IProductExcelService productExcelService,
    IStocktakeService stocktakeService,
    ICurrentUserService currentUserService,
    IHubContext<LanSyncHub> hubContext) : ControllerBase
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProductSummaryDto>>> GetList(
        [FromQuery] string? search = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] string? stockStatus = null,
        [FromQuery] bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        ProductFilterRequest filter = new(search, categoryId, stockStatus, isActive);
        return Ok(await productService.SearchListAsync(filter, cancellationToken));
    }

    [HttpGet("paged")]
    public async Task<ActionResult<PagedProductListResponse>> GetPaged(
        [FromQuery] string? search = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] string? stockStatus = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        ProductFilterRequest filter = new(search, categoryId, stockStatus, isActive);
        return Ok(await productService.SearchPagedAsync(filter, page, pageSize, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ProductSummaryDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await productReadService.GetByIdAsync(id, cancellationToken));
    }

    [HttpGet("quick-search")]
    public async Task<ActionResult<IReadOnlyList<ProductQuickSearchDto>>> QuickSearch(
        [FromQuery] string q = "",
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        return Ok(await productService.QuickSearchAsync(q, limit, cancellationToken));
    }

    [HttpPost("stocks")]
    public async Task<ActionResult<IReadOnlyList<Application.Features.Sales.ProductStockDto>>> GetStocksByIds(
        [FromBody] IReadOnlyCollection<Guid>? productIds,
        CancellationToken cancellationToken = default)
    {
        if (productIds is null || productIds.Count == 0)
        {
            return Ok(Array.Empty<Application.Features.Sales.ProductStockDto>());
        }

        return Ok(await productReadService.GetStocksByIdsAsync(productIds, cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<ProductSummaryDto>> Create(
        [FromBody] CreateProductRequest request,
        CancellationToken cancellationToken)
    {
        ProductSummaryDto created = await productService.CreateAsync(request, cancellationToken);
        if (created.CurrentStock > 0m)
        {
            await hubContext.Clients.All.SendAsync(
                "StockUpdated",
                new[] { new StocktakeStockUpdateDto(created.Id, created.Sku, created.Name, created.CurrentStock) },
                cancellationToken);
        }
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<ProductSummaryDto>> Update(
        Guid id,
        [FromBody] UpdateProductRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await productService.UpdateAsync(id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<DeleteProductResult>> Delete(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await productService.DeleteAsync(id, cancellationToken));
    }

    [HttpPost("{id:guid}/opening-balance")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<ProductSummaryDto>> SetOpeningStock(
        Guid id,
        [FromBody] SetOpeningStockRequest request,
        CancellationToken cancellationToken)
    {
        ProductSummaryDto updated = await productService.SetOpeningStockAsync(id, request, cancellationToken);
        await hubContext.Clients.All.SendAsync(
            "StockUpdated",
            new[] { new StocktakeStockUpdateDto(updated.Id, updated.Sku, updated.Name, updated.CurrentStock) },
            cancellationToken);
        return Ok(updated);
    }

    [HttpPost("{id:guid}/adjust-stock")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<AdjustProductStockResult>> AdjustStock(
        Guid id,
        [FromBody] AdjustProductStockRequest request,
        CancellationToken cancellationToken)
    {
        AdjustProductStockResult result = await stocktakeService.AdjustProductStockAsync(id, request, cancellationToken);
        if (result.UpdatedStocks.Count > 0)
        {
            await hubContext.Clients.All.SendAsync("StockUpdated", result.UpdatedStocks, cancellationToken);
        }

        return Ok(result);
    }

    [HttpGet("import-template")]
    public IActionResult DownloadImportTemplate()
    {
        byte[] bytes = productExcelService.GenerateImportTemplate();
        return File(bytes, XlsxContentType, "FinDesk_Mau_Import_HangHoa.xlsx");
    }

    [HttpPost("import/preview")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ProductImportPreviewResponse>> PreviewImport(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new BusinessRuleException("Vui lòng chọn file Excel (.xlsx) hợp lệ.");
        }

        await using Stream stream = file.OpenReadStream();
        return Ok(await productExcelService.PreviewImportAsync(stream, cancellationToken));
    }

    [HttpPost("import/confirm")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ProductImportConfirmResponse>> ConfirmImport(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new BusinessRuleException("Vui lòng chọn file Excel (.xlsx) hợp lệ.");
        }

        await using Stream stream = file.OpenReadStream();
        ProductImportConfirmResponse result = await productExcelService.ConfirmImportAsync(stream, cancellationToken);
        if (result.ImportedCount > 0)
        {
            await hubContext.Clients.All.SendAsync(
                "StockUpdated",
                Array.Empty<StocktakeStockUpdateDto>(),
                cancellationToken);
        }
        return Ok(result);
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] string? search = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] string? stockStatus = null,
        [FromQuery] bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        ProductFilterRequest filter = new(search, categoryId, stockStatus, isActive);
        byte[] bytes = await productExcelService.ExportProductsAsync(
            filter,
            currentUserService.CanViewCostAndProfit,
            cancellationToken);

        return File(
            bytes,
            XlsxContentType,
            $"FinDesk_HangHoa_{VietnamTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}.xlsx");
    }
}
