using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Abstractions;

public sealed record InventoryOpeningSnapshot(
    Guid ProductId,
    decimal BalanceQtyAfter,
    decimal AvgCostAfter);

public interface IAccountingDbContext
{
    DbSet<Category> Categories { get; }
    DbSet<Unit> Units { get; }
    DbSet<Product> Products { get; }
    DbSet<Partner> Partners { get; }

    DbSet<PurchaseInvoice> PurchaseInvoices { get; }
    DbSet<PurchaseInvoiceItem> PurchaseInvoiceItems { get; }
    DbSet<PurchaseReturn> PurchaseReturns { get; }
    DbSet<PurchaseReturnItem> PurchaseReturnItems { get; }
    DbSet<SalesInvoice> SalesInvoices { get; }
    DbSet<SalesInvoiceItem> SalesInvoiceItems { get; }
    DbSet<SalesReturn> SalesReturns { get; }
    DbSet<SalesReturnItem> SalesReturnItems { get; }
    DbSet<StocktakeVoucher> StocktakeVouchers { get; }
    DbSet<StocktakeVoucherItem> StocktakeVoucherItems { get; }
    DbSet<CashVoucher> CashVouchers { get; }
    DbSet<CashVoucherAllocation> CashVoucherAllocations { get; }

    DbSet<InventoryTransaction> InventoryTransactions { get; }
    DbSet<DebtTransaction> DebtTransactions { get; }
    DbSet<PeriodSnapshot> PeriodSnapshots { get; }
    DbSet<PeriodInventorySnapshot> PeriodInventorySnapshots { get; }
    DbSet<PeriodDebtSnapshot> PeriodDebtSnapshots { get; }
    DbSet<PeriodCashSnapshot> PeriodCashSnapshots { get; }

    DbSet<Role> Roles { get; }
    DbSet<User> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<PasswordResetRequest> PasswordResetRequests { get; }
    DbSet<SystemSetting> SystemSettings { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<PeriodLock> PeriodLocks { get; }
    DbSet<DocumentSequence> DocumentSequences { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<IAsyncDisposable> BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task CommitTransactionAsync(CancellationToken cancellationToken = default);
    Task RollbackTransactionAsync(CancellationToken cancellationToken = default);
    Task LockProductsForUpdateAsync(IEnumerable<Guid> productIds, CancellationToken cancellationToken = default);
    Task LockPartnersForUpdateAsync(IEnumerable<Guid> partnerIds, CancellationToken cancellationToken = default);
    Task AcquireTransactionLockAsync(string lockKey, CancellationToken cancellationToken = default);

    Task<Dictionary<Guid, InventoryOpeningSnapshot>> GetOpeningInventorySnapshotsBeforeAsync(
        IEnumerable<Guid> productIds,
        DateTimeOffset beforeTransactionDateUtc,
        CancellationToken cancellationToken = default);

    Task<Dictionary<Guid, DateTimeOffset>> GetLatestInventoryTransactionDatesAsync(
        IEnumerable<Guid> productIds,
        CancellationToken cancellationToken = default);

    Task<int> GetNextDocumentSequenceAsync(
        string prefixKey,
        int count = 1,
        CancellationToken cancellationToken = default);

    Task SyncDocumentSequenceFloorAsync(
        string prefixKey,
        int usedNumber,
        CancellationToken cancellationToken = default);
}
