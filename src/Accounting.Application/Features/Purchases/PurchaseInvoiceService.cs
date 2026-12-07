using System.Globalization;
using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Purchases;

public sealed record PurchaseInvoiceFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    Guid? SupplierId = null,
    InvoiceStatus? Status = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

public sealed record PurchaseInvoiceSummaryDto(
    Guid Id,
    string Code,
    Guid SupplierId,
    string SupplierCode,
    string SupplierName,
    DateTimeOffset InvoiceDate,
    int ItemCount,
    decimal TotalQuantity,
    [property: CostSensitive] decimal? SubTotal,
    [property: CostSensitive] decimal? Discount,
    [property: CostSensitive] decimal? ExtraCost,
    [property: CostSensitive] decimal? TotalAmount,
    [property: CostSensitive] decimal? PaidAmount,
    InvoiceStatus Status,
    string? Notes,
    string? CancelReason,
    DateTimeOffset CreatedAt,
    string CreatedBy);

public sealed record PurchaseInvoiceListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<PurchaseInvoiceSummaryDto> Items);

public sealed record PurchaseInvoiceItemDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    decimal Quantity,
    [property: CostSensitive] decimal? UnitPrice,
    [property: CostSensitive] decimal? DiscountAmount,
    [property: CostSensitive] decimal? AllocatedCost,
    [property: CostSensitive] decimal? NetUnitCost,
    [property: CostSensitive] decimal? TotalLineAmount,
    string? Notes);

public sealed record PurchaseInvoicePaymentVoucherDto(
    Guid Id,
    string Code,
    VoucherType VoucherType,
    PaymentMethod PaymentMethod,
    string PaymentMethodLabel,
    [property: CostSensitive] decimal? Amount,
    DateTimeOffset VoucherDate,
    InvoiceStatus Status,
    string? Description);

public sealed record PurchaseInvoiceDetailDto(
    Guid Id,
    string Code,
    Guid SupplierId,
    string SupplierCode,
    string SupplierName,
    [property: CostSensitive] decimal? SupplierCurrentPayable,
    DateTimeOffset InvoiceDate,
    [property: CostSensitive] decimal? SubTotal,
    [property: CostSensitive] decimal? Discount,
    [property: CostSensitive] decimal? ExtraCost,
    [property: CostSensitive] decimal? TotalAmount,
    [property: CostSensitive] decimal? PaidAmount,
    InvoiceStatus Status,
    string? Notes,
    string? CancelReason,
    DateTimeOffset? CancelledAt,
    string? CancelledBy,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    IReadOnlyList<PurchaseInvoiceItemDto> Items,
    IReadOnlyList<PurchaseInvoicePaymentVoucherDto> PaymentVouchers);

public sealed record SavePurchaseInvoiceItemRequest(
    Guid ProductId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountAmount = 0m,
    string? Notes = null);

public sealed record SavePurchaseInvoiceRequest(
    Guid SupplierId,
    DateTimeOffset InvoiceDate,
    decimal Discount = 0m,
    decimal ExtraCost = 0m,
    decimal PaidAmount = 0m,
    PaymentMethod PaymentMethod = PaymentMethod.Cash,
    string? Notes = null,
    IReadOnlyList<SavePurchaseInvoiceItemRequest> Items = null!);

public sealed record CompletePurchaseInvoiceRequest(
    decimal? PaidAmount = null,
    PaymentMethod? PaymentMethod = null,
    DateTimeOffset? PaymentDate = null,
    string? Notes = null);

public sealed record CancelPurchaseInvoiceRequest(string CancelReason);

public sealed class CancelPurchaseInvoiceRequestValidator : AbstractValidator<CancelPurchaseInvoiceRequest>
{
    public CancelPurchaseInvoiceRequestValidator()
    {
        RuleFor(x => x.CancelReason)
            .NotEmpty().WithMessage("Vui lòng nhập lý do hủy phiếu nhập hàng.")
            .MaximumLength(500);
    }
}

public sealed record PurchaseStockUpdateDto(
    Guid ProductId,
    string Sku,
    decimal CurrentStock);

public sealed record PurchaseInvoiceCompletionResult(
    PurchaseInvoiceDetailDto Invoice,
    IReadOnlyList<PurchaseStockUpdateDto> UpdatedStocks);

public sealed class SavePurchaseInvoiceItemRequestValidator : AbstractValidator<SavePurchaseInvoiceItemRequest>
{
    public SavePurchaseInvoiceItemRequestValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("Vui lòng chọn sản phẩm.");
        RuleFor(x => x.Quantity).GreaterThan(0m).WithMessage("Số lượng nhập phải lớn hơn 0.");
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).WithMessage("Đơn giá nhập không được âm.");
        RuleFor(x => x.DiscountAmount).GreaterThanOrEqualTo(0m).WithMessage("Chiết khấu dòng không được âm.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class SavePurchaseInvoiceRequestValidator : AbstractValidator<SavePurchaseInvoiceRequest>
{
    public SavePurchaseInvoiceRequestValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty().WithMessage("Vui lòng chọn nhà cung cấp.");
        RuleFor(x => x.Discount).GreaterThanOrEqualTo(0m).WithMessage("Chiết khấu hóa đơn không được âm.");
        RuleFor(x => x.ExtraCost).GreaterThanOrEqualTo(0m).WithMessage("Chi phí mua hàng không được âm.");
        RuleFor(x => x.PaidAmount).GreaterThanOrEqualTo(0m).WithMessage("Số tiền thanh toán không được âm.");
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Phiếu nhập hàng phải có ít nhất 1 mặt hàng.");
        RuleForEach(x => x.Items).SetValidator(new SavePurchaseInvoiceItemRequestValidator());
    }
}

