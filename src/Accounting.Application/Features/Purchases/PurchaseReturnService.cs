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

public sealed record PurchaseReturnFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    Guid? SupplierId = null,
    Guid? PurchaseInvoiceId = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

public sealed record PurchaseReturnSummaryDto(
    Guid Id,
    string Code,
    Guid SupplierId,
    string SupplierCode,
    string SupplierName,
    Guid? PurchaseInvoiceId,
    string? PurchaseInvoiceCode,
    DateTimeOffset ReturnDate,
    int ItemCount,
    decimal TotalQuantity,
    [property: CostSensitive] decimal? TotalAmount,
    [property: CostSensitive] decimal? RefundedAmount,
    InvoiceStatus Status,
    string? Notes,
    DateTimeOffset CreatedAt,
    string CreatedBy);

public sealed record PurchaseReturnListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<PurchaseReturnSummaryDto> Items);

public sealed record PurchaseReturnItemDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    Guid? PurchaseInvoiceItemId,
    decimal Quantity,
    [property: CostSensitive] decimal? ReturnUnitCost,
    [property: CostSensitive] decimal? TotalLineAmount,
    string? Notes);

public sealed record PurchaseReturnDetailDto(
    Guid Id,
    string Code,
    Guid SupplierId,
    string SupplierCode,
    string SupplierName,
    Guid? PurchaseInvoiceId,
    string? PurchaseInvoiceCode,
    DateTimeOffset ReturnDate,
    [property: CostSensitive] decimal? TotalAmount,
    [property: CostSensitive] decimal? RefundedAmount,
    InvoiceStatus Status,
    string? Notes,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    IReadOnlyList<PurchaseReturnItemDto> Items,
    IReadOnlyList<PurchaseInvoicePaymentVoucherDto> RefundVouchers);

public sealed record ReturnablePurchaseItemDto(
    Guid PurchaseInvoiceItemId,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    decimal CurrentStock,
    decimal PurchasedQuantity,
    decimal AlreadyReturnedQuantity,
    decimal RemainingQuantity,
    [property: CostSensitive] decimal? NetUnitCost);

public sealed record ReturnablePurchaseInfoDto(
    Guid PurchaseInvoiceId,
    string PurchaseInvoiceCode,
    Guid SupplierId,
    string SupplierCode,
    string SupplierName,
    DateTimeOffset InvoiceDate,
    [property: CostSensitive] decimal? SupplierCurrentPayable,
    IReadOnlyList<ReturnablePurchaseItemDto> Items);

public sealed record CreatePurchaseReturnItemRequest(
    Guid ProductId,
    Guid? PurchaseInvoiceItemId,
    decimal Quantity,
    decimal? ReturnUnitCost = null,
    string? Notes = null);

public sealed record CreatePurchaseReturnRequest(
    Guid SupplierId,
    Guid? PurchaseInvoiceId,
    DateTimeOffset ReturnDate,
    decimal RefundedAmount = 0m,
    PaymentMethod PaymentMethod = PaymentMethod.Cash,
    string? Notes = null,
    IReadOnlyList<CreatePurchaseReturnItemRequest> Items = null!);

public sealed record PurchaseReturnCompletionResult(
    PurchaseReturnDetailDto ReturnDocument,
    IReadOnlyList<PurchaseStockUpdateDto> UpdatedStocks);

