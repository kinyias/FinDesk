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

public sealed record SalesReturnFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    Guid? CustomerId = null,
    Guid? SalesInvoiceId = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

public sealed record SalesReturnSummaryDto(
    Guid Id,
    string Code,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    Guid SalesInvoiceId,
    string SalesInvoiceCode,
    DateTimeOffset ReturnDate,
    int ItemCount,
    decimal TotalQuantity,
    decimal TotalAmount,
    decimal RefundedAmount,
    InvoiceStatus Status,
    string? Notes,
    DateTimeOffset CreatedAt,
    string CreatedBy);

public sealed record SalesReturnListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<SalesReturnSummaryDto> Items);

public sealed record SalesReturnItemDetailDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    Guid? SalesInvoiceItemId,
    decimal Quantity,
    decimal UnitPrice,
    [property: CostSensitive] decimal? UnitCostSnapshot,
    decimal TotalLineAmount,
    string? Notes);

public sealed record SalesReturnDetailDto(
    Guid Id,
    string Code,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    Guid SalesInvoiceId,
    string SalesInvoiceCode,
    DateTimeOffset ReturnDate,
    decimal TotalAmount,
    decimal RefundedAmount,
    InvoiceStatus Status,
    string? Notes,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    IReadOnlyList<SalesReturnItemDetailDto> Items,
    IReadOnlyList<SalesInvoicePaymentVoucherDto> RefundVouchers);

public sealed record ReturnableSalesItemDto(
    Guid SalesInvoiceItemId,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    decimal CurrentStock,
    decimal SoldQuantity,
    decimal AlreadyReturnedQuantity,
    decimal RemainingQuantity,
    decimal NetReturnUnitPrice);

public sealed record ReturnableSalesInfoDto(
    Guid SalesInvoiceId,
    string SalesInvoiceCode,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    DateTimeOffset InvoiceDate,
    decimal CustomerCurrentReceivable,
    IReadOnlyList<ReturnableSalesItemDto> Items);

public sealed record CreateSalesReturnItemRequest(
    Guid ProductId,
    Guid? SalesInvoiceItemId,
    decimal Quantity,
    string? Notes = null);

public sealed record CreateSalesReturnRequest(
    Guid CustomerId,
    Guid SalesInvoiceId,
    DateTimeOffset ReturnDate,
    decimal RefundedAmount = 0m,
    PaymentMethod PaymentMethod = PaymentMethod.Cash,
    string? Notes = null,
    IReadOnlyList<CreateSalesReturnItemRequest> Items = null!);

public sealed record SalesReturnCompletionResult(
    SalesReturnDetailDto ReturnDocument,
    IReadOnlyList<ProductStockDto> UpdatedStocks);

public sealed class CreateSalesReturnItemRequestValidator : AbstractValidator<CreateSalesReturnItemRequest>
{
    public CreateSalesReturnItemRequestValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("Vui lòng chọn sản phẩm.");
        RuleFor(x => x.Quantity).GreaterThan(0m).WithMessage("Số lượng trả lại phải lớn hơn 0.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class CreateSalesReturnRequestValidator : AbstractValidator<CreateSalesReturnRequest>
{
    public CreateSalesReturnRequestValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("Vui lòng chọn khách hàng.");
        RuleFor(x => x.SalesInvoiceId).NotEmpty().WithMessage("Vui lòng chọn hóa đơn bán hàng gốc.");
        RuleFor(x => x.RefundedAmount).GreaterThanOrEqualTo(0m).WithMessage("Tiền hoàn khách không được âm.");
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.Items).NotEmpty().WithMessage("Phiếu khách trả hàng phải có ít nhất 1 mặt hàng.");
        RuleForEach(x => x.Items).SetValidator(new CreateSalesReturnItemRequestValidator());
    }
}

public interface ISalesReturnService
{
    Task<SalesReturnListResponse> GetListAsync(
        SalesReturnFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<SalesReturnDetailDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<ReturnableSalesInfoDto> GetReturnableFromSalesAsync(
        Guid salesInvoiceId,
        CancellationToken cancellationToken = default);

    Task<SalesReturnCompletionResult> CreateAsync(
        CreateSalesReturnRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductStockDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}

public sealed class SalesReturnService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IRecalculateCostEngine recalculateCostEngine,
    IPeriodLockService periodLockService,
    IValidator<CreateSalesReturnRequest> createValidator) : ISalesReturnService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SalesReturnListResponse> GetListAsync(
        SalesReturnFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 100);

