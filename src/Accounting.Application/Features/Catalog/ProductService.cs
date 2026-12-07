using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Enums;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Catalog;

public sealed record ProductFilterRequest(
    string? Search = null,
    Guid? CategoryId = null,
    string? StockStatus = null,
    bool? IsActive = null);

public sealed record ProductQuickSearchDto(
    Guid Id,
    string Sku,
    string? Barcode,
    string Name,
    string UnitName,
    decimal DefaultSalePrice,
    [property: CostSensitive] decimal? CurrentAvgCost,
    decimal CurrentStock,
    string? Specification);

public sealed record CreateProductRequest(
    string? Sku,
    string? Barcode,
    string Name,
    Guid? CategoryId,
    Guid UnitId,
    decimal DefaultSalePrice,
    decimal MinStock = 0m,
    string? Specification = null,
    string? Notes = null,
    decimal OpeningStock = 0m,
    decimal OpeningCost = 0m);

public sealed record UpdateProductRequest(
    string Sku,
    string? Barcode,
    string Name,
    Guid? CategoryId,
    Guid UnitId,
    decimal DefaultSalePrice,
    decimal MinStock,
    string? Specification,
    string? Notes,
    bool IsActive);

public sealed record SetOpeningStockRequest(
    decimal Quantity,
    decimal UnitCost,
    DateTimeOffset? TransactionDate = null,
    string? Notes = null);

public sealed record DeleteProductResult(bool SoftDeleted, string Message);

public sealed record PagedProductListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<ProductSummaryDto> Items);

