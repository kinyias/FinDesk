using System.Globalization;
using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Purchases;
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

namespace Accounting.Application.Features.Sales;

public sealed record SalesInvoiceFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    Guid? CustomerId = null,
    InvoiceStatus? Status = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

public sealed record SalesInvoiceSummaryDto(
    Guid Id,
    string Code,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    string? CustomerPhone,
    DateTimeOffset InvoiceDate,
    int ItemCount,
    decimal TotalQuantity,
    decimal SubTotal,
    decimal Discount,
    decimal TotalAmount,
    decimal PaidAmount,
    [property: CostSensitive] decimal? Profit,
    InvoiceStatus Status,
    string? Notes,
    string? CancelReason,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    decimal ReturnCreditAmount = 0m);

public sealed record SalesInvoiceListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<SalesInvoiceSummaryDto> Items);

public sealed record SalesInvoiceItemDetailDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    string? Specification,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal TotalLineAmount,
    [property: CostSensitive] decimal? UnitCostSnapshot,
    [property: CostSensitive] decimal? Profit,
    string? Notes,
    decimal CurrentStock = 0m);

public sealed record SalesInvoicePaymentVoucherDto(
    Guid Id,
    string Code,
    VoucherType VoucherType,
    PaymentMethod PaymentMethod,
    string PaymentMethodLabel,
    decimal Amount,
    DateTimeOffset VoucherDate,
    InvoiceStatus Status,
    string? Description);

public sealed record SalesInvoiceDetailDto(
    Guid Id,
    string Code,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    string? CustomerPhone,
    DateTimeOffset InvoiceDate,
    string? RecipientName,
    string? DeliveryPhone,
    string? DeliveryAddress,
    decimal SubTotal,
    decimal Discount,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal OldDebt,
    decimal NewDebt,
    InvoiceStatus Status,
    [property: CostSensitive] decimal? Profit,
    string? Notes,
    string? CancelReason,
    DateTimeOffset? CancelledAt,
    string? CancelledBy,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    IReadOnlyList<SalesInvoiceItemDetailDto> Items,
    IReadOnlyList<SalesInvoicePaymentVoucherDto> PaymentVouchers,
    decimal ReturnCreditAmount = 0m,
    bool IsLedgerPosted = false);

public sealed record SaveSalesInvoiceItemRequest(
    Guid ProductId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountAmount = 0m,
    string? Notes = null);

public sealed record SaveSalesInvoiceRequest(
    Guid CustomerId,
    DateTimeOffset InvoiceDate,
    string? RecipientName = null,
    string? DeliveryPhone = null,
    string? DeliveryAddress = null,
    decimal Discount = 0m,
    decimal PaidAmount = 0m,
    PaymentMethod PaymentMethod = PaymentMethod.Cash,
    string? Notes = null,
    IReadOnlyList<SaveSalesInvoiceItemRequest> Items = null!);

public sealed record CompleteSalesInvoiceRequest(
    decimal? PaidAmount = null,
    PaymentMethod? PaymentMethod = null,
    DateTimeOffset? PaymentDate = null,
    string? Notes = null);

public sealed record CancelSalesInvoiceRequest(string CancelReason);

public sealed record UpdateSalesInvoiceCustomerInfoRequest(
    Guid CustomerId,
    string? RecipientName = null,
    string? DeliveryPhone = null,
    string? DeliveryAddress = null,
    string? Reason = null);

public sealed record ProductStockDto(
    Guid ProductId,
    string Sku,
    string Name,
    decimal CurrentStock);

public sealed record SalesInvoiceCreatedEventDto(
    Guid Id,
    string Code,
    string CustomerName,
    decimal TotalAmount,
    DateTimeOffset InvoiceDate,
    string CreatedBy);

public sealed record SalesInvoiceCompletionResult(
    SalesInvoiceDetailDto Invoice,
    IReadOnlyList<ProductStockDto> UpdatedStocks,
    SalesInvoiceCreatedEventDto? CreatedEvent);

public sealed class SaveSalesInvoiceItemRequestValidator : AbstractValidator<SaveSalesInvoiceItemRequest>
{
    public SaveSalesInvoiceItemRequestValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("Vui lòng chọn sản phẩm.");
        RuleFor(x => x.Quantity).GreaterThan(0m).WithMessage("Số lượng bán phải lớn hơn 0.");
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).WithMessage("Đơn giá bán không được âm.");
        RuleFor(x => x.DiscountAmount).GreaterThanOrEqualTo(0m).WithMessage("Chiết khấu dòng không được âm.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class SaveSalesInvoiceRequestValidator : AbstractValidator<SaveSalesInvoiceRequest>
{
    public SaveSalesInvoiceRequestValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("Vui lòng chọn khách hàng.");
        RuleFor(x => x.Discount).GreaterThanOrEqualTo(0m).WithMessage("Giảm giá hóa đơn không được âm.");
        RuleFor(x => x.PaidAmount).GreaterThanOrEqualTo(0m).WithMessage("Tiền khách trả không được âm.");
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.RecipientName).MaximumLength(200);
        RuleFor(x => x.DeliveryPhone).MaximumLength(32);
        RuleFor(x => x.DeliveryAddress).MaximumLength(500);
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.Items).NotEmpty().WithMessage("Hóa đơn bán hàng phải có ít nhất 1 mặt hàng.");
        RuleForEach(x => x.Items).SetValidator(new SaveSalesInvoiceItemRequestValidator());
    }
}

public sealed class CancelSalesInvoiceRequestValidator : AbstractValidator<CancelSalesInvoiceRequest>
{
    public CancelSalesInvoiceRequestValidator()
    {
        RuleFor(x => x.CancelReason)
            .NotEmpty().WithMessage("Vui lòng nhập lý do hủy hóa đơn.")
            .MaximumLength(500);
    }
}

public sealed class UpdateSalesInvoiceCustomerInfoRequestValidator : AbstractValidator<UpdateSalesInvoiceCustomerInfoRequest>
{
    public UpdateSalesInvoiceCustomerInfoRequestValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("Vui lòng chọn khách hàng.");
        RuleFor(x => x.RecipientName).MaximumLength(200);
        RuleFor(x => x.DeliveryPhone).MaximumLength(32);
        RuleFor(x => x.DeliveryAddress).MaximumLength(500);
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}

