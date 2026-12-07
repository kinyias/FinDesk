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

    [Fact]
    public void ReplayLedger_SyncsSalesReturnAndCancelSaleCost_WhenBackdatedPurchaseChangesSaleMac()
    {
        DateTimeOffset t0 = new(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(7));
        Guid pnOld = Guid.NewGuid();
        Guid pnBackdated = Guid.NewGuid();
        Guid sale1 = Guid.NewGuid();
        Guid sale2 = Guid.NewGuid();
        Guid salesReturn1 = Guid.NewGuid();

        var entries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            new(Guid.NewGuid(), InventoryRefType.Purchase, pnOld, 10m, 100_000m, 1_000_000m, t0, t0),
            // Nhập lùi ngày giữa PN cũ và 2 hóa đơn bán: 10 @ 60.000 -> MAC trước bán thành 80.000
            new(Guid.NewGuid(), InventoryRefType.Purchase, pnBackdated, 10m, 60_000m, 600_000m, t0.AddDays(1), t0.AddDays(5)),
            // Sale 1 (bán 5 cái) -> MAC = 80.000 -> tồn = 15, pool = 1.200.000
            new(Guid.NewGuid(), InventoryRefType.Sale, sale1, -5m, 100_000m, -500_000m, t0.AddDays(2), t0.AddDays(2)),
            // Sale 2 (bán 5 cái) -> MAC = 80.000 -> tồn = 10, pool = 800.000
            new(Guid.NewGuid(), InventoryRefType.Sale, sale2, -5m, 100_000m, -500_000m, t0.AddDays(2).AddHours(1), t0.AddDays(2).AddHours(1)),
            // Khách trả 2 cái từ Sale 1 (ban đầu chụp 100k, replay phải đồng bộ thành 80.000!) -> tồn = 12, pool = 960.000, MAC = 80.000
            new(Guid.NewGuid(), InventoryRefType.SalesReturn, salesReturn1, 2m, 100_000m, 200_000m, t0.AddDays(3), t0.AddDays(3), sale1),
            // Hủy Sale 2 (+5 cái, replay phải đồng bộ thành 80.000!) -> tồn = 17, pool = 1.360.000, MAC = 80.000
            new(Guid.NewGuid(), InventoryRefType.CancelSale, sale2, 5m, 100_000m, 500_000m, t0.AddDays(4), t0.AddDays(4))
        };

        var result = MovingAverageCostCalculator.ReplayLedger(0m, 0m, entries, allowNegativeStock: false);

        Assert.Equal(17m, result.FinalStock);
        Assert.Equal(80_000m, result.FinalAvgCost);

        var returnStep = result.Steps.First(s => s.RefType == InventoryRefType.SalesReturn);
        Assert.Equal(80_000m, returnStep.UnitCost);
        Assert.Equal(160_000m, returnStep.TotalCostChange);

        var cancelSaleStep = result.Steps.First(s => s.RefType == InventoryRefType.CancelSale);
        Assert.Equal(80_000m, cancelSaleStep.UnitCost);
        Assert.Equal(400_000m, cancelSaleStep.TotalCostChange);
    }

    [Fact]
    public void ReplayLedger_SameTimestampPurchaseSaleAndLaterCancelPurchase_PairsCancelDirectlyAfterPurchase()
    {
        DateTimeOffset tSame = new(2026, 3, 5, 9, 0, 0, TimeSpan.FromHours(7));
        Guid pn1 = Guid.NewGuid();
        Guid pnCancelled = Guid.NewGuid();
        Guid sale = Guid.NewGuid();

        var entries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            // Tồn ban đầu nhập 10 @ 100k lúc tSame
            new(Guid.NewGuid(), InventoryRefType.Purchase, pn1, 10m, 100_000m, 1_000_000m, tSame, tSame.AddMinutes(-1)),
            // PN2 nhập cùng ngày tSame 10 @ 200k, sau đó bán 5 cái cùng tSame, rồi sau nữa mới bấm Hủy PN2!
            new(Guid.NewGuid(), InventoryRefType.Purchase, pnCancelled, 10m, 200_000m, 2_000_000m, tSame, tSame),
            new(Guid.NewGuid(), InventoryRefType.Sale, sale, -5m, 0m, 0m, tSame, tSame.AddMinutes(5)),
            new(Guid.NewGuid(), InventoryRefType.CancelPurchase, pnCancelled, -10m, 200_000m, -2_000_000m, tSame, tSame.AddDays(1))
        };

        var result = MovingAverageCostCalculator.ReplayLedger(0m, 0m, entries, allowNegativeStock: false);

        Assert.Equal(5m, result.FinalStock);
        Assert.Equal(100_000m, result.FinalAvgCost);
        var saleStep = result.Steps.First(s => s.RefType == InventoryRefType.Sale);
        Assert.Equal(100_000m, saleStep.UnitCost);
    }

    [Fact]
    public void ReplayLedger_PurchaseReturnToZeroAndNegativePool_ClosesCleanlyAndPreservesAvgCost()
    {
        DateTimeOffset t0 = new(2026, 3, 10, 9, 0, 0, TimeSpan.FromHours(7));
        Guid pnCheap = Guid.NewGuid();
        Guid pnExpensive = Guid.NewGuid();
        Guid retExpensive = Guid.NewGuid();
        Guid retZero = Guid.NewGuid();

        // Case 1: Remaining stock > 0 nhưng giá trả lô cao khiến remainingPool < 0 -> giữ nguyên MAC hiện tại (25k) và ghi nhận xuất kho đúng giá vốn 25k
        var clampEntries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            new(Guid.NewGuid(), InventoryRefType.Purchase, pnCheap, 10m, 10_000m, 100_000m, t0, t0),
            new(Guid.NewGuid(), InventoryRefType.Purchase, pnExpensive, 2m, 100_000m, 200_000m, t0.AddHours(1), t0.AddHours(1)),
            // Bán hết 10 cái @ 25k -> còn 2 cái, pool = 50k, AvgCost = 25k
            new(Guid.NewGuid(), InventoryRefType.Sale, Guid.NewGuid(), -10m, 0m, 0m, t0.AddHours(2), t0.AddHours(2)),
            // Trả 1 cái từ lô 100k khi pool chỉ còn 50k -> còn 1 cái, AvgCost giữ 25k, TotalCostChange = -25k, UnitCost = 25k
            new(Guid.NewGuid(), InventoryRefType.PurchaseReturn, retExpensive, -1m, 100_000m, -100_000m, t0.AddHours(3), t0.AddHours(3))
        };

        var clampResult = MovingAverageCostCalculator.ReplayLedger(0m, 0m, clampEntries, allowNegativeStock: false);
        Assert.Equal(1m, clampResult.FinalStock);
        Assert.Equal(25_000m, clampResult.FinalAvgCost);
        Assert.Equal(25_000m, clampResult.Steps.Sum(s => s.TotalCostChange));
        var retStep = clampResult.Steps.First(s => s.RefId == retExpensive);
        Assert.Equal(25_000m, retStep.UnitCost);
        Assert.Equal(-25_000m, retStep.TotalCostChange);

        // Case 2: Trả nốt 1 cái về tồn 0 -> đóng pool về 0
        clampEntries.Add(new(Guid.NewGuid(), InventoryRefType.PurchaseReturn, retZero, -1m, 100_000m, -100_000m, t0.AddHours(4), t0.AddHours(4)));
        var zeroResult = MovingAverageCostCalculator.ReplayLedger(0m, 0m, clampEntries, allowNegativeStock: false);
        Assert.Equal(0m, zeroResult.FinalStock);
        Assert.Equal(0m, zeroResult.FinalAvgCost);
        Assert.Equal(0m, zeroResult.Steps.Sum(s => s.TotalCostChange));
    }

    [Fact]
    public void ReplayLedger_StocktakeNegativeAndPositive_PreservesOrRecomputesMacCorrectly()
    {
        DateTimeOffset t0 = new(2026, 4, 1, 9, 0, 0, TimeSpan.FromHours(7));
        Guid pn1 = Guid.NewGuid();
        Guid kkDec = Guid.NewGuid();
        Guid kkIncSame = Guid.NewGuid();
        Guid kkIncDiff = Guid.NewGuid();

        // 1. Nhập 10 @ 100.000 -> Tồn = 10, MAC = 100.000
        // 2. Kiểm kê giảm 3 (hao hụt) -> xuất theo MAC 100.000 -> Tồn = 7, MAC giữ nguyên 100.000
        // 3. Kiểm kê tăng 3 với đơn giá = MAC hiện tại (100.000) -> Tồn = 10, MAC giữ nguyên 100.000
        // 4. Kiểm kê tăng 10 với đơn giá lô mới 120.000 -> Tồn = 20, MAC mới = (10*100k + 10*120k)/20 = 110.000
        var entries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            new(Guid.NewGuid(), InventoryRefType.Purchase, pn1, 10m, 100_000m, 1_000_000m, t0, t0),
            new(Guid.NewGuid(), InventoryRefType.Stocktake, kkDec, -3m, 0m, 0m, t0.AddHours(1), t0.AddHours(1)),
            new(Guid.NewGuid(), InventoryRefType.Stocktake, kkIncSame, 3m, 100_000m, 300_000m, t0.AddHours(2), t0.AddHours(2)),
            new(Guid.NewGuid(), InventoryRefType.Stocktake, kkIncDiff, 10m, 120_000m, 1_200_000m, t0.AddHours(3), t0.AddHours(3))
        };

        var result = MovingAverageCostCalculator.ReplayLedger(0m, 0m, entries, allowNegativeStock: false);

        Assert.Equal(20m, result.FinalStock);
        Assert.Equal(110_000m, result.FinalAvgCost);

        var decStep = result.Steps.First(s => s.RefId == kkDec);
        Assert.Equal(100_000m, decStep.UnitCost);
        Assert.Equal(-300_000m, decStep.TotalCostChange);
        Assert.Equal(7m, decStep.BalanceQtyAfter);
        Assert.Equal(100_000m, decStep.AvgCostAfter);

        var incSameStep = result.Steps.First(s => s.RefId == kkIncSame);
        Assert.Equal(10m, incSameStep.BalanceQtyAfter);
        Assert.Equal(100_000m, incSameStep.AvgCostAfter);
    }

    [Fact]
    public void ReplayLedger_StocktakeNegativeBelowZero_ThrowsWhenNegativeStockDisallowed()
    {
        DateTimeOffset t0 = new(2026, 4, 2, 9, 0, 0, TimeSpan.FromHours(7));
        var entries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            new(Guid.NewGuid(), InventoryRefType.Stocktake, Guid.NewGuid(), -5m, 0m, 0m, t0, t0)
        };

        Assert.Throws<InvalidOperationException>(() =>
            MovingAverageCostCalculator.ReplayLedger(3m, 50_000m, entries, allowNegativeStock: false));
    }

    [Fact]
    public void ReplayLedger_StocktakeWithActualQtyAnchor_RecomputesVarianceWhenBackdatedPurchaseInsertedBefore()
    {
        DateTimeOffset t0 = new(2026, 4, 5, 9, 0, 0, TimeSpan.FromHours(7));
        Guid pn1 = Guid.NewGuid();
        Guid pnBackdated = Guid.NewGuid();
        Guid kk1 = Guid.NewGuid();

        // Ban đầu: nhập 10 @ 100k, kiểm kê thực tế 12 (lệch +2, giá vốn 100k).
        // Sau đó chèn thêm phiếu nhập lùi ngày trước kiểm kê: +5 @ 80k (tồn trước kiểm kê thành 15, MAC = 93.333,3333).
        // Khi replay với StocktakeActualQty = 12, kiểm kê tự đổi từ +2 thành -3 (xuất hao hụt theo MAC 93.333,3333) để giữ đúng tồn thực tế 12!
        var entries = new List<MovingAverageCostCalculator.LedgerReplayEntry>
        {
            new(Guid.NewGuid(), InventoryRefType.Purchase, pn1, 10m, 100_000m, 1_000_000m, t0, t0),
            new(Guid.NewGuid(), InventoryRefType.Purchase, pnBackdated, 5m, 80_000m, 400_000m, t0.AddHours(1), t0.AddDays(2)),
            new(Guid.NewGuid(), InventoryRefType.Stocktake, kk1, 2m, 100_000m, 200_000m, t0.AddHours(2), t0.AddHours(2), StocktakeActualQty: 12m)
        };

        var result = MovingAverageCostCalculator.ReplayLedger(0m, 0m, entries, allowNegativeStock: false);

        Assert.Equal(12m, result.FinalStock);
        decimal expectedMac = AccountingMath.RoundUnitPrice(1_400_000m / 15m);
        Assert.Equal(expectedMac, result.FinalAvgCost);

        var kkStep = result.Steps.First(s => s.RefId == kk1);
        Assert.Equal(-3m, kkStep.QtyChange);
        Assert.Equal(expectedMac, kkStep.UnitCost);
        Assert.Equal(AccountingMath.RoundMoney(-3m * expectedMac), kkStep.TotalCostChange);
        Assert.Equal(12m, kkStep.BalanceQtyAfter);
    }
}
