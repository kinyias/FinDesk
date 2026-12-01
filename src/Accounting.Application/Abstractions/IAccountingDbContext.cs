using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Abstractions;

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
    DbSet<CashVoucher> CashVouchers { get; }
    DbSet<CashVoucherAllocation> CashVoucherAllocations { get; }

    DbSet<InventoryTransaction> InventoryTransactions { get; }
    DbSet<DebtTransaction> DebtTransactions { get; }

    DbSet<Role> Roles { get; }
    DbSet<User> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<SystemSetting> SystemSettings { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<PeriodLock> PeriodLocks { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<IAsyncDisposable> BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task CommitTransactionAsync(CancellationToken cancellationToken = default);
    Task RollbackTransactionAsync(CancellationToken cancellationToken = default);
    Task LockProductsForUpdateAsync(IEnumerable<Guid> productIds, CancellationToken cancellationToken = default);
    Task LockPartnersForUpdateAsync(IEnumerable<Guid> partnerIds, CancellationToken cancellationToken = default);
    Task AcquireTransactionLockAsync(string lockKey, CancellationToken cancellationToken = default);
}
