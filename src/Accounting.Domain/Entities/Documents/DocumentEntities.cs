using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;

namespace Accounting.Domain.Entities.Documents;

public sealed class PurchaseInvoice : AuditableEntity, IConcurrencyToken
{
    public string Code { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public Partner? Supplier { get; set; }
    public DateTimeOffset InvoiceDate { get; set; } = DateTimeOffset.UtcNow;

    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal ExtraCost { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public string? Notes { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }
    public uint RowVersion { get; set; }

    public ICollection<PurchaseInvoiceItem> Items { get; set; } = [];
}

public sealed class PurchaseInvoiceItem : BaseEntity
{
    public Guid PurchaseInvoiceId { get; set; }
    public PurchaseInvoice? PurchaseInvoice { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal AllocatedCost { get; set; }
    public decimal NetUnitCost { get; set; }
    public decimal TotalLineAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class SalesInvoice : AuditableEntity, IConcurrencyToken
{
    public string Code { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public Partner? Customer { get; set; }
    public DateTimeOffset InvoiceDate { get; set; } = DateTimeOffset.UtcNow;

    public string? RecipientName { get; set; }
    public string? DeliveryPhone { get; set; }
    public string? DeliveryAddress { get; set; }

    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public string? Notes { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }
    public uint RowVersion { get; set; }

    public ICollection<SalesInvoiceItem> Items { get; set; } = [];
}

public sealed class SalesInvoiceItem : BaseEntity
{
    public SalesInvoiceItem()
    {
    }

    public SalesInvoiceItem(Guid id) : base(id)
    {
    }

    public Guid SalesInvoiceId { get; set; }
    public SalesInvoice? SalesInvoice { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal UnitCostSnapshot { get; set; }
    public decimal TotalLineAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class CashVoucher : AuditableEntity, IConcurrencyToken
{
    public string Code { get; set; } = string.Empty;
    public VoucherType VoucherType { get; set; }
    public VoucherCategory Category { get; set; }
    public Guid? PartnerId { get; set; }
    public Partner? Partner { get; set; }
    public Guid? ReferenceInvoiceId { get; set; }
    public string? ReferenceInvoiceCode { get; set; }

    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public DateTimeOffset VoucherDate { get; set; } = DateTimeOffset.UtcNow;
    public string? Description { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Completed;
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }
    public uint RowVersion { get; set; }

    public ICollection<CashVoucherAllocation> Allocations { get; set; } = [];
}

public sealed class CashVoucherAllocation : BaseEntity
{
    public Guid CashVoucherId { get; set; }
    public CashVoucher? CashVoucher { get; set; }
    public Guid InvoiceId { get; set; }
    public string InvoiceCode { get; set; } = string.Empty;
    public string InvoiceType { get; set; } = string.Empty; // "SalesInvoice" | "PurchaseInvoice"
    public decimal AllocatedAmount { get; set; }
}

public sealed class PurchaseReturn : AuditableEntity, IConcurrencyToken
{
    public string Code { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public Partner? Supplier { get; set; }
    public Guid? PurchaseInvoiceId { get; set; }
    public PurchaseInvoice? PurchaseInvoice { get; set; }
    public DateTimeOffset ReturnDate { get; set; } = DateTimeOffset.UtcNow;

    public decimal TotalAmount { get; set; }
    public decimal RefundedAmount { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Completed;
    public string? Notes { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }
    public uint RowVersion { get; set; }

    public ICollection<PurchaseReturnItem> Items { get; set; } = [];
}

public sealed class PurchaseReturnItem : BaseEntity
{
    public Guid PurchaseReturnId { get; set; }
    public PurchaseReturn? PurchaseReturn { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? PurchaseInvoiceItemId { get; set; }

    public decimal Quantity { get; set; }
    public decimal ReturnUnitCost { get; set; }
    public decimal TotalLineAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class SalesReturn : AuditableEntity, IConcurrencyToken
{
    public string Code { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public Partner? Customer { get; set; }
    public Guid SalesInvoiceId { get; set; }
    public SalesInvoice? SalesInvoice { get; set; }
    public DateTimeOffset ReturnDate { get; set; } = DateTimeOffset.UtcNow;

    public decimal TotalAmount { get; set; }
    public decimal RefundedAmount { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Completed;
    public string? Notes { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }
    public uint RowVersion { get; set; }

    public ICollection<SalesReturnItem> Items { get; set; } = [];
}

public sealed class SalesReturnItem : BaseEntity
{
    public Guid SalesReturnId { get; set; }
    public SalesReturn? SalesReturn { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid? SalesInvoiceItemId { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCostSnapshot { get; set; }
    public decimal TotalLineAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class StocktakeVoucher : AuditableEntity, IConcurrencyToken
{
    public string Code { get; set; } = string.Empty;
    public DateTimeOffset StocktakeDate { get; set; } = DateTimeOffset.UtcNow;

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public string? Notes { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }
    public uint RowVersion { get; set; }

    public ICollection<StocktakeVoucherItem> Items { get; set; } = [];
}

public sealed class StocktakeVoucherItem : BaseEntity
{
    public Guid StocktakeVoucherId { get; set; }
    public StocktakeVoucher? StocktakeVoucher { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    public decimal SystemQty { get; set; }
    public decimal ActualQty { get; set; }
    public decimal VarianceQty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal VarianceValue { get; set; }
    public string? Notes { get; set; }
}