public interface IPurchaseInvoiceService
{
    Task<PurchaseInvoiceListResponse> GetListAsync(
        PurchaseInvoiceFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceDetailDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceDetailDto> CreateDraftAsync(
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceDetailDto> UpdateDraftAsync(
        Guid id,
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseStockUpdateDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceCompletionResult> CompleteAsync(
        Guid id,
        CompletePurchaseInvoiceRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceCompletionResult> CreateAndCompleteAsync(
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceCompletionResult> UpdateAndCompleteAsync(
        Guid id,
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceCompletionResult> CancelAsync(
        Guid id,
        CancelPurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class PurchaseInvoiceService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IRecalculateCostEngine recalculateCostEngine,
    IPeriodLockService periodLockService,
    IValidator<SavePurchaseInvoiceRequest> saveValidator,
    IValidator<CancelPurchaseInvoiceRequest> cancelValidator) : IPurchaseInvoiceService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PurchaseInvoiceListResponse> GetListAsync(
        PurchaseInvoiceFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;
        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 100);

        IQueryable<PurchaseInvoice> query = dbContext.PurchaseInvoices
            .AsNoTracking()
            .Include(x => x.Supplier);

        if (filter.FromDate.HasValue)
        {
            DateTimeOffset fromUtc = filter.FromDate.Value.ToUniversalTime();
            query = query.Where(x => x.InvoiceDate >= fromUtc);
        }

        if (filter.ToDate.HasValue)
        {
            DateTimeOffset toUtc = filter.ToDate.Value.ToUniversalTime();
            query = query.Where(x => x.InvoiceDate <= toUtc);
        }

        if (filter.SupplierId.HasValue)
        {
            query = query.Where(x => x.SupplierId == filter.SupplierId.Value);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(x => x.Status == filter.Status.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string codeUpper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);
            query = query.Where(x =>
                EF.Functions.Like(x.Code, $"%{codeUpper}%") ||
                (x.Notes != null && EF.Functions.Like(x.Notes, $"%{raw}%")) ||
                (x.Supplier != null &&
                    (EF.Functions.Like(x.Supplier.Code, $"%{codeUpper}%") ||
                     EF.Functions.Like(x.Supplier.NormalizedName, $"%{normalized}%"))));
        }

        int totalCount = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(x => x.InvoiceDate)
            .ThenByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.SupplierId,
                SupplierCode = x.Supplier != null ? x.Supplier.Code : string.Empty,
                SupplierName = x.Supplier != null ? x.Supplier.Name : string.Empty,
                x.InvoiceDate,
                ItemCount = x.Items.Count,
                TotalQuantity = x.Items.Sum(i => i.Quantity),
                x.SubTotal,
                x.Discount,
                x.ExtraCost,
                x.TotalAmount,
                x.PaidAmount,
                x.Status,
                x.Notes,
                x.CancelReason,
                x.CreatedAt,
                x.CreatedBy
            })
            .ToListAsync(cancellationToken);

        List<PurchaseInvoiceSummaryDto> items = rows
            .Select(r => new PurchaseInvoiceSummaryDto(
                r.Id,
                r.Code,
                r.SupplierId,
                r.SupplierCode,
                r.SupplierName,
                r.InvoiceDate,
                r.ItemCount,
                r.TotalQuantity,
                canViewCost ? r.SubTotal : null,
                canViewCost ? r.Discount : null,
                canViewCost ? r.ExtraCost : null,
                canViewCost ? r.TotalAmount : null,
                canViewCost ? r.PaidAmount : null,
                r.Status,
                r.Notes,
                r.CancelReason,
                r.CreatedAt,
                r.CreatedBy))
            .ToList();

        return new PurchaseInvoiceListResponse(totalCount, page, pageSize, items);
    }

    public Task<PurchaseInvoiceDetailDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetDetailInternalAsync(id, cancellationToken);

    public async Task<PurchaseInvoiceDetailDto> CreateDraftAsync(
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.InvoiceDate, cancellationToken);

        PreparedPurchaseData prepared = await PrepareAndValidateAsync(request, requireActiveEntities: true, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            string code = await GenerateNextInvoiceCodeAsync(request.InvoiceDate, cancellationToken);
            PurchaseInvoice invoice = CreateInvoiceEntity(code, request, prepared, now);

            dbContext.PurchaseInvoices.Add(invoice);
            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return await GetDetailInternalAsync(invoice.Id, cancellationToken);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<PurchaseInvoiceDetailDto> UpdateDraftAsync(
        Guid id,
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.InvoiceDate, cancellationToken);

        PreparedPurchaseData prepared = await PrepareAndValidateAsync(request, requireActiveEntities: true, cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            PurchaseInvoice invoice = await LoadAndApplyDraftUpdateAsync(id, request, prepared, cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return await GetDetailInternalAsync(invoice.Id, cancellationToken);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<PurchaseInvoiceCompletionResult> UpdateAndCompleteAsync(
        Guid id,
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.InvoiceDate, cancellationToken);

        PreparedPurchaseData prepared = await PrepareAndValidateAsync(request, requireActiveEntities: true, cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            PurchaseInvoice invoice = await LoadAndApplyDraftUpdateAsync(id, request, prepared, cancellationToken);

            IReadOnlyList<PurchaseStockUpdateDto> updatedStocks = await CompleteInTransactionAsync(
                invoice,
                request.PaymentMethod,
                request.InvoiceDate,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            PurchaseInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new PurchaseInvoiceCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private async Task<PurchaseInvoice> LoadAndApplyDraftUpdateAsync(
        Guid id,
        SavePurchaseInvoiceRequest request,
        PreparedPurchaseData prepared,
        CancellationToken cancellationToken)
    {
        PurchaseInvoice invoice = await dbContext.PurchaseInvoices
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phiếu nhập hàng với ID '{id}'.");

        if (invoice.Status != InvoiceStatus.Draft)
        {
            throw new BusinessRuleException(
                $"Chỉ được phép chỉnh sửa phiếu ở trạng thái Nháp (hiện tại: {invoice.Status}).",
                "PURCHASE_NOT_DRAFT");
        }

        await periodLockService.EnsureTransactionDateOpenAsync(invoice.InvoiceDate, "chỉnh sửa phiếu nhập nháp", cancellationToken);

        if (invoice.InvoiceDate.Year != request.InvoiceDate.Year ||
            invoice.InvoiceDate.Month != request.InvoiceDate.Month)
        {
            invoice.Code = await GenerateNextInvoiceCodeAsync(request.InvoiceDate, cancellationToken);
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        invoice.SupplierId = prepared.Supplier.Id;
        invoice.InvoiceDate = request.InvoiceDate;
        invoice.SubTotal = prepared.Allocation.SubTotal;
        invoice.Discount = prepared.Allocation.InvoiceDiscount;
        invoice.ExtraCost = prepared.Allocation.ExtraCost;
        invoice.TotalAmount = prepared.Allocation.TotalAmount;
        invoice.PaidAmount = prepared.PaidAmount;
        invoice.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        invoice.UpdatedAt = now;
        invoice.UpdatedBy = currentUserService.Username;

        dbContext.PurchaseInvoiceItems.RemoveRange(invoice.Items);
        invoice.Items.Clear();

        foreach (PurchaseInvoiceItem item in BuildItemEntities(invoice.Id, request.Items, prepared.Allocation))
        {
            invoice.Items.Add(item);
            dbContext.PurchaseInvoiceItems.Add(item);
        }

        return invoice;
    }

    public async Task<IReadOnlyList<PurchaseStockUpdateDto>> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            PurchaseInvoice invoice = await dbContext.PurchaseInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu nhập hàng với ID '{id}'.");

            if (invoice.Status != InvoiceStatus.Draft &&
                currentUserService.Role is not (UserRole.Admin or UserRole.Accountant))
            {
                throw new ForbiddenException("Chỉ Quản trị viên (Admin) hoặc Kế toán mới được phép xóa phiếu nhập đã hoàn thành hoặc đã hủy.");
            }

            await periodLockService.EnsureTransactionDateOpenAsync(invoice.InvoiceDate, "xóa phiếu nhập hàng", cancellationToken);

            if (invoice.Status == InvoiceStatus.Draft)
            {
                dbContext.PurchaseInvoices.Remove(invoice);
                dbContext.AuditLogs.Add(new AuditLog
                {
                    UserId = currentUserService.UserId,
                    UserName = actor,
                    Timestamp = now,
                    MachineName = currentUserService.MachineName,
                    EntityName = nameof(PurchaseInvoice),
                    EntityId = invoice.Id.ToString(),
                    Action = "Delete",
                    BeforeJson = JsonSerializer.Serialize(new
                    {
                        invoice.Code,
                        invoice.SupplierId,
                        invoice.InvoiceDate,
                        invoice.TotalAmount,
                        invoice.PaidAmount,
                        Status = invoice.Status.ToString()
                    }, AuditJsonOptions)
                });

                await dbContext.SaveChangesAsync(cancellationToken);
                await dbContext.CommitTransactionAsync(cancellationToken);
                return [];
            }

            await periodLockService.EnsureTransactionDateOpenAsync(now, "xóa phiếu nhập hàng", cancellationToken);

            PurchaseReturn? linkedReturn = await dbContext.PurchaseReturns
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.PurchaseInvoiceId == invoice.Id, cancellationToken);

            if (linkedReturn is not null)
            {
                throw new BusinessRuleException(
                    $"Phiếu nhập {invoice.Code} đã phát sinh phiếu trả hàng nhập {linkedReturn.Code}. Vui lòng xóa phiếu trả hàng nhập trước khi xóa phiếu nhập gốc.",
                    "PURCHASE_HAS_RETURNS");
            }

            List<string> activeAllocationVoucherCodes = await dbContext.CashVoucherAllocations
                .AsNoTracking()
                .Where(a => a.InvoiceId == invoice.Id &&
                            a.InvoiceType == "PurchaseInvoice" &&
                            a.CashVoucher != null &&
                            a.CashVoucher.Status == InvoiceStatus.Completed)
                .Select(a => a.CashVoucher!.Code)
                .ToListAsync(cancellationToken);

            if (activeAllocationVoucherCodes.Count > 0)
            {
                throw new BusinessRuleException(
                    $"Phiếu nhập {invoice.Code} đã được gắn phiếu chi trả nợ ({string.Join(", ", activeAllocationVoucherCodes)}). Vui lòng xóa hoặc hủy phiếu chi trên Sổ quỹ trước khi xóa phiếu nhập.",
                    "PURCHASE_HAS_ALLOCATED_VOUCHERS");
            }

            List<Guid> orderedProductIds = invoice.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            if (orderedProductIds.Count > 0)
            {
                await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            }
            await dbContext.LockPartnersForUpdateAsync([invoice.SupplierId], cancellationToken);

            Partner? supplier = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == invoice.SupplierId, cancellationToken);

            List<CashVoucher> linkedVouchers = await dbContext.CashVouchers
                .Include(v => v.Allocations)
                .Where(v => v.ReferenceInvoiceId == invoice.Id)
                .ToListAsync(cancellationToken);

            foreach (CashVoucher linkedVoucher in linkedVouchers)
            {
                await periodLockService.EnsureTransactionDateOpenAsync(
                    linkedVoucher.VoucherDate,
                    $"xóa phiếu chi {linkedVoucher.Code} gắn với phiếu nhập hàng",
                    cancellationToken);
            }

            List<Guid> linkedVoucherIds = linkedVouchers.Select(v => v.Id).ToList();

            List<InventoryTransaction> removedInvTxs = await dbContext.InventoryTransactions
                .Where(t => t.RefId == invoice.Id &&
                            (t.RefType == InventoryRefType.Purchase || t.RefType == InventoryRefType.CancelPurchase))
                .ToListAsync(cancellationToken);

            DateTimeOffset minInvDate = removedInvTxs.Count > 0
                ? removedInvTxs.Select(t => t.TransactionDate.ToUniversalTime()).Append(invoice.InvoiceDate.ToUniversalTime()).Min()
                : invoice.InvoiceDate.ToUniversalTime();

            if (removedInvTxs.Count > 0)
            {
                dbContext.InventoryTransactions.RemoveRange(removedInvTxs);
            }

            List<DebtTransaction> removedDebtTxs = await dbContext.DebtTransactions
                .Where(d =>
                    (d.RefId == invoice.Id &&
                     (d.RefType == DebtRefType.PurchaseInvoice || d.RefType == DebtRefType.CancelPurchaseInvoice)) ||
                    (linkedVoucherIds.Contains(d.RefId) &&
                     (d.RefType == DebtRefType.CashVoucher ||
                      d.RefType == DebtRefType.CancelPurchaseInvoice ||
                      d.RefType == DebtRefType.Adjustment)))
                .ToListAsync(cancellationToken);

            DateTimeOffset minDebtDate = removedDebtTxs.Count > 0
                ? removedDebtTxs.Min(d => d.TransactionDate.ToUniversalTime())
                : invoice.InvoiceDate.ToUniversalTime();

            if (removedDebtTxs.Count > 0)
            {
                dbContext.DebtTransactions.RemoveRange(removedDebtTxs);
            }

            if (linkedVouchers.Count > 0)
            {
                dbContext.CashVouchers.RemoveRange(linkedVouchers);
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            IReadOnlyList<ProductRecalculatedState> recalculated = orderedProductIds.Count > 0
                ? await recalculateCostEngine.RecalculateProductsInTransactionAsync(orderedProductIds, minInvDate, cancellationToken)
                : [];

            if (supplier is not null && removedDebtTxs.Count > 0)
            {
                await PartnerDebtReconciler.ReconcileInTransactionAsync(
                    dbContext,
                    supplier,
                    DebtType.Payable,
                    minDebtDate,
                    now,
                    actor,
                    cancellationToken);
            }

            dbContext.PurchaseInvoices.Remove(invoice);
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(PurchaseInvoice),
                EntityId = invoice.Id.ToString(),
                Action = "Delete",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    invoice.Code,
                    invoice.SupplierId,
                    invoice.InvoiceDate,
                    invoice.TotalAmount,
                    invoice.PaidAmount,
                    PreviousStatus = invoice.Status.ToString(),
                    DeletedLinkedVoucherCodes = linkedVouchers.Select(v => v.Code).ToList()
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return recalculated
                .Select(r => new PurchaseStockUpdateDto(r.ProductId, r.Sku, r.FinalStock))
                .ToList();
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<PurchaseInvoiceCompletionResult> CompleteAsync(
        Guid id,
        CompletePurchaseInvoiceRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            PurchaseInvoice invoice = await dbContext.PurchaseInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu nhập hàng với ID '{id}'.");

            if (invoice.Status != InvoiceStatus.Draft)
            {
                throw new BusinessRuleException(
                    $"Phiếu nhập {invoice.Code} không ở trạng thái Nháp nên không thể chốt.",
                    "PURCHASE_INVALID_STATE");
            }

            await EnsurePeriodUnlockedAsync(invoice.InvoiceDate, cancellationToken);

            decimal paidAmount = request?.PaidAmount.HasValue == true
                ? AccountingMath.RoundMoney(request.PaidAmount.Value)
                : invoice.PaidAmount;

            if (paidAmount < 0m || paidAmount > invoice.TotalAmount)
            {
                throw new BusinessRuleException(
                    "Số tiền thanh toán cho nhà cung cấp phải nằm trong khoảng từ 0 đến tổng tiền hóa đơn.",
                    "INVALID_PAYMENT_AMOUNT");
            }

            invoice.PaidAmount = paidAmount;
            if (!string.IsNullOrWhiteSpace(request?.Notes))
            {
                invoice.Notes = request.Notes.Trim();
            }

            PaymentMethod paymentMethod = request?.PaymentMethod ?? PaymentMethod.Cash;
            DateTimeOffset paymentDate = (request?.PaymentDate ?? invoice.InvoiceDate).ToUniversalTime();
            if (paidAmount > 0m || request?.PaymentDate.HasValue == true)
            {
                await periodLockService.EnsureTransactionDateOpenAsync(
                    paymentDate,
                    "ghi nhận thanh toán phiếu nhập",
                    cancellationToken);
            }

            IReadOnlyList<PurchaseStockUpdateDto> updatedStocks = await CompleteInTransactionAsync(
                invoice,
                paymentMethod,
                paymentDate,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            PurchaseInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new PurchaseInvoiceCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<PurchaseInvoiceCompletionResult> CreateAndCompleteAsync(
        SavePurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.InvoiceDate, cancellationToken);

        PreparedPurchaseData prepared = await PrepareAndValidateAsync(request, requireActiveEntities: true, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            string code = await GenerateNextInvoiceCodeAsync(request.InvoiceDate, cancellationToken);
            PurchaseInvoice invoice = CreateInvoiceEntity(code, request, prepared, now);
            dbContext.PurchaseInvoices.Add(invoice);

            IReadOnlyList<PurchaseStockUpdateDto> updatedStocks = await CompleteInTransactionAsync(
                invoice,
                request.PaymentMethod,
                request.InvoiceDate,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            PurchaseInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new PurchaseInvoiceCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<PurchaseInvoiceCompletionResult> CancelAsync(
        Guid id,
        CancelPurchaseInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await cancelValidator.ValidateAndThrowAsync(request, cancellationToken);
        string reason = request.CancelReason.Trim();
        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            PurchaseInvoice invoice = await dbContext.PurchaseInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu nhập hàng với ID '{id}'.");

            if (invoice.Status != InvoiceStatus.Completed)
            {
                throw new BusinessRuleException(
                    $"Chỉ được hủy phiếu nhập ở trạng thái Đã hoàn thành (hiện tại: {invoice.Status}).",
                    "PURCHASE_CANNOT_CANCEL_STATE");
            }

            await EnsurePeriodUnlockedAsync(invoice.InvoiceDate, cancellationToken);
            await EnsurePeriodUnlockedAsync(now, cancellationToken);

            PurchaseReturn? activeReturn = await dbContext.PurchaseReturns
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.PurchaseInvoiceId == invoice.Id && r.Status == InvoiceStatus.Completed, cancellationToken);

            if (activeReturn is not null)
            {
                throw new BusinessRuleException(
                    $"Phiếu nhập {invoice.Code} đã phát sinh phiếu trả hàng nhập {activeReturn.Code}. Không thể hủy toàn bộ hóa đơn gốc.",
                    "PURCHASE_HAS_ACTIVE_RETURNS");
            }

            List<string> activeAllocationVoucherCodes = await dbContext.CashVoucherAllocations
                .AsNoTracking()
                .Where(a => a.InvoiceId == invoice.Id &&
                            a.InvoiceType == "PurchaseInvoice" &&
                            a.CashVoucher != null &&
                            a.CashVoucher.Status == InvoiceStatus.Completed)
                .Select(a => a.CashVoucher!.Code)
                .ToListAsync(cancellationToken);

            if (activeAllocationVoucherCodes.Count > 0)
            {
                throw new BusinessRuleException(
                    $"Phiếu nhập {invoice.Code} đã được gắn phiếu chi trả nợ ({string.Join(", ", activeAllocationVoucherCodes)}). Vui lòng hủy phiếu chi trên Sổ quỹ trước khi hủy phiếu nhập.",
                    "PURCHASE_HAS_ALLOCATED_VOUCHERS");
            }

            List<Guid> orderedProductIds = invoice.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            await dbContext.LockPartnersForUpdateAsync([invoice.SupplierId], cancellationToken);

            Partner supplier = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == invoice.SupplierId, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy nhà cung cấp với ID '{invoice.SupplierId}'.");

            Dictionary<Guid, DateTimeOffset> origCreatedAtByProduct = await dbContext.InventoryTransactions
                .AsNoTracking()
                .Where(t => !t.IsVoided &&
                            t.RefType == InventoryRefType.Purchase &&
                            t.RefId == invoice.Id)
                .GroupBy(t => t.ProductId)
                .ToDictionaryAsync(g => g.Key, g => g.Max(x => x.CreatedAt), cancellationToken);

            // Ghi bút toán đảo CancelPurchase ngay sau bút toán Purchase gốc (theo TransactionDate + CreatedAt gốc)
            // để SQL ORDER BY và Replay luôn ghép cặp hủy trước các chứng từ bán phát sinh cùng ngày
            DateTimeOffset cancelTransactionDate = invoice.InvoiceDate.ToUniversalTime();
            int cancelLineIndex = 0;
            foreach (PurchaseInvoiceItem item in invoice.Items)
            {
                decimal effectiveTotalCost = AccountingMath.RoundMoney(item.TotalLineAmount + item.AllocatedCost);
                long offsetTicks = (++cancelLineIndex) * 10L;
                DateTimeOffset cancelTxCreatedAt = origCreatedAtByProduct.TryGetValue(item.ProductId, out DateTimeOffset origCreatedAt)
                    ? origCreatedAt.AddTicks(offsetTicks)
                    : now.AddTicks(offsetTicks);

                dbContext.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = item.ProductId,
                    TransactionDate = cancelTransactionDate,
                    RefType = InventoryRefType.CancelPurchase,
                    RefId = invoice.Id,
                    RefCode = $"HUY-{invoice.Code}",
                    QtyChange = -item.Quantity,
                    UnitCost = item.NetUnitCost,
                    TotalCostChange = -effectiveTotalCost,
                    BalanceQtyAfter = 0m,
                    AvgCostAfter = item.NetUnitCost,
                    Notes = $"Hủy phiếu nhập {invoice.Code}: {reason}",
                    IsVoided = false,
                    CreatedAt = cancelTxCreatedAt,
                    CreatedBy = actor
                });
            }

            // Flush để RecalculateCostEngine truy vấn được bút toán CancelPurchase trong cùng Transaction PostgreSQL
            await dbContext.SaveChangesAsync(cancellationToken);

            IReadOnlyList<ProductRecalculatedState> recalculated = await recalculateCostEngine
                .RecalculateProductsInTransactionAsync(orderedProductIds, invoice.InvoiceDate, cancellationToken);

            // Đảo công nợ phải trả NCC (-TotalAmount)
            decimal runningPayable = AccountingMath.RoundMoney(supplier.CurrentPayable - invoice.TotalAmount);
            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = supplier.Id,
                DebtType = DebtType.Payable,
                TransactionDate = now,
                RefType = DebtRefType.CancelPurchaseInvoice,
                RefId = invoice.Id,
                RefCode = invoice.Code,
                AmountChange = -invoice.TotalAmount,
                BalanceAfter = runningPayable,
                Notes = $"Hủy phiếu nhập {invoice.Code}: {reason}",
                CreatedAt = now,
                CreatedBy = actor
            });

            // Hủy các phiếu chi thanh toán gắn trực tiếp với phiếu nhập và hoàn lại số dư công nợ tương ứng
            List<CashVoucher> linkedVouchers = await dbContext.CashVouchers
                .Where(v => v.ReferenceInvoiceId == invoice.Id && v.Status == InvoiceStatus.Completed)
                .ToListAsync(cancellationToken);

            foreach (CashVoucher voucher in linkedVouchers)
            {
                voucher.Status = InvoiceStatus.Cancelled;
                voucher.CancelReason = $"Hủy tự động do hủy phiếu nhập {invoice.Code}: {reason}";
                voucher.CancelledAt = now;
                voucher.CancelledBy = actor;
                voucher.UpdatedAt = now;
                voucher.UpdatedBy = actor;

                decimal adjustment = voucher.VoucherType == VoucherType.Payment
                    ? voucher.Amount
                    : -voucher.Amount;

                runningPayable = AccountingMath.RoundMoney(runningPayable + adjustment);
                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = supplier.Id,
                    DebtType = DebtType.Payable,
                    TransactionDate = now,
                    RefType = DebtRefType.CancelPurchaseInvoice,
                    RefId = voucher.Id,
                    RefCode = voucher.Code,
                    AmountChange = adjustment,
                    BalanceAfter = runningPayable,
                    Notes = $"Hủy phiếu chi {voucher.Code} gắn phiếu nhập {invoice.Code}",
                    CreatedAt = now,
                    CreatedBy = actor
                });
            }

            supplier.CurrentPayable = runningPayable;
            supplier.UpdatedAt = now;
            supplier.UpdatedBy = actor;

            invoice.Status = InvoiceStatus.Cancelled;
            invoice.CancelReason = reason;
            invoice.CancelledAt = now;
            invoice.CancelledBy = actor;
            invoice.UpdatedAt = now;
            invoice.UpdatedBy = actor;

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(PurchaseInvoice),
                EntityId = invoice.Id.ToString(),
                Action = "Cancel",
                AfterJson = JsonSerializer.Serialize(new
                {
                    invoice.Code,
                    invoice.CancelReason,
                    CancelledVoucherCount = linkedVouchers.Count,
                    RecalculatedProducts = recalculated.Count
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            PurchaseInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            List<PurchaseStockUpdateDto> updatedStocks = recalculated
                .Select(r => new PurchaseStockUpdateDto(r.ProductId, r.Sku, r.FinalStock))
                .ToList();

            return new PurchaseInvoiceCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private async Task<IReadOnlyList<PurchaseStockUpdateDto>> CompleteInTransactionAsync(
        PurchaseInvoice invoice,
        PaymentMethod paymentMethod,
        DateTimeOffset paymentDate,
        CancellationToken cancellationToken)
    {
        if (invoice.Items.Count == 0)
        {
            throw new BusinessRuleException("Phiếu nhập hàng không có dòng hàng hóa nào.");
        }

        List<Guid> orderedProductIds = invoice.Items
            .Select(i => i.ProductId)
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        // Khóa đồng bộ sản phẩm theo thứ tự ProductId tăng dần (chống deadlock & race condition) và khóa NCC
        await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
        await dbContext.LockPartnersForUpdateAsync([invoice.SupplierId], cancellationToken);

        Partner supplier = await dbContext.Partners
            .FirstOrDefaultAsync(p => p.Id == invoice.SupplierId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy nhà cung cấp với ID '{invoice.SupplierId}'.");

        if (!supplier.IsActive || supplier.PartnerType is not (PartnerType.Supplier or PartnerType.Both))
        {
            throw new BusinessRuleException("Đối tác không phải nhà cung cấp hợp lệ hoặc đã ngừng hoạt động.");
        }

        Dictionary<Guid, Product> productMap = await dbContext.Products
            .Where(p => orderedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        if (productMap.Count != orderedProductIds.Count)
        {
            throw new NotFoundException("Một hoặc nhiều sản phẩm trong phiếu nhập không còn tồn tại.");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        // Tính lại phân bổ chi phí & giá nhập thực tế nhằm bảo đảm nhất quán 100% ở mức server
        List<PurchaseInvoiceItem> itemList = invoice.Items.ToList();
        List<MovingAverageCostCalculator.PurchaseLineInput> calcInputs = itemList
            .Select(i => new MovingAverageCostCalculator.PurchaseLineInput(i.Quantity, i.UnitPrice, i.DiscountAmount))
            .ToList();

        MovingAverageCostCalculator.PurchaseAllocationSummary allocation =
            MovingAverageCostCalculator.AllocatePurchaseLines(calcInputs, invoice.Discount, invoice.ExtraCost);

        invoice.SubTotal = allocation.SubTotal;
        invoice.Discount = allocation.InvoiceDiscount;
        invoice.ExtraCost = allocation.ExtraCost;
        invoice.TotalAmount = allocation.TotalAmount;
        invoice.Status = InvoiceStatus.Completed;
        invoice.UpdatedAt = now;
        invoice.UpdatedBy = actor;

        // Kiểm tra xem có giao dịch kho nào tồn tại sau ngày nhập hay không (nhập lùi ngày / backdated)
        Dictionary<Guid, DateTimeOffset> latestDateByProduct = await dbContext
            .GetLatestInventoryTransactionDatesAsync(orderedProductIds, cancellationToken);

        List<Guid> backdatedProductIds = orderedProductIds
            .Where(pid => latestDateByProduct.TryGetValue(pid, out DateTimeOffset maxDate) && invoice.InvoiceDate.ToUniversalTime() < maxDate)
            .ToList();

        for (int i = 0; i < itemList.Count; i++)
        {
            PurchaseInvoiceItem item = itemList[i];
            MovingAverageCostCalculator.AllocatedPurchaseLineResult alloc = allocation.Lines[i];
            Product product = productMap[item.ProductId];

            if (!product.IsActive)
            {
                throw new BusinessRuleException($"Hàng hóa '{product.Sku} — {product.Name}' đã ngừng kinh doanh.");
            }

            item.AllocatedCost = alloc.AllocatedNetCost;
            item.NetUnitCost = alloc.NetUnitCost;
            item.TotalLineAmount = alloc.TotalLineAmount;

            decimal newAvgCost = MovingAverageCostCalculator.CalculateMovingAverageCost(
                product.CurrentStock,
                product.CurrentAvgCost,
                item.Quantity,
                alloc.NetUnitCost);

            decimal newStock = AccountingMath.RoundQuantity(product.CurrentStock + item.Quantity);
            decimal totalCostChange = alloc.EffectiveTotalCost;

            dbContext.InventoryTransactions.Add(new InventoryTransaction
            {
                ProductId = product.Id,
                TransactionDate = invoice.InvoiceDate,
                RefType = InventoryRefType.Purchase,
                RefId = invoice.Id,
                RefCode = invoice.Code,
                QtyChange = item.Quantity,
                UnitCost = alloc.NetUnitCost,
                TotalCostChange = totalCostChange,
                BalanceQtyAfter = newStock,
                AvgCostAfter = newAvgCost,
                Notes = $"Nhập hàng {invoice.Code} — {supplier.Name}",
                IsVoided = false,
                CreatedAt = now.AddTicks(i * 10L),
                CreatedBy = actor
            });

            product.CurrentStock = newStock;
            product.CurrentAvgCost = newAvgCost;
            product.UpdatedAt = now;
            product.UpdatedBy = actor;
        }

        // Nếu phiếu nhập lùi ngày trước các giao dịch khác -> kích hoạt RecalculateCostEngine replay toàn bộ lịch sử giá vốn phía sau
        if (backdatedProductIds.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await recalculateCostEngine.RecalculateProductsInTransactionAsync(
                backdatedProductIds,
                invoice.InvoiceDate,
                cancellationToken);
        }

        // Ghi sổ công nợ phải trả (+TotalAmount)
        decimal payableAfterInvoice = AccountingMath.RoundMoney(supplier.CurrentPayable + invoice.TotalAmount);
        dbContext.DebtTransactions.Add(new DebtTransaction
        {
            PartnerId = supplier.Id,
            DebtType = DebtType.Payable,
            TransactionDate = invoice.InvoiceDate,
            RefType = DebtRefType.PurchaseInvoice,
            RefId = invoice.Id,
            RefCode = invoice.Code,
            AmountChange = invoice.TotalAmount,
            BalanceAfter = payableAfterInvoice,
            Notes = $"Phát sinh công nợ phiếu nhập {invoice.Code}",
            CreatedAt = now,
            CreatedBy = actor
        });

        decimal finalPayable = payableAfterInvoice;

        // Nếu có thanh toán ngay -> tự sinh Phiếu chi (PC-YYYYMM-0001) & ghi giảm công nợ phải trả
        DateTimeOffset paymentDateUtc = paymentDate.ToUniversalTime();
        if (invoice.PaidAmount > 0m)
        {
            string voucherCode = await GenerateNextPaymentVoucherCodeAsync(paymentDate, cancellationToken);
            CashVoucher voucher = new()
            {
                Code = voucherCode,
                VoucherType = VoucherType.Payment,
                Category = VoucherCategory.SupplierDebtPayment,
                PartnerId = supplier.Id,
                ReferenceInvoiceId = invoice.Id,
                ReferenceInvoiceCode = invoice.Code,
                Amount = invoice.PaidAmount,
                PaymentMethod = paymentMethod,
                VoucherDate = paymentDateUtc,
                Description = $"Chi tiền trả NCC cho phiếu nhập {invoice.Code}",
                Status = InvoiceStatus.Completed,
                CreatedAt = now,
                CreatedBy = actor
            };
            dbContext.CashVouchers.Add(voucher);

            finalPayable = AccountingMath.RoundMoney(payableAfterInvoice - invoice.PaidAmount);
            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = supplier.Id,
                DebtType = DebtType.Payable,
                TransactionDate = paymentDateUtc,
                RefType = DebtRefType.CashVoucher,
                RefId = voucher.Id,
                RefCode = voucher.Code,
                AmountChange = -invoice.PaidAmount,
                BalanceAfter = finalPayable,
                Notes = $"Thanh toán tiền hàng phiếu nhập {invoice.Code} ({voucher.Code})",
                CreatedAt = now,
                CreatedBy = actor
            });
        }

        supplier.CurrentPayable = finalPayable;
        supplier.UpdatedAt = now;
        supplier.UpdatedBy = actor;

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserService.UserId,
            UserName = actor,
            Timestamp = now,
            MachineName = currentUserService.MachineName,
            EntityName = nameof(PurchaseInvoice),
            EntityId = invoice.Id.ToString(),
            Action = "Complete",
            AfterJson = JsonSerializer.Serialize(new
            {
                invoice.Code,
                invoice.SupplierId,
                invoice.TotalAmount,
                invoice.PaidAmount,
                ItemCount = itemList.Count
            }, AuditJsonOptions)
        });

        return orderedProductIds
            .Select(pid => productMap[pid])
            .Select(p => new PurchaseStockUpdateDto(p.Id, p.Sku, p.CurrentStock))
            .ToList();
    }

    private async Task<PreparedPurchaseData> PrepareAndValidateAsync(
        SavePurchaseInvoiceRequest request,
        bool requireActiveEntities,
        CancellationToken cancellationToken)
    {
        Partner supplier = await dbContext.Partners
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.SupplierId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy nhà cung cấp với ID '{request.SupplierId}'.");

        if (supplier.PartnerType is not (PartnerType.Supplier or PartnerType.Both))
        {
            throw new BusinessRuleException("Đối tác được chọn phải là Nhà cung cấp hoặc Cả hai.", "PARTNER_NOT_SUPPLIER");
        }

        if (requireActiveEntities && !supplier.IsActive)
        {
            throw new BusinessRuleException($"Nhà cung cấp '{supplier.Name}' đang ở trạng thái ngừng hoạt động.");
        }

        List<Guid> distinctProductIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        Dictionary<Guid, Product> existingProducts = await dbContext.Products
            .AsNoTracking()
            .Where(p => distinctProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        if (existingProducts.Count != distinctProductIds.Count)
        {
            throw new NotFoundException("Một hoặc nhiều sản phẩm được chọn không tồn tại.");
        }

        if (requireActiveEntities)
        {
            Product? inactive = existingProducts.Values.FirstOrDefault(p => !p.IsActive);
            if (inactive is not null)
            {
                throw new BusinessRuleException($"Sản phẩm '{inactive.Sku} — {inactive.Name}' đã ngừng kinh doanh.");
            }
        }

        List<MovingAverageCostCalculator.PurchaseLineInput> lineInputs = new(request.Items.Count);
        foreach (SavePurchaseInvoiceItemRequest line in request.Items)
        {
            decimal qty = AccountingMath.RoundQuantity(line.Quantity);
            decimal unitPrice = AccountingMath.RoundUnitPrice(line.UnitPrice);
            decimal discount = AccountingMath.RoundMoney(line.DiscountAmount);
            decimal gross = AccountingMath.RoundMoney(qty * unitPrice);

            if (discount > gross)
            {
                Product p = existingProducts[line.ProductId];
                throw new BusinessRuleException(
                    $"Chiết khấu dòng hàng '{p.Sku}' không được lớn hơn thành tiền ({gross:N0}).",
                    "LINE_DISCOUNT_EXCEEDS_AMOUNT");
            }

            lineInputs.Add(new MovingAverageCostCalculator.PurchaseLineInput(qty, unitPrice, discount));
        }

        MovingAverageCostCalculator.PurchaseAllocationSummary allocation;
        try
        {
            allocation = MovingAverageCostCalculator.AllocatePurchaseLines(
                lineInputs,
                request.Discount,
                request.ExtraCost);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new BusinessRuleException(ex.Message, "PURCHASE_ALLOCATION_INVALID");
        }

        decimal paidAmount = AccountingMath.RoundMoney(request.PaidAmount);
        if (paidAmount > allocation.TotalAmount)
        {
            throw new BusinessRuleException(
                "Số tiền thanh toán cho NCC không được lớn hơn tổng tiền hóa đơn nhập.",
                "PAID_EXCEEDS_TOTAL");
        }

        return new PreparedPurchaseData(supplier, allocation, paidAmount);
    }

    private PurchaseInvoice CreateInvoiceEntity(
        string code,
        SavePurchaseInvoiceRequest request,
        PreparedPurchaseData prepared,
        DateTimeOffset now)
    {
        PurchaseInvoice invoice = new()
        {
            Code = code,
            SupplierId = prepared.Supplier.Id,
            InvoiceDate = request.InvoiceDate,
            SubTotal = prepared.Allocation.SubTotal,
            Discount = prepared.Allocation.InvoiceDiscount,
            ExtraCost = prepared.Allocation.ExtraCost,
            TotalAmount = prepared.Allocation.TotalAmount,
            PaidAmount = prepared.PaidAmount,
            Status = InvoiceStatus.Draft,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = now,
            CreatedBy = currentUserService.Username
        };

        foreach (PurchaseInvoiceItem item in BuildItemEntities(invoice.Id, request.Items, prepared.Allocation))
        {
            invoice.Items.Add(item);
        }

        return invoice;
    }

    private static List<PurchaseInvoiceItem> BuildItemEntities(
        Guid invoiceId,
        IReadOnlyList<SavePurchaseInvoiceItemRequest> requests,
        MovingAverageCostCalculator.PurchaseAllocationSummary allocation)
    {
        List<PurchaseInvoiceItem> entities = new(requests.Count);
        for (int i = 0; i < requests.Count; i++)
        {
            SavePurchaseInvoiceItemRequest req = requests[i];
            MovingAverageCostCalculator.AllocatedPurchaseLineResult alloc = allocation.Lines[i];
            entities.Add(new PurchaseInvoiceItem
            {
                PurchaseInvoiceId = invoiceId,
                ProductId = req.ProductId,
                Quantity = AccountingMath.RoundQuantity(req.Quantity),
                UnitPrice = AccountingMath.RoundUnitPrice(req.UnitPrice),
                DiscountAmount = AccountingMath.RoundMoney(req.DiscountAmount),
                AllocatedCost = alloc.AllocatedNetCost,
                NetUnitCost = alloc.NetUnitCost,
                TotalLineAmount = alloc.TotalLineAmount,
                Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim()
            });
        }

        return entities;
    }

    private async Task<PurchaseInvoiceDetailDto> GetDetailInternalAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        var invoice = await dbContext.PurchaseInvoices
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.SupplierId,
                SupplierCode = x.Supplier != null ? x.Supplier.Code : string.Empty,
                SupplierName = x.Supplier != null ? x.Supplier.Name : string.Empty,
                SupplierCurrentPayable = x.Supplier != null ? x.Supplier.CurrentPayable : 0m,
                x.InvoiceDate,
                x.SubTotal,
                x.Discount,
                x.ExtraCost,
                x.TotalAmount,
                x.PaidAmount,
                x.Status,
                x.Notes,
                x.CancelReason,
                x.CancelledAt,
                x.CancelledBy,
                x.CreatedAt,
                x.CreatedBy,
                Items = x.Items
                    .OrderBy(i => i.Id)
                    .Select(i => new
                    {
                        i.Id,
                        i.ProductId,
                        ProductSku = i.Product != null ? i.Product.Sku : string.Empty,
                        ProductName = i.Product != null ? i.Product.Name : string.Empty,
                        UnitName = i.Product != null && i.Product.Unit != null ? i.Product.Unit.Name : string.Empty,
                        i.Quantity,
                        i.UnitPrice,
                        i.DiscountAmount,
                        i.AllocatedCost,
                        i.NetUnitCost,
                        i.TotalLineAmount,
                        i.Notes
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phiếu nhập hàng với ID '{id}'.");

        var directVouchers = await dbContext.CashVouchers
            .AsNoTracking()
            .Where(v => v.ReferenceInvoiceId == id)
            .Select(v => new
            {
                v.Id,
                v.Code,
                v.VoucherType,
                v.PaymentMethod,
                Amount = v.Amount,
                v.VoucherDate,
                v.CreatedAt,
                v.Status,
                v.Description
            })
            .ToListAsync(cancellationToken);

        var allocatedVouchers = await dbContext.CashVoucherAllocations
            .AsNoTracking()
            .Where(a => a.InvoiceId == id && a.InvoiceType == "PurchaseInvoice" && a.CashVoucher != null)
            .Select(a => new
            {
                a.CashVoucher!.Id,
                a.CashVoucher.Code,
                a.CashVoucher.VoucherType,
                a.CashVoucher.PaymentMethod,
                Amount = a.AllocatedAmount,
                a.CashVoucher.VoucherDate,
                a.CashVoucher.CreatedAt,
                a.CashVoucher.Status,
                a.CashVoucher.Description
            })
            .ToListAsync(cancellationToken);

        List<PurchaseInvoicePaymentVoucherDto> paymentVouchers = directVouchers
            .Concat(allocatedVouchers)
            .GroupBy(v => v.Id)
            .Select(g => g.First())
            .OrderByDescending(v => v.VoucherDate)
            .ThenByDescending(v => v.CreatedAt)
            .Select(v => new PurchaseInvoicePaymentVoucherDto(
                v.Id,
                v.Code,
                v.VoucherType,
                v.PaymentMethod,
                v.PaymentMethod == PaymentMethod.Cash ? "Tiền mặt" : "Chuyển khoản",
                canViewCost ? v.Amount : null,
                v.VoucherDate,
                v.Status,
                v.Description))
            .ToList();

        List<PurchaseInvoiceItemDto> items = invoice.Items
            .Select(i => new PurchaseInvoiceItemDto(
                i.Id,
                i.ProductId,
                i.ProductSku,
                i.ProductName,
                i.UnitName,
                i.Quantity,
                canViewCost ? i.UnitPrice : null,
                canViewCost ? i.DiscountAmount : null,
                canViewCost ? i.AllocatedCost : null,
                canViewCost ? i.NetUnitCost : null,
                canViewCost ? i.TotalLineAmount : null,
                i.Notes))
            .ToList();

        return new PurchaseInvoiceDetailDto(
            invoice.Id,
            invoice.Code,
            invoice.SupplierId,
            invoice.SupplierCode,
            invoice.SupplierName,
            canViewCost ? invoice.SupplierCurrentPayable : null,
            invoice.InvoiceDate,
            canViewCost ? invoice.SubTotal : null,
            canViewCost ? invoice.Discount : null,
            canViewCost ? invoice.ExtraCost : null,
            canViewCost ? invoice.TotalAmount : null,
            canViewCost ? invoice.PaidAmount : null,
            invoice.Status,
            invoice.Notes,
            invoice.CancelReason,
            invoice.CancelledAt,
            invoice.CancelledBy,
            invoice.CreatedAt,
            invoice.CreatedBy,
            items,
            paymentVouchers);
    }

    private async Task<string> GenerateNextInvoiceCodeAsync(DateTimeOffset invoiceDate, CancellationToken cancellationToken)
    {
        string periodPrefix = $"PN-{invoiceDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private async Task<string> GenerateNextPaymentVoucherCodeAsync(DateTimeOffset voucherDate, CancellationToken cancellationToken)
    {
        string periodPrefix = $"PC-{voucherDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private Task EnsurePeriodUnlockedAsync(DateTimeOffset docDate, CancellationToken cancellationToken) =>
        periodLockService.EnsureTransactionDateOpenAsync(docDate, "lập/sửa/hủy phiếu nhập hàng", cancellationToken);

    private sealed record PreparedPurchaseData(
        Partner Supplier,
        MovingAverageCostCalculator.PurchaseAllocationSummary Allocation,
        decimal PaidAmount);
}
