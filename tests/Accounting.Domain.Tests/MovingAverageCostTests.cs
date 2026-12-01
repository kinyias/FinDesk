using Accounting.Domain.Common;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class MovingAverageCostTests
{
    [Fact]
    public void AllocatePurchaseLines_DistributesDiscountAndExtraCostWithExactSum()
    {
        // Dòng 1: 10 * 100.000 = 1.000.000
        // Dòng 2: 20 * 150.000 = 3.000.000 (CK dòng 100.000 -> 2.900.000)
        // Dòng 3: 5  * 220.000 = 1.100.000
        // SubTotal = 5.000.000; Invoice Discount = 250.000; ExtraCost = 100.000 => Total = 4.850.000
        var summary = MovingAverageCostCalculator.AllocatePurchaseLines(
            [
                new(10m, 100_000m, 0m),
                new(20m, 150_000m, 100_000m),
                new(5m, 220_000m, 0m)
            ],
            invoiceDiscount: 250_000m,
            extraCost: 100_000m);

        Assert.Equal(5_000_000m, summary.SubTotal);
        Assert.Equal(4_850_000m, summary.TotalAmount);
        Assert.Equal(250_000m, summary.Lines.Sum(l => l.AllocatedDiscount));
        Assert.Equal(100_000m, summary.Lines.Sum(l => l.AllocatedExtraCost));
        Assert.Equal(summary.TotalAmount, summary.Lines.Sum(l => l.EffectiveTotalCost));

        // Dòng 1: 1M / 5M = 20% -> CK 50.000, CP 20.000 -> Net = 970.000 / 10 = 97.000
        Assert.Equal(970_000m, summary.Lines[0].EffectiveTotalCost);
        Assert.Equal(97_000.0000m, summary.Lines[0].NetUnitCost);

        // Dòng 2: 2.9M / 5M = 58% -> CK 145.000, CP 58.000 -> Net = 2.813.000 / 20 = 140.650
        Assert.Equal(2_813_000m, summary.Lines[1].EffectiveTotalCost);
        Assert.Equal(140_650.0000m, summary.Lines[1].NetUnitCost);

        // Dòng 3: 1.1M / 5M = 22% -> CK 55.000, CP 22.000 -> Net = 1.067.000 / 5 = 213.400
        Assert.Equal(1_067_000m, summary.Lines[2].EffectiveTotalCost);
        Assert.Equal(213_400.0000m, summary.Lines[2].NetUnitCost);
    }

    [Fact]
    public void AllocatePurchaseLines_HandlesPrimeDivisionRemainderWithoutRoundingDrift()
    {
        // Chia 100.000 chi phí vận chuyển cho 3 dòng giá trị đều nhau (1.000.000đ mỗi dòng)
        // Mỗi dòng 3 chiếc -> tổng cộng 3.100.000đ
        var summary = MovingAverageCostCalculator.AllocatePurchaseLines(
            [
                new(3m, 1_000_000m, 0m),
                new(3m, 1_000_000m, 0m),
                new(3m, 1_000_000m, 0m)
            ],
            invoiceDiscount: 0m,
            extraCost: 100_000m);

        Assert.Equal(33_333.33m, summary.Lines[0].AllocatedExtraCost);
        Assert.Equal(33_333.33m, summary.Lines[1].AllocatedExtraCost);
        Assert.Equal(33_333.34m, summary.Lines[2].AllocatedExtraCost);
        Assert.Equal(9_100_000m, summary.Lines.Sum(l => l.EffectiveTotalCost));
        Assert.Equal(1_011_111.11m, summary.Lines[0].NetUnitCost);
        Assert.Equal(1_011_111.11m, summary.Lines[1].NetUnitCost);
        Assert.Equal(1_011_111.1133m, summary.Lines[2].NetUnitCost);
    }

    [Fact]
    public void CalculateMovingAverageCost_MultiBatchWeightedAverageAndEdgeCases_AreExact()
    {
        // Lô 1: tồn cũ 0 -> nhập 10 cái giá 100.000 => MAC = 100.000
        decimal cost1 = MovingAverageCostCalculator.CalculateMovingAverageCost(0m, 0m, 10m, 100_000m);
        Assert.Equal(100_000m, cost1);

        // Lô 2: tồn cũ 10 (MAC 100.000) -> nhập thêm 20 cái giá thực tế 115.000
        // MAC = (10*100.000 + 20*115.000) / 30 = 3.300.000 / 30 = 110.000
        decimal cost2 = MovingAverageCostCalculator.CalculateMovingAverageCost(10m, cost1, 20m, 115_000m);
        Assert.Equal(110_000m, cost2);

        // Xuất 30 cái -> tồn về 0 nhưng vẫn giữ MAC 110.000 để tham chiếu
        var (afterZeroStock, costAtZero) = MovingAverageCostCalculator.CalculateAfterOutbound(30m, cost2, 30m);
        Assert.Equal(0m, afterZeroStock);
        Assert.Equal(110_000m, costAtZero);

        // Bán âm xuống -5 khi đang bật xuất âm -> giá vốn tham chiếu vẫn giữ 110.000
        var (negativeStock, costAtNegative) = MovingAverageCostCalculator.CalculateAfterOutbound(0m, costAtZero, 5m);
        Assert.Equal(-5m, negativeStock);
        Assert.Equal(110_000m, costAtNegative);

        // Biên Q_tồn_cũ <= 0 (-5): nhập bù 20 cái giá 125.000 -> MAC lấy thẳng đơn giá nhập 125.000
        decimal costAfterNegative = MovingAverageCostCalculator.CalculateMovingAverageCost(
            negativeStock, costAtNegative, 20m, 125_000m);
        Assert.Equal(125_000m, costAfterNegative);
    }

    [Fact]
    public void CalculateMovingAverageCost_PreservesFourDecimalPrecisionForFractionalQuantities()
    {
        // Nhập 3.5 kg giá 12.3456/kg khi tồn cũ đang là 1.25 kg giá 10.0000/kg
        // Tổng = 12.5000 + 43.2096 = 55.7096 / 4.75 = 11.72833684... -> 11.7283
        decimal mac = MovingAverageCostCalculator.CalculateMovingAverageCost(
            1.25m, 10.0000m, 3.5m, 12.3456m);

        Assert.Equal(11.7283m, mac);
    }
}
