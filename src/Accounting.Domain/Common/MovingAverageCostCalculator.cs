using Accounting.Domain.Enums;

namespace Accounting.Domain.Common;

/// <summary>
/// Động cơ tính giá nhập thực tế (đã phân bổ chiết khấu hóa đơn + chi phí mua hàng)
/// và Giá vốn bình quân gia quyền di động (Moving Average Cost — MAC) chuẩn 4 chữ số thập phân.
/// </summary>
public static class MovingAverageCostCalculator
{
    public sealed record LedgerReplayEntry(
        Guid Id,
        InventoryRefType RefType,
        Guid RefId,
        decimal QtyChange,
        decimal UnitCost,
        decimal TotalCostChange,
        DateTimeOffset TransactionDate,
        DateTimeOffset CreatedAt,
        Guid? SourceSalesInvoiceId = null,
        decimal? StocktakeActualQty = null);

    public sealed record LedgerReplayStepResult(
        Guid TransactionId,
        InventoryRefType RefType,
        Guid RefId,
        decimal UnitCost,
        decimal TotalCostChange,
        decimal BalanceQtyAfter,
        decimal AvgCostAfter,
        decimal QtyChange = 0m);

    public sealed record LedgerReplaySummary(
        decimal FinalStock,
        decimal FinalAvgCost,
        IReadOnlyList<LedgerReplayStepResult> Steps);
    public sealed record PurchaseLineInput(
        decimal Quantity,
        decimal UnitPrice,
        decimal LineDiscountAmount);

    public sealed record AllocatedPurchaseLineResult(
        decimal TotalLineAmount,
        decimal AllocatedDiscount,
        decimal AllocatedExtraCost,
        decimal AllocatedNetCost,
        decimal EffectiveTotalCost,
        decimal NetUnitCost);

    public sealed record PurchaseAllocationSummary(
        decimal SubTotal,
        decimal InvoiceDiscount,
        decimal ExtraCost,
        decimal TotalAmount,
        IReadOnlyList<AllocatedPurchaseLineResult> Lines);

