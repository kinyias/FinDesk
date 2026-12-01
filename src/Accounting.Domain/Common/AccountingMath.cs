namespace Accounting.Domain.Common;

/// <summary>
/// Quy chuẩn tính toán và làm tròn kế toán dùng chung toàn hệ thống.
/// Tiền tệ dùng scale 2 (NUMERIC(18,2)), số lượng và đơn giá dùng scale 4 (NUMERIC(18,4)).
/// Tuyệt đối không dùng float hoặc double.
/// </summary>
public static class AccountingMath
{
    public const int MoneyScale = 2;
    public const int QuantityScale = 4;
    public const int UnitPriceScale = 4;
    public const MidpointRounding DefaultRounding = MidpointRounding.AwayFromZero;

    public static decimal RoundMoney(decimal value) =>
        decimal.Round(value, MoneyScale, DefaultRounding);

    public static decimal RoundQuantity(decimal value) =>
        decimal.Round(value, QuantityScale, DefaultRounding);

    public static decimal RoundUnitPrice(decimal value) =>
        decimal.Round(value, UnitPriceScale, DefaultRounding);

    public static decimal CalculateLineAmount(decimal quantity, decimal unitPrice, decimal lineDiscount = 0m) =>
        RoundMoney((quantity * unitPrice) - lineDiscount);

    /// <summary>
    /// Phân bổ một tổng giá trị theo tỷ lệ trọng số và dồn phần dư làm tròn vào phần tử có trọng số dương cuối cùng
    /// để bảo đảm tổng sau phân bổ khớp 100% với tổng ban đầu.
    /// </summary>
    public static IReadOnlyList<decimal> AllocateProportionally(
        decimal totalToAllocate,
        IReadOnlyList<decimal> weights,
        int scale = MoneyScale)
    {
        ArgumentNullException.ThrowIfNull(weights);

        if (weights.Count == 0)
        {
            return [];
        }

        decimal roundedTotal = decimal.Round(totalToAllocate, scale, DefaultRounding);
        decimal[] allocations = new decimal[weights.Count];

        if (roundedTotal == 0m)
        {
            return allocations;
        }

        decimal totalWeight = 0m;
        int lastPositiveIndex = -1;
        for (int i = 0; i < weights.Count; i++)
        {
            if (weights[i] < 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(weights), "Trọng số phân bổ không được âm.");
            }

            totalWeight += weights[i];
            if (weights[i] > 0m)
            {
                lastPositiveIndex = i;
            }
        }

        if (totalWeight <= 0m)
        {
            // Nếu toàn bộ trọng số bằng 0, chia đều theo số dòng và dồn dư vào dòng cuối.
            decimal equalShare = decimal.Round(roundedTotal / weights.Count, scale, DefaultRounding);
            decimal running = 0m;
            for (int i = 0; i < weights.Count - 1; i++)
            {
                allocations[i] = equalShare;
                running += equalShare;
            }

            allocations[^1] = decimal.Round(roundedTotal - running, scale, DefaultRounding);
            return allocations;
        }

        decimal allocatedSum = 0m;
        for (int i = 0; i < weights.Count; i++)
        {
            if (i == lastPositiveIndex)
            {
                continue;
            }

            if (weights[i] == 0m)
            {
                allocations[i] = 0m;
                continue;
            }

            decimal raw = roundedTotal * weights[i] / totalWeight;
            decimal rounded = decimal.Round(raw, scale, DefaultRounding);
            allocations[i] = rounded;
            allocatedSum += rounded;
        }

        allocations[lastPositiveIndex] = decimal.Round(roundedTotal - allocatedSum, scale, DefaultRounding);
        return allocations;
    }
}
