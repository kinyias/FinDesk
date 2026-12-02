using System.Data;
using System.Globalization;
using Accounting.Application.Abstractions;
using Accounting.Application.Features.SystemSettings;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Accounting.Infrastructure.Persistence;

public sealed class PeriodSnapshotService(
    AccountingDbContext dbContext,
    IDateTimeProvider dateTimeProvider) : IPeriodSnapshotService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<PeriodSnapshotInfoDto> BuildOrRefreshForLockAsync(
        DateOnly lockDate,
        Guid? periodLockId,
        string generatedBy,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset cutoffUtc = new DateTimeOffset(
            lockDate.AddDays(1),
            TimeOnly.MinValue,
            VietnamOffset).ToUniversalTime();

        Guid snapshotId = Guid.CreateVersion7();
        DateTimeOffset generatedAt = dateTimeProvider.UtcNow;
        string actor = string.IsNullOrWhiteSpace(generatedBy) ? "system" : generatedBy.Trim();
        string lockDateStr = lockDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        DateOnly? maxActiveLockDate = await dbContext.PeriodLocks
            .AsNoTracking()
            .Where(pl => pl.IsActive)
            .MaxAsync(pl => (DateOnly?)pl.LockDate, cancellationToken);

        var prev = maxActiveLockDate.HasValue
            ? await dbContext.PeriodSnapshots
                .AsNoTracking()
                .Where(ps => ps.LockDate < lockDate && ps.LockDate <= maxActiveLockDate.Value)
                .OrderByDescending(ps => ps.LockDate)
                .Select(ps => new { ps.Id, ps.CutoffUtc })
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        NpgsqlConnection conn = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(cancellationToken);
        }

        NpgsqlTransaction? tx = dbContext.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                DELETE FROM "PeriodSnapshots"
                WHERE "LockDate" >= CAST(@LockDateStr AS date);
                """,
                new { LockDateStr = lockDateStr },
                transaction: tx,
                cancellationToken: cancellationToken));

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO "PeriodSnapshots"
                    ("Id", "LockDate", "CutoffUtc", "PeriodLockId", "GeneratedAt", "GeneratedBy", "InventoryRowCount", "DebtRowCount", "CashRowCount")
                VALUES
                    (@Id, CAST(@LockDateStr AS date), @CutoffUtc, @PeriodLockId, @GeneratedAt, @GeneratedBy, 0, 0, 0);
                """,
                new
                {
                    Id = snapshotId,
                    LockDateStr = lockDateStr,
                    CutoffUtc = cutoffUtc,
                    PeriodLockId = periodLockId,
                    GeneratedAt = generatedAt,
                    GeneratedBy = actor
                },
                transaction: tx,
                cancellationToken: cancellationToken));

        int invCount = prev is null
            ? await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "PeriodInventorySnapshots"
                        ("Id", "PeriodSnapshotId", "ProductId", "ClosingQty", "ClosingValue", "ClosingAvgCost")
                    SELECT gen_random_uuid(),
                           @SnapshotId,
                           t."ProductId",
                           ROUND(COALESCE(SUM(t."QtyChange"), 0), 4),
                           ROUND(COALESCE(SUM(t."TotalCostChange"), 0), 2),
                           CASE
                               WHEN ROUND(COALESCE(SUM(t."QtyChange"), 0), 4) > 0
                               THEN ROUND(ROUND(COALESCE(SUM(t."TotalCostChange"), 0), 2) / ROUND(COALESCE(SUM(t."QtyChange"), 0), 4), 2)
                               ELSE 0
                           END
                    FROM "InventoryTransactions" t
                    WHERE t."IsVoided" = false
                      AND t."TransactionDate" < @CutoffUtc
                    GROUP BY t."ProductId"
                    HAVING ROUND(COALESCE(SUM(t."QtyChange"), 0), 4) <> 0
                        OR ROUND(COALESCE(SUM(t."TotalCostChange"), 0), 2) <> 0;
                    """,
                    new { SnapshotId = snapshotId, CutoffUtc = cutoffUtc },
                    transaction: tx,
                    cancellationToken: cancellationToken))
            : await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "PeriodInventorySnapshots"
                        ("Id", "PeriodSnapshotId", "ProductId", "ClosingQty", "ClosingValue", "ClosingAvgCost")
                    SELECT gen_random_uuid(),
                           @SnapshotId,
                           u."ProductId",
                           ROUND(COALESCE(SUM(u.qty), 0), 4),
                           ROUND(COALESCE(SUM(u.val), 0), 2),
                           CASE
                               WHEN ROUND(COALESCE(SUM(u.qty), 0), 4) > 0
                               THEN ROUND(ROUND(COALESCE(SUM(u.val), 0), 2) / ROUND(COALESCE(SUM(u.qty), 0), 4), 2)
                               ELSE 0
                           END
                    FROM (
                        SELECT s."ProductId", s."ClosingQty" AS qty, s."ClosingValue" AS val
                        FROM "PeriodInventorySnapshots" s
                        WHERE s."PeriodSnapshotId" = @PrevSnapshotId
                        UNION ALL
                        SELECT t."ProductId", t."QtyChange" AS qty, t."TotalCostChange" AS val
                        FROM "InventoryTransactions" t
                        WHERE t."IsVoided" = false
                          AND t."TransactionDate" >= @PrevCutoffUtc
                          AND t."TransactionDate" < @CutoffUtc
                    ) u
                    GROUP BY u."ProductId"
                    HAVING ROUND(COALESCE(SUM(u.qty), 0), 4) <> 0
                        OR ROUND(COALESCE(SUM(u.val), 0), 2) <> 0;
                    """,
                    new
                    {
                        SnapshotId = snapshotId,
                        PrevSnapshotId = prev.Id,
                        PrevCutoffUtc = prev.CutoffUtc,
                        CutoffUtc = cutoffUtc
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));

        int debtCount = prev is null
            ? await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "PeriodDebtSnapshots"
                        ("Id", "PeriodSnapshotId", "PartnerId", "DebtType", "ClosingDebt")
                    SELECT gen_random_uuid(),
                           @SnapshotId,
                           d."PartnerId",
                           d."DebtType",
                           ROUND(COALESCE(SUM(d."AmountChange"), 0), 2)
                    FROM "DebtTransactions" d
                    WHERE d."TransactionDate" < @CutoffUtc
                    GROUP BY d."PartnerId", d."DebtType"
                    HAVING ROUND(COALESCE(SUM(d."AmountChange"), 0), 2) <> 0;
                    """,
                    new { SnapshotId = snapshotId, CutoffUtc = cutoffUtc },
                    transaction: tx,
                    cancellationToken: cancellationToken))
            : await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "PeriodDebtSnapshots"
                        ("Id", "PeriodSnapshotId", "PartnerId", "DebtType", "ClosingDebt")
                    SELECT gen_random_uuid(),
                           @SnapshotId,
                           u."PartnerId",
                           u."DebtType",
                           ROUND(COALESCE(SUM(u.amt), 0), 2)
                    FROM (
                        SELECT s."PartnerId", s."DebtType", s."ClosingDebt" AS amt
                        FROM "PeriodDebtSnapshots" s
                        WHERE s."PeriodSnapshotId" = @PrevSnapshotId
                        UNION ALL
                        SELECT d."PartnerId", d."DebtType", d."AmountChange" AS amt
                        FROM "DebtTransactions" d
                        WHERE d."TransactionDate" >= @PrevCutoffUtc
                          AND d."TransactionDate" < @CutoffUtc
                    ) u
                    GROUP BY u."PartnerId", u."DebtType"
                    HAVING ROUND(COALESCE(SUM(u.amt), 0), 2) <> 0;
                    """,
                    new
                    {
                        SnapshotId = snapshotId,
                        PrevSnapshotId = prev.Id,
                        PrevCutoffUtc = prev.CutoffUtc,
                        CutoffUtc = cutoffUtc
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));

        int cashCount = prev is null
            ? await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "PeriodCashSnapshots"
                        ("Id", "PeriodSnapshotId", "PaymentMethod", "ClosingBalance")
                    SELECT gen_random_uuid(),
                           @SnapshotId,
                           c."PaymentMethod",
                           ROUND(COALESCE(SUM(
                               CASE
                                   WHEN c."VoucherType" = 'Receipt' THEN c."Amount"
                                   WHEN c."VoucherType" = 'Payment' THEN -c."Amount"
                                   ELSE 0
                               END
                           ), 0), 2)
                    FROM "CashVouchers" c
                    WHERE c."Status" = 'Completed'
                      AND c."VoucherDate" < @CutoffUtc
                    GROUP BY c."PaymentMethod";
                    """,
                    new { SnapshotId = snapshotId, CutoffUtc = cutoffUtc },
                    transaction: tx,
                    cancellationToken: cancellationToken))
            : await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "PeriodCashSnapshots"
                        ("Id", "PeriodSnapshotId", "PaymentMethod", "ClosingBalance")
                    SELECT gen_random_uuid(),
                           @SnapshotId,
                           u."PaymentMethod",
                           ROUND(COALESCE(SUM(u.amt), 0), 2)
                    FROM (
                        SELECT s."PaymentMethod", s."ClosingBalance" AS amt
                        FROM "PeriodCashSnapshots" s
                        WHERE s."PeriodSnapshotId" = @PrevSnapshotId
                        UNION ALL
                        SELECT c."PaymentMethod",
                               CASE
                                   WHEN c."VoucherType" = 'Receipt' THEN c."Amount"
                                   WHEN c."VoucherType" = 'Payment' THEN -c."Amount"
                                   ELSE 0
                               END AS amt
                        FROM "CashVouchers" c
                        WHERE c."Status" = 'Completed'
                          AND c."VoucherDate" >= @PrevCutoffUtc
                          AND c."VoucherDate" < @CutoffUtc
                    ) u
                    GROUP BY u."PaymentMethod";
                    """,
                    new
                    {
                        SnapshotId = snapshotId,
                        PrevSnapshotId = prev.Id,
                        PrevCutoffUtc = prev.CutoffUtc,
                        CutoffUtc = cutoffUtc
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE "PeriodSnapshots"
                SET "InventoryRowCount" = @InventoryRowCount,
                    "DebtRowCount" = @DebtRowCount,
                    "CashRowCount" = @CashRowCount
                WHERE "Id" = @SnapshotId;
                """,
                new
                {
                    SnapshotId = snapshotId,
                    InventoryRowCount = invCount,
                    DebtRowCount = debtCount,
                    CashRowCount = cashCount
                },
                transaction: tx,
                cancellationToken: cancellationToken));

        return new PeriodSnapshotInfoDto(
            lockDate,
            cutoffUtc,
            generatedAt,
            actor,
            invCount,
            debtCount,
            cashCount);
    }

    public async Task InvalidateAllAsync(CancellationToken cancellationToken = default)
    {
        NpgsqlConnection conn = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(cancellationToken);
        }

        NpgsqlTransaction? tx = dbContext.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

        await conn.ExecuteAsync(
            new CommandDefinition(
                """DELETE FROM "PeriodSnapshots";""",
                transaction: tx,
                cancellationToken: cancellationToken));
    }

    public async Task<PeriodSnapshotInfoDto?> GetLatestActiveSnapshotAsync(CancellationToken cancellationToken = default)
    {
        DateOnly? maxActiveLockDate = await dbContext.PeriodLocks
            .AsNoTracking()
            .Where(pl => pl.IsActive)
            .MaxAsync(pl => (DateOnly?)pl.LockDate, cancellationToken);

        if (!maxActiveLockDate.HasValue)
        {
            return null;
        }

        return await dbContext.PeriodSnapshots
            .AsNoTracking()
            .Where(ps => ps.LockDate <= maxActiveLockDate.Value)
            .OrderByDescending(ps => ps.LockDate)
            .Select(ps => new PeriodSnapshotInfoDto(
                ps.LockDate,
                ps.CutoffUtc,
                ps.GeneratedAt,
                ps.GeneratedBy,
                ps.InventoryRowCount,
                ps.DebtRowCount,
                ps.CashRowCount))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