public interface ISalesInvoiceService
{
    Task<SalesInvoiceListResponse> GetListAsync(
        SalesInvoiceFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceDetailDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceCompletionResult> CreateDraftAsync(
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceCompletionResult> UpdateDraftAsync(
        Guid id,
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductStockDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceCompletionResult> CompleteAsync(
        Guid id,
        CompleteSalesInvoiceRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceCompletionResult> CreateAndCompleteAsync(
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceCompletionResult> UpdateAndCompleteAsync(
        Guid id,
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceCompletionResult> CancelAsync(
        Guid id,
        CancelSalesInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<SalesInvoiceDetailDto> UpdateCustomerInfoAsync(
        Guid id,
        UpdateSalesInvoiceCustomerInfoRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class SalesInvoiceService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IRecalculateCostEngine recalculateCostEngine,
    IPeriodLockService periodLockService,
    IValidator<SaveSalesInvoiceRequest> saveValidator,
    IValidator<CancelSalesInvoiceRequest> cancelValidator,
    IValidator<UpdateSalesInvoiceCustomerInfoRequest> updateCustomerInfoValidator) : ISalesInvoiceService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SalesInvoiceListResponse> GetListAsync(
        SalesInvoiceFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;
        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 100);

        IQueryable<SalesInvoice> query = dbContext.SalesInvoices
            .AsNoTracking()
            .Include(x => x.Customer);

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

        if (filter.CustomerId.HasValue)
        {
            query = query.Where(x => x.CustomerId == filter.CustomerId.Value);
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
                (x.RecipientName != null && EF.Functions.Like(x.RecipientName, $"%{raw}%")) ||
                (x.DeliveryPhone != null && EF.Functions.Like(x.DeliveryPhone, $"%{raw}%")) ||
                (x.Notes != null && EF.Functions.Like(x.Notes, $"%{raw}%")) ||
                (x.Customer != null &&
                    (EF.Functions.Like(x.Customer.Code, $"%{codeUpper}%") ||
                     EF.Functions.Like(x.Customer.NormalizedName, $"%{normalized}%") ||
                     (x.Customer.Phone != null && EF.Functions.Like(x.Customer.Phone, $"%{raw}%")))));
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
                x.CustomerId,
                CustomerCode = x.Customer != null ? x.Customer.Code : string.Empty,
                CustomerName = x.Customer != null ? x.Customer.Name : string.Empty,
                CustomerPhone = x.Customer != null ? x.Customer.Phone : null,
                x.InvoiceDate,
                ItemCount = x.Items.Count,
                TotalQuantity = x.Items.Sum(i => i.Quantity),
                x.SubTotal,
                x.Discount,
                x.TotalAmount,
                x.PaidAmount,
                EstimatedCost = canViewCost ? x.Items.Sum(i => i.Quantity * i.UnitCostSnapshot) : 0m,
                x.Status,
                x.Notes,
                x.CancelReason,
                x.CreatedAt,
                x.CreatedBy
            })
            .ToListAsync(cancellationToken);

        List<Guid> invoiceIds = rows.Select(r => r.Id).ToList();
        Dictionary<Guid, SalesInvoiceReturnSummary> returnSummaries =
            await SalesInvoiceProfitCalculator.LoadReturnSummariesByInvoiceAsync(
                dbContext, invoiceIds, canViewCost, cancellationToken);

        List<SalesInvoiceSummaryDto> items = rows
            .Select(r =>
            {
                SalesInvoiceReturnSummary? returnSummary = returnSummaries.GetValueOrDefault(r.Id);
                decimal? profit = SalesInvoiceProfitCalculator.ComputeListProfit(
                    r.Status, canViewCost, r.TotalAmount, r.EstimatedCost, returnSummary);

                return new SalesInvoiceSummaryDto(
                    r.Id,
                    r.Code,
                    r.CustomerId,
                    r.CustomerCode,
                    r.CustomerName,
                    r.CustomerPhone,
                    r.InvoiceDate,
                    r.ItemCount,
                    r.TotalQuantity,
                    r.SubTotal,
                    r.Discount,
                    r.TotalAmount,
                    r.PaidAmount,
                    profit,
                    r.Status,
                    r.Notes,
                    r.CancelReason,
                    r.CreatedAt,
                    r.CreatedBy,
                    returnSummary?.ReturnCreditAmount ?? 0m);
            })
            .ToList();

        return new SalesInvoiceListResponse(totalCount, page, pageSize, items);
    }

    public Task<SalesInvoiceDetailDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetDetailInternalAsync(id, cancellationToken);

    public async Task<SalesInvoiceCompletionResult> CreateDraftAsync(
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        SaveSalesInvoiceRequest draftRequest = request with { PaidAmount = 0m };
        await saveValidator.ValidateAndThrowAsync(draftRequest, cancellationToken);
        await EnsurePeriodUnlockedAsync(draftRequest.InvoiceDate, cancellationToken);

        PreparedSalesData prepared = await PrepareAndValidateAsync(draftRequest, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            // Khóa Product + Partner TRƯỚC khi sinh số HD liên tiếp để tránh deadlock và chống race condition tuyệt đối
            List<Guid> orderedProductIds = draftRequest.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            await dbContext.LockPartnersForUpdateAsync([draftRequest.CustomerId], cancellationToken);

            string code = await GenerateNextInvoiceCodeAsync(draftRequest.InvoiceDate, cancellationToken);
            SalesInvoice invoice = CreateInvoiceEntity(code, draftRequest, prepared, now);
            invoice.PaidAmount = 0m;

            dbContext.SalesInvoices.Add(invoice);
            SalesCommitOutcome outcome = await CompleteInTransactionAsync(
                invoice,
                draftRequest.PaymentMethod,
                draftRequest.InvoiceDate,
                cancellationToken,
                locksAlreadyAcquired: true,
                targetStatus: InvoiceStatus.Draft,
                auditAction: "CreateDraft");

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            SalesInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new SalesInvoiceCompletionResult(detail, outcome.UpdatedStocks, null);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<SalesInvoiceCompletionResult> UpdateDraftAsync(
        Guid id,
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        SaveSalesInvoiceRequest draftRequest = request with { PaidAmount = 0m };
        await saveValidator.ValidateAndThrowAsync(draftRequest, cancellationToken);
        await EnsurePeriodUnlockedAsync(draftRequest.InvoiceDate, cancellationToken);

        PreparedSalesData prepared = await PrepareAndValidateAsync(draftRequest, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            SalesInvoice existing = await dbContext.SalesInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

            if (existing.Status != InvoiceStatus.Draft)
            {
                throw new BusinessRuleException(
                    $"Chỉ được chỉnh sửa hóa đơn ở trạng thái Nháp (hiện tại: {existing.Status}).",
                    "SALES_NOT_DRAFT");
            }

            await EnsureNoActiveAllocatedVouchersAsync(existing, "chỉnh sửa", cancellationToken);

            List<Guid> oldProductIds = existing.Items.Select(i => i.ProductId).Distinct().ToList();
            List<Guid> unionProductIds = oldProductIds
                .Concat(draftRequest.Items.Select(i => i.ProductId))
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();
            List<Guid> unionPartnerIds = new[] { existing.CustomerId, draftRequest.CustomerId }
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            if (unionProductIds.Count > 0)
            {
                await dbContext.LockProductsForUpdateAsync(unionProductIds, cancellationToken);
            }
            await dbContext.LockPartnersForUpdateAsync(unionPartnerIds, cancellationToken);

            await ReversePostedLedgerForDraftIfExistsAsync(
                existing,
                now,
                actor,
                cancellationToken,
                locksAlreadyAcquired: true);

            SalesInvoice invoice = await LoadAndApplyDraftUpdateAsync(id, draftRequest, prepared, cancellationToken);
            invoice.PaidAmount = 0m;

            SalesCommitOutcome outcome = await CompleteInTransactionAsync(
                invoice,
                draftRequest.PaymentMethod,
                draftRequest.InvoiceDate,
                cancellationToken,
                locksAlreadyAcquired: true,
                targetStatus: InvoiceStatus.Draft,
                auditAction: "UpdateDraft");

            await dbContext.SaveChangesAsync(cancellationToken);

            IReadOnlyList<ProductStockDto> updatedStocks = await MergeRemovedProductStocksAsync(
                outcome.UpdatedStocks,
                oldProductIds,
                cancellationToken);

            await dbContext.CommitTransactionAsync(cancellationToken);

            SalesInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new SalesInvoiceCompletionResult(detail, updatedStocks, null);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<SalesInvoiceCompletionResult> UpdateAndCompleteAsync(
        Guid id,
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.InvoiceDate, cancellationToken);

        PreparedSalesData prepared = await PrepareAndValidateAsync(request, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            SalesInvoice existing = await dbContext.SalesInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

            if (existing.Status != InvoiceStatus.Draft)
            {
                throw new BusinessRuleException(
                    $"Chỉ được chỉnh sửa hóa đơn ở trạng thái Nháp (hiện tại: {existing.Status}).",
                    "SALES_NOT_DRAFT");
            }

            await EnsureNoActiveAllocatedVouchersAsync(existing, "cập nhật và chốt", cancellationToken);

            List<Guid> oldProductIds = existing.Items.Select(i => i.ProductId).Distinct().ToList();
            List<Guid> unionProductIds = oldProductIds
                .Concat(request.Items.Select(i => i.ProductId))
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();
            List<Guid> unionPartnerIds = new[] { existing.CustomerId, request.CustomerId }
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            if (unionProductIds.Count > 0)
            {
                await dbContext.LockProductsForUpdateAsync(unionProductIds, cancellationToken);
            }
            await dbContext.LockPartnersForUpdateAsync(unionPartnerIds, cancellationToken);

            await ReversePostedLedgerForDraftIfExistsAsync(
                existing,
                now,
                actor,
                cancellationToken,
                locksAlreadyAcquired: true);

            SalesInvoice invoice = await LoadAndApplyDraftUpdateAsync(id, request, prepared, cancellationToken);

            SalesCommitOutcome outcome = await CompleteInTransactionAsync(
                invoice,
                request.PaymentMethod,
                request.InvoiceDate,
                cancellationToken,
                locksAlreadyAcquired: true);

            await dbContext.SaveChangesAsync(cancellationToken);

            IReadOnlyList<ProductStockDto> updatedStocks = await MergeRemovedProductStocksAsync(
                outcome.UpdatedStocks,
                oldProductIds,
                cancellationToken);

            await dbContext.CommitTransactionAsync(cancellationToken);

            SalesInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new SalesInvoiceCompletionResult(detail, updatedStocks, outcome.CreatedEvent);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<ProductStockDto>> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            SalesInvoice invoice = await dbContext.SalesInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

            if (invoice.Status != InvoiceStatus.Draft &&
                currentUserService.Role is not (UserRole.Admin or UserRole.Accountant))
            {
                throw new ForbiddenException("Chỉ Quản trị viên (Admin) hoặc Kế toán mới được phép xóa hóa đơn đã hoàn thành hoặc đã hủy.");
            }

            await periodLockService.EnsureTransactionDateOpenAsync(invoice.InvoiceDate, "xóa hóa đơn bán hàng", cancellationToken);

            if (invoice.Status == InvoiceStatus.Draft)
            {
                bool hasPostedLedger = await HasPostedLedgerEntriesAsync(invoice.Id, cancellationToken);
                if (!hasPostedLedger)
                {
                    dbContext.SalesInvoices.Remove(invoice);
                    dbContext.AuditLogs.Add(new AuditLog
                    {
                        UserId = currentUserService.UserId,
                        UserName = actor,
                        Timestamp = now,
                        MachineName = currentUserService.MachineName,
                        EntityName = nameof(SalesInvoice),
                        EntityId = invoice.Id.ToString(),
                        Action = "Delete",
                        BeforeJson = JsonSerializer.Serialize(new
                        {
                            invoice.Code,
                            invoice.CustomerId,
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
            }

            await periodLockService.EnsureTransactionDateOpenAsync(now, "xóa hóa đơn bán hàng", cancellationToken);

            SalesReturn? linkedReturn = await dbContext.SalesReturns
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.SalesInvoiceId == invoice.Id, cancellationToken);

            if (linkedReturn is not null)
            {
                throw new BusinessRuleException(
                    $"Hóa đơn {invoice.Code} đã phát sinh phiếu trả hàng bán {linkedReturn.Code}. Vui lòng xóa phiếu trả hàng bán trước khi xóa hóa đơn gốc.",
                    "SALES_HAS_RETURNS");
            }

            List<string> activeAllocationVoucherCodes = await dbContext.CashVoucherAllocations
                .AsNoTracking()
                .Where(a => a.InvoiceId == invoice.Id &&
                            a.InvoiceType == "SalesInvoice" &&
                            a.CashVoucher != null &&
                            a.CashVoucher.Status == InvoiceStatus.Completed)
                .Select(a => a.CashVoucher!.Code)
                .ToListAsync(cancellationToken);

            if (activeAllocationVoucherCodes.Count > 0)
            {
                throw new BusinessRuleException(
                    $"Hóa đơn {invoice.Code} đã được gắn phiếu thu công nợ ({string.Join(", ", activeAllocationVoucherCodes)}). Vui lòng xóa hoặc hủy phiếu thu trên Sổ quỹ trước khi xóa hóa đơn.",
                    "SALES_HAS_ALLOCATED_VOUCHERS");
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
            await dbContext.LockPartnersForUpdateAsync([invoice.CustomerId], cancellationToken);

            Partner? customer = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == invoice.CustomerId, cancellationToken);

            List<CashVoucher> linkedVouchers = await dbContext.CashVouchers
                .Include(v => v.Allocations)
                .Where(v => v.ReferenceInvoiceId == invoice.Id)
                .ToListAsync(cancellationToken);

            foreach (CashVoucher linkedVoucher in linkedVouchers)
            {
                await periodLockService.EnsureTransactionDateOpenAsync(
                    linkedVoucher.VoucherDate,
                    $"xóa phiếu thu {linkedVoucher.Code} gắn với hóa đơn bán hàng",
                    cancellationToken);
            }

            List<Guid> linkedVoucherIds = linkedVouchers.Select(v => v.Id).ToList();

            List<InventoryTransaction> removedInvTxs = await dbContext.InventoryTransactions
                .Where(t => t.RefId == invoice.Id &&
                            (t.RefType == InventoryRefType.Sale || t.RefType == InventoryRefType.CancelSale))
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
                     (d.RefType == DebtRefType.SalesInvoice || d.RefType == DebtRefType.CancelSalesInvoice)) ||
                    (linkedVoucherIds.Contains(d.RefId) &&
                     (d.RefType == DebtRefType.CashVoucher ||
                      d.RefType == DebtRefType.CancelSalesInvoice ||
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

            if (customer is not null && removedDebtTxs.Count > 0)
            {
                await PartnerDebtReconciler.ReconcileInTransactionAsync(
                    dbContext,
                    customer,
                    DebtType.Receivable,
                    minDebtDate,
                    now,
                    actor,
                    cancellationToken);
            }

            Dictionary<Guid, string> productNameMap = orderedProductIds.Count > 0
                ? await dbContext.Products
                    .AsNoTracking()
                    .Where(p => orderedProductIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken)
                : [];

            dbContext.SalesInvoices.Remove(invoice);
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(SalesInvoice),
                EntityId = invoice.Id.ToString(),
                Action = "Delete",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    invoice.Code,
                    invoice.CustomerId,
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
                .Select(r => new ProductStockDto(r.ProductId, r.Sku, productNameMap.GetValueOrDefault(r.ProductId, string.Empty), r.FinalStock))
                .ToList();
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<SalesInvoiceCompletionResult> CompleteAsync(
        Guid id,
        CompleteSalesInvoiceRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            SalesInvoice invoice = await dbContext.SalesInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

            if (invoice.Status != InvoiceStatus.Draft)
            {
                throw new BusinessRuleException(
                    $"Hóa đơn {invoice.Code} không ở trạng thái Nháp nên không thể thanh toán.",
                    "SALES_INVALID_STATE");
            }

            await EnsurePeriodUnlockedAsync(invoice.InvoiceDate, cancellationToken);

            decimal alreadyPaid = AccountingMath.RoundMoney(invoice.PaidAmount);
            decimal paidAmount = request?.PaidAmount.HasValue == true
                ? AccountingMath.RoundMoney(request.PaidAmount.Value)
                : alreadyPaid;

            if (paidAmount < 0m || paidAmount > invoice.TotalAmount)
            {
                throw new BusinessRuleException(
                    "Số tiền khách thanh toán phải nằm trong khoảng từ 0 đến tổng tiền hóa đơn.",
                    "INVALID_PAYMENT_AMOUNT");
            }

            if (paidAmount < alreadyPaid)
            {
                throw new BusinessRuleException(
                    $"Hóa đơn {invoice.Code} đã ghi nhận thu {alreadyPaid:N0} đ qua Sổ quỹ. Không thể giảm số tiền thanh toán xuống thấp hơn số đã thu.",
                    "PAYMENT_LESS_THAN_ALREADY_PAID");
            }

            invoice.PaidAmount = paidAmount;
            if (!string.IsNullOrWhiteSpace(request?.Notes))
            {
                invoice.Notes = request.Notes.Trim();
            }

            PaymentMethod paymentMethod = request?.PaymentMethod ?? PaymentMethod.Cash;
            DateTimeOffset paymentDate = (request?.PaymentDate ?? invoice.InvoiceDate).ToUniversalTime();
            if (paidAmount > alreadyPaid || request?.PaymentDate.HasValue == true)
            {
                await periodLockService.EnsureTransactionDateOpenAsync(
                    paymentDate,
                    "ghi nhận thu tiền hóa đơn bán hàng",
                    cancellationToken);
            }

            bool hasPostedLedger = await HasPostedLedgerEntriesAsync(invoice.Id, cancellationToken);
            SalesCommitOutcome outcome;
            if (hasPostedLedger)
            {
                outcome = await FinalizePostedDraftAsync(
                    invoice,
                    alreadyPaid,
                    paidAmount,
                    paymentMethod,
                    paymentDate,
                    cancellationToken);
            }
            else
            {
                outcome = await CompleteInTransactionAsync(
                    invoice,
                    paymentMethod,
                    paymentDate,
                    cancellationToken);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            SalesInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new SalesInvoiceCompletionResult(detail, outcome.UpdatedStocks, outcome.CreatedEvent);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<SalesInvoiceCompletionResult> CreateAndCompleteAsync(
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await saveValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.InvoiceDate, cancellationToken);

        PreparedSalesData prepared = await PrepareAndValidateAsync(request, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            // Khóa Product + Partner TRƯỚC khi sinh số HD liên tiếp để tránh deadlock và chống race condition tuyệt đối
            List<Guid> orderedProductIds = request.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            await dbContext.LockPartnersForUpdateAsync([request.CustomerId], cancellationToken);

            string code = await GenerateNextInvoiceCodeAsync(request.InvoiceDate, cancellationToken);
            SalesInvoice invoice = CreateInvoiceEntity(code, request, prepared, now);
            dbContext.SalesInvoices.Add(invoice);

            SalesCommitOutcome outcome = await CompleteInTransactionAsync(
                invoice,
                request.PaymentMethod,
                request.InvoiceDate,
                cancellationToken,
                locksAlreadyAcquired: true);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            SalesInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            return new SalesInvoiceCompletionResult(detail, outcome.UpdatedStocks, outcome.CreatedEvent);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<SalesInvoiceCompletionResult> CancelAsync(
        Guid id,
        CancelSalesInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        await cancelValidator.ValidateAndThrowAsync(request, cancellationToken);
        string reason = request.CancelReason.Trim();
        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            SalesInvoice invoice = await dbContext.SalesInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

            if (invoice.Status != InvoiceStatus.Completed)
            {
                throw new BusinessRuleException(
                    $"Chỉ được hủy hóa đơn ở trạng thái Đã hoàn thành (hiện tại: {invoice.Status}).",
                    "SALES_CANNOT_CANCEL_STATE");
            }

            await EnsurePeriodUnlockedAsync(invoice.InvoiceDate, cancellationToken);
            await EnsurePeriodUnlockedAsync(now, cancellationToken);

            SalesReturn? activeReturn = await dbContext.SalesReturns
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.SalesInvoiceId == invoice.Id && r.Status == InvoiceStatus.Completed, cancellationToken);

            if (activeReturn is not null)
            {
                throw new BusinessRuleException(
                    $"Hóa đơn {invoice.Code} đã phát sinh phiếu trả hàng bán {activeReturn.Code}. Không thể hủy toàn bộ hóa đơn gốc.",
                    "SALES_HAS_ACTIVE_RETURNS");
            }

            List<string> activeAllocationVoucherCodes = await dbContext.CashVoucherAllocations
                .AsNoTracking()
                .Where(a => a.InvoiceId == invoice.Id &&
                            a.InvoiceType == "SalesInvoice" &&
                            a.CashVoucher != null &&
                            a.CashVoucher.Status == InvoiceStatus.Completed)
                .Select(a => a.CashVoucher!.Code)
                .ToListAsync(cancellationToken);

            if (activeAllocationVoucherCodes.Count > 0)
            {
                throw new BusinessRuleException(
                    $"Hóa đơn {invoice.Code} đã được gắn phiếu thu công nợ ({string.Join(", ", activeAllocationVoucherCodes)}). Vui lòng hủy phiếu thu trên Sổ quỹ trước khi hủy hóa đơn.",
                    "SALES_HAS_ALLOCATED_VOUCHERS");
            }

            List<Guid> orderedProductIds = invoice.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            await dbContext.LockPartnersForUpdateAsync([invoice.CustomerId], cancellationToken);

            Partner customer = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == invoice.CustomerId, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy khách hàng với ID '{invoice.CustomerId}'.");

            Dictionary<Guid, Product> productMap = await dbContext.Products
                .Where(p => orderedProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);

            Dictionary<Guid, DateTimeOffset> latestDateByProduct = await dbContext
                .GetLatestInventoryTransactionDatesAsync(orderedProductIds, cancellationToken);

            DateTimeOffset invoiceDateUtc = invoice.InvoiceDate.ToUniversalTime();
            List<Guid> backdatedProductIds = orderedProductIds
                .Where(pid => latestDateByProduct.TryGetValue(pid, out DateTimeOffset maxDate) && invoiceDateUtc < maxDate)
                .ToList();

            int cancelLineIndex = 0;
            foreach (SalesInvoiceItem item in invoice.Items)
            {
                Product product = productMap[item.ProductId];
                decimal lineCost = AccountingMath.RoundMoney(item.Quantity * item.UnitCostSnapshot);
                decimal newAvgCost = MovingAverageCostCalculator.CalculateMovingAverageCost(
                    product.CurrentStock,
                    product.CurrentAvgCost,
                    item.Quantity,
                    item.UnitCostSnapshot);
                decimal newStock = AccountingMath.RoundQuantity(product.CurrentStock + item.Quantity);

                dbContext.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = product.Id,
                    TransactionDate = invoiceDateUtc,
                    RefType = InventoryRefType.CancelSale,
                    RefId = invoice.Id,
                    RefCode = $"HUY-{invoice.Code}",
                    QtyChange = item.Quantity,
                    UnitCost = item.UnitCostSnapshot,
                    TotalCostChange = lineCost,
                    BalanceQtyAfter = newStock,
                    AvgCostAfter = newAvgCost,
                    Notes = $"Hủy hóa đơn bán hàng {invoice.Code}: {reason}",
                    IsVoided = false,
                    CreatedAt = now.AddTicks((cancelLineIndex++) * 10L),
                    CreatedBy = actor
                });

                product.CurrentStock = newStock;
                product.CurrentAvgCost = newAvgCost;
                product.UpdatedAt = now;
                product.UpdatedBy = actor;
            }

            if (backdatedProductIds.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await recalculateCostEngine.RecalculateProductsInTransactionAsync(
                    backdatedProductIds,
                    invoiceDateUtc,
                    cancellationToken);
            }

            // Đảo công nợ phải thu khách hàng (-TotalAmount)
            decimal runningReceivable = AccountingMath.RoundMoney(customer.CurrentReceivable - invoice.TotalAmount);
            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = customer.Id,
                DebtType = DebtType.Receivable,
                TransactionDate = now,
                RefType = DebtRefType.CancelSalesInvoice,
                RefId = invoice.Id,
                RefCode = invoice.Code,
                AmountChange = -invoice.TotalAmount,
                BalanceAfter = runningReceivable,
                Notes = $"Hủy hóa đơn bán hàng {invoice.Code}: {reason}",
                CreatedAt = now,
                CreatedBy = actor
            });

            List<CashVoucher> linkedVouchers = await dbContext.CashVouchers
                .Where(v => v.ReferenceInvoiceId == invoice.Id && v.Status == InvoiceStatus.Completed)
                .ToListAsync(cancellationToken);

            foreach (CashVoucher voucher in linkedVouchers)
            {
                voucher.Status = InvoiceStatus.Cancelled;
                voucher.CancelReason = $"Hủy tự động do hủy hóa đơn bán hàng {invoice.Code}: {reason}";
                voucher.CancelledAt = now;
                voucher.CancelledBy = actor;
                voucher.UpdatedAt = now;
                voucher.UpdatedBy = actor;

                decimal adjustment = voucher.VoucherType == VoucherType.Receipt
                    ? voucher.Amount
                    : -voucher.Amount;

                runningReceivable = AccountingMath.RoundMoney(runningReceivable + adjustment);
                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = customer.Id,
                    DebtType = DebtType.Receivable,
                    TransactionDate = now,
                    RefType = DebtRefType.CancelSalesInvoice,
                    RefId = voucher.Id,
                    RefCode = voucher.Code,
                    AmountChange = adjustment,
                    BalanceAfter = runningReceivable,
                    Notes = $"Hủy phiếu thu {voucher.Code} gắn hóa đơn {invoice.Code}",
                    CreatedAt = now,
                    CreatedBy = actor
                });
            }

            customer.CurrentReceivable = runningReceivable;
            customer.UpdatedAt = now;
            customer.UpdatedBy = actor;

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
                EntityName = nameof(SalesInvoice),
                EntityId = invoice.Id.ToString(),
                Action = "Cancel",
                AfterJson = JsonSerializer.Serialize(new
                {
                    invoice.Code,
                    invoice.CancelReason,
                    CancelledVoucherCount = linkedVouchers.Count
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            SalesInvoiceDetailDto detail = await GetDetailInternalAsync(invoice.Id, cancellationToken);
            List<ProductStockDto> updatedStocks = orderedProductIds
                .Select(pid => productMap[pid])
                .Select(p => new ProductStockDto(p.Id, p.Sku, p.Name, p.CurrentStock))
                .ToList();

            return new SalesInvoiceCompletionResult(detail, updatedStocks, null);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<SalesInvoiceDetailDto> UpdateCustomerInfoAsync(
        Guid id,
        UpdateSalesInvoiceCustomerInfoRequest request,
        CancellationToken cancellationToken = default)
    {
        await updateCustomerInfoValidator.ValidateAndThrowAsync(request, cancellationToken);

        string? recipientName = string.IsNullOrWhiteSpace(request.RecipientName) ? null : request.RecipientName.Trim();
        string? deliveryPhone = string.IsNullOrWhiteSpace(request.DeliveryPhone) ? null : request.DeliveryPhone.Trim();
        string? deliveryAddress = string.IsNullOrWhiteSpace(request.DeliveryAddress) ? null : request.DeliveryAddress.Trim();
        string? reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            SalesInvoice invoice = await dbContext.SalesInvoices
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

            if (invoice.Status != InvoiceStatus.Completed)
            {
                throw new BusinessRuleException(
                    $"Chỉ được cập nhật khách hàng/địa chỉ bằng chức năng này cho hóa đơn đã hoàn thành (hiện tại: {invoice.Status}).",
                    "SALES_INVALID_STATE");
            }

            Guid oldCustomerId = invoice.CustomerId;
            Guid newCustomerId = request.CustomerId;
            bool customerChanged = oldCustomerId != newCustomerId;

            string? oldRecipientName = invoice.RecipientName;
            string? oldDeliveryPhone = invoice.DeliveryPhone;
            string? oldDeliveryAddress = invoice.DeliveryAddress;

            bool deliveryChanged =
                !string.Equals(oldRecipientName, recipientName, StringComparison.Ordinal) ||
                !string.Equals(oldDeliveryPhone, deliveryPhone, StringComparison.Ordinal) ||
                !string.Equals(oldDeliveryAddress, deliveryAddress, StringComparison.Ordinal);

            if (!customerChanged && !deliveryChanged)
            {
                await dbContext.CommitTransactionAsync(cancellationToken);
                return await GetDetailInternalAsync(invoice.Id, cancellationToken);
            }

            string? oldCustomerCode = null;
            string? oldCustomerName = null;
            string? newCustomerCode = null;
            string? newCustomerName = null;
            List<string> reassignedVoucherCodes = [];

            if (customerChanged)
            {
                if (string.IsNullOrWhiteSpace(reason))
                {
                    throw new BusinessRuleException(
                        "Vui lòng nhập lý do khi đổi khách hàng trên hóa đơn đã hoàn thành.",
                        "REASON_REQUIRED");
                }

                await periodLockService.EnsureTransactionDateOpenAsync(
                    invoice.InvoiceDate,
                    "đổi khách hàng trên hóa đơn bán hàng",
                    cancellationToken);

                SalesReturn? activeReturn = await dbContext.SalesReturns
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        r => r.SalesInvoiceId == invoice.Id && r.Status == InvoiceStatus.Completed,
                        cancellationToken);

                if (activeReturn is not null)
                {
                    throw new BusinessRuleException(
                        $"Hóa đơn {invoice.Code} đã phát sinh phiếu trả hàng bán {activeReturn.Code}. Vui lòng xóa phiếu trả hàng bán trước khi đổi khách hàng.",
                        "SALES_HAS_ACTIVE_RETURNS");
                }

                await EnsureNoActiveAllocatedVouchersAsync(invoice, "đổi khách hàng trên", cancellationToken);

                List<Guid> orderedPartnerIds = new[] { oldCustomerId, newCustomerId }
                    .Distinct()
                    .OrderBy(pid => pid)
                    .ToList();

                await dbContext.LockPartnersForUpdateAsync(orderedPartnerIds, cancellationToken);

                Partner oldCustomer = await dbContext.Partners
                    .FirstOrDefaultAsync(p => p.Id == oldCustomerId, cancellationToken)
                    ?? throw new NotFoundException($"Không tìm thấy khách hàng cũ với ID '{oldCustomerId}'.");

                Partner newCustomer = await dbContext.Partners
                    .FirstOrDefaultAsync(p => p.Id == newCustomerId, cancellationToken)
                    ?? throw new NotFoundException($"Không tìm thấy khách hàng mới với ID '{newCustomerId}'.");

                if (newCustomer.PartnerType is not (PartnerType.Customer or PartnerType.Both))
                {
                    throw new BusinessRuleException(
                        "Đối tác được chọn phải là Khách hàng hoặc Cả hai.",
                        "PARTNER_NOT_CUSTOMER");
                }

                if (!newCustomer.IsActive)
                {
                    throw new BusinessRuleException(
                        $"Khách hàng '{newCustomer.Name}' đang ở trạng thái ngừng hoạt động.");
                }

                oldCustomerCode = oldCustomer.Code;
                oldCustomerName = oldCustomer.Name;
                newCustomerCode = newCustomer.Code;
                newCustomerName = newCustomer.Name;

                List<CashVoucher> directVouchers = await dbContext.CashVouchers
                    .Where(v => v.ReferenceInvoiceId == invoice.Id && v.PartnerId == oldCustomerId)
                    .ToListAsync(cancellationToken);

                foreach (CashVoucher voucher in directVouchers)
                {
                    await periodLockService.EnsureTransactionDateOpenAsync(
                        voucher.VoucherDate,
                        $"chuyển khách hàng cho phiếu thu {voucher.Code}",
                        cancellationToken);
                }

                List<Guid> directVoucherIds = directVouchers.Select(v => v.Id).ToList();

                foreach (CashVoucher voucher in directVouchers)
                {
                    voucher.PartnerId = newCustomerId;
                    voucher.UpdatedAt = now;
                    voucher.UpdatedBy = actor;
                    reassignedVoucherCodes.Add(voucher.Code);
                }

                List<DebtTransaction> debtTxs = await dbContext.DebtTransactions
                    .Where(d =>
                        d.PartnerId == oldCustomerId &&
                        d.DebtType == DebtType.Receivable &&
                        ((d.RefId == invoice.Id &&
                          (d.RefType == DebtRefType.SalesInvoice || d.RefType == DebtRefType.CancelSalesInvoice)) ||
                         (directVoucherIds.Contains(d.RefId) &&
                          (d.RefType == DebtRefType.CashVoucher ||
                           d.RefType == DebtRefType.CancelSalesInvoice ||
                           d.RefType == DebtRefType.Adjustment))))
                    .ToListAsync(cancellationToken);

                foreach (DebtTransaction debtTx in debtTxs)
                {
                    await periodLockService.EnsureTransactionDateOpenAsync(
                        debtTx.TransactionDate,
                        $"chuyển bút toán công nợ {debtTx.RefCode}",
                        cancellationToken);
                }

                DateTimeOffset minDebtDate = debtTxs.Count > 0
                    ? debtTxs.Min(d => d.TransactionDate.ToUniversalTime())
                    : invoice.InvoiceDate.ToUniversalTime();

                foreach (DebtTransaction debtTx in debtTxs)
                {
                    debtTx.PartnerId = newCustomerId;
                }

                List<InventoryTransaction> invTxs = await dbContext.InventoryTransactions
                    .Where(t => t.RefId == invoice.Id && t.RefType == InventoryRefType.Sale)
                    .ToListAsync(cancellationToken);

                foreach (InventoryTransaction invTx in invTxs)
                {
                    invTx.Notes = $"Bán hàng {invoice.Code} — {newCustomer.Name}";
                }

                invoice.CustomerId = newCustomerId;
                invoice.RecipientName = recipientName;
                invoice.DeliveryPhone = deliveryPhone;
                invoice.DeliveryAddress = deliveryAddress;
                invoice.UpdatedAt = now;
                invoice.UpdatedBy = actor;

                // Flush PartnerId changes to PostgreSQL BEFORE reconciling both customers' debt ledgers
                await dbContext.SaveChangesAsync(cancellationToken);

                if (debtTxs.Count > 0)
                {
                    await PartnerDebtReconciler.ReconcileInTransactionAsync(
                        dbContext,
                        oldCustomer,
                        DebtType.Receivable,
                        minDebtDate,
                        now,
                        actor,
                        cancellationToken);

                    await PartnerDebtReconciler.ReconcileInTransactionAsync(
                        dbContext,
                        newCustomer,
                        DebtType.Receivable,
                        minDebtDate,
                        now,
                        actor,
                        cancellationToken);
                }
            }
            else
            {
                invoice.RecipientName = recipientName;
                invoice.DeliveryPhone = deliveryPhone;
                invoice.DeliveryAddress = deliveryAddress;
                invoice.UpdatedAt = now;
                invoice.UpdatedBy = actor;
            }

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(SalesInvoice),
                EntityId = invoice.Id.ToString(),
                Action = "UpdateCustomerInfo",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    invoice.Code,
                    CustomerId = oldCustomerId,
                    CustomerCode = oldCustomerCode,
                    CustomerName = oldCustomerName,
                    RecipientName = oldRecipientName,
                    DeliveryPhone = oldDeliveryPhone,
                    DeliveryAddress = oldDeliveryAddress
                }, AuditJsonOptions),
                AfterJson = JsonSerializer.Serialize(new
                {
                    invoice.Code,
                    CustomerId = newCustomerId,
                    CustomerCode = newCustomerCode,
                    CustomerName = newCustomerName,
                    RecipientName = recipientName,
                    DeliveryPhone = deliveryPhone,
                    DeliveryAddress = deliveryAddress,
                    Reason = reason,
                    ReassignedVoucherCodes = reassignedVoucherCodes
                }, AuditJsonOptions)
            });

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

    private async Task<SalesCommitOutcome> CompleteInTransactionAsync(
        SalesInvoice invoice,
        PaymentMethod paymentMethod,
        DateTimeOffset paymentDate,
        CancellationToken cancellationToken,
        bool locksAlreadyAcquired = false,
        InvoiceStatus targetStatus = InvoiceStatus.Completed,
        string auditAction = "Complete")
    {
        if (invoice.Items.Count == 0)
        {
            throw new BusinessRuleException("Hóa đơn bán hàng không có dòng hàng hóa nào.");
        }

        List<Guid> orderedProductIds = invoice.Items
            .Select(i => i.ProductId)
            .Distinct()
            .OrderBy(pid => pid)
            .ToList();

        if (!locksAlreadyAcquired)
        {
            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            await dbContext.LockPartnersForUpdateAsync([invoice.CustomerId], cancellationToken);
        }

        Partner customer = await dbContext.Partners
            .FirstOrDefaultAsync(p => p.Id == invoice.CustomerId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy khách hàng với ID '{invoice.CustomerId}'.");

        if (!customer.IsActive || customer.PartnerType is not (PartnerType.Customer or PartnerType.Both))
        {
            throw new BusinessRuleException("Đối tác không phải khách hàng hợp lệ hoặc đã ngừng hoạt động.");
        }

        // Sau khi giữ lock FOR UPDATE, EF Core truy vấn nhận bản ghi committed mới nhất từ PostgreSQL
        Dictionary<Guid, Product> productMap = await dbContext.Products
            .Where(p => orderedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        if (productMap.Count != orderedProductIds.Count)
        {
            throw new NotFoundException("Một hoặc nhiều sản phẩm trong hóa đơn không còn tồn tại.");
        }

        string? allowNegRaw = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "AllowNegativeStock")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        bool allowNegativeStock = string.Equals(allowNegRaw, "true", StringComparison.OrdinalIgnoreCase);

        DateTimeOffset invoiceDateUtc = invoice.InvoiceDate.ToUniversalTime();
        Dictionary<Guid, DateTimeOffset> latestDateByProduct = await dbContext
            .GetLatestInventoryTransactionDatesAsync(orderedProductIds, cancellationToken);

        List<Guid> backdatedProductIds = orderedProductIds
            .Where(pid => latestDateByProduct.TryGetValue(pid, out DateTimeOffset maxDate) && invoiceDateUtc < maxDate)
            .ToList();

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        decimal subTotal = 0m;
        List<SalesInvoiceItem> itemList = invoice.Items.ToList();

        for (int i = 0; i < itemList.Count; i++)
        {
            SalesInvoiceItem item = itemList[i];
            Product product = productMap[item.ProductId];
            if (!product.IsActive)
            {
                throw new BusinessRuleException($"Hàng hóa '{product.Sku} — {product.Name}' đã ngừng kinh doanh.");
            }

            decimal qty = AccountingMath.RoundQuantity(item.Quantity);
            decimal unitPrice = AccountingMath.RoundUnitPrice(item.UnitPrice);
            decimal lineDiscount = AccountingMath.RoundMoney(item.DiscountAmount);
            decimal lineAmount = AccountingMath.CalculateLineAmount(qty, unitPrice, lineDiscount);
            if (lineAmount < 0m)
            {
                throw new BusinessRuleException($"Chiết khấu dòng hàng '{product.Sku}' không được lớn hơn thành tiền.");
            }

            subTotal = AccountingMath.RoundMoney(subTotal + lineAmount);

            bool isProductBackdated = backdatedProductIds.Contains(product.Id);
            decimal newStock = AccountingMath.RoundQuantity(product.CurrentStock - qty);

            if (!allowNegativeStock && !isProductBackdated && newStock < 0m)
            {
                throw new BusinessRuleException(
                    $"Không đủ tồn kho cho '{product.Sku} — {product.Name}': tồn thực tế còn {product.CurrentStock:0.####}, cần bán {qty:0.####}.",
                    "INSUFFICIENT_STOCK");
            }

            // Chụp cứng giá vốn bình quân gia quyền tại thời điểm bán (UnitCostSnapshot)
            decimal snapshotCost = AccountingMath.RoundUnitPrice(product.CurrentAvgCost);

            item.Quantity = qty;
            item.UnitPrice = unitPrice;
            item.DiscountAmount = lineDiscount;
            item.TotalLineAmount = lineAmount;
            item.UnitCostSnapshot = snapshotCost;

            dbContext.InventoryTransactions.Add(new InventoryTransaction
            {
                ProductId = product.Id,
                TransactionDate = invoiceDateUtc,
                RefType = InventoryRefType.Sale,
                RefId = invoice.Id,
                RefCode = invoice.Code,
                QtyChange = -qty,
                UnitCost = snapshotCost,
                TotalCostChange = AccountingMath.RoundMoney(-qty * snapshotCost),
                BalanceQtyAfter = newStock,
                AvgCostAfter = snapshotCost,
                Notes = $"Bán hàng {invoice.Code} — {customer.Name}",
                IsVoided = false,
                CreatedAt = now.AddTicks(i * 10L),
                CreatedBy = actor
            });

            product.CurrentStock = newStock;
            product.UpdatedAt = now;
            product.UpdatedBy = actor;
        }

        decimal discount = AccountingMath.RoundMoney(invoice.Discount);
        if (discount > subTotal)
        {
            throw new BusinessRuleException("Giảm giá hóa đơn không được vượt quá tổng tiền hàng.");
        }

        decimal totalAmount = AccountingMath.RoundMoney(subTotal - discount);
        decimal paidAmount = AccountingMath.RoundMoney(invoice.PaidAmount);
        if (paidAmount > totalAmount)
        {
            throw new BusinessRuleException("Số tiền ghi nhận thanh toán không được lớn hơn tổng tiền hóa đơn.");
        }

        invoice.SubTotal = subTotal;
        invoice.Discount = discount;
        invoice.TotalAmount = totalAmount;
        invoice.PaidAmount = paidAmount;
        invoice.Status = targetStatus;
        invoice.UpdatedAt = now;
        invoice.UpdatedBy = actor;

        // Nếu bán lùi ngày -> kích hoạt RecalculateCostEngine để lấy đúng giá vốn lịch sử tại InvoiceDate và kiểm tra tồn tại thời điểm đó
        if (backdatedProductIds.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await recalculateCostEngine.RecalculateProductsInTransactionAsync(
                backdatedProductIds,
                invoiceDateUtc,
                cancellationToken);
        }

        // Ghi sổ công nợ phải thu (+TotalAmount) và Phiếu thu tự động nếu PaidAmount > 0
        decimal receivableAfterInvoice = AccountingMath.RoundMoney(customer.CurrentReceivable + totalAmount);
        dbContext.DebtTransactions.Add(new DebtTransaction
        {
            PartnerId = customer.Id,
            DebtType = DebtType.Receivable,
            TransactionDate = invoiceDateUtc,
            RefType = DebtRefType.SalesInvoice,
            RefId = invoice.Id,
            RefCode = invoice.Code,
            AmountChange = totalAmount,
            BalanceAfter = receivableAfterInvoice,
            Notes = $"Phát sinh công nợ hóa đơn bán hàng {invoice.Code}",
            CreatedAt = now,
            CreatedBy = actor
        });

        decimal finalReceivable = receivableAfterInvoice;
        if (paidAmount > 0m)
        {
            string receiptCode = await GenerateNextReceiptVoucherCodeAsync(paymentDate, cancellationToken);
            CashVoucher receiptVoucher = new()
            {
                Code = receiptCode,
                VoucherType = VoucherType.Receipt,
                Category = VoucherCategory.CustomerDebtCollection,
                PartnerId = customer.Id,
                ReferenceInvoiceId = invoice.Id,
                ReferenceInvoiceCode = invoice.Code,
                Amount = paidAmount,
                PaymentMethod = paymentMethod,
                VoucherDate = paymentDate.ToUniversalTime(),
                Description = $"Thu tiền bán hàng hóa đơn {invoice.Code}",
                Status = InvoiceStatus.Completed,
                CreatedAt = now,
                CreatedBy = actor
            };
            dbContext.CashVouchers.Add(receiptVoucher);

            finalReceivable = AccountingMath.RoundMoney(receivableAfterInvoice - paidAmount);
            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = customer.Id,
                DebtType = DebtType.Receivable,
                TransactionDate = paymentDate.ToUniversalTime(),
                RefType = DebtRefType.CashVoucher,
                RefId = receiptVoucher.Id,
                RefCode = receiptVoucher.Code,
                AmountChange = -paidAmount,
                BalanceAfter = finalReceivable,
                Notes = $"Thu tiền bán hàng {invoice.Code} ({receiptVoucher.Code})",
                CreatedAt = now,
                CreatedBy = actor
            });
        }

        customer.CurrentReceivable = finalReceivable;
        customer.UpdatedAt = now;
        customer.UpdatedBy = actor;

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserService.UserId,
            UserName = actor,
            Timestamp = now,
            MachineName = currentUserService.MachineName,
            EntityName = nameof(SalesInvoice),
            EntityId = invoice.Id.ToString(),
            Action = auditAction,
            AfterJson = JsonSerializer.Serialize(new
            {
                invoice.Code,
                invoice.CustomerId,
                invoice.TotalAmount,
                invoice.PaidAmount,
                ItemCount = itemList.Count
            }, AuditJsonOptions)
        });

        List<ProductStockDto> updatedStocks = orderedProductIds
            .Select(pid => productMap[pid])
            .Select(p => new ProductStockDto(p.Id, p.Sku, p.Name, p.CurrentStock))
            .ToList();

        SalesInvoiceCreatedEventDto createdEvent = new(
            invoice.Id,
            invoice.Code,
            customer.Name,
            invoice.TotalAmount,
            invoice.InvoiceDate,
            actor);

        return new SalesCommitOutcome(updatedStocks, createdEvent);
    }

    private async Task<bool> HasPostedLedgerEntriesAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        bool hasInv = await dbContext.InventoryTransactions
            .AsNoTracking()
            .AnyAsync(t => t.RefId == invoiceId && t.RefType == InventoryRefType.Sale, cancellationToken);
        if (hasInv)
        {
            return true;
        }

        return await dbContext.DebtTransactions
            .AsNoTracking()
            .AnyAsync(d => d.RefId == invoiceId && d.RefType == DebtRefType.SalesInvoice, cancellationToken);
    }

    private async Task EnsureNoActiveAllocatedVouchersAsync(
        SalesInvoice invoice,
        string actionLabel,
        CancellationToken cancellationToken)
    {
        List<string> activeAllocationVoucherCodes = await dbContext.CashVoucherAllocations
            .AsNoTracking()
            .Where(a => a.InvoiceId == invoice.Id &&
                        a.InvoiceType == "SalesInvoice" &&
                        a.CashVoucher != null &&
                        a.CashVoucher.Status == InvoiceStatus.Completed)
            .Select(a => a.CashVoucher!.Code)
            .ToListAsync(cancellationToken);

        if (activeAllocationVoucherCodes.Count > 0)
        {
            throw new BusinessRuleException(
                $"Hóa đơn {invoice.Code} đã được gắn phiếu thu công nợ ({string.Join(", ", activeAllocationVoucherCodes)}). Vui lòng xóa hoặc hủy phiếu thu trên Sổ quỹ trước khi {actionLabel} hóa đơn.",
                "SALES_HAS_ALLOCATED_VOUCHERS");
        }
    }

    private async Task<IReadOnlyList<ProductStockDto>> MergeRemovedProductStocksAsync(
        IReadOnlyList<ProductStockDto> currentStocks,
        IReadOnlyCollection<Guid> oldProductIds,
        CancellationToken cancellationToken)
    {
        HashSet<Guid> presentIds = currentStocks.Select(s => s.ProductId).ToHashSet();
        List<Guid> removedProductIds = oldProductIds
            .Where(pid => !presentIds.Contains(pid))
            .Distinct()
            .ToList();

        if (removedProductIds.Count == 0)
        {
            return currentStocks;
        }

        List<ProductStockDto> removedStocks = await dbContext.Products
            .AsNoTracking()
            .Where(p => removedProductIds.Contains(p.Id))
            .Select(p => new ProductStockDto(p.Id, p.Sku, p.Name, p.CurrentStock))
            .ToListAsync(cancellationToken);

        return currentStocks.Concat(removedStocks).ToList();
    }

    private async Task ReversePostedLedgerForDraftIfExistsAsync(
        SalesInvoice invoice,
        DateTimeOffset now,
        string actor,
        CancellationToken cancellationToken,
        bool locksAlreadyAcquired = false)
    {
        bool hasPosted = await HasPostedLedgerEntriesAsync(invoice.Id, cancellationToken);
        if (!hasPosted)
        {
            return;
        }

        await periodLockService.EnsureTransactionDateOpenAsync(invoice.InvoiceDate, "chỉnh sửa hóa đơn nháp", cancellationToken);

        List<Guid> orderedProductIds = invoice.Items
            .Select(i => i.ProductId)
            .Distinct()
            .OrderBy(pid => pid)
            .ToList();

        if (!locksAlreadyAcquired)
        {
            if (orderedProductIds.Count > 0)
            {
                await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            }
            await dbContext.LockPartnersForUpdateAsync([invoice.CustomerId], cancellationToken);
        }

        Partner? customer = await dbContext.Partners
            .FirstOrDefaultAsync(p => p.Id == invoice.CustomerId, cancellationToken);

        List<InventoryTransaction> removedInvTxs = await dbContext.InventoryTransactions
            .Where(t => t.RefId == invoice.Id &&
                        (t.RefType == InventoryRefType.Sale || t.RefType == InventoryRefType.CancelSale))
            .ToListAsync(cancellationToken);

        DateTimeOffset minInvDate = removedInvTxs.Count > 0
            ? removedInvTxs.Select(t => t.TransactionDate.ToUniversalTime()).Append(invoice.InvoiceDate.ToUniversalTime()).Min()
            : invoice.InvoiceDate.ToUniversalTime();

        if (removedInvTxs.Count > 0)
        {
            dbContext.InventoryTransactions.RemoveRange(removedInvTxs);
        }

        List<DebtTransaction> removedDebtTxs = await dbContext.DebtTransactions
            .Where(d => d.RefId == invoice.Id &&
                        (d.RefType == DebtRefType.SalesInvoice || d.RefType == DebtRefType.CancelSalesInvoice))
            .ToListAsync(cancellationToken);

        DateTimeOffset minDebtDate = removedDebtTxs.Count > 0
            ? removedDebtTxs.Min(d => d.TransactionDate.ToUniversalTime())
            : invoice.InvoiceDate.ToUniversalTime();

        if (removedDebtTxs.Count > 0)
        {
            dbContext.DebtTransactions.RemoveRange(removedDebtTxs);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (orderedProductIds.Count > 0)
        {
            await recalculateCostEngine.RecalculateProductsInTransactionAsync(
                orderedProductIds,
                minInvDate,
                cancellationToken);
        }

        if (customer is not null && removedDebtTxs.Count > 0)
        {
            await PartnerDebtReconciler.ReconcileInTransactionAsync(
                dbContext,
                customer,
                DebtType.Receivable,
                minDebtDate,
                now,
                actor,
                cancellationToken);
        }
    }

    private async Task<SalesCommitOutcome> FinalizePostedDraftAsync(
        SalesInvoice invoice,
        decimal alreadyPaid,
        decimal paidAmount,
        PaymentMethod paymentMethod,
        DateTimeOffset paymentDate,
        CancellationToken cancellationToken)
    {
        await dbContext.LockPartnersForUpdateAsync([invoice.CustomerId], cancellationToken);

        Partner customer = await dbContext.Partners
            .FirstOrDefaultAsync(p => p.Id == invoice.CustomerId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy khách hàng với ID '{invoice.CustomerId}'.");

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        invoice.Status = InvoiceStatus.Completed;
        invoice.PaidAmount = paidAmount;
        invoice.UpdatedAt = now;
        invoice.UpdatedBy = actor;

        decimal additionalPayment = AccountingMath.RoundMoney(paidAmount - alreadyPaid);
        if (additionalPayment > 0m)
        {
            string receiptCode = await GenerateNextReceiptVoucherCodeAsync(paymentDate, cancellationToken);
            CashVoucher receiptVoucher = new()
            {
                Code = receiptCode,
                VoucherType = VoucherType.Receipt,
                Category = VoucherCategory.CustomerDebtCollection,
                PartnerId = customer.Id,
                ReferenceInvoiceId = invoice.Id,
                ReferenceInvoiceCode = invoice.Code,
                Amount = additionalPayment,
                PaymentMethod = paymentMethod,
                VoucherDate = paymentDate.ToUniversalTime(),
                Description = $"Thu tiền bán hàng hóa đơn {invoice.Code}",
                Status = InvoiceStatus.Completed,
                CreatedAt = now,
                CreatedBy = actor
            };
            dbContext.CashVouchers.Add(receiptVoucher);

            decimal finalReceivable = AccountingMath.RoundMoney(customer.CurrentReceivable - additionalPayment);
            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = customer.Id,
                DebtType = DebtType.Receivable,
                TransactionDate = paymentDate.ToUniversalTime(),
                RefType = DebtRefType.CashVoucher,
                RefId = receiptVoucher.Id,
                RefCode = receiptVoucher.Code,
                AmountChange = -additionalPayment,
                BalanceAfter = finalReceivable,
                Notes = $"Thu tiền bán hàng {invoice.Code} ({receiptVoucher.Code})",
                CreatedAt = now,
                CreatedBy = actor
            });

            customer.CurrentReceivable = finalReceivable;
            customer.UpdatedAt = now;
            customer.UpdatedBy = actor;
        }

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserService.UserId,
            UserName = actor,
            Timestamp = now,
            MachineName = currentUserService.MachineName,
            EntityName = nameof(SalesInvoice),
            EntityId = invoice.Id.ToString(),
            Action = "Complete",
            AfterJson = JsonSerializer.Serialize(new
            {
                invoice.Code,
                invoice.CustomerId,
                invoice.TotalAmount,
                invoice.PaidAmount,
                ItemCount = invoice.Items.Count
            }, AuditJsonOptions)
        });

        SalesInvoiceCreatedEventDto createdEvent = new(
            invoice.Id,
            invoice.Code,
            customer.Name,
            invoice.TotalAmount,
            invoice.InvoiceDate,
            actor);

        return new SalesCommitOutcome([], createdEvent);
    }

    private async Task<PreparedSalesData> PrepareAndValidateAsync(
        SaveSalesInvoiceRequest request,
        CancellationToken cancellationToken)
    {
        Partner customer = await dbContext.Partners
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.CustomerId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy khách hàng với ID '{request.CustomerId}'.");

        if (customer.PartnerType is not (PartnerType.Customer or PartnerType.Both))
        {
            throw new BusinessRuleException("Đối tác được chọn phải là Khách hàng hoặc Cả hai.", "PARTNER_NOT_CUSTOMER");
        }

        if (!customer.IsActive)
        {
            throw new BusinessRuleException($"Khách hàng '{customer.Name}' đang ở trạng thái ngừng hoạt động.");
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

        Product? inactive = existingProducts.Values.FirstOrDefault(p => !p.IsActive);
        if (inactive is not null)
        {
            throw new BusinessRuleException($"Sản phẩm '{inactive.Sku} — {inactive.Name}' đã ngừng kinh doanh.");
        }

        decimal subTotal = 0m;
        foreach (SaveSalesInvoiceItemRequest line in request.Items)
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

            subTotal = AccountingMath.RoundMoney(subTotal + gross - discount);
        }

        decimal invoiceDiscount = AccountingMath.RoundMoney(request.Discount);
        if (invoiceDiscount > subTotal)
        {
            throw new BusinessRuleException("Giảm giá hóa đơn không được lớn hơn tổng tiền hàng.");
        }

        decimal totalAmount = AccountingMath.RoundMoney(subTotal - invoiceDiscount);
        decimal paidAmount = AccountingMath.RoundMoney(request.PaidAmount);
        if (paidAmount > totalAmount)
        {
            throw new BusinessRuleException("Số tiền khách thanh toán không được lớn hơn tổng tiền hóa đơn.");
        }

        return new PreparedSalesData(customer, subTotal, invoiceDiscount, totalAmount, paidAmount);
    }

    private SalesInvoice CreateInvoiceEntity(
        string code,
        SaveSalesInvoiceRequest request,
        PreparedSalesData prepared,
        DateTimeOffset now)
    {
        SalesInvoice invoice = new()
        {
            Code = code,
            CustomerId = prepared.Customer.Id,
            InvoiceDate = request.InvoiceDate.ToUniversalTime(),
            RecipientName = string.IsNullOrWhiteSpace(request.RecipientName) ? null : request.RecipientName.Trim(),
            DeliveryPhone = string.IsNullOrWhiteSpace(request.DeliveryPhone) ? null : request.DeliveryPhone.Trim(),
            DeliveryAddress = string.IsNullOrWhiteSpace(request.DeliveryAddress) ? null : request.DeliveryAddress.Trim(),
            SubTotal = prepared.SubTotal,
            Discount = prepared.Discount,
            TotalAmount = prepared.TotalAmount,
            PaidAmount = prepared.PaidAmount,
            Status = InvoiceStatus.Draft,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = now,
            CreatedBy = currentUserService.Username
        };

        for (int i = 0; i < request.Items.Count; i++)
        {
            SaveSalesInvoiceItemRequest itemReq = request.Items[i];
            decimal qty = AccountingMath.RoundQuantity(itemReq.Quantity);
            decimal unitPrice = AccountingMath.RoundUnitPrice(itemReq.UnitPrice);
            decimal discountAmount = AccountingMath.RoundMoney(itemReq.DiscountAmount);
            decimal lineAmount = AccountingMath.CalculateLineAmount(qty, unitPrice, discountAmount);

            invoice.Items.Add(new SalesInvoiceItem(Guid.CreateVersion7(now.AddMilliseconds(i)))
            {
                SalesInvoiceId = invoice.Id,
                ProductId = itemReq.ProductId,
                Quantity = qty,
                UnitPrice = unitPrice,
                DiscountAmount = discountAmount,
                UnitCostSnapshot = 0m,
                TotalLineAmount = lineAmount,
                Notes = string.IsNullOrWhiteSpace(itemReq.Notes) ? null : itemReq.Notes.Trim()
            });
        }

        return invoice;
    }

    private async Task<SalesInvoice> LoadAndApplyDraftUpdateAsync(
        Guid id,
        SaveSalesInvoiceRequest request,
        PreparedSalesData prepared,
        CancellationToken cancellationToken)
    {
        SalesInvoice invoice = await dbContext.SalesInvoices
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

        if (invoice.Status != InvoiceStatus.Draft)
        {
            throw new BusinessRuleException(
                $"Chỉ được chỉnh sửa hóa đơn ở trạng thái Nháp (hiện tại: {invoice.Status}).",
                "SALES_NOT_DRAFT");
        }

        await periodLockService.EnsureTransactionDateOpenAsync(invoice.InvoiceDate, "chỉnh sửa hóa đơn nháp", cancellationToken);

        DateTimeOffset targetVn = request.InvoiceDate.ToOffset(TimeSpan.FromHours(7));
        DateTimeOffset currentVn = invoice.InvoiceDate.ToOffset(TimeSpan.FromHours(7));
        if (targetVn.Year != currentVn.Year || targetVn.Month != currentVn.Month)
        {
            invoice.Code = await GenerateNextInvoiceCodeAsync(request.InvoiceDate, cancellationToken);
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        invoice.CustomerId = prepared.Customer.Id;
        invoice.InvoiceDate = request.InvoiceDate.ToUniversalTime();
        invoice.RecipientName = string.IsNullOrWhiteSpace(request.RecipientName) ? null : request.RecipientName.Trim();
        invoice.DeliveryPhone = string.IsNullOrWhiteSpace(request.DeliveryPhone) ? null : request.DeliveryPhone.Trim();
        invoice.DeliveryAddress = string.IsNullOrWhiteSpace(request.DeliveryAddress) ? null : request.DeliveryAddress.Trim();
        invoice.SubTotal = prepared.SubTotal;
        invoice.Discount = prepared.Discount;
        invoice.TotalAmount = prepared.TotalAmount;
        invoice.PaidAmount = prepared.PaidAmount;
        invoice.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        invoice.UpdatedAt = now;
        invoice.UpdatedBy = currentUserService.Username;

        dbContext.SalesInvoiceItems.RemoveRange(invoice.Items);
        invoice.Items.Clear();

        for (int i = 0; i < request.Items.Count; i++)
        {
            SaveSalesInvoiceItemRequest itemReq = request.Items[i];
            decimal qty = AccountingMath.RoundQuantity(itemReq.Quantity);
            decimal unitPrice = AccountingMath.RoundUnitPrice(itemReq.UnitPrice);
            decimal discountAmount = AccountingMath.RoundMoney(itemReq.DiscountAmount);
            decimal lineAmount = AccountingMath.CalculateLineAmount(qty, unitPrice, discountAmount);

            SalesInvoiceItem newItem = new(Guid.CreateVersion7(now.AddMilliseconds(i)))
            {
                SalesInvoiceId = invoice.Id,
                ProductId = itemReq.ProductId,
                Quantity = qty,
                UnitPrice = unitPrice,
                DiscountAmount = discountAmount,
                UnitCostSnapshot = 0m,
                TotalLineAmount = lineAmount,
                Notes = string.IsNullOrWhiteSpace(itemReq.Notes) ? null : itemReq.Notes.Trim()
            };
            invoice.Items.Add(newItem);
            dbContext.SalesInvoiceItems.Add(newItem);
        }

        return invoice;
    }

    private async Task<SalesInvoiceDetailDto> GetDetailInternalAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        var invoice = await dbContext.SalesInvoices
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.CustomerId,
                CustomerCode = x.Customer != null ? x.Customer.Code : string.Empty,
                CustomerName = x.Customer != null ? x.Customer.Name : string.Empty,
                CustomerPhone = x.Customer != null ? x.Customer.Phone : null,
                CustomerCurrentReceivable = x.Customer != null ? x.Customer.CurrentReceivable : 0m,
                x.InvoiceDate,
                x.RecipientName,
                x.DeliveryPhone,
                x.DeliveryAddress,
                x.SubTotal,
                x.Discount,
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
                        Specification = i.Product != null ? i.Product.Specification : null,
                        i.Quantity,
                        i.UnitPrice,
                        i.DiscountAmount,
                        i.TotalLineAmount,
                        UnitCostSnapshot = canViewCost ? i.UnitCostSnapshot : (decimal?)null,
                        i.Notes,
                        CurrentStock = i.Product != null ? i.Product.CurrentStock : 0m
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

        bool computeProfit = canViewCost && invoice.Status == InvoiceStatus.Completed;
        SalesInvoiceReturnDetail returnDetail =
            await SalesInvoiceProfitCalculator.LoadInvoiceReturnDetailAsync(
                dbContext, id, computeProfit, cancellationToken);
        decimal returnCreditAmount = returnDetail.ReturnCreditAmount;

        DebtTransaction? invoiceDebtTx = await dbContext.DebtTransactions
            .AsNoTracking()
            .Where(d => d.RefId == invoice.Id && d.RefType == DebtRefType.SalesInvoice)
            .FirstOrDefaultAsync(cancellationToken);

        bool isLedgerPosted = invoiceDebtTx is not null ||
            await dbContext.InventoryTransactions
                .AsNoTracking()
                .AnyAsync(t => t.RefId == invoice.Id && t.RefType == InventoryRefType.Sale, cancellationToken);

        decimal oldDebt;
        decimal newDebt;
        if (invoiceDebtTx is not null)
        {
            oldDebt = AccountingMath.RoundMoney(invoiceDebtTx.BalanceAfter - invoiceDebtTx.AmountChange);
            newDebt = invoice.CustomerCurrentReceivable;
        }
        else if (invoice.Status == InvoiceStatus.Draft)
        {
            oldDebt = invoice.CustomerCurrentReceivable;
            newDebt = AccountingMath.RoundMoney(oldDebt + invoice.TotalAmount - invoice.PaidAmount);
        }
        else
        {
            oldDebt = 0m;
            newDebt = AccountingMath.RoundMoney(Math.Max(0m, invoice.TotalAmount - invoice.PaidAmount - returnCreditAmount));
        }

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
            .Where(a => a.InvoiceId == id && a.InvoiceType == "SalesInvoice" && a.CashVoucher != null)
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

        List<SalesInvoicePaymentVoucherDto> paymentVouchers = directVouchers
            .Concat(allocatedVouchers)
            .GroupBy(v => v.Id)
            .Select(g => g.First())
            .OrderByDescending(v => v.VoucherDate)
            .ThenByDescending(v => v.CreatedAt)
            .Select(v => new SalesInvoicePaymentVoucherDto(
                v.Id,
                v.Code,
                v.VoucherType,
                v.PaymentMethod,
                v.PaymentMethod == PaymentMethod.Cash ? "Tiền mặt" : "Chuyển khoản",
                v.Amount,
                v.VoucherDate,
                v.Status,
                v.Description))
            .ToList();

        SalesInvoiceProfitResult? profitResult = computeProfit
            ? SalesInvoiceProfitCalculator.ComputeDetailProfit(
                invoice.Discount,
                invoice.TotalAmount,
                invoice.Items
                    .Select(i => new SalesInvoiceProfitLineInput(
                        i.Id, i.ProductId, i.Quantity, i.TotalLineAmount, i.UnitCostSnapshot))
                    .ToList(),
                returnDetail.ReturnedRevenue,
                returnDetail.Items)
            : null;

        List<SalesInvoiceItemDetailDto> items = invoice.Items.Select((i, idx) =>
        {
            decimal? lineProfit = profitResult?.LineProfits[idx];

            return new SalesInvoiceItemDetailDto(
                i.Id,
                i.ProductId,
                i.ProductSku,
                i.ProductName,
                i.UnitName,
                i.Specification,
                i.Quantity,
                i.UnitPrice,
                i.DiscountAmount,
                i.TotalLineAmount,
                canViewCost ? i.UnitCostSnapshot : null,
                lineProfit,
                i.Notes,
                i.CurrentStock);
        }).ToList();

        decimal? invoiceProfit = profitResult?.InvoiceProfit;

        return new SalesInvoiceDetailDto(
            invoice.Id,
            invoice.Code,
            invoice.CustomerId,
            invoice.CustomerCode,
            invoice.CustomerName,
            invoice.CustomerPhone,
            invoice.InvoiceDate,
            invoice.RecipientName,
            invoice.DeliveryPhone,
            invoice.DeliveryAddress,
            invoice.SubTotal,
            invoice.Discount,
            invoice.TotalAmount,
            invoice.PaidAmount,
            oldDebt,
            newDebt,
            invoice.Status,
            invoiceProfit,
            invoice.Notes,
            invoice.CancelReason,
            invoice.CancelledAt,
            invoice.CancelledBy,
            invoice.CreatedAt,
            invoice.CreatedBy,
            items,
            paymentVouchers,
            returnCreditAmount,
            isLedgerPosted);
    }

    private async Task<string> GenerateNextInvoiceCodeAsync(DateTimeOffset invoiceDate, CancellationToken cancellationToken)
    {
        DateTimeOffset vnDate = invoiceDate.ToOffset(TimeSpan.FromHours(7));
        string periodPrefix = $"HD-{vnDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private async Task<string> GenerateNextReceiptVoucherCodeAsync(DateTimeOffset voucherDate, CancellationToken cancellationToken)
    {
        DateTimeOffset vnDate = voucherDate.ToOffset(TimeSpan.FromHours(7));
        string periodPrefix = $"PT-{vnDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private Task EnsurePeriodUnlockedAsync(DateTimeOffset docDate, CancellationToken cancellationToken) =>
        periodLockService.EnsureTransactionDateOpenAsync(docDate, "lập/sửa/hủy hóa đơn bán hàng", cancellationToken);

    private sealed record PreparedSalesData(
        Partner Customer,
        decimal SubTotal,
        decimal Discount,
        decimal TotalAmount,
        decimal PaidAmount);

    private sealed record SalesCommitOutcome(
        IReadOnlyList<ProductStockDto> UpdatedStocks,
        SalesInvoiceCreatedEventDto CreatedEvent);
}
