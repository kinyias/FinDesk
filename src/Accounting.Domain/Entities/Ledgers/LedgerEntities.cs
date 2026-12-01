using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;

namespace Accounting.Domain.Entities.Ledgers;

public sealed class InventoryTransaction : BaseEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public DateTimeOffset TransactionDate { get; set; }
    public InventoryRefType RefType { get; set; }
    public Guid RefId { get; set; }
    public string RefCode { get; set; } = string.Empty;

    public decimal QtyChange { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCostChange { get; set; }
    public decimal BalanceQtyAfter { get; set; }
    public decimal AvgCostAfter { get; set; }

    public string? Notes { get; set; }
    public bool IsVoided { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedBy { get; set; } = "system";
}

public sealed class DebtTransaction : BaseEntity
{
    public Guid PartnerId { get; set; }
    public Partner? Partner { get; set; }
    public DebtType DebtType { get; set; }
    public DateTimeOffset TransactionDate { get; set; }
    public DebtRefType RefType { get; set; }
    public Guid RefId { get; set; }
    public string RefCode { get; set; } = string.Empty;

    public decimal AmountChange { get; set; }
    public decimal BalanceAfter { get; set; }

    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedBy { get; set; } = "system";
}
