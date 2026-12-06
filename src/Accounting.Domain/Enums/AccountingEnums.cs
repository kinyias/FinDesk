namespace Accounting.Domain.Enums;

public enum PartnerType
{
    Customer = 1,
    Supplier = 2,
    Both = 3
}

public enum InvoiceStatus
{
    Draft = 0,
    Completed = 1,
    Cancelled = 2
}

public enum VoucherType
{
    Receipt = 1,
    Payment = 2
}

public enum VoucherCategory
{
    CustomerDebtCollection = 1,
    SupplierDebtPayment = 2,
    OperatingExpense = 3,
    OtherIncome = 4,
    OtherExpense = 5,
    SalesRefund = 6,
    PurchaseRefund = 7
}

public enum PaymentMethod
{
    Cash = 1,
    BankTransfer = 2
}

public enum InventoryRefType
{
    Purchase = 1,
    Sale = 2,
    CancelPurchase = 3,
    CancelSale = 4,
    PurchaseReturn = 5,
    SalesReturn = 6,
    Adjustment = 7,
    Stocktake = 8
}

public enum DebtType
{
    Receivable = 1,
    Payable = 2
}

public enum DebtRefType
{
    SalesInvoice = 1,
    PurchaseInvoice = 2,
    CashVoucher = 3,
    CancelSalesInvoice = 4,
    CancelPurchaseInvoice = 5,
    SalesReturn = 6,
    PurchaseReturn = 7,
    OpeningBalance = 8,
    Adjustment = 9
}

public enum UserRole
{
    Admin = 1,
    Accountant = 2,
    SalesStaff = 3
}

public enum PasswordResetStatus
{
    Pending = 1,
    CodeIssued = 2,
    Completed = 3,
    Rejected = 4,
    Revoked = 5
}
