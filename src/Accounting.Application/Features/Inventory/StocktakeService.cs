using System.Globalization;
using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Inventory;

public interface IStocktakeService
{
    Task<StocktakeListResponse> GetListAsync(
        StocktakeFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<StocktakeDetailDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<StocktakeDetailDto> CreateDraftAsync(
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default);

    Task<StocktakeDetailDto> UpdateDraftAsync(
        Guid id,
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default);

    Task<StocktakeCompletionResult> CompleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<StocktakeCompletionResult> CreateAndCompleteAsync(
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default);

    Task<StocktakeCompletionResult> UpdateAndCompleteAsync(
        Guid id,
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default);

    Task<StocktakeCompletionResult> CancelAsync(
        Guid id,
        CancelStocktakeRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StocktakeStockUpdateDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<AdjustProductStockResult> AdjustProductStockAsync(
        Guid productId,
        AdjustProductStockRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StocktakePreviewStateItemDto>> PreviewStateAtDateAsync(
        StocktakePreviewStateRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class StocktakeService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IPeriodLockService periodLockService,
    IRecalculateCostEngine recalculateCostEngine,
    IValidator<SaveStocktakeRequest> saveValidator,
    IValidator<AdjustProductStockRequest> adjustValidator,
    IValidator<CancelStocktakeRequest> cancelValidator) : IStocktakeService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StocktakeListResponse> GetListAsync(
        StocktakeFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        IQueryable<StocktakeVoucher> query = dbContext.StocktakeVouchers.AsNoTracking();

        if (filter.FromDate.HasValue)
        {
            DateTimeOffset from = filter.FromDate.Value.ToUniversalTime();
            query = query.Where(v => v.StocktakeDate >= from);
        }

        if (filter.ToDate.HasValue)
        {
            DateTimeOffset to = filter.ToDate.Value.ToUniversalTime();
            query = query.Where(v => v.StocktakeDate <= to);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(v => v.Status == filter.Status.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string upper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);

            query = query.Where(v =>
                EF.Functions.Like(v.Code, $"%{upper}%") ||
                (v.Notes != null && EF.Functions.Like(v.Notes, $"%{raw}%")) ||
                v.Items.Any(i =>
                    i.Product != null &&
                    (EF.Functions.Like(i.Product.Sku, $"%{upper}%") ||
                     EF.Functions.Like(i.Product.NormalizedName, $"%{normalized}%"))));
        }

        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 100);
        int totalCount = await query.CountAsync(cancellationToken);

        bool canViewCost = currentUserService.CanViewCostAndProfit;

        var rows = await query
            .OrderByDescending(v => v.StocktakeDate)
            .ThenByDescending(v => v.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(v => new
            {
                v.Id,
                v.Code,
                v.StocktakeDate,
                v.Status,
                v.Notes,
                v.CreatedAt,
                v.CreatedBy,
                ItemCount = v.Items.Count,
                IncreaseItemCount = v.Items.Count(i => i.VarianceQty > 0m),
                DecreaseItemCount = v.Items.Count(i => i.VarianceQty < 0m),
                MatchedItemCount = v.Items.Count(i => i.VarianceQty == 0m),
                TotalIncreaseQty = v.Items.Where(i => i.VarianceQty > 0m).Sum(i => (decimal?)i.VarianceQty) ?? 0m,
                TotalDecreaseQty = v.Items.Where(i => i.VarianceQty < 0m).Sum(i => (decimal?)(-i.VarianceQty)) ?? 0m,
                TotalIncreaseValue = v.Items.Where(i => i.VarianceValue > 0m).Sum(i => (decimal?)i.VarianceValue) ?? 0m,
                TotalDecreaseValue = v.Items.Where(i => i.VarianceValue < 0m).Sum(i => (decimal?)(-i.VarianceValue)) ?? 0m,
                NetVarianceValue = v.Items.Sum(i => (decimal?)i.VarianceValue) ?? 0m
            })
            .ToListAsync(cancellationToken);

        List<StocktakeSummaryDto> items = rows.Select(r => new StocktakeSummaryDto(
            r.Id,
            r.Code,
            r.StocktakeDate,
            r.Status,
            r.ItemCount,
            r.IncreaseItemCount,
            r.DecreaseItemCount,
            r.MatchedItemCount,
            AccountingMath.RoundQuantity(r.TotalIncreaseQty),
            AccountingMath.RoundQuantity(r.TotalDecreaseQty),
            canViewCost ? AccountingMath.RoundMoney(r.TotalIncreaseValue) : null,
            canViewCost ? AccountingMath.RoundMoney(r.TotalDecreaseValue) : null,
            canViewCost ? AccountingMath.RoundMoney(r.NetVarianceValue) : null,
            r.Notes,
            r.CreatedAt,
            r.CreatedBy)).ToList();

        return new StocktakeListResponse(totalCount, page, pageSize, items);
    }

    public Task<StocktakeDetailDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        GetDetailInternalAsync(id, cancellationToken);

    public async Task<StocktakeDetailDto> CreateDraftAsync(
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        DateTimeOffset stocktakeDate = request.StocktakeDate.ToUniversalTime();
        await EnsurePeriodUnlockedAsync(stocktakeDate, cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            List<Guid> orderedProductIds = ValidateNoDuplicateProductsAndOrderIds(request.Items);
            Dictionary<Guid, Product> productMap = await LoadActiveProductsAsync(orderedProductIds, cancellationToken);
            Dictionary<Guid, InventoryStateAtPoint> stateMap = await GetInventoryStateAtDateAsync(
                orderedProductIds,
                productMap,
                stocktakeDate,
                cancellationToken);

            DateTimeOffset now = dateTimeProvider.UtcNow;
            string actor = currentUserService.Username;
            string code = await GenerateNextCodeAsync(stocktakeDate, cancellationToken);

            StocktakeVoucher voucher = new()
            {
                Code = code,
                StocktakeDate = stocktakeDate,
                Status = InvoiceStatus.Draft,
                Notes = TrimOrNull(request.Notes),
                CreatedAt = now,
                CreatedBy = actor
            };

            UpsertVoucherItems(voucher, request.Items, stateMap);
            dbContext.StocktakeVouchers.Add(voucher);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return await GetDetailInternalAsync(voucher.Id, cancellationToken);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<StocktakeDetailDto> UpdateDraftAsync(
        Guid id,
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        DateTimeOffset stocktakeDate = request.StocktakeDate.ToUniversalTime();

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            StocktakeVoucher voucher = await dbContext.StocktakeVouchers
                .Include(v => v.Items)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu kiểm kê với ID '{id}'.");

            if (voucher.Status != InvoiceStatus.Draft)
            {
                throw new BusinessRuleException(
                    $"Chỉ được sửa phiếu kiểm kê ở trạng thái Phiếu tạm (hiện tại: {voucher.Status}).",
                    "STOCKTAKE_CANNOT_EDIT_NON_DRAFT");
            }

            await EnsurePeriodUnlockedAsync(voucher.StocktakeDate, cancellationToken);
            await EnsurePeriodUnlockedAsync(stocktakeDate, cancellationToken);

            List<Guid> orderedProductIds = ValidateNoDuplicateProductsAndOrderIds(request.Items);
            Dictionary<Guid, Product> productMap = await LoadActiveProductsAsync(orderedProductIds, cancellationToken);
            Dictionary<Guid, InventoryStateAtPoint> stateMap = await GetInventoryStateAtDateAsync(
                orderedProductIds,
                productMap,
                stocktakeDate,
                cancellationToken);

            DateTimeOffset targetVn = stocktakeDate.ToOffset(TimeSpan.FromHours(7));
            DateTimeOffset currentVn = voucher.StocktakeDate.ToOffset(TimeSpan.FromHours(7));
            if (targetVn.Year != currentVn.Year || targetVn.Month != currentVn.Month)
            {
                voucher.Code = await GenerateNextCodeAsync(stocktakeDate, cancellationToken);
            }

            voucher.StocktakeDate = stocktakeDate;
            voucher.Notes = TrimOrNull(request.Notes);
            voucher.UpdatedAt = dateTimeProvider.UtcNow;
            voucher.UpdatedBy = currentUserService.Username;

            UpsertVoucherItems(voucher, request.Items, stateMap);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return await GetDetailInternalAsync(voucher.Id, cancellationToken);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<StocktakeCompletionResult> CompleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            StocktakeVoucher voucher = await dbContext.StocktakeVouchers
                .Include(v => v.Items)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu kiểm kê với ID '{id}'.");

            if (voucher.Status != InvoiceStatus.Draft)
            {
                throw new BusinessRuleException(
                    $"Chỉ được hoàn thành phiếu kiểm kê ở trạng thái Phiếu tạm (hiện tại: {voucher.Status}).",
                    "STOCKTAKE_CANNOT_COMPLETE_STATE");
            }

            await EnsurePeriodUnlockedAsync(voucher.StocktakeDate, cancellationToken);
            await EnsurePeriodUnlockedAsync(dateTimeProvider.UtcNow, cancellationToken);

            List<SaveStocktakeItemRequest> itemInputs = voucher.Items
                .Select(i => new SaveStocktakeItemRequest(
                    i.ProductId,
                    i.ActualQty,
                    i.VarianceQty > 0m && i.UnitCost > 0m ? i.UnitCost : null,
                    i.Notes))
                .ToList();

            IReadOnlyList<StocktakeStockUpdateDto> updatedStocks = await CompleteInTransactionAsync(
                voucher,
                itemInputs,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            StocktakeDetailDto detail = await GetDetailInternalAsync(voucher.Id, cancellationToken);
            return new StocktakeCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<StocktakeCompletionResult> CreateAndCompleteAsync(
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        DateTimeOffset stocktakeDate = request.StocktakeDate.ToUniversalTime();
        await EnsurePeriodUnlockedAsync(stocktakeDate, cancellationToken);
        await EnsurePeriodUnlockedAsync(dateTimeProvider.UtcNow, cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            ValidateNoDuplicateProductsAndOrderIds(request.Items);

            DateTimeOffset now = dateTimeProvider.UtcNow;
            string actor = currentUserService.Username;
            string code = await GenerateNextCodeAsync(stocktakeDate, cancellationToken);

            StocktakeVoucher voucher = new()
            {
                Code = code,
                StocktakeDate = stocktakeDate,
                Status = InvoiceStatus.Draft,
                Notes = TrimOrNull(request.Notes),
                CreatedAt = now,
                CreatedBy = actor
            };

            dbContext.StocktakeVouchers.Add(voucher);

            IReadOnlyList<StocktakeStockUpdateDto> updatedStocks = await CompleteInTransactionAsync(
                voucher,
                request.Items,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            StocktakeDetailDto detail = await GetDetailInternalAsync(voucher.Id, cancellationToken);
            return new StocktakeCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<StocktakeCompletionResult> UpdateAndCompleteAsync(
        Guid id,
        SaveStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        DateTimeOffset stocktakeDate = request.StocktakeDate.ToUniversalTime();

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            StocktakeVoucher voucher = await dbContext.StocktakeVouchers
                .Include(v => v.Items)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu kiểm kê với ID '{id}'.");

            if (voucher.Status != InvoiceStatus.Draft)
            {
                throw new BusinessRuleException(
                    $"Chỉ được sửa và hoàn thành phiếu kiểm kê ở trạng thái Phiếu tạm (hiện tại: {voucher.Status}).",
                    "STOCKTAKE_CANNOT_COMPLETE_STATE");
            }

            await EnsurePeriodUnlockedAsync(voucher.StocktakeDate, cancellationToken);
            await EnsurePeriodUnlockedAsync(stocktakeDate, cancellationToken);
            await EnsurePeriodUnlockedAsync(dateTimeProvider.UtcNow, cancellationToken);

            ValidateNoDuplicateProductsAndOrderIds(request.Items);

            DateTimeOffset targetVn = stocktakeDate.ToOffset(TimeSpan.FromHours(7));
            DateTimeOffset currentVn = voucher.StocktakeDate.ToOffset(TimeSpan.FromHours(7));
            if (targetVn.Year != currentVn.Year || targetVn.Month != currentVn.Month)
            {
                voucher.Code = await GenerateNextCodeAsync(stocktakeDate, cancellationToken);
            }

            voucher.StocktakeDate = stocktakeDate;
            voucher.Notes = TrimOrNull(request.Notes);

            IReadOnlyList<StocktakeStockUpdateDto> updatedStocks = await CompleteInTransactionAsync(
                voucher,
                request.Items,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            StocktakeDetailDto detail = await GetDetailInternalAsync(voucher.Id, cancellationToken);
            return new StocktakeCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<StocktakeCompletionResult> CancelAsync(
        Guid id,
        CancelStocktakeRequest request,
        CancellationToken cancellationToken = default)
    {
        await cancelValidator.ValidateAndThrowAsync(request, cancellationToken);
        string reason = request.CancelReason.Trim();
        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            StocktakeVoucher voucher = await dbContext.StocktakeVouchers
                .Include(v => v.Items)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu kiểm kê với ID '{id}'.");

            if (voucher.Status != InvoiceStatus.Completed)
            {
                throw new BusinessRuleException(
                    $"Chỉ được hủy phiếu kiểm kê ở trạng thái Đã hoàn thành (hiện tại: {voucher.Status}).",
                    "STOCKTAKE_CANNOT_CANCEL_STATE");
            }

            await EnsurePeriodUnlockedAsync(voucher.StocktakeDate, cancellationToken);
            await EnsurePeriodUnlockedAsync(now, cancellationToken);

            IReadOnlyList<StocktakeStockUpdateDto> updatedStocks = await VoidLedgerAndRecalculateAsync(
                voucher,
                cancellationToken);

            voucher.Status = InvoiceStatus.Cancelled;
            voucher.CancelReason = reason;
            voucher.CancelledAt = now;
            voucher.CancelledBy = actor;
            voucher.UpdatedAt = now;
            voucher.UpdatedBy = actor;

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(StocktakeVoucher),
                EntityId = voucher.Id.ToString(),
                Action = "Cancel",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    voucher.Code,
                    voucher.StocktakeDate,
                    Status = nameof(InvoiceStatus.Completed)
                }, AuditJsonOptions),
                AfterJson = JsonSerializer.Serialize(new
                {
                    voucher.Code,
                    voucher.StocktakeDate,
                    Status = nameof(InvoiceStatus.Cancelled),
                    voucher.CancelReason
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            StocktakeDetailDto detail = await GetDetailInternalAsync(voucher.Id, cancellationToken);
            return new StocktakeCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<StocktakeStockUpdateDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            StocktakeVoucher voucher = await dbContext.StocktakeVouchers
                .Include(v => v.Items)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu kiểm kê với ID '{id}'.");

            if (voucher.Status != InvoiceStatus.Draft &&
                currentUserService.Role is not (UserRole.Admin or UserRole.Accountant))
            {
                throw new ForbiddenException(
                    "Chỉ Quản trị viên (Admin) hoặc Kế toán mới được phép xóa phiếu kiểm kê đã hoàn thành hoặc đã hủy.");
            }

            await EnsurePeriodUnlockedAsync(voucher.StocktakeDate, cancellationToken);
            if (voucher.Status != InvoiceStatus.Draft)
            {
                await EnsurePeriodUnlockedAsync(now, cancellationToken);
            }

            IReadOnlyList<StocktakeStockUpdateDto> updatedStocks = voucher.Status == InvoiceStatus.Completed
                ? await VoidLedgerAndRecalculateAsync(voucher, cancellationToken)
                : [];

            dbContext.StocktakeVouchers.Remove(voucher);
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(StocktakeVoucher),
                EntityId = voucher.Id.ToString(),
                Action = "Delete",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    voucher.Code,
                    voucher.StocktakeDate,
                    ItemCount = voucher.Items.Count,
                    Status = voucher.Status.ToString()
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return updatedStocks;
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<AdjustProductStockResult> AdjustProductStockAsync(
        Guid productId,
        AdjustProductStockRequest request,
        CancellationToken cancellationToken = default)
    {
        await adjustValidator.ValidateAndThrowAsync(request, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        DateTimeOffset txDate = (request.TransactionDate ?? now).ToUniversalTime();
        await EnsurePeriodUnlockedAsync(txDate, cancellationToken);
        await EnsurePeriodUnlockedAsync(now, cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            await dbContext.LockProductsForUpdateAsync([productId], cancellationToken);

            Product product = await dbContext.Products
                .Include(p => p.Category)
                .Include(p => p.Unit)
                .FirstOrDefaultAsync(p => p.Id == productId, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hàng hóa với ID '{productId}'.");

            if (!product.IsActive)
            {
                throw new BusinessRuleException(
                    $"Hàng hóa '{product.Sku} — {product.Name}' đã ngừng kinh doanh, không thể điều chỉnh tồn kho.");
            }

            Dictionary<Guid, Product> productMap = new() { [product.Id] = product };
            Dictionary<Guid, InventoryStateAtPoint> stateMap = await GetInventoryStateAtDateAsync(
                [productId],
                productMap,
                txDate,
                cancellationToken);

            InventoryStateAtPoint state = stateMap[productId];
            decimal actualQty = AccountingMath.RoundQuantity(request.ActualQty);
            decimal varianceQty = AccountingMath.RoundQuantity(actualQty - state.Quantity);

            if (varianceQty == 0m)
            {
                throw new BusinessRuleException(
                    "Số lượng thực tế khớp với tồn kho sổ sách tại thời điểm kiểm kê, không phát sinh chênh lệch để điều chỉnh.",
                    "STOCK_ADJUSTMENT_NO_VARIANCE");
            }

            string actor = currentUserService.Username;
            string code = await GenerateNextCodeAsync(txDate, cancellationToken);
            string notes = TrimOrNull(request.Notes) ?? "Điều chỉnh tồn kho nhanh";

            StocktakeVoucher voucher = new()
            {
                Code = code,
                StocktakeDate = txDate,
                Status = InvoiceStatus.Draft,
                Notes = notes,
                CreatedAt = now,
                CreatedBy = actor
            };

            dbContext.StocktakeVouchers.Add(voucher);

            IReadOnlyList<StocktakeStockUpdateDto> updatedStocks = await CompleteInTransactionAsync(
                voucher,
                [new SaveStocktakeItemRequest(productId, actualQty, request.UnitCost, notes)],
                cancellationToken,
                alreadyLockedProductMap: productMap,
                precomputedStateMap: stateMap);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            StocktakeDetailDto detail = await GetDetailInternalAsync(voucher.Id, cancellationToken);

            ProductSummaryDto productDto = new(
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

            return new AdjustProductStockResult(productDto, detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<StocktakePreviewStateItemDto>> PreviewStateAtDateAsync(
        StocktakePreviewStateRequest request,
        CancellationToken cancellationToken = default)
    {
        List<Guid> orderedProductIds = (request.ProductIds ?? [])
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        if (orderedProductIds.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, Product> productMap = await dbContext.Products
            .AsNoTracking()
            .Where(p => orderedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        List<Guid> existingIds = orderedProductIds.Where(productMap.ContainsKey).ToList();
        if (existingIds.Count == 0)
        {
            return [];
        }

        DateTimeOffset targetDateUtc = request.StocktakeDate.ToUniversalTime();
        Dictionary<Guid, InventoryStateAtPoint> stateMap = await GetInventoryStateAtDateAsync(
            existingIds,
            productMap,
            targetDateUtc,
            cancellationToken);

        bool canViewCost = currentUserService.CanViewCostAndProfit;
        return existingIds
            .Select(pid =>
            {
                InventoryStateAtPoint state = stateMap[pid];
                return new StocktakePreviewStateItemDto(
                    pid,
                    state.Quantity,
                    canViewCost ? state.AvgCost : null);
            })
            .ToList();
    }

    private async Task<IReadOnlyList<StocktakeStockUpdateDto>> CompleteInTransactionAsync(
        StocktakeVoucher voucher,
        IReadOnlyList<SaveStocktakeItemRequest> itemInputs,
        CancellationToken cancellationToken,
        Dictionary<Guid, Product>? alreadyLockedProductMap = null,
        Dictionary<Guid, InventoryStateAtPoint>? precomputedStateMap = null)
    {
        if (itemInputs.Count == 0)
        {
            throw new BusinessRuleException("Phiếu kiểm kê kho phải có ít nhất 1 mặt hàng.");
        }

        List<Guid> orderedProductIds = ValidateNoDuplicateProductsAndOrderIds(itemInputs);
        Dictionary<Guid, Product> productMap;
        if (alreadyLockedProductMap is not null)
        {
            productMap = alreadyLockedProductMap;
        }
        else
        {
            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            productMap = await LoadActiveProductsAsync(orderedProductIds, cancellationToken);
        }

        DateTimeOffset stocktakeDate = voucher.StocktakeDate.ToUniversalTime();
        Dictionary<Guid, InventoryStateAtPoint> stateMap = precomputedStateMap
            ?? await GetInventoryStateAtDateAsync(orderedProductIds, productMap, stocktakeDate, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        UpsertVoucherItems(voucher, itemInputs, stateMap);

        List<Guid> changedProductIds = [];
        List<StocktakeStockUpdateDto> updatedStocks = [];

        foreach (StocktakeVoucherItem voucherItem in voucher.Items)
        {
            Product product = productMap[voucherItem.ProductId];
            InventoryStateAtPoint state = stateMap[voucherItem.ProductId];

            if (voucherItem.VarianceQty != 0m)
            {
                changedProductIds.Add(product.Id);

                dbContext.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = product.Id,
                    TransactionDate = stocktakeDate,
                    RefType = InventoryRefType.Stocktake,
                    RefId = voucher.Id,
                    RefCode = voucher.Code,
                    QtyChange = voucherItem.VarianceQty,
                    UnitCost = voucherItem.UnitCost,
                    TotalCostChange = voucherItem.VarianceValue,
                    BalanceQtyAfter = voucherItem.ActualQty,
                    AvgCostAfter = state.AvgCost,
                    Notes = voucherItem.Notes ?? voucher.Notes ?? $"Kiểm kê kho {voucher.Code}",
                    CreatedAt = now,
                    CreatedBy = actor
                });
            }
        }

        voucher.StocktakeDate = stocktakeDate;
        voucher.Status = InvoiceStatus.Completed;
        voucher.UpdatedAt = now;
        voucher.UpdatedBy = actor;

        if (changedProductIds.Count > 0)
        {
            // Cần SaveChanges trước khi RecalculateProductsInTransactionAsync truy vấn lại InventoryTransactions vừa thêm
            await dbContext.SaveChangesAsync(cancellationToken);

            IReadOnlyList<ProductRecalculatedState> recalculated = await recalculateCostEngine.RecalculateProductsInTransactionAsync(
                changedProductIds,
                stocktakeDate,
                cancellationToken);

            updatedStocks = recalculated
                .Select(r => new StocktakeStockUpdateDto(r.ProductId, r.Sku, productMap[r.ProductId].Name, r.FinalStock))
                .ToList();
        }

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserService.UserId,
            UserName = actor,
            Timestamp = now,
            MachineName = currentUserService.MachineName,
            EntityName = nameof(StocktakeVoucher),
            EntityId = voucher.Id.ToString(),
            Action = "Complete",
            AfterJson = JsonSerializer.Serialize(new
            {
                voucher.Code,
                voucher.StocktakeDate,
                ItemCount = voucher.Items.Count,
                ChangedCount = changedProductIds.Count,
                TotalIncreaseQty = voucher.Items.Where(i => i.VarianceQty > 0m).Sum(i => i.VarianceQty),
                TotalDecreaseQty = voucher.Items.Where(i => i.VarianceQty < 0m).Sum(i => -i.VarianceQty),
                NetVarianceValue = voucher.Items.Sum(i => i.VarianceValue),
                Status = nameof(InvoiceStatus.Completed)
            }, AuditJsonOptions)
        });

        return updatedStocks;
    }

    private async Task<IReadOnlyList<StocktakeStockUpdateDto>> VoidLedgerAndRecalculateAsync(
        StocktakeVoucher voucher,
        CancellationToken cancellationToken)
    {
        List<InventoryTransaction> ledgerTxs = await dbContext.InventoryTransactions
            .Where(t => !t.IsVoided &&
                        t.RefType == InventoryRefType.Stocktake &&
                        t.RefId == voucher.Id)
            .ToListAsync(cancellationToken);

        List<Guid> orderedProductIds = ledgerTxs
            .Select(t => t.ProductId)
            .Distinct()
            .OrderBy(pid => pid)
            .ToList();

        if (orderedProductIds.Count == 0)
        {
            return [];
        }

        await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);

        Dictionary<Guid, string> productNameById = await dbContext.Products
            .AsNoTracking()
            .Where(p => orderedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        foreach (InventoryTransaction ledgerTx in ledgerTxs)
        {
            ledgerTx.IsVoided = true;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        IReadOnlyList<ProductRecalculatedState> recalculated = await recalculateCostEngine.RecalculateProductsInTransactionAsync(
            orderedProductIds,
            voucher.StocktakeDate,
            cancellationToken);

        return recalculated
            .Select(r => new StocktakeStockUpdateDto(
                r.ProductId,
                r.Sku,
                productNameById.GetValueOrDefault(r.ProductId, string.Empty),
                r.FinalStock))
            .ToList();
    }

    private static List<Guid> ValidateNoDuplicateProductsAndOrderIds(IReadOnlyList<SaveStocktakeItemRequest> items)
    {
        HashSet<Guid> seen = [];
        foreach (SaveStocktakeItemRequest item in items)
        {
            if (!seen.Add(item.ProductId))
            {
                throw new BusinessRuleException(
                    "Mỗi sản phẩm chỉ được xuất hiện 1 dòng trong cùng một phiếu kiểm kê.",
                    "STOCKTAKE_DUPLICATE_PRODUCT");
            }
        }

        return seen.OrderBy(id => id).ToList();
    }

    private async Task<Dictionary<Guid, Product>> LoadActiveProductsAsync(
        List<Guid> orderedProductIds,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, Product> productMap = await dbContext.Products
            .Where(p => orderedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        if (productMap.Count != orderedProductIds.Count)
        {
            throw new NotFoundException("Một hoặc nhiều sản phẩm trong phiếu kiểm kê không còn tồn tại.");
        }

        foreach (Guid productId in orderedProductIds)
        {
            Product product = productMap[productId];
            if (!product.IsActive)
            {
                throw new BusinessRuleException(
                    $"Hàng hóa '{product.Sku} — {product.Name}' đã ngừng kinh doanh.");
            }
        }

        return productMap;
    }

    private async Task<Dictionary<Guid, InventoryStateAtPoint>> GetInventoryStateAtDateAsync(
        List<Guid> orderedProductIds,
        Dictionary<Guid, Product> productMap,
        DateTimeOffset targetDateUtc,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, DateTimeOffset> latestDateMap = await dbContext
            .GetLatestInventoryTransactionDatesAsync(orderedProductIds, cancellationToken);

        List<Guid> backdatedIds = orderedProductIds
            .Where(pid => latestDateMap.TryGetValue(pid, out DateTimeOffset maxDate) && targetDateUtc <= maxDate)
            .ToList();

        Dictionary<Guid, InventoryStateAtPoint> result = new(orderedProductIds.Count);

        foreach (Guid pid in orderedProductIds)
        {
            if (!backdatedIds.Contains(pid))
            {
                Product p = productMap[pid];
                result[pid] = new InventoryStateAtPoint(
                    AccountingMath.RoundQuantity(p.CurrentStock),
                    AccountingMath.RoundUnitPrice(p.CurrentAvgCost));
            }
        }

        if (backdatedIds.Count > 0)
        {
            Dictionary<Guid, InventoryOpeningSnapshot> beforeMap = await dbContext
                .GetOpeningInventorySnapshotsBeforeAsync(backdatedIds, targetDateUtc, cancellationToken);

            List<InventoryTransaction> sameTimestampTxs = await dbContext.InventoryTransactions
                .AsNoTracking()
                .Where(t => backdatedIds.Contains(t.ProductId) &&
                            !t.IsVoided &&
                            t.TransactionDate == targetDateUtc)
                .OrderBy(t => t.CreatedAt)
                .ThenBy(t => t.Id)
                .ToListAsync(cancellationToken);

            string? allowNegRaw = await dbContext.SystemSettings
                .AsNoTracking()
                .Where(s => s.Key == "AllowNegativeStock")
                .Select(s => s.Value)
                .FirstOrDefaultAsync(cancellationToken);

            bool allowNegativeStock = string.Equals(allowNegRaw, "true", StringComparison.OrdinalIgnoreCase);

            Dictionary<Guid, List<InventoryTransaction>> sameTsByProduct = sameTimestampTxs
                .GroupBy(t => t.ProductId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (Guid pid in backdatedIds)
            {
                beforeMap.TryGetValue(pid, out InventoryOpeningSnapshot? prior);
                decimal startQty = prior?.BalanceQtyAfter ?? 0m;
                decimal startAvg = prior?.AvgCostAfter ?? 0m;

                if (sameTsByProduct.TryGetValue(pid, out List<InventoryTransaction>? txsAtPoint) && txsAtPoint.Count > 0)
                {
                    List<MovingAverageCostCalculator.LedgerReplayEntry> entries = txsAtPoint
                        .Select(t => new MovingAverageCostCalculator.LedgerReplayEntry(
                            t.Id,
                            t.RefType,
                            t.RefId,
                            t.QtyChange,
                            t.UnitCost,
                            t.TotalCostChange,
                            t.TransactionDate,
                            t.CreatedAt))
                        .ToList();

                    MovingAverageCostCalculator.LedgerReplaySummary summary = MovingAverageCostCalculator.ReplayLedger(
                        startQty,
                        startAvg,
                        entries,
                        allowNegativeStock);

                    result[pid] = new InventoryStateAtPoint(summary.FinalStock, summary.FinalAvgCost);
                }
                else
                {
                    result[pid] = new InventoryStateAtPoint(
                        AccountingMath.RoundQuantity(startQty),
                        AccountingMath.RoundUnitPrice(startAvg));
                }
            }
        }

        return result;
    }

    private void UpsertVoucherItems(
        StocktakeVoucher voucher,
        IReadOnlyList<SaveStocktakeItemRequest> itemInputs,
        Dictionary<Guid, InventoryStateAtPoint> stateMap)
    {
        HashSet<Guid> incomingIds = itemInputs.Select(i => i.ProductId).ToHashSet();
        List<StocktakeVoucherItem> toRemove = voucher.Items
            .Where(i => !incomingIds.Contains(i.ProductId))
            .ToList();

        if (toRemove.Count > 0)
        {
            dbContext.StocktakeVoucherItems.RemoveRange(toRemove);
            foreach (StocktakeVoucherItem removed in toRemove)
            {
                voucher.Items.Remove(removed);
            }
        }

        Dictionary<Guid, StocktakeVoucherItem> existingByProduct = voucher.Items.ToDictionary(i => i.ProductId);

        foreach (SaveStocktakeItemRequest input in itemInputs)
        {
            InventoryStateAtPoint state = stateMap[input.ProductId];
            decimal systemQty = state.Quantity;
            decimal actualQty = AccountingMath.RoundQuantity(input.ActualQty);
            decimal varianceQty = AccountingMath.RoundQuantity(actualQty - systemQty);
            decimal unitCost = ResolveItemUnitCost(varianceQty, state.AvgCost, input.UnitCost);
            decimal varianceValue = AccountingMath.RoundMoney(varianceQty * unitCost);
            string? itemNotes = TrimOrNull(input.Notes);

            if (existingByProduct.TryGetValue(input.ProductId, out StocktakeVoucherItem? existing))
            {
                existing.SystemQty = systemQty;
                existing.ActualQty = actualQty;
                existing.VarianceQty = varianceQty;
                existing.UnitCost = unitCost;
                existing.VarianceValue = varianceValue;
                existing.Notes = itemNotes;
            }
            else
            {
                StocktakeVoucherItem added = new()
                {
                    StocktakeVoucherId = voucher.Id,
                    ProductId = input.ProductId,
                    SystemQty = systemQty,
                    ActualQty = actualQty,
                    VarianceQty = varianceQty,
                    UnitCost = unitCost,
                    VarianceValue = varianceValue,
                    Notes = itemNotes
                };
                voucher.Items.Add(added);
                dbContext.StocktakeVoucherItems.Add(added);
            }
        }
    }

    private static decimal ResolveItemUnitCost(decimal varianceQty, decimal systemAvgCost, decimal? requestedUnitCost)
    {
        if (varianceQty < 0m)
        {
            return AccountingMath.RoundUnitPrice(systemAvgCost);
        }

        if (varianceQty > 0m && requestedUnitCost.HasValue)
        {
            return AccountingMath.RoundUnitPrice(requestedUnitCost.Value);
        }

        return AccountingMath.RoundUnitPrice(systemAvgCost);
    }

    private async Task<StocktakeDetailDto> GetDetailInternalAsync(Guid id, CancellationToken cancellationToken)
    {
        StocktakeVoucher voucher = await dbContext.StocktakeVouchers
            .AsNoTracking()
            .Include(v => v.Items)
            .ThenInclude(i => i.Product)
            .ThenInclude(p => p!.Unit)
            .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phiếu kiểm kê với ID '{id}'.");

        bool canViewCost = currentUserService.CanViewCostAndProfit;

        List<StocktakeItemDto> items = voucher.Items
            .OrderBy(i => i.Product?.Sku ?? string.Empty, StringComparer.Ordinal)
            .Select(i => new StocktakeItemDto(
                i.Id,
                i.ProductId,
                i.Product?.Sku ?? string.Empty,
                i.Product?.Name ?? string.Empty,
                i.Product?.Unit?.Name ?? string.Empty,
                i.SystemQty,
                i.ActualQty,
                i.VarianceQty,
                canViewCost ? i.UnitCost : null,
                canViewCost ? i.VarianceValue : null,
                i.Notes))
            .ToList();

        decimal totalIncQty = AccountingMath.RoundQuantity(voucher.Items.Where(i => i.VarianceQty > 0m).Sum(i => i.VarianceQty));
        decimal totalDecQty = AccountingMath.RoundQuantity(voucher.Items.Where(i => i.VarianceQty < 0m).Sum(i => -i.VarianceQty));
        decimal totalIncVal = AccountingMath.RoundMoney(voucher.Items.Where(i => i.VarianceValue > 0m).Sum(i => i.VarianceValue));
        decimal totalDecVal = AccountingMath.RoundMoney(voucher.Items.Where(i => i.VarianceValue < 0m).Sum(i => -i.VarianceValue));
        decimal netVal = AccountingMath.RoundMoney(voucher.Items.Sum(i => i.VarianceValue));

        return new StocktakeDetailDto(
            voucher.Id,
            voucher.Code,
            voucher.StocktakeDate,
            voucher.Status,
            totalIncQty,
            totalDecQty,
            canViewCost ? totalIncVal : null,
            canViewCost ? totalDecVal : null,
            canViewCost ? netVal : null,
            voucher.Notes,
            voucher.CancelReason,
            voucher.CancelledAt,
            voucher.CancelledBy,
            voucher.CreatedAt,
            voucher.CreatedBy,
            items);
    }

    private async Task<string> GenerateNextCodeAsync(DateTimeOffset stocktakeDate, CancellationToken cancellationToken)
    {
        DateTimeOffset vnDate = stocktakeDate.ToOffset(TimeSpan.FromHours(7));
        string periodPrefix = $"KK-{vnDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private Task EnsurePeriodUnlockedAsync(DateTimeOffset docDate, CancellationToken cancellationToken) =>
        periodLockService.EnsureTransactionDateOpenAsync(docDate, "lập/sửa/hủy phiếu kiểm kê kho", cancellationToken);

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record InventoryStateAtPoint(decimal Quantity, decimal AvgCost);
}
