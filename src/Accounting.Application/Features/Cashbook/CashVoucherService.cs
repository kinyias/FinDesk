using System.Globalization;
using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Cashbook;

public sealed record CashVoucherAllocationDto(
    Guid Id,
    Guid InvoiceId,
    string InvoiceCode,
    string InvoiceType,
    decimal AllocatedAmount);

public sealed record CashVoucherDto(
    Guid Id,
    string Code,
    VoucherType VoucherType,
    string VoucherTypeLabel,
    VoucherCategory Category,
    string CategoryLabel,
    Guid? PartnerId,
    string? PartnerCode,
    string? PartnerName,
    Guid? ReferenceInvoiceId,
    string? ReferenceInvoiceCode,
    decimal Amount,
    PaymentMethod PaymentMethod,
    string PaymentMethodLabel,
    DateTimeOffset VoucherDate,
    string? Description,
    InvoiceStatus Status,
    string? CancelReason,
    DateTimeOffset? CancelledAt,
    string? CancelledBy,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    IReadOnlyList<CashVoucherAllocationDto> Allocations);

public sealed record CashVoucherListResponse(
    decimal OpeningBalance,
    decimal TotalReceipt,
    decimal TotalPayment,
    decimal NetCashFlow,
    decimal ClosingBalance,
    int ReceiptCount,
    int PaymentCount,
    IReadOnlyList<CashVoucherDto> Items,
    int TotalCount = 0,
    int Page = 1,
    int PageSize = 0);

public sealed record CashVoucherFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    VoucherType? VoucherType = null,
    VoucherCategory? Category = null,
    PaymentMethod? PaymentMethod = null,
    InvoiceStatus? Status = null,
    string? Search = null,
    int? Page = null,
    int? PageSize = null);

public sealed record OpenDebtInvoiceDto(
    Guid InvoiceId,
    string Code,
    string InvoiceType,
    DateTimeOffset InvoiceDate,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    decimal ReturnCreditAmount = 0m);

public sealed record PartnerOpenDebtResponse(
    Guid PartnerId,
    string PartnerCode,
    string PartnerName,
    DebtType DebtType,
    decimal CurrentPartnerDebt,
    IReadOnlyList<OpenDebtInvoiceDto> OpenInvoices);

public sealed record CashVoucherInvoiceAllocationInput(
    Guid InvoiceId,
    decimal AllocatedAmount);

public sealed record CreateCashVoucherRequest(
    VoucherType VoucherType,
    VoucherCategory Category,
    Guid? PartnerId,
    decimal Amount,
    PaymentMethod PaymentMethod,
    DateTimeOffset VoucherDate,
    string? Description,
    bool AutoAllocateFifo = false,
    IReadOnlyList<CashVoucherInvoiceAllocationInput>? InvoiceAllocations = null);

public sealed record CancelCashVoucherRequest(string CancelReason);

public sealed class CreateCashVoucherRequestValidator : AbstractValidator<CreateCashVoucherRequest>
{
    public CreateCashVoucherRequestValidator()
    {
        RuleFor(x => x.VoucherType).IsInEnum();
        RuleFor(x => x.Category).IsInEnum();
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Số tiền thu/chi phải lớn hơn 0.");
        RuleFor(x => x.Description).MaximumLength(500);
        RuleForEach(x => x.InvoiceAllocations).ChildRules(alloc =>
        {
            alloc.RuleFor(a => a.InvoiceId).NotEmpty();
            alloc.RuleFor(a => a.AllocatedAmount)
                .GreaterThan(0m)
                .WithMessage("Số tiền phân bổ cho mỗi hóa đơn phải lớn hơn 0.");
        });
    }
}

public sealed class CancelCashVoucherRequestValidator : AbstractValidator<CancelCashVoucherRequest>
{
    public CancelCashVoucherRequestValidator()
    {
        RuleFor(x => x.CancelReason)
            .NotEmpty().WithMessage("Vui lòng nhập lý do hủy phiếu.")
            .MaximumLength(500);
    }
}