public sealed class CreatePurchaseReturnItemRequestValidator : AbstractValidator<CreatePurchaseReturnItemRequest>
{
    public CreatePurchaseReturnItemRequestValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("Vui lòng chọn sản phẩm.");
        RuleFor(x => x.Quantity).GreaterThan(0m).WithMessage("Số lượng trả lại phải lớn hơn 0.");
        RuleFor(x => x.ReturnUnitCost)
            .GreaterThanOrEqualTo(0m)
            .When(x => x.ReturnUnitCost.HasValue)
            .WithMessage("Đơn giá trả lại không được âm.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class CreatePurchaseReturnRequestValidator : AbstractValidator<CreatePurchaseReturnRequest>
{
    public CreatePurchaseReturnRequestValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty().WithMessage("Vui lòng chọn nhà cung cấp.");
        RuleFor(x => x.RefundedAmount).GreaterThanOrEqualTo(0m).WithMessage("Tiền NCC hoàn lại không được âm.");
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Phiếu trả hàng nhập phải có ít nhất 1 mặt hàng.");
        RuleForEach(x => x.Items).SetValidator(new CreatePurchaseReturnItemRequestValidator());
    }
}

public interface IPurchaseReturnService
{
    Task<PurchaseReturnListResponse> GetListAsync(
        PurchaseReturnFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<PurchaseReturnDetailDto> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<ReturnablePurchaseInfoDto> GetReturnableFromPurchaseAsync(
        Guid purchaseInvoiceId,
        CancellationToken cancellationToken = default);

    Task<PurchaseReturnCompletionResult> CreateAsync(
        CreatePurchaseReturnRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseStockUpdateDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}

public sealed class PurchaseReturnService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IRecalculateCostEngine recalculateCostEngine,
    IPeriodLockService periodLockService,
    IValidator<CreatePurchaseReturnRequest> createValidator) : IPurchaseReturnService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PurchaseReturnListResponse> GetListAsync(
        PurchaseReturnFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;
        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 100);

        IQueryable<PurchaseReturn> query = dbContext.PurchaseReturns
            .AsNoTracking()
            .Include(x => x.Supplier)
            .Include(x => x.PurchaseInvoice);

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

        if (filter.SupplierId.HasValue)
        {
            query = query.Where(x => x.SupplierId == filter.SupplierId.Value);
        }

        if (filter.PurchaseInvoiceId.HasValue)
        {
            query = query.Where(x => x.PurchaseInvoiceId == filter.PurchaseInvoiceId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string raw = filter.Search.Trim();
            string codeUpper = raw.ToUpperInvariant();
            string normalized = VietnameseTextNormalizer.Normalize(raw);
            query = query.Where(x =>
                EF.Functions.Like(x.Code, $"%{codeUpper}%") ||
                (x.PurchaseInvoice != null && EF.Functions.Like(x.PurchaseInvoice.Code, $"%{codeUpper}%")) ||
                (x.Notes != null && EF.Functions.Like(x.Notes, $"%{raw}%")) ||
                (x.Supplier != null &&
                    (EF.Functions.Like(x.Supplier.Code, $"%{codeUpper}%") ||
                     EF.Functions.Like(x.Supplier.NormalizedName, $"%{normalized}%"))));
        }

        int totalCount = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(x => x.ReturnDate)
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
                x.PurchaseInvoiceId,
                PurchaseInvoiceCode = x.PurchaseInvoice != null ? x.PurchaseInvoice.Code : null,
                x.ReturnDate,
                ItemCount = x.Items.Count,
                TotalQuantity = x.Items.Sum(i => i.Quantity),
                x.TotalAmount,
                x.RefundedAmount,
                x.Status,
                x.Notes,
                x.CreatedAt,
                x.CreatedBy
            })
            .ToListAsync(cancellationToken);

        List<PurchaseReturnSummaryDto> items = rows
            .Select(r => new PurchaseReturnSummaryDto(
                r.Id,
                r.Code,
                r.SupplierId,
                r.SupplierCode,
                r.SupplierName,
                r.PurchaseInvoiceId,
                r.PurchaseInvoiceCode,
                r.ReturnDate,
                r.ItemCount,
                r.TotalQuantity,
                canViewCost ? r.TotalAmount : null,
                canViewCost ? r.RefundedAmount : null,
                r.Status,
                r.Notes,
                r.CreatedAt,
                r.CreatedBy))
            .ToList();

