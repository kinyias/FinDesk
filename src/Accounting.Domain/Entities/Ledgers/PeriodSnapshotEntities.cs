using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;

namespace Accounting.Domain.Entities.Ledgers;

public sealed class PeriodSnapshot : BaseEntity
{
    public DateOnly LockDate { get; set; }
    public DateTimeOffset CutoffUtc { get; set; }
    public Guid? PeriodLockId { get; set; }
    public PeriodLock? PeriodLock { get; set; }
    public DateTimeOffset GeneratedAt { get; set; } = DateTimeOffset.UtcNow;
    public string GeneratedBy { get; set; } = "system";

    public int InventoryRowCount { get; set; }
    public int DebtRowCount { get; set; }
    public int CashRowCount { get; set; }

    public ICollection<PeriodInventorySnapshot> InventoryItems { get; set; } = new List<PeriodInventorySnapshot>();
    public ICollection<PeriodDebtSnapshot> DebtItems { get; set; } = new List<PeriodDebtSnapshot>();
    public ICollection<PeriodCashSnapshot> CashItems { get; set; } = new List<PeriodCashSnapshot>();
}

public sealed class PeriodInventorySnapshot : BaseEntity
{
    public Guid PeriodSnapshotId { get; set; }
    public PeriodSnapshot? PeriodSnapshot { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    public decimal ClosingQty { get; set; }
    public decimal ClosingValue { get; set; }
    public decimal ClosingAvgCost { get; set; }
}

public sealed class PeriodDebtSnapshot : BaseEntity
{
    public Guid PeriodSnapshotId { get; set; }
    public PeriodSnapshot? PeriodSnapshot { get; set; }
    public Guid PartnerId { get; set; }
    public Partner? Partner { get; set; }
    public DebtType DebtType { get; set; }

    public decimal ClosingDebt { get; set; }
}

public sealed class PeriodCashSnapshot : BaseEntity
{
    public Guid PeriodSnapshotId { get; set; }
    public PeriodSnapshot? PeriodSnapshot { get; set; }
    public PaymentMethod PaymentMethod { get; set; }

    public decimal ClosingBalance { get; set; }
}