    /// <summary>
    /// Phân bổ chiết khấu chung của hóa đơn và chi phí vận chuyển/khác theo tỷ lệ giá trị từng dòng hàng
    /// (làm tròn phần dư ở dòng có trọng số dương cuối cùng để tổng khớp 100%).
    /// </summary>
    public static PurchaseAllocationSummary AllocatePurchaseLines(
        IReadOnlyList<PurchaseLineInput> lines,
        decimal invoiceDiscount,
        decimal extraCost)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            return new PurchaseAllocationSummary(0m, 0m, 0m, 0m, []);
        }

        decimal[] lineAmounts = new decimal[lines.Count];
        decimal[] quantities = new decimal[lines.Count];
        decimal subTotal = 0m;

        for (int i = 0; i < lines.Count; i++)
        {
            PurchaseLineInput line = lines[i];
            if (line.Quantity <= 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), "Số lượng nhập của từng dòng phải lớn hơn 0.");
            }

            if (line.UnitPrice < 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), "Đơn giá nhập không được âm.");
            }

            decimal qty = AccountingMath.RoundQuantity(line.Quantity);
            decimal unitPrice = AccountingMath.RoundUnitPrice(line.UnitPrice);
            decimal lineDiscount = AccountingMath.RoundMoney(line.LineDiscountAmount);
            if (lineDiscount < 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), "Chiết khấu dòng hàng không được âm.");
            }

            decimal lineAmount = AccountingMath.CalculateLineAmount(qty, unitPrice, lineDiscount);
            if (lineAmount < 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), "Chiết khấu dòng không được lớn hơn thành tiền dòng.");
            }

            quantities[i] = qty;
            lineAmounts[i] = lineAmount;
            subTotal = AccountingMath.RoundMoney(subTotal + lineAmount);
        }

        decimal roundedDiscount = AccountingMath.RoundMoney(invoiceDiscount);
        decimal roundedExtraCost = AccountingMath.RoundMoney(extraCost);

        if (roundedDiscount < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(invoiceDiscount), "Chiết khấu hóa đơn không được âm.");
        }

        if (roundedExtraCost < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(extraCost), "Chi phí mua hàng không được âm.");
        }

        if (roundedDiscount > subTotal)
        {
            throw new ArgumentOutOfRangeException(nameof(invoiceDiscount), "Chiết khấu hóa đơn không được vượt quá tổng tiền hàng.");
        }

        // Nếu tổng tiền hàng bằng 0 (hàng tặng/giá 0đ), phân bổ chi phí dựa theo tỷ lệ số lượng.
        IReadOnlyList<decimal> weights = subTotal > 0m ? lineAmounts : quantities;

        IReadOnlyList<decimal> allocatedDiscounts = AccountingMath.AllocateProportionally(
            roundedDiscount,
            weights,
            AccountingMath.MoneyScale);

        IReadOnlyList<decimal> allocatedExtras = AccountingMath.AllocateProportionally(
            roundedExtraCost,
            weights,
            AccountingMath.MoneyScale);

        List<AllocatedPurchaseLineResult> results = new(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            decimal lineDiscountShare = allocatedDiscounts[i];
            decimal lineExtraShare = allocatedExtras[i];
            decimal netAllocatedCost = AccountingMath.RoundMoney(lineExtraShare - lineDiscountShare);
            decimal effectiveTotal = AccountingMath.RoundMoney(lineAmounts[i] + netAllocatedCost);
            if (effectiveTotal < 0m)
            {
                effectiveTotal = 0m;
            }

            decimal netUnitCost = AccountingMath.RoundUnitPrice(effectiveTotal / quantities[i]);
            results.Add(new AllocatedPurchaseLineResult(
                lineAmounts[i],
                lineDiscountShare,
                lineExtraShare,
                netAllocatedCost,
                effectiveTotal,
                netUnitCost));
        }

        decimal totalAmount = AccountingMath.RoundMoney(subTotal - roundedDiscount + roundedExtraCost);
        return new PurchaseAllocationSummary(
            subTotal,
            roundedDiscount,
            roundedExtraCost,
            totalAmount,
            results);
    }

    /// <summary>
    /// Tính đơn giá nhập thực tế từ các thành phần của một dòng hàng.
    /// </summary>
    public static decimal CalculateEffectiveImportUnitCost(
        decimal quantity,
        decimal grossLineAmount,
        decimal allocatedDiscount,
        decimal allocatedExtraCost)
    {
        if (quantity <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Số lượng nhập phải lớn hơn 0.");
        }

        decimal effectiveTotal = AccountingMath.RoundMoney(grossLineAmount - allocatedDiscount + allocatedExtraCost);
        if (effectiveTotal < 0m)
        {
            effectiveTotal = 0m;
        }

        return AccountingMath.RoundUnitPrice(effectiveTotal / AccountingMath.RoundQuantity(quantity));
    }

    /// <summary>
    /// Công thức Giá vốn bình quân gia quyền di động (Moving Average Cost):
    /// - Khi Q_cũ &lt;= 0: giá vốn mới = P_nhập thực tế (tránh kéo lệch do tồn âm trước đó).
    /// - Khi Q_cũ + Q_nhập &lt;= 0: giữ giá vốn tham chiếu gần nhất (nếu Q_nhập &gt; 0 ưu tiên P_nhập nếu tồn mới &lt;= 0 chưa bù dương).
    /// - Ngược lại: ((Q_cũ * C_cũ) + (Q_nhập * P_nhập)) / (Q_cũ + Q_nhập).
    /// </summary>
    public static decimal CalculateMovingAverageCost(
        decimal oldStockQty,
        decimal oldAvgCost,
        decimal incomingQty,
        decimal effectiveIncomingUnitCost)
    {
        decimal roundedOldStock = AccountingMath.RoundQuantity(oldStockQty);
        decimal roundedOldCost = AccountingMath.RoundUnitPrice(oldAvgCost);
        decimal roundedInQty = AccountingMath.RoundQuantity(incomingQty);
        decimal roundedInCost = AccountingMath.RoundUnitPrice(effectiveIncomingUnitCost);

        if (roundedInQty <= 0m)
        {
            return roundedOldCost;
        }

        if (roundedOldStock <= 0m)
        {
            return roundedInCost;
        }

        decimal newTotalQty = roundedOldStock + roundedInQty;
        if (newTotalQty <= 0m)
        {
            return roundedInCost;
        }

        decimal weightedValue = (roundedOldStock * roundedOldCost) + (roundedInQty * roundedInCost);
        return AccountingMath.RoundUnitPrice(weightedValue / newTotalQty);
    }

    /// <summary>
    /// Cập nhật tồn & giá vốn sau nghiệp vụ xuất kho (bán hàng/xuất khác):
    /// nếu tồn về 0 hoặc âm vẫn giữ nguyên giá vốn bình quân gần nhất để tham chiếu.
    /// </summary>
    public static (decimal NewStock, decimal AvgCost) CalculateAfterOutbound(
        decimal currentStockQty,
        decimal currentAvgCost,
        decimal outboundQty)
    {
        decimal newStock = AccountingMath.RoundQuantity(currentStockQty - Math.Abs(outboundQty));
        return (newStock, AccountingMath.RoundUnitPrice(currentAvgCost));
    }

    /// <summary>
    /// Phát lại (replay) chuỗi giao dịch kho từ mốc số dư đầu (startingQty, startingAvgCost) theo đúng trình tự thời gian,
    /// tự động tính lại giá vốn MAC tiến cho các giao dịch nhập, giá vốn xuất cho các lần bán,
    /// và khấu trừ đích danh giá vốn lô cho các lần trả hàng nhập / hủy phiếu nhập.
    /// </summary>
    public static LedgerReplaySummary ReplayLedger(
        decimal startingQty,
        decimal startingAvgCost,
        IReadOnlyList<LedgerReplayEntry> entries,
        bool allowNegativeStock)
    {
        ArgumentNullException.ThrowIfNull(entries);

        decimal runningQty = AccountingMath.RoundQuantity(startingQty);
        decimal runningAvgCost = AccountingMath.RoundUnitPrice(startingAvgCost);

        Dictionary<(DateTimeOffset TransactionDate, Guid RefId), DateTimeOffset> purchaseCreatedAtLookup = entries
            .Where(e => e.RefType == InventoryRefType.Purchase)
            .GroupBy(e => (e.TransactionDate, e.RefId))
            .ToDictionary(g => g.Key, g => g.Max(x => x.CreatedAt));

        List<LedgerReplayEntry> ordered = entries
            .OrderBy(e => e.TransactionDate)
            .ThenBy(e => e.RefType == InventoryRefType.CancelPurchase &&
                         purchaseCreatedAtLookup.TryGetValue((e.TransactionDate, e.RefId), out DateTimeOffset origCreatedAt)
                ? origCreatedAt
                : e.CreatedAt)
            .ThenBy(e => e.RefType switch
            {
                InventoryRefType.Purchase => 0,
                InventoryRefType.CancelPurchase => 1,
                _ => 2
            })
            .ThenBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .ToList();

        Dictionary<Guid, decimal> replayedSaleUnitCostByInvoiceId = new();
        List<LedgerReplayStepResult> steps = new(ordered.Count);

        foreach (LedgerReplayEntry entry in ordered)
        {
            decimal qtyChange = entry.RefType == InventoryRefType.Stocktake && entry.StocktakeActualQty.HasValue
                ? AccountingMath.RoundQuantity(entry.StocktakeActualQty.Value - runningQty)
                : AccountingMath.RoundQuantity(entry.QtyChange);
            decimal updatedUnitCost = AccountingMath.RoundUnitPrice(entry.UnitCost);
            decimal updatedTotalCostChange = AccountingMath.RoundMoney(entry.TotalCostChange);

            bool isOutboundSaleOrNegAdj =
                entry.RefType == InventoryRefType.Sale ||
                (entry.RefType is InventoryRefType.Adjustment or InventoryRefType.Stocktake && qtyChange < 0m);

            bool isBatchCostReversal =
                entry.RefType is InventoryRefType.PurchaseReturn or InventoryRefType.CancelPurchase;

            if (isOutboundSaleOrNegAdj)
            {
                updatedUnitCost = runningAvgCost;
                updatedTotalCostChange = AccountingMath.RoundMoney(qtyChange * updatedUnitCost);
                if (entry.RefType == InventoryRefType.Sale)
                {
                    replayedSaleUnitCostByInvoiceId[entry.RefId] = updatedUnitCost;
                }

                decimal nextQty = AccountingMath.RoundQuantity(runningQty + qtyChange);

                if (!allowNegativeStock && nextQty < 0m)
                {
                    throw new InvalidOperationException(
                        $"Tồn kho bị âm ({nextQty:0.####}) tại chứng từ phát sinh lúc {entry.TransactionDate:dd/MM/yyyy HH:mm}. Vui lòng kiểm tra lại hoặc bật cho phép xuất âm kho.");
                }

                runningQty = nextQty;
            }
            else if (isBatchCostReversal)
            {
                decimal nextQty = AccountingMath.RoundQuantity(runningQty + qtyChange);

                if (!allowNegativeStock && nextQty < 0m)
                {
                    throw new InvalidOperationException(
                        $"Tồn kho bị âm ({nextQty:0.####}) sau khi hoàn trả/hủy nhập hàng tại thời điểm {entry.TransactionDate:dd/MM/yyyy HH:mm}.");
                }

                if (runningQty > 0m)
                {
                    decimal runningPool = AccountingMath.RoundMoney(runningQty * runningAvgCost);
                    if (nextQty == 0m)
                    {
                        updatedTotalCostChange = -runningPool;
                        updatedUnitCost = runningAvgCost;
                        runningAvgCost = 0m;
                    }
                    else if (nextQty > 0m)
                    {
                        decimal remainingPool = AccountingMath.RoundMoney(runningPool + updatedTotalCostChange);
                        if (remainingPool >= 0m)
                        {
                            runningAvgCost = AccountingMath.RoundUnitPrice(remainingPool / nextQty);
                        }
                        else
                        {
                            decimal targetPool = AccountingMath.RoundMoney(nextQty * runningAvgCost);
                            updatedTotalCostChange = AccountingMath.RoundMoney(targetPool - runningPool);
                            updatedUnitCost = runningAvgCost;
                        }
                    }
                }

                runningQty = nextQty;
            }
            else
            {
                if (entry.RefType == InventoryRefType.CancelSale &&
                    replayedSaleUnitCostByInvoiceId.TryGetValue(entry.RefId, out decimal cancelSaleCost))
                {
                    updatedUnitCost = cancelSaleCost;
                    updatedTotalCostChange = AccountingMath.RoundMoney(qtyChange * updatedUnitCost);
                }
                else if (entry.RefType == InventoryRefType.SalesReturn &&
                         entry.SourceSalesInvoiceId.HasValue &&
                         replayedSaleUnitCostByInvoiceId.TryGetValue(entry.SourceSalesInvoiceId.Value, out decimal sourceSaleCost))
                {
                    updatedUnitCost = sourceSaleCost;
                    updatedTotalCostChange = AccountingMath.RoundMoney(qtyChange * updatedUnitCost);
                }

                else if (entry.RefType == InventoryRefType.Stocktake)
                {
                    if (qtyChange == 0m)
                    {
                        updatedUnitCost = runningAvgCost;
                        updatedTotalCostChange = 0m;
                    }
                    else
                    {
                        if (entry.QtyChange <= 0m || updatedUnitCost <= 0m)
                        {
                            updatedUnitCost = runningAvgCost;
                        }
                        updatedTotalCostChange = AccountingMath.RoundMoney(qtyChange * updatedUnitCost);
                    }
                }

                // Nhập hàng (Purchase), Nhập điều chỉnh dương (Adjustment >= 0), Khách trả hàng / Hủy xuất bán (SalesReturn / CancelSale), Kiểm kê dương
                decimal newAvg = CalculateMovingAverageCost(runningQty, runningAvgCost, qtyChange, updatedUnitCost);
                runningQty = AccountingMath.RoundQuantity(runningQty + qtyChange);
                runningAvgCost = newAvg;
            }

            steps.Add(new LedgerReplayStepResult(
                entry.Id,
                entry.RefType,
                entry.RefId,
                updatedUnitCost,
                updatedTotalCostChange,
                runningQty,
                runningAvgCost,
                qtyChange));
        }

        return new LedgerReplaySummary(runningQty, runningAvgCost, steps);
    }
}
