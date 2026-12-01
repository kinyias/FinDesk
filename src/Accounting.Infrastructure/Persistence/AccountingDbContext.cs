using System.Data;
using System.Reflection;
using Accounting.Application.Abstractions;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Accounting.Infrastructure.Persistence;

public sealed class AccountingDbContext(DbContextOptions<AccountingDbContext> options)
    : DbContext(options), IAccountingDbContext
{
    private IDbContextTransaction? _currentTransaction;

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Partner> Partners => Set<Partner>();

    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseInvoiceItem> PurchaseInvoiceItems => Set<PurchaseInvoiceItem>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnItem> PurchaseReturnItems => Set<PurchaseReturnItem>();
    public DbSet<SalesInvoice> SalesInvoices => Set<SalesInvoice>();
    public DbSet<SalesInvoiceItem> SalesInvoiceItems => Set<SalesInvoiceItem>();
    public DbSet<SalesReturn> SalesReturns => Set<SalesReturn>();
    public DbSet<SalesReturnItem> SalesReturnItems => Set<SalesReturnItem>();
    public DbSet<CashVoucher> CashVouchers => Set<CashVoucher>();
    public DbSet<CashVoucherAllocation> CashVoucherAllocations => Set<CashVoucherAllocation>();

    public DbSet<InventoryTransaction> InventoryTransactions => Set<InventoryTransaction>();
    public DbSet<DebtTransaction> DebtTransactions => Set<DebtTransaction>();

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<PeriodLock> PeriodLocks => Set<PeriodLock>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.HasPostgresExtension("unaccent");

        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
    }

    public async Task<IAsyncDisposable> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_currentTransaction is not null)
        {
            return _currentTransaction;
        }

        _currentTransaction = await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        return _currentTransaction;
    }

    public async Task CommitTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_currentTransaction is null)
        {
            return;
        }

        try
        {
            await _currentTransaction.CommitAsync(cancellationToken);
        }
        finally
        {
            await _currentTransaction.DisposeAsync();
            _currentTransaction = null;
        }
    }

    public async Task RollbackTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_currentTransaction is null)
        {
            return;
        }

        try
        {
            await _currentTransaction.RollbackAsync(cancellationToken);
        }
        finally
        {
            await _currentTransaction.DisposeAsync();
            _currentTransaction = null;
        }
    }

    public async Task LockProductsForUpdateAsync(
        IEnumerable<Guid> productIds,
        CancellationToken cancellationToken = default)
    {
        Guid[] sortedIds = productIds.Distinct().OrderBy(id => id).ToArray();
        if (sortedIds.Length == 0)
        {
            return;
        }

        await Database.ExecuteSqlRawAsync(
            "SELECT \"Id\" FROM \"Products\" WHERE \"Id\" = ANY(@p0) ORDER BY \"Id\" FOR UPDATE",
            [sortedIds],
            cancellationToken);
    }

    public async Task LockPartnersForUpdateAsync(
        IEnumerable<Guid> partnerIds,
        CancellationToken cancellationToken = default)
    {
        Guid[] sortedIds = partnerIds.Distinct().OrderBy(id => id).ToArray();
        if (sortedIds.Length == 0)
        {
            return;
        }

        await Database.ExecuteSqlRawAsync(
            "SELECT \"Id\" FROM \"Partners\" WHERE \"Id\" = ANY(@p0) ORDER BY \"Id\" FOR UPDATE",
            [sortedIds],
            cancellationToken);
    }

    public async Task AcquireTransactionLockAsync(
        string lockKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockKey);
        await Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtext(@p0)::bigint)",
            [lockKey],
            cancellationToken);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        NormalizeDateTimeOffsetsToUtc();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void NormalizeDateTimeOffsetsToUtc()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (var prop in entry.Properties)
            {
                if (prop.Metadata.ClrType == typeof(DateTimeOffset) &&
                    prop.CurrentValue is DateTimeOffset dto &&
                    dto.Offset != TimeSpan.Zero)
                {
                    prop.CurrentValue = dto.ToUniversalTime();
                }
                else if (prop.Metadata.ClrType == typeof(DateTimeOffset?) &&
                         prop.CurrentValue is DateTimeOffset nullableDto &&
                         nullableDto.Offset != TimeSpan.Zero)
                {
                    prop.CurrentValue = (DateTimeOffset?)nullableDto.ToUniversalTime();
                }
            }
        }
    }
}
