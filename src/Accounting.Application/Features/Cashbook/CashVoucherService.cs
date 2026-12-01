using System.Globalization;
using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Cashbook;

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
    string CreatedBy);

public sealed record CashVoucherListResponse(
    decimal TotalReceipt,
    decimal TotalPayment,
    decimal NetCashFlow,
    int ReceiptCount,
    int PaymentCount,
    IReadOnlyList<CashVoucherDto> Items);

public sealed record CashVoucherFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    VoucherType? VoucherType = null,
    VoucherCategory? Category = null,
    PaymentMethod? PaymentMethod = null,
    InvoiceStatus? Status = null,
    string? Search = null);

public sealed record CreateCashVoucherRequest(
    VoucherType VoucherType,
    VoucherCategory Category,
    Guid? PartnerId,
    decimal Amount,
    PaymentMethod PaymentMethod,
    DateTimeOffset VoucherDate,
    string? Description);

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
    Task<CashVoucherDto> CreateAsync(CreateCashVoucherRequest request, CancellationToken cancellationToken = default);
    Task<CashVoucherDto> CancelAsync(Guid id, CancelCashVoucherRequest request, CancellationToken cancellationToken = default);
}

public sealed class CashVoucherService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<CreateCashVoucherRequest> createValidator,
    IValidator<CancelCashVoucherRequest> cancelValidator) : ICashVoucherService
{
    public async Task<CashVoucherListResponse> GetListAsync(
        CashVoucherFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        IQueryable<CashVoucher> query = dbContext.CashVouchers
            .AsNoTracking()
            .Include(v => v.Partner);

        if (filter.FromDate.HasValue)
        {
            query = query.Where(v => v.VoucherDate >= filter.FromDate.Value);
        }

        if (filter.ToDate.HasValue)
        {
            query = query.Where(v => v.VoucherDate <= filter.ToDate.Value);
        }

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

        if (filter.Status.HasValue)
        {
            query = query.Where(v => v.Status == filter.Status.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string codeUpper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);
            query = query.Where(v =>
                EF.Functions.Like(v.Code, $"%{codeUpper}%") ||
                (v.Description != null && EF.Functions.Like(v.Description, $"%{raw}%")) ||
                (v.Partner != null && EF.Functions.Like(v.Partner.NormalizedName, $"%{normalized}%")));
        }

        List<CashVoucher> vouchers = await query
            .OrderByDescending(v => v.VoucherDate)
            .ThenByDescending(v => v.CreatedAt)
            .ToListAsync(cancellationToken);

        List<CashVoucher> active = vouchers.Where(v => v.Status == InvoiceStatus.Completed).ToList();
        decimal totalReceipt = AccountingMath.RoundMoney(
            active.Where(v => v.VoucherType == VoucherType.Receipt).Sum(v => v.Amount));
        decimal totalPayment = AccountingMath.RoundMoney(
            active.Where(v => v.VoucherType == VoucherType.Payment).Sum(v => v.Amount));

        return new CashVoucherListResponse(
            totalReceipt,
            totalPayment,
            AccountingMath.RoundMoney(totalReceipt - totalPayment),
            active.Count(v => v.VoucherType == VoucherType.Receipt),
            active.Count(v => v.VoucherType == VoucherType.Payment),
            vouchers.Select(MapDto).ToList());
    }

    public async Task<CashVoucherDto> CreateAsync(
        CreateCashVoucherRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);
        ValidateVoucherCategory(request.VoucherType, request.Category);

        if (request.Category is VoucherCategory.CustomerDebtCollection or VoucherCategory.SupplierDebtPayment &&
            !request.PartnerId.HasValue)
        {
            throw new BusinessRuleException("Phiếu thu/chi công nợ bắt buộc chọn Đối tác.");
        }

        string prefix = request.VoucherType == VoucherType.Receipt ? "PT" : "PC";
        string periodPrefix = $"{prefix}-{request.VoucherDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";

        decimal amount = AccountingMath.RoundMoney(request.Amount);
        DateTimeOffset now = dateTimeProvider.UtcNow;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            List<string> existingCodes = await dbContext.CashVouchers
                .AsNoTracking()
                .Where(v => EF.Functions.Like(v.Code, $"{periodPrefix}%"))
                .Select(v => v.Code)
                .ToListAsync(cancellationToken);

            int nextNum = CodeSequenceHelper.ExtractMaxNumericSuffix(existingCodes, periodPrefix) + 1;
            string code = CodeSequenceHelper.FormatSequenceCode(periodPrefix, nextNum, 4);

            Partner? partner = null;
            if (request.PartnerId.HasValue)
            {
                await dbContext.LockPartnersForUpdateAsync([request.PartnerId.Value], cancellationToken);
                partner = await dbContext.Partners
                    .FirstOrDefaultAsync(p => p.Id == request.PartnerId.Value, cancellationToken)
                    ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{request.PartnerId.Value}'.");
            }

            CashVoucher voucher = new()
            {
                Code = code,
                VoucherType = request.VoucherType,
                Category = request.Category,
                PartnerId = partner?.Id,
                Amount = amount,
                PaymentMethod = request.PaymentMethod,
                VoucherDate = request.VoucherDate,
                Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
                Status = InvoiceStatus.Completed,
                CreatedAt = now,
                CreatedBy = currentUserService.Username
            };

            dbContext.CashVouchers.Add(voucher);

            if (partner is not null && request.Category == VoucherCategory.CustomerDebtCollection)
            {
                decimal newReceivable = AccountingMath.RoundMoney(partner.CurrentReceivable - amount);
                partner.CurrentReceivable = newReceivable;
                partner.UpdatedAt = now;
                partner.UpdatedBy = currentUserService.Username;

                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = partner.Id,
                    DebtType = DebtType.Receivable,
                    TransactionDate = request.VoucherDate,
                    RefType = DebtRefType.CashVoucher,
                    RefId = voucher.Id,
                    RefCode = voucher.Code,
                    AmountChange = -amount,
                    BalanceAfter = newReceivable,
                    Notes = voucher.Description ?? "Thu nợ khách hàng",
                    CreatedAt = now,
                    CreatedBy = currentUserService.Username
                });
            }
            else if (partner is not null && request.Category == VoucherCategory.SupplierDebtPayment)
            {
                decimal newPayable = AccountingMath.RoundMoney(partner.CurrentPayable - amount);
                partner.CurrentPayable = newPayable;
                partner.UpdatedAt = now;
                partner.UpdatedBy = currentUserService.Username;

                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = partner.Id,
                    DebtType = DebtType.Payable,
                    TransactionDate = request.VoucherDate,
                    RefType = DebtRefType.CashVoucher,
                    RefId = voucher.Id,
                    RefCode = voucher.Code,
                    AmountChange = -amount,
                    BalanceAfter = newPayable,
                    Notes = voucher.Description ?? "Trả nợ nhà cung cấp",
                    CreatedAt = now,
                    CreatedBy = currentUserService.Username
                });
            }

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
            CashVoucher voucher = await dbContext.CashVouchers
                .Include(v => v.Partner)
                .FirstOrDefaultAsync(v => v.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu thu/chi với ID '{id}'.");

            if (voucher.Status == InvoiceStatus.Cancelled)
            {
                throw new BusinessRuleException("Phiếu thu/chi này đã được hủy trước đó.", "VOUCHER_ALREADY_CANCELLED");
            }

            DateTimeOffset now = dateTimeProvider.UtcNow;
            voucher.Status = InvoiceStatus.Cancelled;
            voucher.CancelReason = request.CancelReason.Trim();
            voucher.CancelledAt = now;
            voucher.CancelledBy = currentUserService.Username;
            voucher.UpdatedAt = now;
            voucher.UpdatedBy = currentUserService.Username;

            if (voucher.PartnerId.HasValue &&
                voucher.Category is VoucherCategory.CustomerDebtCollection or VoucherCategory.SupplierDebtPayment)
            {
                await dbContext.LockPartnersForUpdateAsync([voucher.PartnerId.Value], cancellationToken);
                Partner? partner = await dbContext.Partners
                    .FirstOrDefaultAsync(p => p.Id == voucher.PartnerId.Value, cancellationToken);

                if (partner is not null)
                {
                    if (voucher.Category == VoucherCategory.CustomerDebtCollection)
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
                            CreatedBy = currentUserService.Username
                        });
                    }
                    else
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
                            CreatedBy = currentUserService.Username
                        });
                    }

                    partner.UpdatedAt = now;
                    partner.UpdatedBy = currentUserService.Username;
                }
            }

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
            v.CreatedBy);
}