public interface ICashVoucherService
{
    Task<CashVoucherListResponse> GetListAsync(CashVoucherFilterRequest filter, CancellationToken cancellationToken = default);
    Task<CashVoucherDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PartnerOpenDebtResponse> GetOpenInvoicesAsync(Guid partnerId, DebtType debtType, CancellationToken cancellationToken = default);
    Task<CashVoucherDto> CreateAsync(CreateCashVoucherRequest request, CancellationToken cancellationToken = default);
    Task<CashVoucherDto> CancelAsync(Guid id, CancelCashVoucherRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class CashVoucherService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IPeriodLockService periodLockService,
    IValidator<CreateCashVoucherRequest> createValidator,
    IValidator<CancelCashVoucherRequest> cancelValidator) : ICashVoucherService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<CashVoucherListResponse> GetListAsync(
        CashVoucherFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;
        bool hasNarrowFilter =
            filter.VoucherType.HasValue ||
            filter.Category.HasValue ||
            !string.IsNullOrWhiteSpace(filter.Search);

        decimal openingBalance = 0m;
        if (filter.FromDate.HasValue)
        {
            DateTimeOffset fromUtc = filter.FromDate.Value.ToUniversalTime();

            DateOnly? maxActiveLockDate = await dbContext.PeriodLocks
                .AsNoTracking()
                .Where(pl => pl.IsActive)
                .MaxAsync(pl => (DateOnly?)pl.LockDate, cancellationToken);

            var snapshot = canViewCost && !hasNarrowFilter && maxActiveLockDate.HasValue
                ? await dbContext.PeriodSnapshots
                    .AsNoTracking()
                    .Where(ps => ps.CutoffUtc <= fromUtc && ps.LockDate <= maxActiveLockDate.Value)
                    .OrderByDescending(ps => ps.CutoffUtc)
                    .Select(ps => new { ps.Id, ps.CutoffUtc })
                    .FirstOrDefaultAsync(cancellationToken)
                : null;

            decimal snapshotOpening = 0m;
            if (snapshot is not null)
            {
                IQueryable<PeriodCashSnapshot> cashSnapQuery = dbContext.PeriodCashSnapshots
                    .AsNoTracking()
                    .Where(cs => cs.PeriodSnapshotId == snapshot.Id);

                if (filter.PaymentMethod.HasValue)
                {
                    cashSnapQuery = cashSnapQuery.Where(cs => cs.PaymentMethod == filter.PaymentMethod.Value);
                }

                snapshotOpening = await cashSnapQuery.SumAsync(cs => (decimal?)cs.ClosingBalance, cancellationToken) ?? 0m;
            }

            IQueryable<CashVoucher> prePeriodQuery = dbContext.CashVouchers
                .AsNoTracking()
                .Where(v => v.Status == InvoiceStatus.Completed && v.VoucherDate < fromUtc);

            if (!canViewCost)
            {
                prePeriodQuery = prePeriodQuery.Where(v =>
                    v.Category == VoucherCategory.CustomerDebtCollection ||
                    v.Category == VoucherCategory.SalesRefund);
            }

            if (snapshot is not null)
            {
                prePeriodQuery = prePeriodQuery.Where(v => v.VoucherDate >= snapshot.CutoffUtc);
            }

            prePeriodQuery = ApplyCommonFilters(prePeriodQuery, filter);

            var preTotals = await prePeriodQuery
                .GroupBy(v => v.VoucherType)
                .Select(g => new { VoucherType = g.Key, Total = g.Sum(x => x.Amount) })
                .ToListAsync(cancellationToken);

            decimal preReceipt = preTotals.FirstOrDefault(x => x.VoucherType == VoucherType.Receipt)?.Total ?? 0m;
            decimal prePayment = preTotals.FirstOrDefault(x => x.VoucherType == VoucherType.Payment)?.Total ?? 0m;

            openingBalance = AccountingMath.RoundMoney(snapshotOpening + preReceipt - prePayment);
        }

        IQueryable<CashVoucher> query = dbContext.CashVouchers.AsNoTracking();
        if (!canViewCost)
        {
            query = query.Where(v =>
                v.Category == VoucherCategory.CustomerDebtCollection ||
                v.Category == VoucherCategory.SalesRefund);
        }

        if (filter.FromDate.HasValue)
        {
            DateTimeOffset fromUtc = filter.FromDate.Value.ToUniversalTime();
            query = query.Where(v => v.VoucherDate >= fromUtc);
        }

        if (filter.ToDate.HasValue)
        {
            DateTimeOffset toUtc = filter.ToDate.Value.ToUniversalTime();
            query = query.Where(v => v.VoucherDate <= toUtc);
        }

        query = ApplyCommonFilters(query, filter);

        if (filter.Status.HasValue)
        {
            query = query.Where(v => v.Status == filter.Status.Value);
        }

        var kpis = await query
            .Where(v => v.Status == InvoiceStatus.Completed)
            .GroupBy(v => v.VoucherType)
            .Select(g => new
            {
                VoucherType = g.Key,
                Total = g.Sum(x => x.Amount),
                Count = g.Count()
            })
            .ToListAsync(cancellationToken);

        decimal totalReceipt = AccountingMath.RoundMoney(
            kpis.FirstOrDefault(x => x.VoucherType == VoucherType.Receipt)?.Total ?? 0m);
        decimal totalPayment = AccountingMath.RoundMoney(
            kpis.FirstOrDefault(x => x.VoucherType == VoucherType.Payment)?.Total ?? 0m);
        int receiptCount = kpis.FirstOrDefault(x => x.VoucherType == VoucherType.Receipt)?.Count ?? 0;
        int paymentCount = kpis.FirstOrDefault(x => x.VoucherType == VoucherType.Payment)?.Count ?? 0;
        decimal netCashFlow = AccountingMath.RoundMoney(totalReceipt - totalPayment);
        decimal closingBalance = AccountingMath.RoundMoney(openingBalance + netCashFlow);

        int totalCount = await query.CountAsync(cancellationToken);

        IQueryable<CashVoucher> orderedQuery = query
            .Include(v => v.Partner)
            .Include(v => v.Allocations)
            .OrderByDescending(v => v.VoucherDate)
            .ThenByDescending(v => v.CreatedAt);

        int resolvedPage = 1;
        int resolvedPageSize = totalCount;
        if (filter.Page.HasValue || filter.PageSize.HasValue)
        {
            resolvedPage = Math.Max(1, filter.Page ?? 1);
            resolvedPageSize = Math.Clamp(filter.PageSize ?? 50, 1, 200);
            orderedQuery = orderedQuery
                .Skip((resolvedPage - 1) * resolvedPageSize)
                .Take(resolvedPageSize);
        }

        List<CashVoucher> vouchers = await orderedQuery.ToListAsync(cancellationToken);

        return new CashVoucherListResponse(
            openingBalance,
            totalReceipt,
            totalPayment,
            netCashFlow,
            closingBalance,
            receiptCount,
            paymentCount,
            vouchers.Select(MapDto).ToList(),
            totalCount,
            resolvedPage,
            resolvedPageSize);
    }

    public async Task<CashVoucherDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        CashVoucher voucher = await dbContext.CashVouchers
            .AsNoTracking()
            .Include(v => v.Partner)
            .Include(v => v.Allocations)
            .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phiếu thu/chi với ID '{id}'.");

        if (!currentUserService.CanViewCostAndProfit &&
            voucher.Category is not (VoucherCategory.CustomerDebtCollection or VoucherCategory.SalesRefund))
        {
            throw new ForbiddenException("Bạn không có quyền xem chứng từ chi phí hoặc công nợ nhà cung cấp.");
        }