        IQueryable<SalesReturn> query = dbContext.SalesReturns
            .AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.SalesInvoice);

        if (filter.FromDate.HasValue)
        {
            DateTimeOffset fromUtc = filter.FromDate.Value.ToUniversalTime();
            query = query.Where(x => x.ReturnDate >= fromUtc);
        }

        if (filter.ToDate.HasValue)
        {
            DateTimeOffset toUtc = filter.ToDate.Value.ToUniversalTime();
            query = query.Where(x => x.ReturnDate <= toUtc);
        }

        if (filter.CustomerId.HasValue)
        {
            query = query.Where(x => x.CustomerId == filter.CustomerId.Value);
        }

        if (filter.SalesInvoiceId.HasValue)
        {
            query = query.Where(x => x.SalesInvoiceId == filter.SalesInvoiceId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string codeUpper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);
            query = query.Where(x =>
                EF.Functions.Like(x.Code, $"%{codeUpper}%") ||
                (x.SalesInvoice != null && EF.Functions.Like(x.SalesInvoice.Code, $"%{codeUpper}%")) ||
                (x.Notes != null && EF.Functions.Like(x.Notes, $"%{raw}%")) ||
                (x.Customer != null &&
                    (EF.Functions.Like(x.Customer.Code, $"%{codeUpper}%") ||
                     EF.Functions.Like(x.Customer.NormalizedName, $"%{normalized}%"))));
        }

        int totalCount = await query.CountAsync(cancellationToken);

        List<SalesReturnSummaryDto> items = await query
            .OrderByDescending(x => x.ReturnDate)
            .ThenByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new SalesReturnSummaryDto(
                x.Id,
                x.Code,
                x.CustomerId,
                x.Customer != null ? x.Customer.Code : string.Empty,
                x.Customer != null ? x.Customer.Name : string.Empty,
                x.SalesInvoiceId,
                x.SalesInvoice != null ? x.SalesInvoice.Code : string.Empty,
                x.ReturnDate,
                x.Items.Count,
                x.Items.Sum(i => i.Quantity),
                x.TotalAmount,
                x.RefundedAmount,
                x.Status,
                x.Notes,
                x.CreatedAt,
                x.CreatedBy))
            .ToListAsync(cancellationToken);

        return new SalesReturnListResponse(totalCount, page, pageSize, items);
    }

    public Task<SalesReturnDetailDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        GetDetailInternalAsync(id, cancellationToken);

    public async Task<ReturnableSalesInfoDto> GetReturnableFromSalesAsync(
        Guid salesInvoiceId,
        CancellationToken cancellationToken = default)
    {
        SalesInvoice invoice = await dbContext.SalesInvoices
            .AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Items)
                .ThenInclude(i => i.Product)
                    .ThenInclude(p => p!.Unit)
            .FirstOrDefaultAsync(x => x.Id == salesInvoiceId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{salesInvoiceId}'.");

        if (invoice.Status != InvoiceStatus.Completed)
        {
            throw new BusinessRuleException("Chỉ hỗ trợ trả hàng từ hóa đơn bán hàng đã Hoàn thành.");
        }

        List<SalesReturnItem> returnedItems = await dbContext.SalesReturnItems
            .AsNoTracking()
            .Where(ri => ri.SalesReturn != null &&
                         ri.SalesReturn.SalesInvoiceId == salesInvoiceId &&
                         ri.SalesReturn.Status == InvoiceStatus.Completed)
            .ToListAsync(cancellationToken);

        Dictionary<Guid, decimal> returnedByLineId = returnedItems
            .Where(ri => ri.SalesInvoiceItemId.HasValue)
            .GroupBy(ri => ri.SalesInvoiceItemId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        List<SalesInvoiceItem> orderedInvoiceItems = invoice.Items
            .OrderBy(i => i.Id)
            .ToList();

        IReadOnlyList<decimal> allocatedDiscounts = AccountingMath.AllocateProportionally(
            invoice.Discount,
            orderedInvoiceItems.Select(i => i.TotalLineAmount).ToList(),
            AccountingMath.MoneyScale);

        List<ReturnableSalesItemDto> items = orderedInvoiceItems
            .Select((i, idx) =>
            {
                decimal alreadyReturned = returnedByLineId.GetValueOrDefault(i.Id, 0m);
                decimal remaining = Math.Max(0m, AccountingMath.RoundQuantity(i.Quantity - alreadyReturned));
                decimal effectiveLineNet = Math.Max(0m, AccountingMath.RoundMoney(i.TotalLineAmount - allocatedDiscounts[idx]));
                decimal netUnitPrice = i.Quantity > 0m
                    ? AccountingMath.RoundUnitPrice(effectiveLineNet / i.Quantity)
                    : i.UnitPrice;

                return new ReturnableSalesItemDto(
                    i.Id,
                    i.ProductId,
                    i.Product?.Sku ?? string.Empty,
                    i.Product?.Name ?? string.Empty,
                    i.Product?.Unit?.Name ?? string.Empty,
                    i.Product?.CurrentStock ?? 0m,
                    i.Quantity,
                    alreadyReturned,
                    remaining,
                    netUnitPrice);
            })
            .ToList();

        return new ReturnableSalesInfoDto(
            invoice.Id,
            invoice.Code,
            invoice.CustomerId,
            invoice.Customer?.Code ?? string.Empty,
            invoice.Customer?.Name ?? string.Empty,
            invoice.InvoiceDate,
            invoice.Customer?.CurrentReceivable ?? 0m,
            items);
    }

    public async Task<SalesReturnCompletionResult> CreateAsync(
        CreateSalesReturnRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.ReturnDate, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;
        DateTimeOffset returnDateUtc = request.ReturnDate.ToUniversalTime();

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            List<Guid> orderedProductIds = request.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            await dbContext.LockPartnersForUpdateAsync([request.CustomerId], cancellationToken);

            Partner customer = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == request.CustomerId, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy khách hàng với ID '{request.CustomerId}'.");

            SalesInvoice sourceInvoice = await dbContext.SalesInvoices
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == request.SalesInvoiceId, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng gốc với ID '{request.SalesInvoiceId}'.");

            if (sourceInvoice.Status != InvoiceStatus.Completed)
            {
                throw new BusinessRuleException("Chỉ được lập phiếu trả hàng cho hóa đơn đã Hoàn thành.");
            }

            if (sourceInvoice.CustomerId != customer.Id)
            {
                throw new BusinessRuleException("Khách hàng không khớp với hóa đơn bán hàng gốc.");
            }

            if (returnDateUtc < sourceInvoice.InvoiceDate.ToUniversalTime())
            {
                throw new BusinessRuleException("Ngày khách trả hàng không được trước ngày lập hóa đơn bán hàng gốc.");
            }

            Dictionary<Guid, Product> productMap = await dbContext.Products
                .Where(p => orderedProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);

            if (productMap.Count != orderedProductIds.Count)
            {
                throw new NotFoundException("Một hoặc nhiều sản phẩm trả lại không tồn tại.");
            }

            List<SalesReturnItem> priorReturnItems = await dbContext.SalesReturnItems
                .AsNoTracking()
                .Where(ri => ri.SalesReturn != null &&
                             ri.SalesReturn.SalesInvoiceId == sourceInvoice.Id &&
                             ri.SalesReturn.Status == InvoiceStatus.Completed &&
                             ri.SalesInvoiceItemId.HasValue)
                .ToListAsync(cancellationToken);

            Dictionary<Guid, decimal> alreadyReturnedByLineId = priorReturnItems
                .GroupBy(ri => ri.SalesInvoiceItemId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

            Dictionary<Guid, decimal> alreadyReturnedAmountByLineId = priorReturnItems
                .GroupBy(ri => ri.SalesInvoiceItemId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalLineAmount));

            Dictionary<Guid, DateTimeOffset> latestDateByProduct = await dbContext
                .GetLatestInventoryTransactionDatesAsync(orderedProductIds, cancellationToken);

            List<Guid> backdatedProductIds = orderedProductIds
                .Where(pid => latestDateByProduct.TryGetValue(pid, out DateTimeOffset maxDate) && returnDateUtc < maxDate)
                .ToList();

            List<SalesInvoiceItem> orderedSourceItems = sourceInvoice.Items
                .OrderBy(i => i.Id)
                .ToList();

            IReadOnlyList<decimal> allocatedDiscounts = AccountingMath.AllocateProportionally(
                sourceInvoice.Discount,
                orderedSourceItems.Select(i => i.TotalLineAmount).ToList(),
                AccountingMath.MoneyScale);

            Dictionary<Guid, decimal> netLineTotalById = orderedSourceItems
                .Select((item, idx) => new
                {
                    item.Id,
                    NetTotal = Math.Max(0m, AccountingMath.RoundMoney(item.TotalLineAmount - allocatedDiscounts[idx]))
                })
                .ToDictionary(x => x.Id, x => x.NetTotal);

            string code = await GenerateNextReturnCodeAsync(request.ReturnDate, cancellationToken);
            SalesReturn returnDoc = new()
            {
                Code = code,
                CustomerId = customer.Id,
                SalesInvoiceId = sourceInvoice.Id,
                ReturnDate = returnDateUtc,
                Status = InvoiceStatus.Completed,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                CreatedAt = now,
                CreatedBy = actor
            };

            Dictionary<Guid, decimal> pendingByLineId = new();
            Dictionary<Guid, decimal> pendingAmountByLineId = new();
            decimal totalReturnAmount = 0m;
            int returnLineIndex = 0;

            foreach (CreateSalesReturnItemRequest reqItem in request.Items)
            {
                Product product = productMap[reqItem.ProductId];
                decimal qty = AccountingMath.RoundQuantity(reqItem.Quantity);

                SalesInvoiceItem? matchedLine = reqItem.SalesInvoiceItemId.HasValue
                    ? sourceInvoice.Items.FirstOrDefault(i => i.Id == reqItem.SalesInvoiceItemId.Value && i.ProductId == reqItem.ProductId)
                    : sourceInvoice.Items.FirstOrDefault(i => i.ProductId == reqItem.ProductId);

                if (matchedLine is null)
                {
                    throw new BusinessRuleException(
                        $"Sản phẩm '{product.Sku}' không thuộc hóa đơn {sourceInvoice.Code}.",
                        "PRODUCT_NOT_IN_SALES_INVOICE");
                }

                decimal prior = alreadyReturnedByLineId.GetValueOrDefault(matchedLine.Id, 0m);
                decimal batch = pendingByLineId.GetValueOrDefault(matchedLine.Id, 0m);
                decimal totalAfter = AccountingMath.RoundQuantity(prior + batch + qty);

                if (totalAfter > matchedLine.Quantity)
                {
                    decimal remaining = Math.Max(0m, AccountingMath.RoundQuantity(matchedLine.Quantity - prior - batch));
                    throw new BusinessRuleException(
                        $"Số lượng trả của '{product.Sku}' ({qty:0.####}) vượt quá số lượng đã mua còn lại trên {sourceInvoice.Code} (còn {remaining:0.####}).",
                        "RETURN_EXCEEDS_SOLD");
                }

                pendingByLineId[matchedLine.Id] = AccountingMath.RoundQuantity(batch + qty);

                decimal effectiveLineNet = netLineTotalById.GetValueOrDefault(matchedLine.Id, matchedLine.TotalLineAmount);
                decimal priorAmount = alreadyReturnedAmountByLineId.GetValueOrDefault(matchedLine.Id, 0m);
                decimal batchAmount = pendingAmountByLineId.GetValueOrDefault(matchedLine.Id, 0m);
                decimal remainingLineAmount = Math.Max(0m, AccountingMath.RoundMoney(effectiveLineNet - priorAmount - batchAmount));

                decimal netReturnUnitPrice;
                decimal lineReturnAmount;
                if (totalAfter == matchedLine.Quantity)
                {
                    lineReturnAmount = remainingLineAmount;
                    netReturnUnitPrice = qty > 0m
                        ? AccountingMath.RoundUnitPrice(lineReturnAmount / qty)
                        : matchedLine.UnitPrice;
                }
                else
                {
                    netReturnUnitPrice = matchedLine.Quantity > 0m
                        ? AccountingMath.RoundUnitPrice(effectiveLineNet / matchedLine.Quantity)
                        : matchedLine.UnitPrice;
                    lineReturnAmount = Math.Min(remainingLineAmount, AccountingMath.RoundMoney(qty * netReturnUnitPrice));
                }

                pendingAmountByLineId[matchedLine.Id] = AccountingMath.RoundMoney(batchAmount + lineReturnAmount);
                totalReturnAmount = AccountingMath.RoundMoney(totalReturnAmount + lineReturnAmount);

                // Nhập lại kho theo đúng giá vốn (UnitCostSnapshot) đã chụp của hóa đơn bán gốc (P4-S6-02)
                decimal returnUnitCost = matchedLine.UnitCostSnapshot;
                decimal costRestored = AccountingMath.RoundMoney(qty * returnUnitCost);

                decimal newAvgCost = MovingAverageCostCalculator.CalculateMovingAverageCost(
                    product.CurrentStock,
                    product.CurrentAvgCost,
                    qty,
                    returnUnitCost);
                decimal newStock = AccountingMath.RoundQuantity(product.CurrentStock + qty);

                returnDoc.Items.Add(new SalesReturnItem
                {
                    SalesReturnId = returnDoc.Id,
                    ProductId = product.Id,
                    SalesInvoiceItemId = matchedLine.Id,
                    Quantity = qty,
                    UnitPrice = netReturnUnitPrice,
                    UnitCostSnapshot = returnUnitCost,
                    TotalLineAmount = lineReturnAmount,
                    Notes = string.IsNullOrWhiteSpace(reqItem.Notes) ? null : reqItem.Notes.Trim()
                });

                dbContext.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = product.Id,
                    TransactionDate = returnDateUtc,
                    RefType = InventoryRefType.SalesReturn,
                    RefId = returnDoc.Id,
                    RefCode = returnDoc.Code,
                    QtyChange = qty,
                    UnitCost = returnUnitCost,
                    TotalCostChange = costRestored,
                    BalanceQtyAfter = newStock,
                    AvgCostAfter = newAvgCost,
                    Notes = $"Khách trả hàng bán {returnDoc.Code} (hóa đơn {sourceInvoice.Code})",
                    IsVoided = false,
                    CreatedAt = now.AddTicks((returnLineIndex++) * 10L),
                    CreatedBy = actor
                });

                product.CurrentStock = newStock;
                product.CurrentAvgCost = newAvgCost;
                product.UpdatedAt = now;
                product.UpdatedBy = actor;
            }

            decimal refundedAmount = AccountingMath.RoundMoney(request.RefundedAmount);
            if (refundedAmount > totalReturnAmount)
            {
                throw new BusinessRuleException(
                    "Số tiền chi hoàn trả khách hàng không được lớn hơn tổng giá trị hàng trả lại.",
                    "REFUND_EXCEEDS_RETURN_TOTAL");
            }

            returnDoc.TotalAmount = totalReturnAmount;
            returnDoc.RefundedAmount = refundedAmount;
            dbContext.SalesReturns.Add(returnDoc);

            if (backdatedProductIds.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await recalculateCostEngine.RecalculateProductsInTransactionAsync(
                    backdatedProductIds,
                    returnDateUtc,
                    cancellationToken);
            }

            // Giảm công nợ phải thu khách hàng (-TotalAmount)
            decimal receivableAfterReturn = AccountingMath.RoundMoney(customer.CurrentReceivable - totalReturnAmount);
            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = customer.Id,
                DebtType = DebtType.Receivable,
                TransactionDate = returnDateUtc,
                RefType = DebtRefType.SalesReturn,
                RefId = returnDoc.Id,
                RefCode = returnDoc.Code,
                AmountChange = -totalReturnAmount,
                BalanceAfter = receivableAfterReturn,
                Notes = $"Giảm nợ khách hàng theo phiếu trả hàng bán {returnDoc.Code}",
                CreatedAt = now,
                CreatedBy = actor
            });

            decimal finalReceivable = receivableAfterReturn;
            if (refundedAmount > 0m)
            {
                string voucherCode = await GenerateNextPaymentVoucherCodeAsync(request.ReturnDate, cancellationToken);
                CashVoucher refundVoucher = new()
                {
                    Code = voucherCode,
                    VoucherType = VoucherType.Payment,
                    Category = VoucherCategory.SalesRefund,
                    PartnerId = customer.Id,
                    ReferenceInvoiceId = returnDoc.Id,
                    ReferenceInvoiceCode = returnDoc.Code,
                    Amount = refundedAmount,
                    PaymentMethod = request.PaymentMethod,
                    VoucherDate = returnDateUtc,
                    Description = $"Chi tiền hoàn khách cho phiếu trả hàng bán {returnDoc.Code}",
                    Status = InvoiceStatus.Completed,
                    CreatedAt = now,
                    CreatedBy = actor
                };
                dbContext.CashVouchers.Add(refundVoucher);

                finalReceivable = AccountingMath.RoundMoney(receivableAfterReturn + refundedAmount);
                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = customer.Id,
                    DebtType = DebtType.Receivable,
                    TransactionDate = returnDateUtc,
                    RefType = DebtRefType.CashVoucher,
                    RefId = refundVoucher.Id,
                    RefCode = refundVoucher.Code,
                    AmountChange = refundedAmount,
                    BalanceAfter = finalReceivable,
                    Notes = $"Chi hoàn tiền khách trả hàng {returnDoc.Code} ({refundVoucher.Code})",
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
                EntityName = nameof(SalesReturn),
                EntityId = returnDoc.Id.ToString(),
                Action = "Create",
                AfterJson = JsonSerializer.Serialize(new
                {
                    returnDoc.Code,
                    returnDoc.CustomerId,
                    returnDoc.SalesInvoiceId,
                    returnDoc.TotalAmount,
                    returnDoc.RefundedAmount
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            SalesReturnDetailDto detail = await GetDetailInternalAsync(returnDoc.Id, cancellationToken);
            List<ProductStockDto> updatedStocks = orderedProductIds
                .Select(pid => productMap[pid])
                .Select(p => new ProductStockDto(p.Id, p.Sku, p.Name, p.CurrentStock))
                .ToList();

            return new SalesReturnCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<ProductStockDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (currentUserService.Role is not (UserRole.Admin or UserRole.Accountant))
        {
            throw new ForbiddenException("Chỉ Quản trị viên (Admin) hoặc Kế toán mới được phép xóa phiếu trả hàng bán.");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            SalesReturn returnDoc = await dbContext.SalesReturns
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu trả hàng bán với ID '{id}'.");

            await periodLockService.EnsureTransactionDateOpenAsync(returnDoc.ReturnDate, "xóa phiếu trả hàng bán", cancellationToken);
            await periodLockService.EnsureTransactionDateOpenAsync(now, "xóa phiếu trả hàng bán", cancellationToken);

            List<Guid> orderedProductIds = returnDoc.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            if (orderedProductIds.Count > 0)
            {
                await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            }
            await dbContext.LockPartnersForUpdateAsync([returnDoc.CustomerId], cancellationToken);

            Partner? customer = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == returnDoc.CustomerId, cancellationToken);

            List<CashVoucher> linkedVouchers = await dbContext.CashVouchers
                .Where(v => v.ReferenceInvoiceId == returnDoc.Id)
                .ToListAsync(cancellationToken);

            foreach (CashVoucher linkedVoucher in linkedVouchers)
            {
                await periodLockService.EnsureTransactionDateOpenAsync(
                    linkedVoucher.VoucherDate,
                    $"xóa phiếu chi hoàn tiền {linkedVoucher.Code} gắn phiếu trả hàng bán",
                    cancellationToken);
            }

            List<Guid> linkedVoucherIds = linkedVouchers.Select(v => v.Id).ToList();

            List<InventoryTransaction> removedInvTxs = await dbContext.InventoryTransactions
                .Where(t => t.RefId == returnDoc.Id && t.RefType == InventoryRefType.SalesReturn)
                .ToListAsync(cancellationToken);

            DateTimeOffset minInvDate = removedInvTxs.Count > 0
                ? removedInvTxs.Select(t => t.TransactionDate.ToUniversalTime()).Append(returnDoc.ReturnDate.ToUniversalTime()).Min()
                : returnDoc.ReturnDate.ToUniversalTime();

            if (removedInvTxs.Count > 0)
            {
                dbContext.InventoryTransactions.RemoveRange(removedInvTxs);
            }

            List<DebtTransaction> removedDebtTxs = await dbContext.DebtTransactions
                .Where(d =>
                    (d.RefId == returnDoc.Id && d.RefType == DebtRefType.SalesReturn) ||
                    (linkedVoucherIds.Contains(d.RefId) &&
                     (d.RefType == DebtRefType.CashVoucher || d.RefType == DebtRefType.Adjustment)))
                .ToListAsync(cancellationToken);

            DateTimeOffset minDebtDate = removedDebtTxs.Count > 0
                ? removedDebtTxs.Min(d => d.TransactionDate.ToUniversalTime())
                : returnDoc.ReturnDate.ToUniversalTime();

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

            dbContext.SalesReturns.Remove(returnDoc);
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(SalesReturn),
                EntityId = returnDoc.Id.ToString(),
                Action = "Delete",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    returnDoc.Code,
                    returnDoc.CustomerId,
                    returnDoc.SalesInvoiceId,
                    returnDoc.ReturnDate,
                    returnDoc.TotalAmount,
                    returnDoc.RefundedAmount,
                    PreviousStatus = returnDoc.Status.ToString(),
                    DeletedRefundVoucherCodes = linkedVouchers.Select(v => v.Code).ToList()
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

    private async Task<SalesReturnDetailDto> GetDetailInternalAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        var doc = await dbContext.SalesReturns
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.CustomerId,
                CustomerCode = x.Customer != null ? x.Customer.Code : string.Empty,
                CustomerName = x.Customer != null ? x.Customer.Name : string.Empty,
                x.SalesInvoiceId,
                SalesInvoiceCode = x.SalesInvoice != null ? x.SalesInvoice.Code : string.Empty,
                x.ReturnDate,
                x.TotalAmount,
                x.RefundedAmount,
                x.Status,
                x.Notes,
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
                        i.SalesInvoiceItemId,
                        i.Quantity,
                        i.UnitPrice,
                        UnitCostSnapshot = canViewCost ? i.UnitCostSnapshot : (decimal?)null,
                        i.TotalLineAmount,
                        i.Notes
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phiếu khách trả hàng với ID '{id}'.");

        List<SalesInvoicePaymentVoucherDto> refundVouchers = await dbContext.CashVouchers
            .AsNoTracking()
            .Where(v => v.ReferenceInvoiceId == id)
            .OrderByDescending(v => v.VoucherDate)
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
            .ToListAsync(cancellationToken);

        return new SalesReturnDetailDto(
            doc.Id,
            doc.Code,
            doc.CustomerId,
            doc.CustomerCode,
            doc.CustomerName,
            doc.SalesInvoiceId,
            doc.SalesInvoiceCode,
            doc.ReturnDate,
            doc.TotalAmount,
            doc.RefundedAmount,
            doc.Status,
            doc.Notes,
            doc.CreatedAt,
            doc.CreatedBy,
            doc.Items.Select(i => new SalesReturnItemDetailDto(
                i.Id,
                i.ProductId,
                i.ProductSku,
                i.ProductName,
                i.UnitName,
                i.SalesInvoiceItemId,
                i.Quantity,
                i.UnitPrice,
                canViewCost ? i.UnitCostSnapshot : null,
                i.TotalLineAmount,
                i.Notes)).ToList(),
            refundVouchers);
    }

    private async Task<string> GenerateNextReturnCodeAsync(DateTimeOffset returnDate, CancellationToken cancellationToken)
    {
        DateTimeOffset vnDate = returnDate.ToOffset(TimeSpan.FromHours(7));
        string periodPrefix = $"THB-{vnDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private async Task<string> GenerateNextPaymentVoucherCodeAsync(DateTimeOffset voucherDate, CancellationToken cancellationToken)
    {
        DateTimeOffset vnDate = voucherDate.ToOffset(TimeSpan.FromHours(7));
        string periodPrefix = $"PC-{vnDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private Task EnsurePeriodUnlockedAsync(DateTimeOffset docDate, CancellationToken cancellationToken) =>
        periodLockService.EnsureTransactionDateOpenAsync(docDate, "lập phiếu trả hàng bán", cancellationToken);
}