public sealed class CreateProductRequestValidator : AbstractValidator<CreateProductRequest>
{
    public CreateProductRequestValidator()
    {
        RuleFor(x => x.Sku).MaximumLength(64);
        RuleFor(x => x.Barcode).MaximumLength(64);
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên hàng hóa không được để trống.")
            .MaximumLength(250);
        RuleFor(x => x.UnitId).NotEmpty().WithMessage("Vui lòng chọn đơn vị tính.");
        RuleFor(x => x.DefaultSalePrice).GreaterThanOrEqualTo(0m).WithMessage("Giá bán không được âm.");
        RuleFor(x => x.MinStock).GreaterThanOrEqualTo(0m).WithMessage("Tồn tối thiểu không được âm.");
        RuleFor(x => x.OpeningStock).GreaterThanOrEqualTo(0m).WithMessage("Tồn đầu kỳ không được âm.");
        RuleFor(x => x.OpeningCost).GreaterThanOrEqualTo(0m).WithMessage("Giá vốn đầu kỳ không được âm.");
        RuleFor(x => x.Specification).MaximumLength(250);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public sealed class UpdateProductRequestValidator : AbstractValidator<UpdateProductRequest>
{
    public UpdateProductRequestValidator()
    {
        RuleFor(x => x.Sku)
            .NotEmpty().WithMessage("Mã hàng (SKU) không được để trống.")
            .MaximumLength(64);
        RuleFor(x => x.Barcode).MaximumLength(64);
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên hàng hóa không được để trống.")
            .MaximumLength(250);
        RuleFor(x => x.UnitId).NotEmpty().WithMessage("Vui lòng chọn đơn vị tính.");
        RuleFor(x => x.DefaultSalePrice).GreaterThanOrEqualTo(0m).WithMessage("Giá bán không được âm.");
        RuleFor(x => x.MinStock).GreaterThanOrEqualTo(0m).WithMessage("Tồn tối thiểu không được âm.");
        RuleFor(x => x.Specification).MaximumLength(250);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public sealed class SetOpeningStockRequestValidator : AbstractValidator<SetOpeningStockRequest>
{
    public SetOpeningStockRequestValidator()
    {
        RuleFor(x => x.Quantity).GreaterThanOrEqualTo(0m).WithMessage("Số lượng tồn đầu kỳ không được âm.");
        RuleFor(x => x.UnitCost).GreaterThanOrEqualTo(0m).WithMessage("Giá vốn đầu kỳ không được âm.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public interface IProductQuickSearchQuery
{
    Task<IReadOnlyList<ProductQuickSearchDto>> SearchAsync(
        string query,
        bool includeCost,
        int limit = 20,
        CancellationToken cancellationToken = default);
}

public interface IProductService
{
    Task<IReadOnlyList<ProductSummaryDto>> SearchListAsync(ProductFilterRequest filter, CancellationToken cancellationToken = default);
    Task<PagedProductListResponse> SearchPagedAsync(ProductFilterRequest filter, int page = 1, int pageSize = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductQuickSearchDto>> QuickSearchAsync(string query, int limit = 20, CancellationToken cancellationToken = default);
    Task<ProductSummaryDto> CreateAsync(CreateProductRequest request, CancellationToken cancellationToken = default);
    Task<ProductSummaryDto> UpdateAsync(Guid id, UpdateProductRequest request, CancellationToken cancellationToken = default);
    Task<DeleteProductResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ProductSummaryDto> SetOpeningStockAsync(Guid id, SetOpeningStockRequest request, CancellationToken cancellationToken = default);
}

public sealed class ProductService(
    IAccountingDbContext dbContext,
    IProductQuickSearchQuery quickSearchQuery,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IPeriodLockService periodLockService,
    IValidator<CreateProductRequest> createValidator,
    IValidator<UpdateProductRequest> updateValidator,
    IValidator<SetOpeningStockRequest> openingStockValidator) : IProductService
{
    public async Task<IReadOnlyList<ProductSummaryDto>> SearchListAsync(
        ProductFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;
        IQueryable<Product> query = await BuildFilteredQueryAsync(filter, cancellationToken);

        return await ProjectSummary(query, canViewCost)
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedProductListResponse> SearchPagedAsync(
        ProductFilterRequest filter,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        int resolvedPage = Math.Max(1, page);
        int resolvedPageSize = Math.Clamp(pageSize, 1, 200);
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        IQueryable<Product> query = await BuildFilteredQueryAsync(filter, cancellationToken);
        int totalCount = await query.CountAsync(cancellationToken);

        List<ProductSummaryDto> items = await ProjectSummary(query, canViewCost)
            .Skip((resolvedPage - 1) * resolvedPageSize)
            .Take(resolvedPageSize)
            .ToListAsync(cancellationToken);

        return new PagedProductListResponse(totalCount, resolvedPage, resolvedPageSize, items);
    }

    private async Task<IQueryable<Product>> BuildFilteredQueryAsync(
        ProductFilterRequest filter,
        CancellationToken cancellationToken)
    {
        IQueryable<Product> query = dbContext.Products.AsNoTracking();

        if (filter.IsActive.HasValue)
        {
            query = query.Where(p => p.IsActive == filter.IsActive.Value);
        }

        if (filter.CategoryId.HasValue)
        {
            List<Guid> categoryIds = await GetCategoryAndDescendantIdsAsync(filter.CategoryId.Value, cancellationToken);
            query = query.Where(p => p.CategoryId.HasValue && categoryIds.Contains(p.CategoryId.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.StockStatus))
        {
            query = filter.StockStatus switch
            {
                "in_stock" => query.Where(p => p.CurrentStock > 0m),
                "out_of_stock" => query.Where(p => p.CurrentStock <= 0m),
                "low_stock" => query.Where(p => p.CurrentStock <= p.MinStock),
                _ => query
            };
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string skuUpper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);
            query = query.Where(p =>
                EF.Functions.Like(p.Sku, $"%{skuUpper}%") ||
                (p.Barcode != null && p.Barcode == raw) ||
                EF.Functions.Like(p.NormalizedName, $"%{normalized}%"));
        }

        return query.OrderBy(p => p.Sku);
    }

    private static IQueryable<ProductSummaryDto> ProjectSummary(IQueryable<Product> query, bool canViewCost) =>
        query.Select(p => new ProductSummaryDto(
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
            p.Notes));

    public async Task<IReadOnlyList<ProductQuickSearchDto>> QuickSearchAsync(
        string query,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        int safeLimit = Math.Clamp(limit, 1, 50);
        return await quickSearchQuery.SearchAsync(
            query.Trim(),
            currentUserService.CanViewCostAndProfit,
            safeLimit,
            cancellationToken);
    }

    public async Task<ProductSummaryDto> CreateAsync(
        CreateProductRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);

        Unit unit = await dbContext.Units
            .FirstOrDefaultAsync(u => u.Id == request.UnitId && u.IsActive, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đơn vị tính với ID '{request.UnitId}'.");

        Category? category = null;
        if (request.CategoryId.HasValue)
        {
            category = await dbContext.Categories
                .FirstOrDefaultAsync(c => c.Id == request.CategoryId.Value && c.IsActive, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy nhóm hàng với ID '{request.CategoryId.Value}'.");
        }

        string? barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();
        if (barcode is not null)
        {
            bool barcodeExists = await dbContext.Products
                .AnyAsync(p => p.Barcode == barcode, cancellationToken);
            if (barcodeExists)
            {
                throw new ConflictException($"Mã vạch '{barcode}' đã được sử dụng cho sản phẩm khác.", "PRODUCT_BARCODE_DUPLICATE");
            }
        }

        string? manualSku = string.IsNullOrWhiteSpace(request.Sku)
            ? null
            : request.Sku.Trim().ToUpperInvariant();
        if (manualSku is not null)
        {
            bool skuExists = await dbContext.Products
                .AnyAsync(p => p.Sku == manualSku, cancellationToken);
            if (skuExists)
            {
                throw new ConflictException($"Mã hàng (SKU) '{manualSku}' đã tồn tại.", "PRODUCT_SKU_DUPLICATE");
            }
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string name = request.Name.Trim();
        decimal openingQty = AccountingMath.RoundQuantity(request.OpeningStock);
        decimal openingCost = AccountingMath.RoundUnitPrice(request.OpeningCost);
        if (openingQty > 0m)
        {
            await periodLockService.EnsureTransactionDateOpenAsync(
                now,
                "tạo hàng hóa có tồn kho đầu kỳ",
                cancellationToken);
        }

        Product? product = null;
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            string sku;
            if (manualSku is null)
            {
                int nextNum = await dbContext.GetNextDocumentSequenceAsync("SP-", 1, cancellationToken);
                sku = CodeSequenceHelper.FormatSequenceCode("SP-", nextNum, 5);
            }
            else
            {
                sku = manualSku;
                if (CodeSequenceHelper.TryExtractNumericSuffix(sku, "SP-", out int manualNum))
                {
                    await dbContext.SyncDocumentSequenceFloorAsync("SP-", manualNum, cancellationToken);
                }
            }

            product = new Product
            {
                Sku = sku,
                Barcode = barcode,
                Name = name,
                NormalizedName = VietnameseTextNormalizer.Normalize(name),
                CategoryId = category?.Id,
                UnitId = unit.Id,
                DefaultSalePrice = AccountingMath.RoundUnitPrice(request.DefaultSalePrice),
                CurrentAvgCost = openingQty > 0m || openingCost > 0m ? openingCost : 0m,
                CurrentStock = openingQty,
                MinStock = AccountingMath.RoundQuantity(request.MinStock),
                Specification = string.IsNullOrWhiteSpace(request.Specification) ? null : request.Specification.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                IsActive = true,
                CreatedAt = now,
                CreatedBy = currentUserService.Username
            };

            dbContext.Products.Add(product);

            if (openingQty > 0m)
            {
                dbContext.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = product.Id,
                    TransactionDate = now,
                    RefType = InventoryRefType.Adjustment,
                    RefId = product.Id,
                    RefCode = $"DK-{product.Sku}",
                    QtyChange = openingQty,
                    UnitCost = openingCost,
                    TotalCostChange = AccountingMath.RoundMoney(openingQty * openingCost),
                    BalanceQtyAfter = openingQty,
                    AvgCostAfter = openingCost,
                    Notes = "Khởi tạo tồn đầu kỳ khi tạo mới sản phẩm",
                    CreatedAt = now,
                    CreatedBy = currentUserService.Username
                });
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }

        return new ProductSummaryDto(
            product.Id,
            product.Sku,
            product.Barcode,
            product.Name,
            product.CategoryId,
            category?.Name,
            product.UnitId,
            unit.Name,
            product.DefaultSalePrice,
            currentUserService.CanViewCostAndProfit ? product.CurrentAvgCost : null,
            product.CurrentStock,
            product.MinStock,
            product.Specification,
            product.IsActive,
            product.Notes);
    }

    public async Task<ProductSummaryDto> UpdateAsync(
        Guid id,
        UpdateProductRequest request,
        CancellationToken cancellationToken = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, cancellationToken);

        Product product = await dbContext.Products
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hàng hóa với ID '{id}'.");

        Unit unit = await dbContext.Units
            .FirstOrDefaultAsync(u => u.Id == request.UnitId && u.IsActive, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đơn vị tính với ID '{request.UnitId}'.");

        Category? category = null;
        if (request.CategoryId.HasValue)
        {
            category = await dbContext.Categories
                .FirstOrDefaultAsync(c => c.Id == request.CategoryId.Value && c.IsActive, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy nhóm hàng với ID '{request.CategoryId.Value}'.");
        }

        string sku = request.Sku.Trim().ToUpperInvariant();
        bool skuExists = await dbContext.Products
            .AnyAsync(p => p.Id != id && p.Sku == sku, cancellationToken);
        if (skuExists)
        {
            throw new ConflictException($"Mã hàng (SKU) '{sku}' đã tồn tại.", "PRODUCT_SKU_DUPLICATE");
        }

        string? barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();
        if (barcode is not null)
        {
            bool barcodeExists = await dbContext.Products
                .AnyAsync(p => p.Id != id && p.Barcode == barcode, cancellationToken);
            if (barcodeExists)
            {
                throw new ConflictException($"Mã vạch '{barcode}' đã được sử dụng cho sản phẩm khác.", "PRODUCT_BARCODE_DUPLICATE");
            }
        }

        string name = request.Name.Trim();
        product.Sku = sku;
        product.Barcode = barcode;
        product.Name = name;
        product.NormalizedName = VietnameseTextNormalizer.Normalize(name);
        product.CategoryId = category?.Id;
        product.UnitId = unit.Id;
        product.DefaultSalePrice = AccountingMath.RoundUnitPrice(request.DefaultSalePrice);
        product.MinStock = AccountingMath.RoundQuantity(request.MinStock);
        product.Specification = string.IsNullOrWhiteSpace(request.Specification) ? null : request.Specification.Trim();
        product.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        product.IsActive = request.IsActive;
        product.UpdatedAt = dateTimeProvider.UtcNow;
        product.UpdatedBy = currentUserService.Username;

        await dbContext.SaveChangesAsync(cancellationToken);

        return new ProductSummaryDto(
            product.Id,
            product.Sku,
            product.Barcode,
            product.Name,
            product.CategoryId,
            category?.Name,
            product.UnitId,
            unit.Name,
            product.DefaultSalePrice,
            currentUserService.CanViewCostAndProfit ? product.CurrentAvgCost : null,
            product.CurrentStock,
            product.MinStock,
            product.Specification,
            product.IsActive,
            product.Notes);
    }

    public async Task<DeleteProductResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Product product = await dbContext.Products
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hàng hóa với ID '{id}'.");

        bool hasTransactions =
            await dbContext.InventoryTransactions.AnyAsync(t => t.ProductId == id, cancellationToken) ||
            await dbContext.PurchaseInvoiceItems.AnyAsync(i => i.ProductId == id, cancellationToken) ||
            await dbContext.SalesInvoiceItems.AnyAsync(i => i.ProductId == id, cancellationToken) ||
            await dbContext.StocktakeVoucherItems.AnyAsync(i => i.ProductId == id, cancellationToken);

        if (hasTransactions)
        {
            product.IsActive = false;
            product.UpdatedAt = dateTimeProvider.UtcNow;
            product.UpdatedBy = currentUserService.Username;
            await dbContext.SaveChangesAsync(cancellationToken);

            return new DeleteProductResult(
                true,
                $"Sản phẩm '{product.Sku}' đã phát sinh giao dịch nên được chuyển sang trạng thái ngừng kinh doanh.");
        }

        dbContext.Products.Remove(product);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new DeleteProductResult(false, $"Đã xóa vĩnh viễn sản phẩm '{product.Sku}'.");
    }

    public async Task<ProductSummaryDto> SetOpeningStockAsync(
        Guid id,
        SetOpeningStockRequest request,
        CancellationToken cancellationToken = default)
    {
        await openingStockValidator.ValidateAndThrowAsync(request, cancellationToken);
        DateTimeOffset txDateCheck = request.TransactionDate ?? dateTimeProvider.UtcNow;
        await periodLockService.EnsureTransactionDateOpenAsync(txDateCheck, "nhập/điều chỉnh tồn kho đầu kỳ", cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            await dbContext.LockProductsForUpdateAsync([id], cancellationToken);

            Product product = await dbContext.Products
                .Include(p => p.Category)
                .Include(p => p.Unit)
                .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hàng hóa với ID '{id}'.");

            bool hasInvoiceHistory =
                await dbContext.PurchaseInvoiceItems.AnyAsync(i => i.ProductId == id, cancellationToken) ||
                await dbContext.SalesInvoiceItems.AnyAsync(i => i.ProductId == id, cancellationToken) ||
                await dbContext.PurchaseReturnItems.AnyAsync(i => i.ProductId == id, cancellationToken) ||
                await dbContext.SalesReturnItems.AnyAsync(i => i.ProductId == id, cancellationToken) ||
                await dbContext.InventoryTransactions.AnyAsync(
                    t => t.ProductId == id && !t.IsVoided && t.RefType != InventoryRefType.Adjustment,
                    cancellationToken);

            if (hasInvoiceHistory)
            {
                throw new BusinessRuleException(
                    "Sản phẩm đã phát sinh hóa đơn mua/bán, không thể nhập lại tồn đầu kỳ.",
                    "OPENING_STOCK_ALREADY_TRANSACTED");
            }

            decimal targetQty = AccountingMath.RoundQuantity(request.Quantity);
            decimal targetCost = targetQty > 0m ? AccountingMath.RoundUnitPrice(request.UnitCost) : 0m;
            DateTimeOffset txDate = (request.TransactionDate ?? dateTimeProvider.UtcNow).ToUniversalTime();
            DateTimeOffset now = dateTimeProvider.UtcNow;
            string actor = currentUserService.Username;

            List<InventoryTransaction> existingOpenings = await dbContext.InventoryTransactions
                .Where(t => t.ProductId == id && !t.IsVoided && t.RefType == InventoryRefType.Adjustment)
                .OrderBy(t => t.TransactionDate)
                .ThenBy(t => t.CreatedAt)
                .ToListAsync(cancellationToken);

            foreach (InventoryTransaction existing in existingOpenings)
            {
                await periodLockService.EnsureTransactionDateOpenAsync(
                    existing.TransactionDate,
                    "cập nhật tồn kho đầu kỳ",
                    cancellationToken);
                existing.IsVoided = true;
            }

            decimal targetValue = AccountingMath.RoundMoney(targetQty * targetCost);

            product.CurrentStock = targetQty;
            product.CurrentAvgCost = targetCost;
            product.UpdatedAt = now;
            product.UpdatedBy = actor;

            if (targetQty > 0m)
            {
                dbContext.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = product.Id,
                    TransactionDate = txDate,
                    RefType = InventoryRefType.Adjustment,
                    RefId = product.Id,
                    RefCode = $"DK-{product.Sku}",
                    QtyChange = targetQty,
                    UnitCost = targetCost,
                    TotalCostChange = targetValue,
                    BalanceQtyAfter = targetQty,
                    AvgCostAfter = targetCost,
                    Notes = string.IsNullOrWhiteSpace(request.Notes) ? "Nhập tồn đầu kỳ" : request.Notes.Trim(),
                    CreatedAt = now,
                    CreatedBy = actor
                });
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return new ProductSummaryDto(
                product.Id,
                product.Sku,
                product.Barcode,
                product.Name,
                product.CategoryId,
                product.Category?.Name,
                product.UnitId,
                product.Unit?.Name ?? string.Empty,
                product.DefaultSalePrice,
                currentUserService.CanViewCostAndProfit ? product.CurrentAvgCost : null,
                product.CurrentStock,
                product.MinStock,
                product.Specification,
                product.IsActive,
                product.Notes);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private async Task<List<Guid>> GetCategoryAndDescendantIdsAsync(Guid rootId, CancellationToken cancellationToken)
    {
        var all = await dbContext.Categories
            .AsNoTracking()
            .Select(c => new { c.Id, c.ParentId })
            .ToListAsync(cancellationToken);

        HashSet<Guid> result = [rootId];
        bool added = true;
        while (added)
        {
            added = false;
            foreach (var item in all)
            {
                if (item.ParentId.HasValue && result.Contains(item.ParentId.Value) && result.Add(item.Id))
                {
                    added = true;
                }
            }
        }

        return result.ToList();
    }
}