        return MapDto(voucher);
    }

    public async Task<PartnerOpenDebtResponse> GetOpenInvoicesAsync(
        Guid partnerId,
        DebtType debtType,
        CancellationToken cancellationToken = default)
    {
        if (debtType == DebtType.Payable && !currentUserService.CanViewCostAndProfit)
        {
            throw new ForbiddenException("Bạn không có quyền truy cập công nợ phải trả nhà cung cấp.");
        }

        Partner partner = await dbContext.Partners
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == partnerId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{partnerId}'.");

        List<OpenDebtInvoiceDto> openInvoices;
        decimal currentDebt;

        if (debtType == DebtType.Receivable)
        {
            currentDebt = partner.CurrentReceivable;
            var candidates = await dbContext.SalesInvoices
                .AsNoTracking()
                .Where(s =>
                    s.CustomerId == partnerId &&
                    (s.Status == InvoiceStatus.Completed ||
                     (s.Status == InvoiceStatus.Draft &&
                      dbContext.DebtTransactions.Any(d => d.RefId == s.Id && d.RefType == DebtRefType.SalesInvoice))) &&
                    s.TotalAmount > s.PaidAmount)
                .OrderBy(s => s.InvoiceDate)
                .ThenBy(s => s.CreatedAt)
                .Select(s => new
                {
                    s.Id,
                    s.Code,
                    s.InvoiceDate,
                    s.TotalAmount,
                    s.PaidAmount
                })
                .ToListAsync(cancellationToken);

            Dictionary<Guid, decimal> returnCredits = await GetSalesReturnCreditsByInvoiceIdsAsync(
                candidates.Select(x => x.Id).ToList(),
                cancellationToken);

            openInvoices = candidates
                .Select(s =>
                {
                    decimal returnCredit = returnCredits.GetValueOrDefault(s.Id);
                    decimal remaining = Math.Max(0m, AccountingMath.RoundMoney(s.TotalAmount - s.PaidAmount - returnCredit));
                    return new OpenDebtInvoiceDto(
                        s.Id,
                        s.Code,
                        "SalesInvoice",
                        s.InvoiceDate,
                        s.TotalAmount,
                        s.PaidAmount,
                        remaining,
                        returnCredit);
                })
                .Where(x => x.RemainingAmount > 0m)
                .ToList();
        }
        else
        {
            currentDebt = partner.CurrentPayable;
            var candidates = await dbContext.PurchaseInvoices
                .AsNoTracking()
                .Where(p =>
                    p.SupplierId == partnerId &&
                    p.Status == InvoiceStatus.Completed &&
                    p.TotalAmount > p.PaidAmount)
                .OrderBy(p => p.InvoiceDate)
                .ThenBy(p => p.CreatedAt)
                .Select(p => new
                {
                    p.Id,
                    p.Code,
                    p.InvoiceDate,
                    p.TotalAmount,
                    p.PaidAmount
                })
                .ToListAsync(cancellationToken);

            Dictionary<Guid, decimal> returnCredits = await GetPurchaseReturnCreditsByInvoiceIdsAsync(
                candidates.Select(x => x.Id).ToList(),
                cancellationToken);

            openInvoices = candidates
                .Select(p =>
                {
                    decimal returnCredit = returnCredits.GetValueOrDefault(p.Id);
                    decimal remaining = Math.Max(0m, AccountingMath.RoundMoney(p.TotalAmount - p.PaidAmount - returnCredit));
                    return new OpenDebtInvoiceDto(
                        p.Id,
                        p.Code,
                        "PurchaseInvoice",
                        p.InvoiceDate,
                        p.TotalAmount,
                        p.PaidAmount,
                        remaining,
                        returnCredit);
                })
                .Where(x => x.RemainingAmount > 0m)
                .ToList();
        }

        return new PartnerOpenDebtResponse(
            partner.Id,
            partner.Code,
            partner.Name,
            debtType,
            currentDebt,
            openInvoices);
    }

    public async Task<CashVoucherDto> CreateAsync(
        CreateCashVoucherRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);
        ValidateVoucherCategory(request.VoucherType, request.Category);
        if (request.Category is VoucherCategory.SalesRefund or VoucherCategory.PurchaseRefund)
        {
            throw new BusinessRuleException(
                "Phiếu hoàn tiền trả hàng chỉ được tạo tự động từ nghiệp vụ Trả hàng bán / Trả hàng nhập.",
                "MANUAL_REFUND_VOUCHER_FORBIDDEN");
        }

        if (!currentUserService.CanViewCostAndProfit &&
            request.Category != VoucherCategory.CustomerDebtCollection)
        {
            throw new ForbiddenException("Nhân viên bán hàng chỉ được phép lập phiếu thu nợ khách hàng.");
        }

        await periodLockService.EnsureTransactionDateOpenAsync(request.VoucherDate, "lập phiếu thu/chi", cancellationToken);

        bool isDebtSettlement = request.Category is VoucherCategory.CustomerDebtCollection or VoucherCategory.SupplierDebtPayment;
        if (isDebtSettlement && !request.PartnerId.HasValue)
        {
            throw new BusinessRuleException("Phiếu thu/chi công nợ bắt buộc chọn Đối tác.");
        }

        if (!isDebtSettlement &&
            (request.AutoAllocateFifo || (request.InvoiceAllocations is { Count: > 0 })))
        {
            throw new BusinessRuleException("Chỉ hỗ trợ phân bổ vào hóa đơn cho danh mục Thu nợ khách hàng hoặc Trả nợ nhà cung cấp.");
        }

        string prefix = request.VoucherType == VoucherType.Receipt ? "PT" : "PC";
        DateTimeOffset voucherDateUtc = request.VoucherDate.ToUniversalTime();
        string periodPrefix = $"{prefix}-{voucherDateUtc.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";

        decimal amount = AccountingMath.RoundMoney(request.Amount);
        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            int nextNum = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
            string code = CodeSequenceHelper.FormatSequenceCode(periodPrefix, nextNum, 4);

            Partner? partner = null;
            if (request.PartnerId.HasValue)
            {
                await dbContext.LockPartnersForUpdateAsync([request.PartnerId.Value], cancellationToken);
                partner = await dbContext.Partners
                    .FirstOrDefaultAsync(p => p.Id == request.PartnerId.Value, cancellationToken)
                    ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{request.PartnerId.Value}'.");

                if (request.Category == VoucherCategory.CustomerDebtCollection &&
                    partner.PartnerType == PartnerType.Supplier)
                {
                    throw new BusinessRuleException(
                        "Không thể lập phiếu thu nợ khách hàng cho đối tác chỉ là Nhà cung cấp.",
                        "PARTNER_TYPE_MISMATCH");
                }

                if (request.Category == VoucherCategory.SupplierDebtPayment &&
                    partner.PartnerType == PartnerType.Customer)
                {
                    throw new BusinessRuleException(
                        "Không thể lập phiếu trả nợ nhà cung cấp cho đối tác chỉ là Khách hàng.",
                        "PARTNER_TYPE_MISMATCH");
                }
            }

            CashVoucher voucher = new()
            {
                Code = code,
                VoucherType = request.VoucherType,
                Category = request.Category,
                PartnerId = partner?.Id,
                Amount = amount,
                PaymentMethod = request.PaymentMethod,
                VoucherDate = voucherDateUtc,
                Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
                Status = InvoiceStatus.Completed,
                CreatedAt = now,
                CreatedBy = actor
            };

            if (partner is not null && request.Category == VoucherCategory.CustomerDebtCollection)
            {
                await ApplySalesInvoiceAllocationsAsync(voucher, partner, amount, request, now, actor, cancellationToken);

                decimal newReceivable = AccountingMath.RoundMoney(partner.CurrentReceivable - amount);
                partner.CurrentReceivable = newReceivable;
                partner.UpdatedAt = now;
                partner.UpdatedBy = actor;

                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = partner.Id,
                    DebtType = DebtType.Receivable,
                    TransactionDate = voucherDateUtc,
                    RefType = DebtRefType.CashVoucher,
                    RefId = voucher.Id,
                    RefCode = voucher.Code,
                    AmountChange = -amount,
                    BalanceAfter = newReceivable,
                    Notes = voucher.Description ?? (string.IsNullOrWhiteSpace(voucher.ReferenceInvoiceCode)
                        ? "Thu nợ khách hàng"
                        : $"Thu nợ KH ({voucher.ReferenceInvoiceCode})"),
                    CreatedAt = now,
                    CreatedBy = actor
                });
            }
            else if (partner is not null && request.Category == VoucherCategory.SupplierDebtPayment)
            {
                await ApplyPurchaseInvoiceAllocationsAsync(voucher, partner, amount, request, now, actor, cancellationToken);

                decimal newPayable = AccountingMath.RoundMoney(partner.CurrentPayable - amount);
                partner.CurrentPayable = newPayable;
                partner.UpdatedAt = now;
                partner.UpdatedBy = actor;

                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = partner.Id,
                    DebtType = DebtType.Payable,
                    TransactionDate = voucherDateUtc,
                    RefType = DebtRefType.CashVoucher,
                    RefId = voucher.Id,
                    RefCode = voucher.Code,
                    AmountChange = -amount,
                    BalanceAfter = newPayable,
                    Notes = voucher.Description ?? (string.IsNullOrWhiteSpace(voucher.ReferenceInvoiceCode)
                        ? "Trả nợ nhà cung cấp"
                        : $"Trả nợ NCC ({voucher.ReferenceInvoiceCode})"),
                    CreatedAt = now,
                    CreatedBy = actor
                });
            }

            dbContext.CashVouchers.Add(voucher);

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(CashVoucher),
                EntityId = voucher.Id.ToString(),
                Action = "Create",
                AfterJson = JsonSerializer.Serialize(new
                {
                    voucher.Code,
                    voucher.Category,
                    voucher.Amount,
                    voucher.PartnerId,
                    AllocationCount = voucher.Allocations.Count
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            voucher.Partner = partner;
            return MapDto(voucher);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<CashVoucherDto> CancelAsync(
        Guid id,
        CancelCashVoucherRequest request,
        CancellationToken cancellationToken = default)
    {
        await cancelValidator.ValidateAndThrowAsync(request, cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            await dbContext.AcquireTransactionLockAsync($"CASH_VOUCHER_CANCEL_{id:N}", cancellationToken);

            CashVoucher voucher = await dbContext.CashVouchers
                .Include(v => v.Allocations)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu thu/chi với ID '{id}'.");

            if (voucher.Status == InvoiceStatus.Cancelled)
            {
                throw new BusinessRuleException("Phiếu thu/chi này đã được hủy trước đó.", "VOUCHER_ALREADY_CANCELLED");
            }

            DateTimeOffset now = dateTimeProvider.UtcNow;
            await periodLockService.EnsureTransactionDateOpenAsync(voucher.VoucherDate, "hủy phiếu thu/chi", cancellationToken);
            await periodLockService.EnsureTransactionDateOpenAsync(now, "hủy phiếu thu/chi", cancellationToken);
            string actor = currentUserService.Username;

            Partner? partner = null;
            if (voucher.PartnerId.HasValue)
            {
                await dbContext.LockPartnersForUpdateAsync([voucher.PartnerId.Value], cancellationToken);
                partner = await dbContext.Partners
                    .FirstOrDefaultAsync(p => p.Id == voucher.PartnerId.Value, cancellationToken);
                voucher.Partner = partner;
            }

            voucher.Status = InvoiceStatus.Cancelled;
            voucher.CancelReason = request.CancelReason.Trim();
            voucher.CancelledAt = now;
            voucher.CancelledBy = actor;
            voucher.UpdatedAt = now;
            voucher.UpdatedBy = actor;

            await RevertAllocatedInvoicePaidAmountsAsync(voucher, now, actor, cancellationToken);

            if (partner is not null)
            {
                switch (voucher.Category)
                {
                    case VoucherCategory.CustomerDebtCollection:
                    {
                        decimal restored = AccountingMath.RoundMoney(partner.CurrentReceivable + voucher.Amount);
                        partner.CurrentReceivable = restored;
                        dbContext.DebtTransactions.Add(new DebtTransaction
                        {
                            PartnerId = partner.Id,
                            DebtType = DebtType.Receivable,
                            TransactionDate = now,
                            RefType = DebtRefType.Adjustment,
                            RefId = voucher.Id,
                            RefCode = $"HUY-{voucher.Code}",
                            AmountChange = voucher.Amount,
                            BalanceAfter = restored,
                            Notes = $"Hủy phiếu thu {voucher.Code}: {voucher.CancelReason}",
                            CreatedAt = now,
                            CreatedBy = actor
                        });
                        partner.UpdatedAt = now;
                        partner.UpdatedBy = actor;
                        break;
                    }
                    case VoucherCategory.SupplierDebtPayment:
                    {
                        decimal restored = AccountingMath.RoundMoney(partner.CurrentPayable + voucher.Amount);
                        partner.CurrentPayable = restored;
                        dbContext.DebtTransactions.Add(new DebtTransaction
                        {
                            PartnerId = partner.Id,
                            DebtType = DebtType.Payable,
                            TransactionDate = now,
                            RefType = DebtRefType.Adjustment,
                            RefId = voucher.Id,
                            RefCode = $"HUY-{voucher.Code}",
                            AmountChange = voucher.Amount,
                            BalanceAfter = restored,
                            Notes = $"Hủy phiếu chi {voucher.Code}: {voucher.CancelReason}",
                            CreatedAt = now,
                            CreatedBy = actor
                        });
                        partner.UpdatedAt = now;
                        partner.UpdatedBy = actor;
                        break;
                    }
                    case VoucherCategory.SalesRefund:
                    {
                        decimal adjustedReceivable = AccountingMath.RoundMoney(partner.CurrentReceivable - voucher.Amount);
                        partner.CurrentReceivable = adjustedReceivable;
                        dbContext.DebtTransactions.Add(new DebtTransaction
                        {
                            PartnerId = partner.Id,
                            DebtType = DebtType.Receivable,
                            TransactionDate = voucher.VoucherDate,
                            RefType = DebtRefType.Adjustment,
                            RefId = voucher.Id,
                            RefCode = $"HUY-{voucher.Code}",
                            AmountChange = -voucher.Amount,
                            BalanceAfter = adjustedReceivable,
                            Notes = $"Hủy phiếu chi hoàn tiền khách trả hàng {voucher.Code}: {voucher.CancelReason}",
                            CreatedAt = now,
                            CreatedBy = actor
                        });
                        partner.UpdatedAt = now;
                        partner.UpdatedBy = actor;
                        break;
                    }
                    case VoucherCategory.PurchaseRefund:
                    {
                        decimal adjustedPayable = AccountingMath.RoundMoney(partner.CurrentPayable - voucher.Amount);
                        partner.CurrentPayable = adjustedPayable;
                        dbContext.DebtTransactions.Add(new DebtTransaction
                        {
                            PartnerId = partner.Id,
                            DebtType = DebtType.Payable,
                            TransactionDate = voucher.VoucherDate,
                            RefType = DebtRefType.Adjustment,
                            RefId = voucher.Id,
                            RefCode = $"HUY-{voucher.Code}",
                            AmountChange = -voucher.Amount,
                            BalanceAfter = adjustedPayable,
                            Notes = $"Hủy phiếu thu NCC hoàn tiền trả hàng {voucher.Code}: {voucher.CancelReason}",
                            CreatedAt = now,
                            CreatedBy = actor
                        });
                        partner.UpdatedAt = now;
                        partner.UpdatedBy = actor;
                        break;
                    }
                }
            }

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(CashVoucher),
                EntityId = voucher.Id.ToString(),
                Action = "Cancel",
                AfterJson = JsonSerializer.Serialize(new
                {
                    voucher.Code,
                    voucher.CancelReason,
                    RevertedAllocations = voucher.Allocations.Count
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return MapDto(voucher);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (currentUserService.Role is not (UserRole.Admin or UserRole.Accountant))
        {
            throw new ForbiddenException("Chỉ Quản trị viên (Admin) hoặc Kế toán mới được phép xóa phiếu thu/chi.");
        }

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            await dbContext.AcquireTransactionLockAsync($"CASH_VOUCHER_CANCEL_{id:N}", cancellationToken);

            CashVoucher voucher = await dbContext.CashVouchers
                .Include(v => v.Allocations)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu thu/chi với ID '{id}'.");

            DateTimeOffset now = dateTimeProvider.UtcNow;
            await periodLockService.EnsureTransactionDateOpenAsync(voucher.VoucherDate, "xóa phiếu thu/chi", cancellationToken);
            await periodLockService.EnsureTransactionDateOpenAsync(now, "xóa phiếu thu/chi", cancellationToken);
            string actor = currentUserService.Username;

            Partner? partner = null;
            if (voucher.PartnerId.HasValue)
            {
                await dbContext.LockPartnersForUpdateAsync([voucher.PartnerId.Value], cancellationToken);
                partner = await dbContext.Partners
                    .FirstOrDefaultAsync(p => p.Id == voucher.PartnerId.Value, cancellationToken);
            }

            if (voucher.Status == InvoiceStatus.Completed)
            {
                await RevertAllocatedInvoicePaidAmountsAsync(voucher, now, actor, cancellationToken);
            }

            List<DebtTransaction> removedDebtTxs = await dbContext.DebtTransactions
                .Where(d => d.RefId == voucher.Id &&
                            (d.RefType == DebtRefType.CashVoucher || d.RefType == DebtRefType.Adjustment))
                .ToListAsync(cancellationToken);

            if (removedDebtTxs.Count > 0)
            {
                dbContext.DebtTransactions.RemoveRange(removedDebtTxs);
            }

            dbContext.CashVouchers.Remove(voucher);
            await dbContext.SaveChangesAsync(cancellationToken);

            if (partner is not null && removedDebtTxs.Count > 0)
            {
                foreach (IGrouping<DebtType, DebtTransaction> grp in removedDebtTxs.GroupBy(d => d.DebtType))
                {
                    DateTimeOffset minDebtDate = grp.Min(d => d.TransactionDate.ToUniversalTime());
                    await PartnerDebtReconciler.ReconcileInTransactionAsync(
                        dbContext,
                        partner,
                        grp.Key,
                        minDebtDate,
                        now,
                        actor,
                        cancellationToken);
                }
            }

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(CashVoucher),
                EntityId = voucher.Id.ToString(),
                Action = "Delete",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    voucher.Code,
                    VoucherType = voucher.VoucherType.ToString(),
                    Category = voucher.Category.ToString(),
                    voucher.PartnerId,
                    voucher.ReferenceInvoiceId,
                    voucher.ReferenceInvoiceCode,
                    voucher.Amount,
                    voucher.VoucherDate,
                    PreviousStatus = voucher.Status.ToString(),
                    AllocationCount = voucher.Allocations.Count
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private async Task ApplySalesInvoiceAllocationsAsync(
        CashVoucher voucher,
        Partner customer,
        decimal totalVoucherAmount,
        CreateCashVoucherRequest request,
        DateTimeOffset now,
        string actor,
        CancellationToken cancellationToken)
    {
        List<CashVoucherInvoiceAllocationInput> requested = MergeAllocationInputs(request.InvoiceAllocations);

        if (requested.Count > 0)
        {
            decimal totalAllocated = AccountingMath.RoundMoney(requested.Sum(x => x.AllocatedAmount));
            if (totalAllocated > totalVoucherAmount)
            {
                throw new BusinessRuleException(
                    $"Tổng số tiền phân bổ ({totalAllocated:N0} đ) không được vượt quá giá trị phiếu thu ({totalVoucherAmount:N0} đ).");
            }

            List<Guid> ids = requested.Select(x => x.InvoiceId).ToList();
            List<SalesInvoice> invoices = await dbContext.SalesInvoices
                .Where(s => ids.Contains(s.Id))
                .ToListAsync(cancellationToken);

            if (invoices.Count != ids.Count)
            {
                throw new NotFoundException("Một hoặc nhiều hóa đơn bán hàng được chọn không tồn tại.");
            }

            HashSet<Guid> postedDraftIds = invoices
                .Where(inv => inv.Status == InvoiceStatus.Draft)
                .Select(inv => inv.Id)
                .ToHashSet();

            if (postedDraftIds.Count > 0)
            {
                List<Guid> verifiedPostedDraftIds = await dbContext.DebtTransactions
                    .AsNoTracking()
                    .Where(d => postedDraftIds.Contains(d.RefId) && d.RefType == DebtRefType.SalesInvoice)
                    .Select(d => d.RefId)
                    .Distinct()
                    .ToListAsync(cancellationToken);
                postedDraftIds = verifiedPostedDraftIds.ToHashSet();
            }

            Dictionary<Guid, decimal> returnCredits = await GetSalesReturnCreditsByInvoiceIdsAsync(ids, cancellationToken);
            Dictionary<Guid, SalesInvoice> map = invoices.ToDictionary(x => x.Id);
            foreach (CashVoucherInvoiceAllocationInput item in requested)
            {
                SalesInvoice inv = map[item.InvoiceId];
                if (inv.CustomerId != customer.Id)
                {
                    throw new BusinessRuleException($"Hóa đơn {inv.Code} không thuộc khách hàng {customer.Name}.");
                }
                bool isCollectibleDraft = inv.Status == InvoiceStatus.Draft && postedDraftIds.Contains(inv.Id);
                if (inv.Status != InvoiceStatus.Completed && !isCollectibleDraft)
                {
                    throw new BusinessRuleException($"Chỉ được phân bổ thanh toán vào hóa đơn đã hoàn thành hoặc phiếu tạm đã ghi công nợ ({inv.Code}).");
                }

                decimal returnCredit = returnCredits.GetValueOrDefault(inv.Id);
                decimal remaining = Math.Max(0m, AccountingMath.RoundMoney(inv.TotalAmount - inv.PaidAmount - returnCredit));
                decimal allocAmt = AccountingMath.RoundMoney(item.AllocatedAmount);
                if (allocAmt > remaining)
                {
                    throw new BusinessRuleException(
                        $"Số tiền thu cho hóa đơn {inv.Code} ({allocAmt:N0} đ) vượt quá số nợ còn lại của hóa đơn ({remaining:N0} đ).");
                }

                inv.PaidAmount = AccountingMath.RoundMoney(inv.PaidAmount + allocAmt);
                inv.UpdatedAt = now;
                inv.UpdatedBy = actor;

                voucher.Allocations.Add(new CashVoucherAllocation
                {
                    CashVoucherId = voucher.Id,
                    InvoiceId = inv.Id,
                    InvoiceCode = inv.Code,
                    InvoiceType = "SalesInvoice",
                    AllocatedAmount = allocAmt
                });
            }
        }
        else if (request.AutoAllocateFifo)
        {
            List<SalesInvoice> openInvoices = await dbContext.SalesInvoices
                .Where(s =>
                    s.CustomerId == customer.Id &&
                    (s.Status == InvoiceStatus.Completed ||
                     (s.Status == InvoiceStatus.Draft &&
                      dbContext.DebtTransactions.Any(d => d.RefId == s.Id && d.RefType == DebtRefType.SalesInvoice))) &&
                    s.TotalAmount > s.PaidAmount)
                .OrderBy(s => s.InvoiceDate)
                .ThenBy(s => s.CreatedAt)
                .ToListAsync(cancellationToken);

            Dictionary<Guid, decimal> returnCredits = await GetSalesReturnCreditsByInvoiceIdsAsync(
                openInvoices.Select(x => x.Id).ToList(),
                cancellationToken);

            decimal left = totalVoucherAmount;
            foreach (SalesInvoice inv in openInvoices)
            {
                if (left <= 0m) break;

                decimal returnCredit = returnCredits.GetValueOrDefault(inv.Id);
                decimal remaining = Math.Max(0m, AccountingMath.RoundMoney(inv.TotalAmount - inv.PaidAmount - returnCredit));
                decimal take = Math.Min(left, remaining);
                if (take <= 0m) continue;

                inv.PaidAmount = AccountingMath.RoundMoney(inv.PaidAmount + take);
                inv.UpdatedAt = now;
                inv.UpdatedBy = actor;

                voucher.Allocations.Add(new CashVoucherAllocation
                {
                    CashVoucherId = voucher.Id,
                    InvoiceId = inv.Id,
                    InvoiceCode = inv.Code,
                    InvoiceType = "SalesInvoice",
                    AllocatedAmount = take
                });

                left = AccountingMath.RoundMoney(left - take);
            }
        }

        voucher.ReferenceInvoiceCode = FormatAllocationSummaryCode(voucher.Allocations);
    }

    private async Task ApplyPurchaseInvoiceAllocationsAsync(
        CashVoucher voucher,
        Partner supplier,
        decimal totalVoucherAmount,
        CreateCashVoucherRequest request,
        DateTimeOffset now,
        string actor,
        CancellationToken cancellationToken)
    {
        List<CashVoucherInvoiceAllocationInput> requested = MergeAllocationInputs(request.InvoiceAllocations);

        if (requested.Count > 0)
        {
            decimal totalAllocated = AccountingMath.RoundMoney(requested.Sum(x => x.AllocatedAmount));
            if (totalAllocated > totalVoucherAmount)
            {
                throw new BusinessRuleException(
                    $"Tổng số tiền phân bổ ({totalAllocated:N0} đ) không được vượt quá giá trị phiếu chi ({totalVoucherAmount:N0} đ).");
            }

            List<Guid> ids = requested.Select(x => x.InvoiceId).ToList();
            List<PurchaseInvoice> invoices = await dbContext.PurchaseInvoices
                .Where(p => ids.Contains(p.Id))
                .ToListAsync(cancellationToken);

            if (invoices.Count != ids.Count)
            {
                throw new NotFoundException("Một hoặc nhiều phiếu nhập hàng được chọn không tồn tại.");
            }

            Dictionary<Guid, decimal> returnCredits = await GetPurchaseReturnCreditsByInvoiceIdsAsync(ids, cancellationToken);
            Dictionary<Guid, PurchaseInvoice> map = invoices.ToDictionary(x => x.Id);
            foreach (CashVoucherInvoiceAllocationInput item in requested)
            {
                PurchaseInvoice inv = map[item.InvoiceId];
                if (inv.SupplierId != supplier.Id)
                {
                    throw new BusinessRuleException($"Phiếu nhập {inv.Code} không thuộc nhà cung cấp {supplier.Name}.");
                }
                if (inv.Status != InvoiceStatus.Completed)
                {
                    throw new BusinessRuleException($"Chỉ được phân bổ trả nợ vào phiếu nhập đã hoàn thành ({inv.Code}).");
                }

                decimal returnCredit = returnCredits.GetValueOrDefault(inv.Id);
                decimal remaining = Math.Max(0m, AccountingMath.RoundMoney(inv.TotalAmount - inv.PaidAmount - returnCredit));
                decimal allocAmt = AccountingMath.RoundMoney(item.AllocatedAmount);
                if (allocAmt > remaining)
                {
                    throw new BusinessRuleException(
                        $"Số tiền chi cho phiếu nhập {inv.Code} ({allocAmt:N0} đ) vượt quá số nợ còn lại ({remaining:N0} đ).");
                }

                inv.PaidAmount = AccountingMath.RoundMoney(inv.PaidAmount + allocAmt);
                inv.UpdatedAt = now;
                inv.UpdatedBy = actor;

                voucher.Allocations.Add(new CashVoucherAllocation
                {
                    CashVoucherId = voucher.Id,
                    InvoiceId = inv.Id,
                    InvoiceCode = inv.Code,
                    InvoiceType = "PurchaseInvoice",
                    AllocatedAmount = allocAmt
                });
            }
        }
        else if (request.AutoAllocateFifo)
        {
            List<PurchaseInvoice> openInvoices = await dbContext.PurchaseInvoices
                .Where(p =>
                    p.SupplierId == supplier.Id &&
                    p.Status == InvoiceStatus.Completed &&
                    p.TotalAmount > p.PaidAmount)
                .OrderBy(p => p.InvoiceDate)
                .ThenBy(p => p.CreatedAt)
                .ToListAsync(cancellationToken);

            Dictionary<Guid, decimal> returnCredits = await GetPurchaseReturnCreditsByInvoiceIdsAsync(
                openInvoices.Select(x => x.Id).ToList(),
                cancellationToken);

            decimal left = totalVoucherAmount;
            foreach (PurchaseInvoice inv in openInvoices)
            {
                if (left <= 0m) break;

                decimal returnCredit = returnCredits.GetValueOrDefault(inv.Id);
                decimal remaining = Math.Max(0m, AccountingMath.RoundMoney(inv.TotalAmount - inv.PaidAmount - returnCredit));
                decimal take = Math.Min(left, remaining);
                if (take <= 0m) continue;

                inv.PaidAmount = AccountingMath.RoundMoney(inv.PaidAmount + take);
                inv.UpdatedAt = now;
                inv.UpdatedBy = actor;

                voucher.Allocations.Add(new CashVoucherAllocation
                {
                    CashVoucherId = voucher.Id,
                    InvoiceId = inv.Id,
                    InvoiceCode = inv.Code,
                    InvoiceType = "PurchaseInvoice",
                    AllocatedAmount = take
                });

                left = AccountingMath.RoundMoney(left - take);
            }
        }

        voucher.ReferenceInvoiceCode = FormatAllocationSummaryCode(voucher.Allocations);
    }

    private async Task RevertAllocatedInvoicePaidAmountsAsync(
        CashVoucher voucher,
        DateTimeOffset now,
        string actor,
        CancellationToken cancellationToken)
    {
        if (voucher.Allocations.Count > 0)
        {
            List<Guid> salesIds = voucher.Allocations
                .Where(a => a.InvoiceType == "SalesInvoice")
                .Select(a => a.InvoiceId)
                .Distinct()
                .ToList();

            if (salesIds.Count > 0)
            {
                Dictionary<Guid, SalesInvoice> salesMap = await dbContext.SalesInvoices
                    .Where(s => salesIds.Contains(s.Id))
                    .ToDictionaryAsync(s => s.Id, cancellationToken);

                foreach (CashVoucherAllocation alloc in voucher.Allocations.Where(a => a.InvoiceType == "SalesInvoice"))
                {
                    if (salesMap.TryGetValue(alloc.InvoiceId, out SalesInvoice? inv) &&
                        inv.Status is InvoiceStatus.Completed or InvoiceStatus.Draft)
                    {
                        inv.PaidAmount = Math.Max(0m, AccountingMath.RoundMoney(inv.PaidAmount - alloc.AllocatedAmount));
                        inv.UpdatedAt = now;
                        inv.UpdatedBy = actor;
                    }
                }
            }

            List<Guid> purchaseIds = voucher.Allocations
                .Where(a => a.InvoiceType == "PurchaseInvoice")
                .Select(a => a.InvoiceId)
                .Distinct()
                .ToList();

            if (purchaseIds.Count > 0)
            {
                Dictionary<Guid, PurchaseInvoice> purchaseMap = await dbContext.PurchaseInvoices
                    .Where(p => purchaseIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id, cancellationToken);

                foreach (CashVoucherAllocation alloc in voucher.Allocations.Where(a => a.InvoiceType == "PurchaseInvoice"))
                {
                    if (purchaseMap.TryGetValue(alloc.InvoiceId, out PurchaseInvoice? inv) && inv.Status == InvoiceStatus.Completed)
                    {
                        inv.PaidAmount = Math.Max(0m, AccountingMath.RoundMoney(inv.PaidAmount - alloc.AllocatedAmount));
                        inv.UpdatedAt = now;
                        inv.UpdatedBy = actor;
                    }
                }
            }

            return;
        }

        if (!voucher.ReferenceInvoiceId.HasValue)
        {
            return;
        }

        if (voucher.Category == VoucherCategory.CustomerDebtCollection)
        {
            SalesInvoice? inv = await dbContext.SalesInvoices
                .FirstOrDefaultAsync(
                    s => s.Id == voucher.ReferenceInvoiceId.Value &&
                         (s.Status == InvoiceStatus.Completed || s.Status == InvoiceStatus.Draft),
                    cancellationToken);
            if (inv is not null)
            {
                inv.PaidAmount = Math.Max(0m, AccountingMath.RoundMoney(inv.PaidAmount - voucher.Amount));
                inv.UpdatedAt = now;
                inv.UpdatedBy = actor;
            }
        }
        else if (voucher.Category == VoucherCategory.SupplierDebtPayment)
        {
            PurchaseInvoice? inv = await dbContext.PurchaseInvoices
                .FirstOrDefaultAsync(p => p.Id == voucher.ReferenceInvoiceId.Value && p.Status == InvoiceStatus.Completed, cancellationToken);
            if (inv is not null)
            {
                inv.PaidAmount = Math.Max(0m, AccountingMath.RoundMoney(inv.PaidAmount - voucher.Amount));
                inv.UpdatedAt = now;
                inv.UpdatedBy = actor;
            }
        }
        else if (voucher.Category == VoucherCategory.SalesRefund)
        {
            SalesReturn? sr = await dbContext.SalesReturns
                .FirstOrDefaultAsync(r => r.Id == voucher.ReferenceInvoiceId.Value && r.Status == InvoiceStatus.Completed, cancellationToken);
            if (sr is not null)
            {
                sr.RefundedAmount = Math.Max(0m, AccountingMath.RoundMoney(sr.RefundedAmount - voucher.Amount));
                sr.UpdatedAt = now;
                sr.UpdatedBy = actor;
            }
        }
        else if (voucher.Category == VoucherCategory.PurchaseRefund)
        {
            PurchaseReturn? pr = await dbContext.PurchaseReturns
                .FirstOrDefaultAsync(r => r.Id == voucher.ReferenceInvoiceId.Value && r.Status == InvoiceStatus.Completed, cancellationToken);
            if (pr is not null)
            {
                pr.RefundedAmount = Math.Max(0m, AccountingMath.RoundMoney(pr.RefundedAmount - voucher.Amount));
                pr.UpdatedAt = now;
                pr.UpdatedBy = actor;
            }
        }
    }

    private async Task<Dictionary<Guid, decimal>> GetSalesReturnCreditsByInvoiceIdsAsync(
        List<Guid> invoiceIds,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0)
        {
            return [];
        }

        var rows = await dbContext.SalesReturns
            .AsNoTracking()
            .Where(sr => sr.Status == InvoiceStatus.Completed && invoiceIds.Contains(sr.SalesInvoiceId))
            .GroupBy(sr => sr.SalesInvoiceId)
            .Select(g => new
            {
                InvoiceId = g.Key,
                Credit = g.Sum(x => x.TotalAmount - x.RefundedAmount)
            })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            x => x.InvoiceId,
            x => Math.Max(0m, AccountingMath.RoundMoney(x.Credit)));
    }

    private async Task<Dictionary<Guid, decimal>> GetPurchaseReturnCreditsByInvoiceIdsAsync(
        List<Guid> invoiceIds,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0)
        {
            return [];
        }

        var rows = await dbContext.PurchaseReturns
            .AsNoTracking()
            .Where(pr =>
                pr.Status == InvoiceStatus.Completed &&
                pr.PurchaseInvoiceId.HasValue &&
                invoiceIds.Contains(pr.PurchaseInvoiceId.Value))
            .GroupBy(pr => pr.PurchaseInvoiceId!.Value)
            .Select(g => new
            {
                InvoiceId = g.Key,
                Credit = g.Sum(x => x.TotalAmount - x.RefundedAmount)
            })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            x => x.InvoiceId,
            x => Math.Max(0m, AccountingMath.RoundMoney(x.Credit)));
    }

    private static List<CashVoucherInvoiceAllocationInput> MergeAllocationInputs(
        IReadOnlyList<CashVoucherInvoiceAllocationInput>? rawInputs)
    {
        if (rawInputs is null || rawInputs.Count == 0)
        {
            return [];
        }

        return rawInputs
            .GroupBy(x => x.InvoiceId)
            .Select(g => new CashVoucherInvoiceAllocationInput(
                g.Key,
                AccountingMath.RoundMoney(g.Sum(x => x.AllocatedAmount))))
            .Where(x => x.AllocatedAmount > 0m)
            .ToList();
    }

    private static string? FormatAllocationSummaryCode(ICollection<CashVoucherAllocation> allocations)
    {
        if (allocations.Count == 0)
        {
            return null;
        }
        if (allocations.Count == 1)
        {
            return allocations.First().InvoiceCode;
        }
        string firstCode = allocations.First().InvoiceCode;
        string summary = $"{firstCode} (+{allocations.Count - 1})";
        return summary.Length <= 32 ? summary : firstCode;
    }

    private static IQueryable<CashVoucher> ApplyCommonFilters(
        IQueryable<CashVoucher> query,
        CashVoucherFilterRequest filter)
    {
        if (filter.VoucherType.HasValue)
        {
            query = query.Where(v => v.VoucherType == filter.VoucherType.Value);
        }

        if (filter.Category.HasValue)
        {
            query = query.Where(v => v.Category == filter.Category.Value);
        }

        if (filter.PaymentMethod.HasValue)
        {
            query = query.Where(v => v.PaymentMethod == filter.PaymentMethod.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string codeUpper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);
            query = query.Where(v =>
                EF.Functions.Like(v.Code, $"%{codeUpper}%") ||
                (v.ReferenceInvoiceCode != null && EF.Functions.Like(v.ReferenceInvoiceCode, $"%{codeUpper}%")) ||
                (v.Description != null && EF.Functions.Like(v.Description, $"%{raw}%")) ||
                (v.Partner != null && EF.Functions.Like(v.Partner.NormalizedName, $"%{normalized}%")));
        }

        return query;
    }

    private static void ValidateVoucherCategory(VoucherType voucherType, VoucherCategory category)
    {
        bool valid = voucherType switch
        {
            VoucherType.Receipt => category is VoucherCategory.CustomerDebtCollection
                or VoucherCategory.OtherIncome
                or VoucherCategory.PurchaseRefund,
            VoucherType.Payment => category is VoucherCategory.SupplierDebtPayment
                or VoucherCategory.OperatingExpense
                or VoucherCategory.OtherExpense
                or VoucherCategory.SalesRefund,
            _ => false
        };

        if (!valid)
        {
            throw new BusinessRuleException("Loại chứng từ và danh mục thu/chi không tương thích.");
        }
    }

    private static CashVoucherDto MapDto(CashVoucher v) =>
        new(
            v.Id,
            v.Code,
            v.VoucherType,
            v.VoucherType == VoucherType.Receipt ? "Phiếu thu" : "Phiếu chi",
            v.Category,
            v.Category switch
            {
                VoucherCategory.CustomerDebtCollection => "Thu nợ khách hàng",
                VoucherCategory.SupplierDebtPayment => "Trả nợ nhà cung cấp",
                VoucherCategory.OperatingExpense => "Chi phí vận hành",
                VoucherCategory.OtherIncome => "Thu nhập khác",
                VoucherCategory.OtherExpense => "Chi phí khác",
                VoucherCategory.SalesRefund => "Hoàn tiền khách trả",
                VoucherCategory.PurchaseRefund => "NCC hoàn tiền",
                _ => v.Category.ToString()
            },
            v.PartnerId,
            v.Partner?.Code,
            v.Partner?.Name,
            v.ReferenceInvoiceId,
            v.ReferenceInvoiceCode,
            v.Amount,
            v.PaymentMethod,
            v.PaymentMethod == PaymentMethod.Cash ? "Tiền mặt" : "Chuyển khoản",
            v.VoucherDate,
            v.Description,
            v.Status,
            v.CancelReason,
            v.CancelledAt,
            v.CancelledBy,
            v.CreatedAt,
            v.CreatedBy,
            v.Allocations
                .Select(a => new CashVoucherAllocationDto(
                    a.Id,
                    a.InvoiceId,
                    a.InvoiceCode,
                    a.InvoiceType,
                    a.AllocatedAmount))
                .ToList());
}
