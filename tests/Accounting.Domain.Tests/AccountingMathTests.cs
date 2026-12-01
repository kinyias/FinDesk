using Accounting.Domain.Common;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class AccountingMathTests
{
    [Theory]
    [InlineData(100.004, 100.00)]
    [InlineData(100.005, 100.01)]
    [InlineData(100.015, 100.02)]
    [InlineData(-100.005, -100.01)]
    public void RoundMoney_UsesAwayFromZeroWithTwoDecimals(decimal input, decimal expected)
    {
        Assert.Equal(expected, AccountingMath.RoundMoney(input));
    }

    [Theory]
    [InlineData(12.34564, 12.3456)]
    [InlineData(12.34565, 12.3457)]
    [InlineData(0.00005, 0.0001)]
    public void RoundQuantityAndUnitPrice_UsesAwayFromZeroWithFourDecimals(decimal input, decimal expected)
    {
        Assert.Equal(expected, AccountingMath.RoundQuantity(input));
        Assert.Equal(expected, AccountingMath.RoundUnitPrice(input));
    }

    [Fact]
    public void AllocateProportionally_DistributesAndAssignsRemainderToLastPositiveWeight()
    {
        // Tổng chi phí 100.000đ chia cho 3 dòng giá trị bằng nhau -> 33.333,33 + 33.333,33 + 33.333,34 = 100.000,00
        IReadOnlyList<decimal> result = AccountingMath.AllocateProportionally(
            100_000m,
            [1_000_000m, 1_000_000m, 1_000_000m],
            AccountingMath.MoneyScale);

        Assert.Equal(3, result.Count);
        Assert.Equal(33_333.33m, result[0]);
        Assert.Equal(33_333.33m, result[1]);
        Assert.Equal(33_333.34m, result[2]);
        Assert.Equal(100_000m, result.Sum());
    }

    [Fact]
    public void AllocateProportionally_WithTrailingZeroWeight_AssignsRemainderToLastPositiveWeight()
    {
        IReadOnlyList<decimal> result = AccountingMath.AllocateProportionally(
            100m,
            [1m, 2m, 0m],
            AccountingMath.MoneyScale);

        Assert.Equal(33.33m, result[0]);
        Assert.Equal(66.67m, result[1]);
        Assert.Equal(0m, result[2]);
        Assert.Equal(100m, result.Sum());
    }
}
