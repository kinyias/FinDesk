using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Sales;
using Accounting.Application.Security;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Catalog;

public sealed record ProductSummaryDto(
    Guid Id,
    string Sku,
    string? Barcode,
    string Name,
    Guid? CategoryId,
    string? CategoryName,
    Guid UnitId,
    string UnitName,
    decimal DefaultSalePrice,
    [property: CostSensitive] decimal? CurrentAvgCost,
    decimal CurrentStock,
    decimal MinStock,
    string? Specification,
    bool IsActive,
    string? Notes = null);

public interface IProductReadService
{
    Task<IReadOnlyList<ProductSummaryDto>> GetListAsync(CancellationToken cancellationToken = default);
    Task<ProductSummaryDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductStockDto>> GetStocksByIdsAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken = default);
}

public sealed class ProductReadService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService) : IProductReadService
{
    public async Task<IReadOnlyList<ProductSummaryDto>> GetListAsync(CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        return await dbContext.Products
            .AsNoTracking()
            .OrderBy(p => p.Sku)
            .Select(p => new ProductSummaryDto(
                p.Id,
                p.Sku,
                p.Barcode,
                p.Name,
                p.CategoryId,
                p.Category != null ? p.Category.Name : null,
                p.UnitId,
                p.Unit != null ? p.Unit.Name : string.Empty,
                p.DefaultSalePrice,
                canViewCost ? p.CurrentAvgCost : null,
                p.CurrentStock,
                p.MinStock,
                p.Specification,
                p.IsActive,
                p.Notes))
            .ToListAsync(cancellationToken);
    }

    public async Task<ProductSummaryDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        ProductSummaryDto? dto = await dbContext.Products
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new ProductSummaryDto(
                p.Id,
                p.Sku,
                p.Barcode,
                p.Name,
                p.CategoryId,
                p.Category != null ? p.Category.Name : null,
                p.UnitId,
                p.Unit != null ? p.Unit.Name : string.Empty,
                p.DefaultSalePrice,
                canViewCost ? p.CurrentAvgCost : null,
                p.CurrentStock,
                p.MinStock,
                p.Specification,
                p.IsActive,
                p.Notes))
            .FirstOrDefaultAsync(cancellationToken);

        return dto ?? throw new NotFoundException($"Không tìm thấy hàng hóa với ID '{id}'.");
    }

    public async Task<IReadOnlyList<ProductStockDto>> GetStocksByIdsAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0)
        {
            return [];
        }

        List<Guid> distinctIds = productIds.Distinct().Take(200).ToList();

        return await dbContext.Products
            .AsNoTracking()
            .Where(p => distinctIds.Contains(p.Id))
            .Select(p => new ProductStockDto(p.Id, p.Sku, p.Name, p.CurrentStock))
            .ToListAsync(cancellationToken);
    }
}
