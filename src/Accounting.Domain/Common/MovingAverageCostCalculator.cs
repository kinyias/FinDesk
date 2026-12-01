namespace Accounting.Domain.Common;

/// <summary>
/// Động cơ tính giá nhập thực tế (đã phân bổ chiết khấu hóa đơn + chi phí mua hàng)
/// và Giá vốn bình quân gia quyền di động (Moving Average Cost — MAC) chuẩn 4 chữ số thập phân.
/// </summary>
public static class MovingAverageCostCalculator
{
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
}