        return new PurchaseReturnListResponse(totalCount, page, pageSize, items);
    }

    public Task<PurchaseReturnDetailDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        GetDetailInternalAsync(id, cancellationToken);

    public async Task<ReturnablePurchaseInfoDto> GetReturnableFromPurchaseAsync(
        Guid purchaseInvoiceId,
        CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        PurchaseInvoice invoice = await dbContext.PurchaseInvoices
            .AsNoTracking()
            .Include(x => x.Supplier)
            .Include(x => x.Items)
                .ThenInclude(i => i.Product)
                    .ThenInclude(p => p!.Unit)
            .FirstOrDefaultAsync(x => x.Id == purchaseInvoiceId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phiếu nhập hàng với ID '{purchaseInvoiceId}'.");

        if (invoice.Status != InvoiceStatus.Completed)
        {
            throw new BusinessRuleException("Chỉ được trả hàng từ phiếu nhập đã Hoàn thành.");
        }

        List<PurchaseReturnItem> returnedItems = await dbContext.PurchaseReturnItems
            .AsNoTracking()
            .Where(ri => ri.PurchaseReturn != null &&
                         ri.PurchaseReturn.PurchaseInvoiceId == purchaseInvoiceId &&
                         ri.PurchaseReturn.Status == InvoiceStatus.Completed)
            .ToListAsync(cancellationToken);

        Dictionary<Guid, decimal> returnedByLineId = returnedItems
            .Where(ri => ri.PurchaseInvoiceItemId.HasValue)
            .GroupBy(ri => ri.PurchaseInvoiceItemId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        List<ReturnablePurchaseItemDto> items = invoice.Items
            .OrderBy(i => i.Id)
            .Select(i =>
            {
                decimal alreadyReturned = returnedByLineId.GetValueOrDefault(i.Id, 0m);
                decimal remaining = Math.Max(0m, AccountingMath.RoundQuantity(i.Quantity - alreadyReturned));

                return new ReturnablePurchaseItemDto(
                    i.Id,
                    i.ProductId,
                    i.Product?.Sku ?? string.Empty,
                    i.Product?.Name ?? string.Empty,
                    i.Product?.Unit?.Name ?? string.Empty,
                    i.Product?.CurrentStock ?? 0m,
                    i.Quantity,
                    alreadyReturned,
                    remaining,
                    canViewCost ? i.NetUnitCost : null);
            })
            .ToList();

        return new ReturnablePurchaseInfoDto(
            invoice.Id,
            invoice.Code,
            invoice.SupplierId,
            invoice.Supplier?.Code ?? string.Empty,
            invoice.Supplier?.Name ?? string.Empty,
            invoice.InvoiceDate,
            canViewCost ? (invoice.Supplier?.CurrentPayable ?? 0m) : null,
            items);
    }

    public async Task<PurchaseReturnCompletionResult> CreateAsync(
        CreatePurchaseReturnRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);
        await EnsurePeriodUnlockedAsync(request.ReturnDate, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            List<Guid> orderedProductIds = request.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            await dbContext.LockPartnersForUpdateAsync([request.SupplierId], cancellationToken);

            Partner supplier = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == request.SupplierId, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy nhà cung cấp với ID '{request.SupplierId}'.");

            if (!supplier.IsActive || supplier.PartnerType is not (PartnerType.Supplier or PartnerType.Both))
            {
                throw new BusinessRuleException("Đối tác không phải nhà cung cấp hợp lệ hoặc đã ngừng hoạt động.");
            }

            Dictionary<Guid, Product> productMap = await dbContext.Products
                .Where(p => orderedProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);

            if (productMap.Count != orderedProductIds.Count)
            {
                throw new NotFoundException("Một hoặc nhiều sản phẩm cần trả hàng không tồn tại.");
            }

            PurchaseInvoice? sourceInvoice = null;
            Dictionary<Guid, decimal> alreadyReturnedByItemId = new();

            if (request.PurchaseInvoiceId.HasValue)
            {
                sourceInvoice = await dbContext.PurchaseInvoices
                    .Include(x => x.Items)
                    .FirstOrDefaultAsync(x => x.Id == request.PurchaseInvoiceId.Value, cancellationToken)
                    ?? throw new NotFoundException($"Không tìm thấy phiếu nhập gốc với ID '{request.PurchaseInvoiceId.Value}'.");

                if (sourceInvoice.Status != InvoiceStatus.Completed)
                {
                    throw new BusinessRuleException("Chỉ có thể trả hàng từ phiếu nhập đã Hoàn thành.");
                }

                if (sourceInvoice.SupplierId != supplier.Id)
                {
                    throw new BusinessRuleException("Nhà cung cấp không khớp với phiếu nhập hàng gốc.");
                }

                if (request.ReturnDate < sourceInvoice.InvoiceDate)
                {
                    throw new BusinessRuleException("Ngày trả hàng nhập không được trước ngày chứng từ của phiếu nhập gốc.");
                }

                alreadyReturnedByItemId = (await dbContext.PurchaseReturnItems
                    .AsNoTracking()
                    .Where(ri => ri.PurchaseReturn != null &&
                                 ri.PurchaseReturn.PurchaseInvoiceId == sourceInvoice.Id &&
                                 ri.PurchaseReturn.Status == InvoiceStatus.Completed &&
                                 ri.PurchaseInvoiceItemId.HasValue)
                    .ToListAsync(cancellationToken))
                    .GroupBy(ri => ri.PurchaseInvoiceItemId!.Value)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
            }

            string? allowNegRaw = await dbContext.SystemSettings
                .AsNoTracking()
                .Where(s => s.Key == "AllowNegativeStock")
                .Select(s => s.Value)
                .FirstOrDefaultAsync(cancellationToken);

            bool allowNegativeStock = string.Equals(allowNegRaw, "true", StringComparison.OrdinalIgnoreCase);

            // Kiểm tra giao dịch sau ReturnDate để kích hoạt RecalculateCostEngine nếu là trả hàng lùi ngày
            Dictionary<Guid, DateTimeOffset> latestDateByProduct = await dbContext
                .GetLatestInventoryTransactionDatesAsync(orderedProductIds, cancellationToken);

            List<Guid> backdatedProductIds = orderedProductIds
                .Where(pid => latestDateByProduct.TryGetValue(pid, out DateTimeOffset maxDate) && request.ReturnDate.ToUniversalTime() < maxDate)
                .ToList();

            string code = await GenerateNextReturnCodeAsync(request.ReturnDate, cancellationToken);
            PurchaseReturn returnDoc = new()
            {
                Code = code,
                SupplierId = supplier.Id,
                PurchaseInvoiceId = sourceInvoice?.Id,
                ReturnDate = request.ReturnDate,
                Status = InvoiceStatus.Completed,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                CreatedAt = now,
                CreatedBy = actor
            };

            Dictionary<Guid, decimal> pendingReturnQtyByLine = new();
            decimal totalReturnAmount = 0m;
            int returnLineIndex = 0;

            foreach (CreatePurchaseReturnItemRequest reqItem in request.Items)
            {
                Product product = productMap[reqItem.ProductId];
                decimal qty = AccountingMath.RoundQuantity(reqItem.Quantity);
                decimal returnUnitCost;
                Guid? sourceItemId = null;

                if (sourceInvoice is not null)
                {
                    PurchaseInvoiceItem? matchedLine = reqItem.PurchaseInvoiceItemId.HasValue
                        ? sourceInvoice.Items.FirstOrDefault(i => i.Id == reqItem.PurchaseInvoiceItemId.Value && i.ProductId == reqItem.ProductId)
                        : sourceInvoice.Items.FirstOrDefault(i => i.ProductId == reqItem.ProductId);

                    if (matchedLine is null)
                    {
                        throw new BusinessRuleException(
                            $"Sản phẩm '{product.Sku}' không thuộc phiếu nhập {sourceInvoice.Code}.",
                            "PRODUCT_NOT_IN_PURCHASE");
                    }

                    sourceItemId = matchedLine.Id;
                    decimal priorReturned = alreadyReturnedByItemId.GetValueOrDefault(matchedLine.Id, 0m);
                    decimal currentBatchReturned = pendingReturnQtyByLine.GetValueOrDefault(matchedLine.Id, 0m);
                    decimal totalAfter = AccountingMath.RoundQuantity(priorReturned + currentBatchReturned + qty);

                    if (totalAfter > matchedLine.Quantity)
                    {
                        decimal remaining = Math.Max(0m, AccountingMath.RoundQuantity(matchedLine.Quantity - priorReturned - currentBatchReturned));
                        throw new BusinessRuleException(
                            $"Số lượng trả của '{product.Sku}' ({qty:0.####}) vượt quá số lượng còn có thể trả từ {sourceInvoice.Code} (còn {remaining:0.####}).",
                            "RETURN_EXCEEDS_PURCHASED");
                    }

                    pendingReturnQtyByLine[matchedLine.Id] = AccountingMath.RoundQuantity(currentBatchReturned + qty);
                    // Trả hàng nhập luôn xuất trả theo đúng NetUnitCost của lô nhập gốc (P3-S5-05)
                    returnUnitCost = matchedLine.NetUnitCost;
                }
                else
                {
                    returnUnitCost = AccountingMath.RoundUnitPrice(reqItem.ReturnUnitCost ?? product.CurrentAvgCost);
                }

                decimal lineAmount = AccountingMath.RoundMoney(qty * returnUnitCost);
                totalReturnAmount = AccountingMath.RoundMoney(totalReturnAmount + lineAmount);

                decimal newQty = AccountingMath.RoundQuantity(product.CurrentStock - qty);
                if (!allowNegativeStock && !backdatedProductIds.Contains(product.Id) && newQty < 0m)
                {
                    throw new BusinessRuleException(
                        $"Tồn kho của '{product.Sku} — {product.Name}' hiện còn {product.CurrentStock:0.####}, không đủ để trả {qty:0.####}.",
                        "INSUFFICIENT_STOCK");
                }

                decimal totalCostChange = -lineAmount;
                decimal txUnitCost = returnUnitCost;
                decimal newAvgCost = product.CurrentAvgCost;
                if (product.CurrentStock > 0m)
                {
                    decimal runningPool = AccountingMath.RoundMoney(product.CurrentStock * product.CurrentAvgCost);
                    if (newQty == 0m)
                    {
                        totalCostChange = -runningPool;
                        txUnitCost = product.CurrentAvgCost;
                        newAvgCost = 0m;
                    }
                    else if (newQty > 0m)
                    {
                        decimal remainingPool = AccountingMath.RoundMoney(runningPool + totalCostChange);
                        if (remainingPool >= 0m)
                        {
                            newAvgCost = AccountingMath.RoundUnitPrice(remainingPool / newQty);
                        }
                        else
                        {
                            decimal targetPool = AccountingMath.RoundMoney(newQty * product.CurrentAvgCost);
                            totalCostChange = AccountingMath.RoundMoney(targetPool - runningPool);
                            txUnitCost = product.CurrentAvgCost;
                            newAvgCost = product.CurrentAvgCost;
                        }
                    }
                }

                returnDoc.Items.Add(new PurchaseReturnItem
                {
                    PurchaseReturnId = returnDoc.Id,
                    ProductId = product.Id,
                    PurchaseInvoiceItemId = sourceItemId,
                    Quantity = qty,
                    ReturnUnitCost = returnUnitCost,
                    TotalLineAmount = lineAmount,
                    Notes = string.IsNullOrWhiteSpace(reqItem.Notes) ? null : reqItem.Notes.Trim()
                });

                dbContext.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = product.Id,
                    TransactionDate = request.ReturnDate,
                    RefType = InventoryRefType.PurchaseReturn,
                    RefId = returnDoc.Id,
                    RefCode = returnDoc.Code,
                    QtyChange = -qty,
                    UnitCost = txUnitCost,
                    TotalCostChange = totalCostChange,
                    BalanceQtyAfter = newQty,
                    AvgCostAfter = newAvgCost,
                    Notes = sourceInvoice is not null
                        ? $"Trả hàng nhập {returnDoc.Code} (theo {sourceInvoice.Code})"
                        : $"Trả hàng nhập {returnDoc.Code} — {supplier.Name}",
                    IsVoided = false,
                    CreatedAt = now.AddTicks((returnLineIndex++) * 10L),
                    CreatedBy = actor
                });

                product.CurrentStock = newQty;
                product.CurrentAvgCost = newAvgCost;
                product.UpdatedAt = now;
                product.UpdatedBy = actor;
            }

            decimal refundedAmount = AccountingMath.RoundMoney(request.RefundedAmount);
            if (refundedAmount > totalReturnAmount)
            {
                throw new BusinessRuleException(
                    "Số tiền NCC hoàn trả lại không được lớn hơn tổng giá trị hàng trả lại.",
                    "REFUND_EXCEEDS_RETURN_TOTAL");
            }

            returnDoc.TotalAmount = totalReturnAmount;
            returnDoc.RefundedAmount = refundedAmount;
            dbContext.PurchaseReturns.Add(returnDoc);

            if (backdatedProductIds.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await recalculateCostEngine.RecalculateProductsInTransactionAsync(
                    backdatedProductIds,
                    request.ReturnDate,
                    cancellationToken);
            }

            // Giảm công nợ phải trả NCC (-TotalAmount)
            decimal payableAfterReturn = AccountingMath.RoundMoney(supplier.CurrentPayable - totalReturnAmount);
            dbContext.DebtTransactions.Add(new DebtTransaction
            {
                PartnerId = supplier.Id,
                DebtType = DebtType.Payable,
                TransactionDate = request.ReturnDate,
                RefType = DebtRefType.PurchaseReturn,
                RefId = returnDoc.Id,
                RefCode = returnDoc.Code,
                AmountChange = -totalReturnAmount,
                BalanceAfter = payableAfterReturn,
                Notes = $"Giảm công nợ NCC theo phiếu trả hàng nhập {returnDoc.Code}",
                CreatedAt = now,
                CreatedBy = actor
            });

            decimal finalPayable = payableAfterReturn;
            if (refundedAmount > 0m)
            {
                string receiptCode = await GenerateNextReceiptVoucherCodeAsync(request.ReturnDate, cancellationToken);
                CashVoucher refundVoucher = new()
                {
                    Code = receiptCode,
                    VoucherType = VoucherType.Receipt,
                    Category = VoucherCategory.PurchaseRefund,
                    PartnerId = supplier.Id,
                    ReferenceInvoiceId = returnDoc.Id,
                    ReferenceInvoiceCode = returnDoc.Code,
                    Amount = refundedAmount,
                    PaymentMethod = request.PaymentMethod,
                    VoucherDate = request.ReturnDate,
                    Description = $"Thu tiền NCC hoàn lại cho phiếu trả hàng nhập {returnDoc.Code}",
                    Status = InvoiceStatus.Completed,
                    CreatedAt = now,
                    CreatedBy = actor
                };
                dbContext.CashVouchers.Add(refundVoucher);

                finalPayable = AccountingMath.RoundMoney(payableAfterReturn + refundedAmount);
                dbContext.DebtTransactions.Add(new DebtTransaction
                {
                    PartnerId = supplier.Id,
                    DebtType = DebtType.Payable,
                    TransactionDate = request.ReturnDate,
                    RefType = DebtRefType.CashVoucher,
                    RefId = refundVoucher.Id,
                    RefCode = refundVoucher.Code,
                    AmountChange = refundedAmount,
                    BalanceAfter = finalPayable,
                    Notes = $"NCC hoàn tiền cho phiếu trả hàng nhập {returnDoc.Code} ({refundVoucher.Code})",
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
                EntityName = nameof(PurchaseReturn),
                EntityId = returnDoc.Id.ToString(),
                Action = "Create",
                AfterJson = JsonSerializer.Serialize(new
                {
                    returnDoc.Code,
                    returnDoc.SupplierId,
                    returnDoc.PurchaseInvoiceId,
                    returnDoc.TotalAmount,
                    returnDoc.RefundedAmount
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            PurchaseReturnDetailDto detail = await GetDetailInternalAsync(returnDoc.Id, cancellationToken);
            List<PurchaseStockUpdateDto> updatedStocks = orderedProductIds
                .Select(pid => productMap[pid])
                .Select(p => new PurchaseStockUpdateDto(p.Id, p.Sku, p.CurrentStock))
                .ToList();

            return new PurchaseReturnCompletionResult(detail, updatedStocks);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<PurchaseStockUpdateDto>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (currentUserService.Role is not (UserRole.Admin or UserRole.Accountant))
        {
            throw new ForbiddenException("Chỉ Quản trị viên (Admin) hoặc Kế toán mới được phép xóa phiếu trả hàng nhập.");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            PurchaseReturn returnDoc = await dbContext.PurchaseReturns
                .Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy phiếu trả hàng nhập với ID '{id}'.");

            await periodLockService.EnsureTransactionDateOpenAsync(returnDoc.ReturnDate, "xóa phiếu trả hàng nhập", cancellationToken);
            await periodLockService.EnsureTransactionDateOpenAsync(now, "xóa phiếu trả hàng nhập", cancellationToken);

            List<Guid> orderedProductIds = returnDoc.Items
                .Select(i => i.ProductId)
                .Distinct()
                .OrderBy(pid => pid)
                .ToList();

            if (orderedProductIds.Count > 0)
            {
                await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);
            }
            await dbContext.LockPartnersForUpdateAsync([returnDoc.SupplierId], cancellationToken);

            Partner? supplier = await dbContext.Partners
                .FirstOrDefaultAsync(p => p.Id == returnDoc.SupplierId, cancellationToken);

            List<CashVoucher> linkedVouchers = await dbContext.CashVouchers
                .Where(v => v.ReferenceInvoiceId == returnDoc.Id)
                .ToListAsync(cancellationToken);

            foreach (CashVoucher linkedVoucher in linkedVouchers)
            {
                await periodLockService.EnsureTransactionDateOpenAsync(
                    linkedVoucher.VoucherDate,
                    $"xóa phiếu thu hoàn tiền {linkedVoucher.Code} gắn phiếu trả hàng nhập",
                    cancellationToken);
            }

            List<Guid> linkedVoucherIds = linkedVouchers.Select(v => v.Id).ToList();

            List<InventoryTransaction> removedInvTxs = await dbContext.InventoryTransactions
                .Where(t => t.RefId == returnDoc.Id && t.RefType == InventoryRefType.PurchaseReturn)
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
                    (d.RefId == returnDoc.Id && d.RefType == DebtRefType.PurchaseReturn) ||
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

            dbContext.PurchaseReturns.Remove(returnDoc);
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(PurchaseReturn),
                EntityId = returnDoc.Id.ToString(),
                Action = "Delete",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    returnDoc.Code,
                    returnDoc.SupplierId,
                    returnDoc.PurchaseInvoiceId,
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
                .Select(r => new PurchaseStockUpdateDto(r.ProductId, r.Sku, r.FinalStock))
                .ToList();
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private async Task<PurchaseReturnDetailDto> GetDetailInternalAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        var doc = await dbContext.PurchaseReturns
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.SupplierId,
                SupplierCode = x.Supplier != null ? x.Supplier.Code : string.Empty,
                SupplierName = x.Supplier != null ? x.Supplier.Name : string.Empty,
                x.PurchaseInvoiceId,
                PurchaseInvoiceCode = x.PurchaseInvoice != null ? x.PurchaseInvoice.Code : null,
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
                        i.PurchaseInvoiceItemId,
                        i.Quantity,
                        i.ReturnUnitCost,
                        i.TotalLineAmount,
                        i.Notes
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phiếu trả hàng nhập với ID '{id}'.");

        List<PurchaseInvoicePaymentVoucherDto> refundVouchers = await dbContext.CashVouchers
            .AsNoTracking()
            .Where(v => v.ReferenceInvoiceId == id)
            .OrderByDescending(v => v.VoucherDate)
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
            .ToListAsync(cancellationToken);

        return new PurchaseReturnDetailDto(
            doc.Id,
            doc.Code,
            doc.SupplierId,
            doc.SupplierCode,
            doc.SupplierName,
            doc.PurchaseInvoiceId,
            doc.PurchaseInvoiceCode,
            doc.ReturnDate,
            canViewCost ? doc.TotalAmount : null,
            canViewCost ? doc.RefundedAmount : null,
            doc.Status,
            doc.Notes,
            doc.CreatedAt,
            doc.CreatedBy,
            doc.Items.Select(i => new PurchaseReturnItemDto(
                i.Id,
                i.ProductId,
                i.ProductSku,
                i.ProductName,
                i.UnitName,
                i.PurchaseInvoiceItemId,
                i.Quantity,
                canViewCost ? i.ReturnUnitCost : null,
                canViewCost ? i.TotalLineAmount : null,
                i.Notes)).ToList(),
            refundVouchers);
    }

    private async Task<string> GenerateNextReturnCodeAsync(DateTimeOffset returnDate, CancellationToken cancellationToken)
    {
        string periodPrefix = $"THN-{returnDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private async Task<string> GenerateNextReceiptVoucherCodeAsync(DateTimeOffset voucherDate, CancellationToken cancellationToken)
    {
        string periodPrefix = $"PT-{voucherDate.ToString("yyyyMM", CultureInfo.InvariantCulture)}-";
        int next = await dbContext.GetNextDocumentSequenceAsync(periodPrefix, 1, cancellationToken);
        return CodeSequenceHelper.FormatSequenceCode(periodPrefix, next, 4);
    }

    private Task EnsurePeriodUnlockedAsync(DateTimeOffset docDate, CancellationToken cancellationToken) =>
        periodLockService.EnsureTransactionDateOpenAsync(docDate, "lập phiếu trả hàng nhập", cancellationToken);
}
