using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class RecalculateLedgerTests
{
    [Fact]
    public void ReplayLedger_BackdatedPurchaseAndCancelAndReturn_MatchesExactHandCalculatedExcel()
    {
        DateTimeOffset t0 = new(2026, 1, 1, 9, 0, 0, TimeSpan.FromHours(7));
        Guid inv1 = Guid.NewGuid();
        Guid inv0 = Guid.NewGuid();
        Guid inv2 = Guid.NewGuid();
        Guid sale1 = Guid.NewGuid();
        Guid ret1 = Guid.NewGuid();

        var entries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            new(Guid.NewGuid(), InventoryRefType.Purchase, inv1, 10m, 100_000m, 1_000_000m, t0, t0),
            new(Guid.NewGuid(), InventoryRefType.Purchase, inv0, 20m, 85_000m, 1_700_000m, t0.AddDays(1), t0.AddDays(5)), // nhập lùi ngày
            new(Guid.NewGuid(), InventoryRefType.Purchase, inv2, 10m, 130_000m, 1_300_000m, t0.AddDays(2), t0.AddDays(2)),
            new(Guid.NewGuid(), InventoryRefType.CancelPurchase, inv2, -10m, 130_000m, -1_300_000m, t0.AddDays(2), t0.AddDays(6)), // hủy PN-2
            new(Guid.NewGuid(), InventoryRefType.Sale, sale1, -6m, 0m, 0m, t0.AddDays(3), t0.AddDays(3)),
            new(Guid.NewGuid(), InventoryRefType.PurchaseReturn, ret1, -4m, 100_000m, -400_000m, t0.AddDays(4), t0.AddDays(7))
        };

        var result = MovingAverageCostCalculator.ReplayLedger(0m, 0m, entries, allowNegativeStock: false);

        Assert.Equal(20m, result.FinalStock);
        Assert.Equal(88_000m, result.FinalAvgCost);

        // Kiểm tra Sale HD-1 (t0 + 3d) tự cập nhật UnitCost = 90.000
        var saleStep = result.Steps.First(s => s.RefId == sale1);
        Assert.Equal(90_000m, saleStep.UnitCost);
        Assert.Equal(-540_000m, saleStep.TotalCostChange);
        Assert.Equal(24m, saleStep.BalanceQtyAfter);
        Assert.Equal(90_000m, saleStep.AvgCostAfter);
    }

    [Fact]
    public void ReplayLedger_AllowNegativeStockResetsMacOnCompensatingPurchase_AndBlocksWhenDisabled()
    {
        DateTimeOffset t0 = new(2026, 2, 1, 9, 0, 0, TimeSpan.FromHours(7));
        Guid saleNeg = Guid.NewGuid();
        Guid compPurchase = Guid.NewGuid();

        var entries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            new(Guid.NewGuid(), InventoryRefType.Sale, saleNeg, -5m, 0m, 0m, t0, t0),
            new(Guid.NewGuid(), InventoryRefType.Purchase, compPurchase, 15m, 120_000m, 1_800_000m, t0.AddHours(2), t0.AddHours(2))
        };

        Assert.Throws<InvalidOperationException>(() =>
            MovingAverageCostCalculator.ReplayLedger(2m, 100_000m, entries, allowNegativeStock: false));

        var allowed = MovingAverageCostCalculator.ReplayLedger(2m, 100_000m, entries, allowNegativeStock: true);
        Assert.Equal(-3m, allowed.Steps[0].BalanceQtyAfter);
        Assert.Equal(100_000m, allowed.Steps[0].UnitCost);

        // Khi Q_tồn_cũ = -3 <= 0 -> lô nhập bù 15 cái giá 120.000 thiết lập MAC mới = 120.000
        Assert.Equal(12m, allowed.FinalStock);
        Assert.Equal(120_000m, allowed.FinalAvgCost);
    }
}
