using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Purchases;

public sealed record ProductRecalculatedState(
    Guid ProductId,
    string Sku,
    decimal FinalStock,
    decimal FinalAvgCost,
    int ReplayedTransactionCount,
    int UpdatedSalesItemCount);

public interface IRecalculateCostEngine
{
    Task<IReadOnlyList<ProductRecalculatedState>> RecalculateProductAsync(
        Guid productId,
        DateTimeOffset fromTransactionDate,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductRecalculatedState>> RecalculateProductsAsync(
        IReadOnlyList<Guid> productIds,
        DateTimeOffset fromTransactionDate,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductRecalculatedState>> RecalculateProductsInTransactionAsync(
        IReadOnlyList<Guid> productIds,
        DateTimeOffset fromTransactionDate,
        CancellationToken cancellationToken = default);
}

public sealed class RecalculateCostEngine(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider) : IRecalculateCostEngine
{
    public Task<IReadOnlyList<ProductRecalculatedState>> RecalculateProductAsync(
        Guid productId,
        DateTimeOffset fromTransactionDate,
        CancellationToken cancellationToken = default) =>
        RecalculateProductsAsync([productId], fromTransactionDate, cancellationToken);

    public async Task<IReadOnlyList<ProductRecalculatedState>> RecalculateProductsAsync(
        IReadOnlyList<Guid> productIds,
        DateTimeOffset fromTransactionDate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        if (productIds.Count == 0)
        {
            return [];
        }

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            IReadOnlyList<ProductRecalculatedState> results = await RecalculateProductsInTransactionAsync(
                productIds,
                fromTransactionDate,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);
            return results;
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<ProductRecalculatedState>> RecalculateProductsInTransactionAsync(
        IReadOnlyList<Guid> productIds,
        DateTimeOffset fromTransactionDate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        fromTransactionDate = fromTransactionDate.ToUniversalTime();

        List<Guid> orderedProductIds = productIds
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        if (orderedProductIds.Count == 0)
        {
            return [];
        }

        // Khóa bi quan theo thứ tự ProductId tăng dần để tránh race condition và deadlock trên LAN
        await dbContext.LockProductsForUpdateAsync(orderedProductIds, cancellationToken);

        Dictionary<Guid, Product> products = await dbContext.Products
            .Where(p => orderedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        if (products.Count != orderedProductIds.Count)
        {
            throw new NotFoundException("Một hoặc nhiều sản phẩm cần tính lại giá vốn không tồn tại.");
        }

        string? allowNegRaw = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "AllowNegativeStock")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        bool allowNegativeStock = string.Equals(allowNegRaw, "true", StringComparison.OrdinalIgnoreCase);

        // Nạp toàn bộ giao dịch kho hợp lệ từ mốc thời gian cần tính lại đến hiện tại
        List<InventoryTransaction> replayTxs = await dbContext.InventoryTransactions
            .Where(t => orderedProductIds.Contains(t.ProductId) &&
                        !t.IsVoided &&
                        t.TransactionDate >= fromTransactionDate)
            .OrderBy(t => t.TransactionDate)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);

        // Nạp giao dịch chốt số dư cuối cùng ngay trước fromTransactionDate cho từng ProductId (O(1) qua LATERAL + partial index)
        Dictionary<Guid, InventoryOpeningSnapshot> openingSnapshotMap =
            await dbContext.GetOpeningInventorySnapshotsBeforeAsync(
                orderedProductIds,
                fromTransactionDate,
                cancellationToken);

        // Nạp sẵn các dòng chi tiết hóa đơn bán hàng cần đồng bộ UnitCostSnapshot
        List<Guid> saleInvoiceIds = replayTxs
            .Where(t => t.RefType == InventoryRefType.Sale)
            .Select(t => t.RefId)
            .Distinct()
            .ToList();

        Dictionary<(Guid SalesInvoiceId, Guid ProductId), List<SalesInvoiceItem>> salesItemsByKey = new();
        if (saleInvoiceIds.Count > 0)
        {
            List<SalesInvoiceItem> salesItems = await dbContext.SalesInvoiceItems
                .Where(i => saleInvoiceIds.Contains(i.SalesInvoiceId) &&
                            orderedProductIds.Contains(i.ProductId))
                .OrderBy(i => i.Id)
                .ToListAsync(cancellationToken);

            salesItemsByKey = salesItems
                .GroupBy(i => (i.SalesInvoiceId, i.ProductId))
                .ToDictionary(g => g.Key, g => g.ToList());
        }

        // Nạp sẵn các phiếu trả hàng bán & dòng chi tiết để đồng bộ giá vốn nhập lại khi hóa đơn bán gốc đổi MAC
        List<Guid> salesReturnIds = replayTxs
            .Where(t => t.RefType == InventoryRefType.SalesReturn)
            .Select(t => t.RefId)
            .Distinct()
            .ToList();

        Dictionary<Guid, Guid> salesReturnSourceInvoiceMap = new();
        Dictionary<(Guid SalesReturnId, Guid ProductId), List<SalesReturnItem>> salesReturnItemsByKey = new();
        if (salesReturnIds.Count > 0)
        {
            salesReturnSourceInvoiceMap = await dbContext.SalesReturns
                .AsNoTracking()
                .Where(r => salesReturnIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.SalesInvoiceId, cancellationToken);

            List<SalesReturnItem> salesReturnItems = await dbContext.SalesReturnItems
                .Where(i => salesReturnIds.Contains(i.SalesReturnId) &&
                            orderedProductIds.Contains(i.ProductId))
                .OrderBy(i => i.Id)
                .ToListAsync(cancellationToken);

            salesReturnItemsByKey = salesReturnItems
                .GroupBy(i => (i.SalesReturnId, i.ProductId))
                .ToDictionary(g => g.Key, g => g.ToList());
        }

        // Nạp sẵn các dòng kiểm kê để neo lại đúng số lượng thực tế (ActualQty) khi phát lại lùi ngày
        List<Guid> stocktakeIds = replayTxs
            .Where(t => t.RefType == InventoryRefType.Stocktake)
            .Select(t => t.RefId)
            .Distinct()
            .ToList();

        Dictionary<(Guid StocktakeVoucherId, Guid ProductId), StocktakeVoucherItem> stocktakeItemsByKey = new();
        if (stocktakeIds.Count > 0)
        {
            List<StocktakeVoucherItem> stocktakeItems = await dbContext.StocktakeVoucherItems
                .Where(i => stocktakeIds.Contains(i.StocktakeVoucherId) &&
                            orderedProductIds.Contains(i.ProductId))
                .ToListAsync(cancellationToken);

            stocktakeItemsByKey = stocktakeItems
                .GroupBy(i => (i.StocktakeVoucherId, i.ProductId))
                .ToDictionary(g => g.Key, g => g.First());
        }

        // Nạp giá vốn gốc của các dòng Trả hàng nhập & Hủy phiếu nhập để không bị mất giá vốn gốc sau khi InventoryTransactions từng bị clamp
        List<Guid> purchaseReturnIds = replayTxs
            .Where(t => t.RefType == InventoryRefType.PurchaseReturn)
            .Select(t => t.RefId)
            .Distinct()
            .ToList();

        Dictionary<(Guid PurchaseReturnId, Guid ProductId), List<PurchaseReturnItem>> purchaseReturnItemsByKey = new();
        if (purchaseReturnIds.Count > 0)
        {
            List<PurchaseReturnItem> purchaseReturnItems = await dbContext.PurchaseReturnItems
                .AsNoTracking()
                .Where(i => purchaseReturnIds.Contains(i.PurchaseReturnId) &&
                            orderedProductIds.Contains(i.ProductId))
                .OrderBy(i => i.Id)
                .ToListAsync(cancellationToken);

            purchaseReturnItemsByKey = purchaseReturnItems
                .GroupBy(i => (i.PurchaseReturnId, i.ProductId))
                .ToDictionary(g => g.Key, g => g.ToList());
        }

        List<Guid> cancelPurchaseIds = replayTxs
            .Where(t => t.RefType == InventoryRefType.CancelPurchase)
            .Select(t => t.RefId)
            .Distinct()
            .ToList();

        Dictionary<(Guid PurchaseInvoiceId, Guid ProductId), List<PurchaseInvoiceItem>> cancelPurchaseItemsByKey = new();
        if (cancelPurchaseIds.Count > 0)
        {
            List<PurchaseInvoiceItem> cancelPurchaseItems = await dbContext.PurchaseInvoiceItems
                .AsNoTracking()
                .Where(i => cancelPurchaseIds.Contains(i.PurchaseInvoiceId) &&
                            orderedProductIds.Contains(i.ProductId))
                .OrderBy(i => i.Id)
                .ToListAsync(cancellationToken);

            cancelPurchaseItemsByKey = cancelPurchaseItems
                .GroupBy(i => (i.PurchaseInvoiceId, i.ProductId))
                .ToDictionary(g => g.Key, g => g.ToList());
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;
        Dictionary<Guid, List<InventoryTransaction>> replayByProduct = replayTxs
            .GroupBy(t => t.ProductId)
            .ToDictionary(g => g.Key, g => g.ToList());

        List<ProductRecalculatedState> results = new(orderedProductIds.Count);

        foreach (Guid productId in orderedProductIds)
        {
            Product product = products[productId];
            openingSnapshotMap.TryGetValue(productId, out InventoryOpeningSnapshot? prior);

            decimal startingQty = prior?.BalanceQtyAfter ?? 0m;
            decimal startingAvgCost = prior?.AvgCostAfter ?? 0m;

            List<InventoryTransaction> productTxs = replayByProduct.GetValueOrDefault(productId, []);
            Dictionary<Guid, List<PurchaseReturnItem>> remainingReturnItemsByDoc = new();
            Dictionary<Guid, List<PurchaseInvoiceItem>> remainingCancelItemsByDoc = new();

            List<MovingAverageCostCalculator.LedgerReplayEntry> entries = productTxs
                .Select(t =>
                {
                    Guid? sourceSalesInvoiceId = t.RefType == InventoryRefType.SalesReturn &&
                                                 salesReturnSourceInvoiceMap.TryGetValue(t.RefId, out Guid origId)
                        ? origId
                        : null;

                    decimal? stocktakeActualQty = t.RefType == InventoryRefType.Stocktake &&
                                                  stocktakeItemsByKey.TryGetValue((t.RefId, productId), out StocktakeVoucherItem? stItem)
                        ? stItem.ActualQty
                        : null;

                    decimal entryUnitCost = t.UnitCost;
                    decimal entryTotalCostChange = t.TotalCostChange;

                    if (t.RefType == InventoryRefType.PurchaseReturn &&
                        purchaseReturnItemsByKey.TryGetValue((t.RefId, productId), out List<PurchaseReturnItem>? retPool))
                    {
                        if (!remainingReturnItemsByDoc.TryGetValue(t.RefId, out List<PurchaseReturnItem>? remaining))
                        {
                            remaining = [.. retPool];
                            remainingReturnItemsByDoc[t.RefId] = remaining;
                        }

                        PurchaseReturnItem? matched = ConsumeMatchingItem(remaining, Math.Abs(t.QtyChange), static i => i.Quantity);
                        if (matched is not null)
                        {
                            entryUnitCost = AccountingMath.RoundUnitPrice(matched.ReturnUnitCost);
                            entryTotalCostChange = -AccountingMath.RoundMoney(matched.TotalLineAmount);
                        }
                    }
                    else if (t.RefType == InventoryRefType.CancelPurchase &&
                             cancelPurchaseItemsByKey.TryGetValue((t.RefId, productId), out List<PurchaseInvoiceItem>? cancelPool))
                    {
                        if (!remainingCancelItemsByDoc.TryGetValue(t.RefId, out List<PurchaseInvoiceItem>? remaining))
                        {
                            remaining = [.. cancelPool];
                            remainingCancelItemsByDoc[t.RefId] = remaining;
                        }

                        PurchaseInvoiceItem? matched = ConsumeMatchingItem(remaining, Math.Abs(t.QtyChange), static i => i.Quantity);
                        if (matched is not null)
                        {
                            decimal effectiveTotalCost = Math.Max(0m, AccountingMath.RoundMoney(matched.TotalLineAmount + matched.AllocatedCost));
                            entryUnitCost = AccountingMath.RoundUnitPrice(matched.NetUnitCost);
                            entryTotalCostChange = -effectiveTotalCost;
                        }
                    }

                    return new MovingAverageCostCalculator.LedgerReplayEntry(
                        t.Id,
                        t.RefType,
                        t.RefId,
                        t.QtyChange,
                        entryUnitCost,
                        entryTotalCostChange,
                        t.TransactionDate,
                        t.CreatedAt,
                        sourceSalesInvoiceId,
                        stocktakeActualQty);
                })
                .ToList();

            MovingAverageCostCalculator.LedgerReplaySummary summary;
            try
            {
                summary = MovingAverageCostCalculator.ReplayLedger(
                    startingQty,
                    startingAvgCost,
                    entries,
                    allowNegativeStock);
            }
            catch (InvalidOperationException ex)
            {
                throw new BusinessRuleException(
                    $"Sản phẩm '{product.Sku} — {product.Name}': {ex.Message}",
                    "INSUFFICIENT_STOCK_ON_REPLAY");
            }

            Dictionary<Guid, InventoryTransaction> txById = productTxs.ToDictionary(t => t.Id);
            int updatedSalesItems = 0;

            foreach (MovingAverageCostCalculator.LedgerReplayStepResult step in summary.Steps)
            {
                InventoryTransaction tx = txById[step.TransactionId];
                tx.QtyChange = step.QtyChange;
                tx.UnitCost = step.UnitCost;
                tx.TotalCostChange = step.TotalCostChange;
                tx.BalanceQtyAfter = step.BalanceQtyAfter;
                tx.AvgCostAfter = step.AvgCostAfter;

                if (step.RefType == InventoryRefType.Sale &&
                    salesItemsByKey.TryGetValue((step.RefId, productId), out List<SalesInvoiceItem>? matchingItems))
                {
                    foreach (SalesInvoiceItem saleItem in matchingItems)
                    {
                        saleItem.UnitCostSnapshot = step.UnitCost;
                        updatedSalesItems++;
                    }
                }
                else if (step.RefType == InventoryRefType.SalesReturn &&
                         salesReturnItemsByKey.TryGetValue((step.RefId, productId), out List<SalesReturnItem>? matchingReturnItems))
                {
                    foreach (SalesReturnItem returnItem in matchingReturnItems)
                    {
                        returnItem.UnitCostSnapshot = step.UnitCost;
                    }
                }
                else if (step.RefType == InventoryRefType.Stocktake &&
                         stocktakeItemsByKey.TryGetValue((step.RefId, productId), out StocktakeVoucherItem? stItem))
                {
                    stItem.SystemQty = AccountingMath.RoundQuantity(stItem.ActualQty - step.QtyChange);
                    stItem.VarianceQty = step.QtyChange;
                    stItem.UnitCost = step.UnitCost;
                    stItem.VarianceValue = step.TotalCostChange;
                }
            }

            product.CurrentStock = summary.FinalStock;
            product.CurrentAvgCost = summary.FinalAvgCost;
            product.UpdatedAt = now;
            product.UpdatedBy = actor;

            results.Add(new ProductRecalculatedState(
                product.Id,
                product.Sku,
                summary.FinalStock,
                summary.FinalAvgCost,
                productTxs.Count,
                updatedSalesItems));
        }

        return results;
    }

    private static TItem? ConsumeMatchingItem<TItem>(
        List<TItem> remaining,
        decimal targetQty,
        Func<TItem, decimal> qtySelector) where TItem : class
    {
        if (remaining.Count == 0)
        {
            return null;
        }

        decimal roundedTarget = AccountingMath.RoundQuantity(targetQty);
        int matchIdx = remaining.FindIndex(item => AccountingMath.RoundQuantity(qtySelector(item)) == roundedTarget);
        if (matchIdx < 0)
        {
            matchIdx = 0;
        }

        TItem matched = remaining[matchIdx];
        remaining.RemoveAt(matchIdx);
        return matched;
    }
}
