using System.Data;
using System.Globalization;
using System.Reflection;
using Accounting.Application.Abstractions;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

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
    public DbSet<StocktakeVoucher> StocktakeVouchers => Set<StocktakeVoucher>();
    public DbSet<StocktakeVoucherItem> StocktakeVoucherItems => Set<StocktakeVoucherItem>();
    public DbSet<CashVoucher> CashVouchers => Set<CashVoucher>();
    public DbSet<CashVoucherAllocation> CashVoucherAllocations => Set<CashVoucherAllocation>();

    public DbSet<InventoryTransaction> InventoryTransactions => Set<InventoryTransaction>();
    public DbSet<DebtTransaction> DebtTransactions => Set<DebtTransaction>();

    public DbSet<PeriodSnapshot> PeriodSnapshots => Set<PeriodSnapshot>();
    public DbSet<PeriodInventorySnapshot> PeriodInventorySnapshots => Set<PeriodInventorySnapshot>();
    public DbSet<PeriodDebtSnapshot> PeriodDebtSnapshots => Set<PeriodDebtSnapshot>();
    public DbSet<PeriodCashSnapshot> PeriodCashSnapshots => Set<PeriodCashSnapshot>();

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetRequest> PasswordResetRequests => Set<PasswordResetRequest>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<PeriodLock> PeriodLocks => Set<PeriodLock>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();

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

    public async Task<Dictionary<Guid, InventoryOpeningSnapshot>> GetOpeningInventorySnapshotsBeforeAsync(
        IEnumerable<Guid> productIds,
        DateTimeOffset beforeTransactionDateUtc,
        CancellationToken cancellationToken = default)
    {
        Guid[] ids = productIds.Distinct().ToArray();
        Dictionary<Guid, InventoryOpeningSnapshot> result = new(ids.Length);
        if (ids.Length == 0)
        {
            return result;
        }

        DateTimeOffset beforeUtc = beforeTransactionDateUtc.ToUniversalTime();
        NpgsqlConnection conn = (NpgsqlConnection)Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(cancellationToken);
        }

        await using NpgsqlCommand cmd = new(
            """
            SELECT p."ProductId", latest."BalanceQtyAfter", latest."AvgCostAfter"
            FROM unnest(@p_ids) AS p("ProductId")
            CROSS JOIN LATERAL (
                SELECT t."BalanceQtyAfter", t."AvgCostAfter"
                FROM "InventoryTransactions" t
                WHERE t."ProductId" = p."ProductId"
                  AND t."IsVoided" = false
                  AND t."TransactionDate" < @p_before
                ORDER BY t."TransactionDate" DESC, t."CreatedAt" DESC, t."Id" DESC
                LIMIT 1
            ) latest;
            """,
            conn,
            Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction);

        cmd.Parameters.Add("p_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = ids;
        cmd.Parameters.Add("p_before", NpgsqlDbType.TimestampTz).Value = beforeUtc;

        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            Guid productId = reader.GetGuid(0);
            result[productId] = new InventoryOpeningSnapshot(
                productId,
                reader.GetDecimal(1),
                reader.GetDecimal(2));
        }

        return result;
    }

    public async Task<Dictionary<Guid, DateTimeOffset>> GetLatestInventoryTransactionDatesAsync(
        IEnumerable<Guid> productIds,
        CancellationToken cancellationToken = default)
    {
        Guid[] ids = productIds.Distinct().ToArray();
        Dictionary<Guid, DateTimeOffset> result = new(ids.Length);
        if (ids.Length == 0)
        {
            return result;
        }

        NpgsqlConnection conn = (NpgsqlConnection)Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(cancellationToken);
        }

        await using NpgsqlCommand cmd = new(
            """
            SELECT p."ProductId", latest."TransactionDate"
            FROM unnest(@p_ids) AS p("ProductId")
            CROSS JOIN LATERAL (
                SELECT t."TransactionDate"
                FROM "InventoryTransactions" t
                WHERE t."ProductId" = p."ProductId"
                  AND t."IsVoided" = false
                ORDER BY t."TransactionDate" DESC, t."CreatedAt" DESC, t."Id" DESC
                LIMIT 1
            ) latest;
            """,
            conn,
            Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction);

        cmd.Parameters.Add("p_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = ids;

        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            Guid productId = reader.GetGuid(0);
            result[productId] = reader.GetFieldValue<DateTimeOffset>(1).ToUniversalTime();
        }

        return result;
    }

    public async Task<int> GetNextDocumentSequenceAsync(
        string prefixKey,
        int count = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefixKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        NpgsqlConnection conn = (NpgsqlConnection)Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(cancellationToken);
        }

        await using NpgsqlCommand cmd = new(
            """
            INSERT INTO "DocumentSequences" ("PrefixKey", "LastNumber", "UpdatedAt")
            VALUES (@p_key, @p_count, NOW())
            ON CONFLICT ("PrefixKey")
            DO UPDATE SET
                "LastNumber" = "DocumentSequences"."LastNumber" + @p_count,
                "UpdatedAt" = NOW()
            RETURNING "LastNumber";
            """,
            conn,
            Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction);

        cmd.Parameters.Add("p_key", NpgsqlDbType.Varchar).Value = prefixKey;
        cmd.Parameters.Add("p_count", NpgsqlDbType.Integer).Value = count;

        object? scalar = await cmd.ExecuteScalarAsync(cancellationToken);
        int lastNumber = Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
        return lastNumber - count + 1;
    }

    public async Task SyncDocumentSequenceFloorAsync(
        string prefixKey,
        int usedNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(prefixKey) || usedNumber <= 0)
        {
            return;
        }

        NpgsqlConnection conn = (NpgsqlConnection)Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(cancellationToken);
        }

        await using NpgsqlCommand cmd = new(
            """
            INSERT INTO "DocumentSequences" ("PrefixKey", "LastNumber", "UpdatedAt")
            VALUES (@p_key, @p_num, NOW())
            ON CONFLICT ("PrefixKey")
            DO UPDATE SET
                "LastNumber" = GREATEST("DocumentSequences"."LastNumber", EXCLUDED."LastNumber"),
                "UpdatedAt" = NOW();
            """,
            conn,
            Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction);

        cmd.Parameters.Add("p_key", NpgsqlDbType.Varchar).Value = prefixKey;
        cmd.Parameters.Add("p_num", NpgsqlDbType.Integer).Value = usedNumber;

        await cmd.ExecuteNonQueryAsync(cancellationToken);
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
