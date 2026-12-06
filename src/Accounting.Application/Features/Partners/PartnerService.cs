using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Partners;

public sealed record PartnerDto(
    Guid Id,
    string Code,
    string Name,
    PartnerType PartnerType,
    string PartnerTypeLabel,
    string? Phone,
    string? Address,
    string? TaxCode,
    string? Email,
    string? Notes,
    decimal CurrentReceivable,
    [property: CostSensitive] decimal? CurrentPayable,
    bool IsActive,
    DateTimeOffset CreatedAt);

public sealed record PartnerFilterRequest(
    PartnerType? PartnerType = null,
    string? Search = null,
    bool? HasDebt = null,
    bool? IsActive = null);

public sealed record CreatePartnerRequest(
    string? Code,
    string Name,
    PartnerType PartnerType,
    string? Phone = null,
    string? Address = null,
    string? TaxCode = null,
    string? Email = null,
    string? Notes = null,
    decimal OpeningReceivable = 0m,
    decimal OpeningPayable = 0m);

public sealed record UpdatePartnerRequest(
    string Code,
    string Name,
    PartnerType PartnerType,
    string? Phone,
    string? Address,
    string? TaxCode,
    string? Email,
    string? Notes,
    bool IsActive);

public sealed record SetOpeningDebtRequest(
    DebtType DebtType,
    decimal Amount,
    DateTimeOffset? TransactionDate = null,
    string? Notes = null);

public sealed record DeletePartnerResult(bool SoftDeleted, string Message);

public sealed record PagedPartnerListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<PartnerDto> Items);

public sealed record PartnerQuickSearchDto(
    Guid Id,
    string Code,
    string Name,
    PartnerType PartnerType,
    string? Phone,
    decimal CurrentReceivable,
    [property: CostSensitive] decimal? CurrentPayable);

public sealed class CreatePartnerRequestValidator : AbstractValidator<CreatePartnerRequest>
{
    public CreatePartnerRequestValidator()
    {
        RuleFor(x => x.Code).MaximumLength(50);
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên đối tác không được để trống.")
            .MaximumLength(250);
        RuleFor(x => x.PartnerType).IsInEnum().WithMessage("Loại đối tác không hợp lệ.");
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(500);
        RuleFor(x => x.TaxCode).MaximumLength(32);
        RuleFor(x => x.Email)
            .EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email))
            .MaximumLength(150);
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.OpeningReceivable).GreaterThanOrEqualTo(0m);
        RuleFor(x => x.OpeningPayable).GreaterThanOrEqualTo(0m);
    }
}

public sealed class UpdatePartnerRequestValidator : AbstractValidator<UpdatePartnerRequest>
{
    public UpdatePartnerRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("Mã đối tác không được để trống.")
            .MaximumLength(50);
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên đối tác không được để trống.")
            .MaximumLength(250);
        RuleFor(x => x.PartnerType).IsInEnum();
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(500);
        RuleFor(x => x.TaxCode).MaximumLength(32);
        RuleFor(x => x.Email)
            .EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email))
            .MaximumLength(150);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public sealed class SetOpeningDebtRequestValidator : AbstractValidator<SetOpeningDebtRequest>
{
    public SetOpeningDebtRequestValidator()
    {
        RuleFor(x => x.DebtType).IsInEnum();
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0m).WithMessage("Số dư công nợ đầu kỳ không được âm.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public interface IPartnerService
{
    Task<IReadOnlyList<PartnerDto>> GetListAsync(PartnerFilterRequest filter, CancellationToken cancellationToken = default);
    Task<PagedPartnerListResponse> SearchPagedAsync(PartnerFilterRequest filter, int page = 1, int pageSize = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartnerQuickSearchDto>> QuickSearchAsync(string? query, PartnerType? partnerType = null, int limit = 20, CancellationToken cancellationToken = default);
    Task<PartnerDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PartnerDto> CreateAsync(CreatePartnerRequest request, CancellationToken cancellationToken = default);
    Task<PartnerDto> UpdateAsync(Guid id, UpdatePartnerRequest request, CancellationToken cancellationToken = default);
    Task<DeletePartnerResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PartnerDto> SetOpeningDebtAsync(Guid id, SetOpeningDebtRequest request, CancellationToken cancellationToken = default);
}

public sealed class PartnerService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IPeriodLockService periodLockService,
    IValidator<CreatePartnerRequest> createValidator,
    IValidator<UpdatePartnerRequest> updateValidator,
    IValidator<SetOpeningDebtRequest> openingDebtValidator) : IPartnerService
{
    public async Task<IReadOnlyList<PartnerDto>> GetListAsync(
        PartnerFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        List<Partner> items = await BuildFilteredQuery(filter)
            .ToListAsync(cancellationToken);
        return items.Select(MapDto).ToList();
    }

    public async Task<PagedPartnerListResponse> SearchPagedAsync(
        PartnerFilterRequest filter,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        int resolvedPage = Math.Max(1, page);
        int resolvedPageSize = Math.Clamp(pageSize, 1, 200);

        IQueryable<Partner> query = BuildFilteredQuery(filter);
        int totalCount = await query.CountAsync(cancellationToken);

        List<Partner> items = await query
            .Skip((resolvedPage - 1) * resolvedPageSize)
            .Take(resolvedPageSize)
            .ToListAsync(cancellationToken);

        return new PagedPartnerListResponse(
            totalCount,
            resolvedPage,
            resolvedPageSize,
            items.Select(MapDto).ToList());
    }

    public async Task<IReadOnlyList<PartnerQuickSearchDto>> QuickSearchAsync(
        string? query,
        PartnerType? partnerType = null,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        int resolvedLimit = Math.Clamp(limit, 1, 50);

        IQueryable<Partner> dbQuery = BuildFilteredQuery(
            new PartnerFilterRequest(
                PartnerType: partnerType,
                Search: query,
                HasDebt: null,
                IsActive: true));

        bool canViewCost = currentUserService.CanViewCostAndProfit;
        return await dbQuery
            .Take(resolvedLimit)
            .Select(p => new PartnerQuickSearchDto(
                p.Id,
                p.Code,
                p.Name,
                p.PartnerType,
                p.Phone,
                p.CurrentReceivable,
                canViewCost ? p.CurrentPayable : null))
            .ToListAsync(cancellationToken);
    }

    private IQueryable<Partner> BuildFilteredQuery(PartnerFilterRequest filter)
    {
        IQueryable<Partner> query = dbContext.Partners.AsNoTracking();

        if (filter.IsActive.HasValue)
        {
            query = query.Where(p => p.IsActive == filter.IsActive.Value);
        }

        if (filter.PartnerType.HasValue)
        {
            query = filter.PartnerType.Value switch
            {
                PartnerType.Customer => query.Where(p => p.PartnerType == PartnerType.Customer || p.PartnerType == PartnerType.Both),
                PartnerType.Supplier => query.Where(p => p.PartnerType == PartnerType.Supplier || p.PartnerType == PartnerType.Both),
                _ => query.Where(p => p.PartnerType == PartnerType.Both)
            };
        }

        if (filter.HasDebt == true)
        {
            query = query.Where(p => p.CurrentReceivable != 0m || p.CurrentPayable != 0m);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string codeUpper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);
            query = query.Where(p =>
                EF.Functions.Like(p.Code, $"%{codeUpper}%") ||
                (p.Phone != null && EF.Functions.Like(p.Phone, $"%{raw}%")) ||
                EF.Functions.Like(p.NormalizedName, $"%{normalized}%"));
        }

        return query.OrderBy(p => p.Code);
    }

    public async Task<PartnerDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Partner partner = await dbContext.Partners
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{id}'.");

        return MapDto(partner);
    }

    public async Task<PartnerDto> CreateAsync(
        CreatePartnerRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);

        decimal openingReceivable = AccountingMath.RoundMoney(request.OpeningReceivable);
        decimal openingPayable = AccountingMath.RoundMoney(request.OpeningPayable);

        if (!currentUserService.CanViewCostAndProfit)
        {
            if (request.PartnerType != PartnerType.Customer)
            {
                throw new ForbiddenException("Nhân viên bán hàng chỉ được phép tạo đối tác loại Khách hàng.");
            }

            if (openingReceivable > 0m || openingPayable > 0m)
            {
                throw new ForbiddenException("Nhân viên bán hàng không có quyền khởi tạo số dư công nợ đầu kỳ.");
            }
        }

        if (openingReceivable > 0m && request.PartnerType == PartnerType.Supplier)
        {
            throw new BusinessRuleException("Nhà cung cấp không áp dụng dư nợ phải thu đầu kỳ.");
        }

        if (openingPayable > 0m && request.PartnerType == PartnerType.Customer)
        {
            throw new BusinessRuleException("Khách hàng không áp dụng dư nợ phải trả đầu kỳ.");
        }

        string prefix = request.PartnerType == PartnerType.Supplier ? "NCC-" : "KH-";
        string? manualCode = string.IsNullOrWhiteSpace(request.Code)
            ? null
            : request.Code.Trim().ToUpperInvariant();
        if (manualCode is not null)
        {
            bool codeExists = await dbContext.Partners
                .AnyAsync(p => p.Code == manualCode, cancellationToken);
            if (codeExists)
            {
                throw new ConflictException($"Mã đối tác '{manualCode}' đã tồn tại.", "PARTNER_CODE_DUPLICATE");
            }
        }

        string? phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        if (phone is not null)
        {
            bool phoneExists = await dbContext.Partners
                .AnyAsync(p => p.Phone == phone, cancellationToken);
            if (phoneExists)
            {
                throw new ConflictException($"Số điện thoại '{phone}' đã thuộc về đối tác khác.", "PARTNER_PHONE_DUPLICATE");
            }
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        if (openingReceivable > 0m || openingPayable > 0m)
        {
            await periodLockService.EnsureTransactionDateOpenAsync(
                now,
                "tạo đối tác có công nợ đầu kỳ",
                cancellationToken);
        }

        string name = request.Name.Trim();

        Partner? partner = null;
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            string code;
            if (manualCode is null)
            {
                int nextNum = await dbContext.GetNextDocumentSequenceAsync(prefix, 1, cancellationToken);
                code = CodeSequenceHelper.FormatSequenceCode(prefix, nextNum, 4);
            }
            else
            {
                code = manualCode;
                if (CodeSequenceHelper.TryExtractNumericSuffix(code, "KH-", out int khNum))
                {
                    await dbContext.SyncDocumentSequenceFloorAsync("KH-", khNum, cancellationToken);
                }
                else if (CodeSequenceHelper.TryExtractNumericSuffix(code, "NCC-", out int nccNum))
                {
                    await dbContext.SyncDocumentSequenceFloorAsync("NCC-", nccNum, cancellationToken);
                }
            }

            partner = new Partner
            {
                Code = code,
                Name = name,
                NormalizedName = VietnameseTextNormalizer.Normalize(name),
                PartnerType = request.PartnerType,
                Phone = phone,
                Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim(),
                TaxCode = string.IsNullOrWhiteSpace(request.TaxCode) ? null : request.TaxCode.Trim(),
                Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                CurrentReceivable = openingReceivable,
                CurrentPayable = openingPayable,
                IsActive = true,
                CreatedAt = now,
                CreatedBy = currentUserService.Username
            };

            dbContext.Partners.Add(partner);

            if (openingReceivable > 0m)
            {
                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = partner.Id,
                    DebtType = DebtType.Receivable,
                    TransactionDate = now,
                    RefType = DebtRefType.OpeningBalance,
                    RefId = partner.Id,
                    RefCode = $"NDK-{partner.Code}",
                    AmountChange = openingReceivable,
                    BalanceAfter = openingReceivable,
                    Notes = "Khởi tạo nợ phải thu đầu kỳ",
                    CreatedAt = now,
                    CreatedBy = currentUserService.Username
                });
            }

            if (openingPayable > 0m)
            {
                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = partner.Id,
                    DebtType = DebtType.Payable,
                    TransactionDate = now,
                    RefType = DebtRefType.OpeningBalance,
                    RefId = partner.Id,
                    RefCode = $"NDK-{partner.Code}",
                    AmountChange = openingPayable,
                    BalanceAfter = openingPayable,
                    Notes = "Khởi tạo nợ phải trả đầu kỳ",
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

        return MapDto(partner);
    }

    public async Task<PartnerDto> UpdateAsync(
        Guid id,
        UpdatePartnerRequest request,
        CancellationToken cancellationToken = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, cancellationToken);

        Partner partner = await dbContext.Partners
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{id}'.");

        if (!currentUserService.CanViewCostAndProfit)
        {
            if (partner.PartnerType != PartnerType.Customer || request.PartnerType != PartnerType.Customer)
            {
                throw new ForbiddenException("Nhân viên bán hàng chỉ được phép cập nhật thông tin Khách hàng.");
            }

            if (partner.IsActive && !request.IsActive)
            {
                throw new ForbiddenException("Nhân viên bán hàng không có quyền ngừng hoạt động đối tác.");
            }
        }

        if (request.PartnerType == PartnerType.Supplier && partner.CurrentReceivable != 0m)
        {
            throw new BusinessRuleException(
                "Không thể chuyển đối tác sang chỉ là Nhà cung cấp khi vẫn còn số dư công nợ phải thu khách hàng.",
                "PARTNER_TYPE_HAS_ACTIVE_DEBT");
        }

        if (request.PartnerType == PartnerType.Customer && partner.CurrentPayable != 0m)
        {
            throw new BusinessRuleException(
                "Không thể chuyển đối tác sang chỉ là Khách hàng khi vẫn còn số dư công nợ phải trả nhà cung cấp.",
                "PARTNER_TYPE_HAS_ACTIVE_DEBT");
        }

        string code = request.Code.Trim().ToUpperInvariant();
        bool codeExists = await dbContext.Partners
            .AnyAsync(p => p.Id != id && p.Code == code, cancellationToken);
        if (codeExists)
        {
            throw new ConflictException($"Mã đối tác '{code}' đã tồn tại.", "PARTNER_CODE_DUPLICATE");
        }

        string? phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        if (phone is not null)
        {
            bool phoneExists = await dbContext.Partners
                .AnyAsync(p => p.Id != id && p.Phone == phone, cancellationToken);
            if (phoneExists)
            {
                throw new ConflictException($"Số điện thoại '{phone}' đã thuộc về đối tác khác.", "PARTNER_PHONE_DUPLICATE");
            }
        }

        string name = request.Name.Trim();
        partner.Code = code;
        partner.Name = name;
        partner.NormalizedName = VietnameseTextNormalizer.Normalize(name);
        partner.PartnerType = request.PartnerType;
        partner.Phone = phone;
        partner.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        partner.TaxCode = string.IsNullOrWhiteSpace(request.TaxCode) ? null : request.TaxCode.Trim();
        partner.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        partner.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        partner.IsActive = request.IsActive;
        partner.UpdatedAt = dateTimeProvider.UtcNow;
        partner.UpdatedBy = currentUserService.Username;

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapDto(partner);
    }

    public async Task<DeletePartnerResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Partner partner = await dbContext.Partners
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{id}'.");

        bool hasHistory =
            await dbContext.DebtTransactions.AnyAsync(d => d.PartnerId == id, cancellationToken) ||
            await dbContext.SalesInvoices.AnyAsync(s => s.CustomerId == id, cancellationToken) ||
            await dbContext.PurchaseInvoices.AnyAsync(p => p.SupplierId == id, cancellationToken) ||
            await dbContext.CashVouchers.AnyAsync(c => c.PartnerId == id, cancellationToken);

        if (hasHistory)
        {
            partner.IsActive = false;
            partner.UpdatedAt = dateTimeProvider.UtcNow;
            partner.UpdatedBy = currentUserService.Username;
            await dbContext.SaveChangesAsync(cancellationToken);

            return new DeletePartnerResult(
                true,
                $"Đối tác '{partner.Code}' đã phát sinh giao dịch/công nợ nên được chuyển sang ngừng hoạt động.");
        }

        dbContext.Partners.Remove(partner);
        await dbContext.SaveChangesAsync(cancellationToken);
        return new DeletePartnerResult(false, $"Đã xóa đối tác '{partner.Code}'.");
    }

    public async Task<PartnerDto> SetOpeningDebtAsync(
        Guid id,
        SetOpeningDebtRequest request,
        CancellationToken cancellationToken = default)
    {
        await openingDebtValidator.ValidateAndThrowAsync(request, cancellationToken);
        DateTimeOffset txDateCheck = request.TransactionDate ?? dateTimeProvider.UtcNow;
        await periodLockService.EnsureTransactionDateOpenAsync(txDateCheck, "nhập/điều chỉnh công nợ đầu kỳ", cancellationToken);

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            await dbContext.LockPartnersForUpdateAsync([id], cancellationToken);

            Partner partner = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{id}'.");

            if (request.DebtType == DebtType.Receivable && partner.PartnerType == PartnerType.Supplier)
            {
                throw new BusinessRuleException("Đối tác chỉ là Nhà cung cấp, không áp dụng nợ phải thu.");
            }

            if (request.DebtType == DebtType.Payable && partner.PartnerType == PartnerType.Customer)
            {
                throw new BusinessRuleException("Đối tác chỉ là Khách hàng, không áp dụng nợ phải trả.");
            }

            bool hasNonOpeningTx = await dbContext.DebtTransactions.AnyAsync(
                d => d.PartnerId == id && d.DebtType == request.DebtType && d.RefType != DebtRefType.OpeningBalance,
                cancellationToken);

            if (hasNonOpeningTx)
            {
                throw new BusinessRuleException(
                    "Đối tác đã phát sinh chứng từ công nợ, không thể ghi đè số dư đầu kỳ.",
                    "OPENING_DEBT_ALREADY_TRANSACTED");
            }

            decimal targetAmount = AccountingMath.RoundMoney(request.Amount);
            decimal currentBalance = request.DebtType == DebtType.Receivable
                ? partner.CurrentReceivable
                : partner.CurrentPayable;
            decimal delta = AccountingMath.RoundMoney(targetAmount - currentBalance);
            DateTimeOffset txDate = request.TransactionDate ?? dateTimeProvider.UtcNow;

            if (request.DebtType == DebtType.Receivable)
            {
                partner.CurrentReceivable = targetAmount;
            }
            else
            {
                partner.CurrentPayable = targetAmount;
            }

            partner.UpdatedAt = dateTimeProvider.UtcNow;
            partner.UpdatedBy = currentUserService.Username;

            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = partner.Id,
                DebtType = request.DebtType,
                TransactionDate = txDate,
                RefType = DebtRefType.OpeningBalance,
                RefId = partner.Id,
                RefCode = $"NDK-{partner.Code}",
                AmountChange = delta,
                BalanceAfter = targetAmount,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? "Nhập công nợ đầu kỳ" : request.Notes.Trim(),
                CreatedAt = dateTimeProvider.UtcNow,
                CreatedBy = currentUserService.Username
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return MapDto(partner);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private PartnerDto MapDto(Partner p) =>
        new(
            p.Id,
            p.Code,
            p.Name,
            p.PartnerType,
            p.PartnerType switch
            {
                PartnerType.Customer => "Khách hàng",
                PartnerType.Supplier => "Nhà cung cấp",
                PartnerType.Both => "KH & NCC",
                _ => p.PartnerType.ToString()
            },
            p.Phone,
            p.Address,
            p.TaxCode,
            p.Email,
            p.Notes,
            p.CurrentReceivable,
            currentUserService.CanViewCostAndProfit ? p.CurrentPayable : null,
            p.IsActive,
            p.CreatedAt);
}
