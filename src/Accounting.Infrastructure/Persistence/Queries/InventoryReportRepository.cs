using System.Data.Common;
using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Dapper;

namespace Accounting.Infrastructure.Persistence.Queries;

public sealed class InventoryReportRepository(
    IDbConnectionFactory connectionFactory,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider) : IInventoryReportService
{
    public async Task<InventorySummaryReportResponse> GetInventorySummaryAsync(
        InventorySummaryFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        (DateTimeOffset fromUtc, DateTimeOffset toUtc) = ResolveDateWindow(filter.FromDate, filter.ToDate);
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        string? rawSearch = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();
        string? searchContains = rawSearch is null ? null : $"%{rawSearch}%";
        string? normalizedContains = rawSearch is null ? null : $"%{VietnameseTextNormalizer.Normalize(rawSearch)}%";

        await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        ActivePeriodSnapshotRow? snapshot = await FindActiveSnapshotAsync(conn, fromUtc, cancellationToken);
        Guid snapId = snapshot?.Id ?? Guid.Empty;
        DateTimeOffset deltaFromUtc = snapshot?.CutoffUtc ?? new DateTimeOffset(1000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        const string sql = """
            WITH RECURSIVE cat_tree AS (
                SELECT c."Id"
                FROM "Categories" c
                WHERE c."Id" = CAST(@CategoryId AS uuid)
                UNION ALL
                SELECT c."Id"
                FROM "Categories" c
                INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
            ),
            product_scope AS (
                SELECT p."Id" AS "ProductId",
                       p."Sku",
                       p."Name" AS "ProductName",
                       c."Name" AS "CategoryName",
                       u."Name" AS "UnitName",
                       p."CurrentAvgCost"
                FROM "Products" p
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
                WHERE (CAST(@CategoryId AS uuid) IS NULL OR p."CategoryId" IN (SELECT "Id" FROM cat_tree))
                  AND (CAST(@ProductId AS uuid) IS NULL OR p."Id" = CAST(@ProductId AS uuid))
                  AND (
                      CAST(@SearchContains AS text) IS NULL
                      OR p."Sku" ILIKE @SearchContains
                      OR COALESCE(p."Barcode", '') ILIKE @SearchContains
                      OR p."NormalizedName" ILIKE @NormalizedContains
                  )
            ),
            snap_agg AS (
                SELECT s."ProductId", s."ClosingQty", s."ClosingValue"
                FROM "PeriodInventorySnapshots" s
                WHERE s."PeriodSnapshotId" = @SnapId
                  AND (CAST(@ProductId AS uuid) IS NULL OR s."ProductId" = CAST(@ProductId AS uuid))
            ),
            delta_agg AS (
                SELECT t."ProductId",
                       COALESCE(SUM(CASE WHEN t."TransactionDate" < @FromUtc THEN t."QtyChange" ELSE 0 END), 0) AS "DeltaOpenQty",
                       COALESCE(SUM(CASE WHEN t."TransactionDate" < @FromUtc THEN t."TotalCostChange" ELSE 0 END), 0) AS "DeltaOpenValue",
                       COALESCE(SUM(CASE WHEN t."TransactionDate" >= @FromUtc AND t."TransactionDate" <= @ToUtc AND t."QtyChange" > 0 THEN t."QtyChange" ELSE 0 END), 0) AS "InQty",
                       COALESCE(SUM(CASE WHEN t."TransactionDate" >= @FromUtc AND t."TransactionDate" <= @ToUtc AND t."TotalCostChange" > 0 THEN t."TotalCostChange" ELSE 0 END), 0) AS "InValue",
                       COALESCE(SUM(CASE WHEN t."TransactionDate" >= @FromUtc AND t."TransactionDate" <= @ToUtc AND t."QtyChange" < 0 THEN -t."QtyChange" ELSE 0 END), 0) AS "OutQty",
                       COALESCE(SUM(CASE WHEN t."TransactionDate" >= @FromUtc AND t."TransactionDate" <= @ToUtc AND t."TotalCostChange" < 0 THEN -t."TotalCostChange" ELSE 0 END), 0) AS "OutValue"
                FROM "InventoryTransactions" t
                WHERE t."IsVoided" = false
                  AND t."TransactionDate" >= @DeltaFromUtc
                  AND t."TransactionDate" <= @ToUtc
                  AND (CAST(@ProductId AS uuid) IS NULL OR t."ProductId" = CAST(@ProductId AS uuid))
                GROUP BY t."ProductId"
            )
            SELECT ps."ProductId",
                   ps."Sku",
                   ps."ProductName",
                   ps."CategoryName",
                   ps."UnitName",
                   ps."CurrentAvgCost",
                   COALESCE(sn."ClosingQty", 0) + COALESCE(da."DeltaOpenQty", 0) AS "OpeningQty",
                   COALESCE(sn."ClosingValue", 0) + COALESCE(da."DeltaOpenValue", 0) AS "OpeningValue",
                   COALESCE(da."InQty", 0) AS "InQty",
                   COALESCE(da."InValue", 0) AS "InValue",
                   COALESCE(da."OutQty", 0) AS "OutQty",
                   COALESCE(da."OutValue", 0) AS "OutValue"
            FROM product_scope ps
            LEFT JOIN snap_agg sn ON sn."ProductId" = ps."ProductId"
            LEFT JOIN delta_agg da ON da."ProductId" = ps."ProductId"
            ORDER BY ps."Sku";
            """;

        IEnumerable<InventorySummaryRawRow> rows = await conn.QueryAsync<InventorySummaryRawRow>(
            new CommandDefinition(
                sql,
                new
                {
                    filter.CategoryId,
                    filter.ProductId,
                    SnapId = snapId,
                    DeltaFromUtc = deltaFromUtc,
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    SearchContains = searchContains,
                    NormalizedContains = normalizedContains
                },
                cancellationToken: cancellationToken));

        List<InventorySummaryRowDto> items = [];
        decimal totalOpenQty = 0m, totalOpenVal = 0m;
        decimal totalInQty = 0m, totalInVal = 0m;
        decimal totalOutQty = 0m, totalOutVal = 0m;
        decimal totalCloseQty = 0m, totalCloseVal = 0m;

        foreach (InventorySummaryRawRow r in rows)
        {
            decimal openQty = AccountingMath.RoundQuantity(r.OpeningQty);
            decimal inQty = AccountingMath.RoundQuantity(r.InQty);
            decimal outQty = AccountingMath.RoundQuantity(r.OutQty);
            decimal closeQty = AccountingMath.RoundQuantity(openQty + inQty - outQty);

            decimal openVal = AccountingMath.RoundMoney(r.OpeningValue);
            decimal inVal = AccountingMath.RoundMoney(r.InValue);
            decimal outVal = AccountingMath.RoundMoney(r.OutValue);
            decimal closeVal = AccountingMath.RoundMoney(openVal + inVal - outVal);

            if (filter.OnlyWithActivity &&
                openQty == 0m && inQty == 0m && outQty == 0m && closeQty == 0m &&
                openVal == 0m && inVal == 0m && outVal == 0m && closeVal == 0m)
            {
                continue;
            }

            items.Add(new InventorySummaryRowDto(
                r.ProductId,
                r.Sku,
                r.ProductName,
                r.CategoryName,
                r.UnitName,
                openQty,
                canViewCost ? openVal : null,
                inQty,
                canViewCost ? inVal : null,
                outQty,
                canViewCost ? outVal : null,
                closeQty,
                canViewCost ? closeVal : null,
                canViewCost ? AccountingMath.RoundUnitPrice(r.CurrentAvgCost) : null));

            totalOpenQty = AccountingMath.RoundQuantity(totalOpenQty + openQty);
            totalInQty = AccountingMath.RoundQuantity(totalInQty + inQty);
            totalOutQty = AccountingMath.RoundQuantity(totalOutQty + outQty);
            totalCloseQty = AccountingMath.RoundQuantity(totalCloseQty + closeQty);

            totalOpenVal = AccountingMath.RoundMoney(totalOpenVal + openVal);
            totalInVal = AccountingMath.RoundMoney(totalInVal + inVal);
            totalOutVal = AccountingMath.RoundMoney(totalOutVal + outVal);
            totalCloseVal = AccountingMath.RoundMoney(totalCloseVal + closeVal);
        }

        bool isReconciled = totalCloseQty == AccountingMath.RoundQuantity(totalOpenQty + totalInQty - totalOutQty)
            && totalCloseVal == AccountingMath.RoundMoney(totalOpenVal + totalInVal - totalOutVal);

        return new InventorySummaryReportResponse(
            fromUtc,
            toUtc,
            totalOpenQty,
            canViewCost ? totalOpenVal : null,
            totalInQty,
            canViewCost ? totalInVal : null,
            totalOutQty,
            canViewCost ? totalOutVal : null,
            totalCloseQty,
            canViewCost ? totalCloseVal : null,
            isReconciled,
            items);
    }

    public async Task<ProductStockCardResponse> GetStockCardAsync(
        Guid productId,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        CancellationToken cancellationToken = default)
    {
        (DateTimeOffset fromUtc, DateTimeOffset toUtc) = ResolveDateWindow(fromDate, toDate);
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);

        ProductMetaRow? meta = await conn.QueryFirstOrDefaultAsync<ProductMetaRow>(
            new CommandDefinition(
                """
                SELECT p."Id" AS "ProductId",
                       p."Sku",
                       p."Name" AS "ProductName",
                       c."Name" AS "CategoryName",
                       u."Name" AS "UnitName"
                FROM "Products" p
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
                WHERE p."Id" = @ProductId
                LIMIT 1;
                """,
                new { ProductId = productId },
                cancellationToken: cancellationToken))
            ?? throw new NotFoundException($"Không tìm thấy sản phẩm với ID '{productId}'.");

        ActivePeriodSnapshotRow? snapshot = await FindActiveSnapshotAsync(conn, fromUtc, cancellationToken);
        Guid snapId = snapshot?.Id ?? Guid.Empty;
        DateTimeOffset deltaFromUtc = snapshot?.CutoffUtc ?? new DateTimeOffset(1000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        OpeningTotalsRow openingRow = await conn.QueryFirstAsync<OpeningTotalsRow>(
            new CommandDefinition(
                """
                SELECT COALESCE((
                           SELECT s."ClosingQty"
                           FROM "PeriodInventorySnapshots" s
                           WHERE s."PeriodSnapshotId" = @SnapId
                             AND s."ProductId" = @ProductId
                       ), 0)
                     + COALESCE(SUM("QtyChange"), 0) AS "OpeningQty",
                       COALESCE((
                           SELECT s."ClosingValue"
                           FROM "PeriodInventorySnapshots" s
                           WHERE s."PeriodSnapshotId" = @SnapId
                             AND s."ProductId" = @ProductId
                       ), 0)
                     + COALESCE(SUM("TotalCostChange"), 0) AS "OpeningValue"
                FROM "InventoryTransactions"
                WHERE "ProductId" = @ProductId
                  AND "IsVoided" = false
                  AND "TransactionDate" >= @DeltaFromUtc
                  AND "TransactionDate" < @FromUtc;
                """,
                new
                {
                    ProductId = productId,
                    SnapId = snapId,
                    DeltaFromUtc = deltaFromUtc,
                    FromUtc = fromUtc
                },
                cancellationToken: cancellationToken));

        decimal openingQty = AccountingMath.RoundQuantity(openingRow.OpeningQty);
        decimal openingVal = AccountingMath.RoundMoney(openingRow.OpeningValue);

        const string cardSql = """
            SELECT t."Id",
                   t."TransactionDate",
                   t."RefType",
                   t."RefId",
                   t."RefCode",
                   t."QtyChange",
                   t."UnitCost",
                   t."TotalCostChange",
                   @OpeningQty + SUM(t."QtyChange") OVER (
                       ORDER BY t."TransactionDate", t."CreatedAt", t."Id"
                       ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW
                   ) AS "BalanceQtyAfter",
                   t."AvgCostAfter",
                   t."Notes",
                   t."CreatedBy"
            FROM "InventoryTransactions" t
            WHERE t."ProductId" = @ProductId
              AND t."IsVoided" = false
              AND t."TransactionDate" >= @FromUtc
              AND t."TransactionDate" <= @ToUtc
            ORDER BY t."TransactionDate", t."CreatedAt", t."Id";
            """;

        IEnumerable<StockCardRawRow> rawEntries = await conn.QueryAsync<StockCardRawRow>(
            new CommandDefinition(
                cardSql,
                new
                {
                    ProductId = productId,
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    OpeningQty = openingQty
                },
                cancellationToken: cancellationToken));

        List<StockCardEntryDto> entries = [];
        decimal inQty = 0m, inVal = 0m;
        decimal outQty = 0m, outVal = 0m;

        foreach (StockCardRawRow r in rawEntries)
        {
            InventoryRefType refType = Enum.Parse<InventoryRefType>(r.RefType, ignoreCase: true);
            decimal qtyChange = AccountingMath.RoundQuantity(r.QtyChange);
            decimal costChange = AccountingMath.RoundMoney(r.TotalCostChange);

            decimal rowIn = qtyChange > 0m ? qtyChange : 0m;
            decimal rowOut = qtyChange < 0m ? -qtyChange : 0m;

            if (qtyChange > 0m)
            {
                inQty = AccountingMath.RoundQuantity(inQty + rowIn);
            }
            else if (qtyChange < 0m)
            {
                outQty = AccountingMath.RoundQuantity(outQty + rowOut);
            }

            if (costChange > 0m)
            {
                inVal = AccountingMath.RoundMoney(inVal + costChange);
            }
            else if (costChange < 0m)
            {
                outVal = AccountingMath.RoundMoney(outVal + (-costChange));
            }

            entries.Add(new StockCardEntryDto(
                r.Id,
                r.TransactionDate,
                refType,
                MapInventoryRefTypeLabel(refType),
                r.RefId,
                r.RefCode,
                rowIn,
                rowOut,
                qtyChange,
                canViewCost ? AccountingMath.RoundUnitPrice(r.UnitCost) : null,
                canViewCost ? costChange : null,
                AccountingMath.RoundQuantity(r.BalanceQtyAfter),
                canViewCost ? AccountingMath.RoundUnitPrice(r.AvgCostAfter) : null,
                r.Notes,
                r.CreatedBy));
        }

        decimal closingQty = AccountingMath.RoundQuantity(openingQty + inQty - outQty);
        decimal closingVal = AccountingMath.RoundMoney(openingVal + inVal - outVal);
        bool isReconciled = entries.Count == 0
            ? closingQty == openingQty
            : entries[^1].BalanceQtyAfter == closingQty;

        return new ProductStockCardResponse(
            meta.ProductId,
            meta.Sku,
            meta.ProductName,
            meta.CategoryName,
            meta.UnitName,
            fromUtc,
            toUtc,
            openingQty,
            canViewCost ? openingVal : null,
            inQty,
            canViewCost ? inVal : null,
            outQty,
            canViewCost ? outVal : null,
            closingQty,
            canViewCost ? closingVal : null,
            isReconciled,
            entries);
    }

    private (DateTimeOffset FromUtc, DateTimeOffset ToUtc) ResolveDateWindow(
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate)
    {
        DateTimeOffset nowLocal = dateTimeProvider.UtcNow.ToOffset(TimeSpan.FromHours(7));
        DateTimeOffset defaultFrom = new DateTimeOffset(nowLocal.Year, nowLocal.Month, 1, 0, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();
        DateTimeOffset fromUtc = fromDate?.ToUniversalTime() ?? defaultFrom;
        DateTimeOffset toUtc = toDate?.ToUniversalTime() ?? dateTimeProvider.UtcNow;
        return (fromUtc, toUtc);
    }

    private static string MapInventoryRefTypeLabel(InventoryRefType refType) => refType switch
    {
        InventoryRefType.Purchase => "Nhập hàng",
        InventoryRefType.Sale => "Xuất bán hàng",
        InventoryRefType.CancelPurchase => "Hủy phiếu nhập",
        InventoryRefType.CancelSale => "Hủy hóa đơn bán",
        InventoryRefType.PurchaseReturn => "Trả hàng nhập NCC",
        InventoryRefType.SalesReturn => "Khách trả hàng bán",
        InventoryRefType.Adjustment => "Tồn đầu / Điều chỉnh",
        InventoryRefType.Stocktake => "Kiểm kê / Điều chỉnh kho",
        _ => refType.ToString()
    };

    private static async Task<ActivePeriodSnapshotRow?> FindActiveSnapshotAsync(
        DbConnection conn,
        DateTimeOffset fromUtc,
        CancellationToken cancellationToken)
    {
        return await conn.QueryFirstOrDefaultAsync<ActivePeriodSnapshotRow>(
            new CommandDefinition(
                """
                SELECT ps."Id", ps."CutoffUtc"
                FROM "PeriodSnapshots" ps
                WHERE ps."CutoffUtc" <= @FromUtc
                  AND ps."LockDate" <= (
                      SELECT MAX(pl."LockDate") FROM "PeriodLocks" pl WHERE pl."IsActive" = true
                  )
                ORDER BY ps."CutoffUtc" DESC
                LIMIT 1;
                """,
                new { FromUtc = fromUtc },
                cancellationToken: cancellationToken));
    }

    private sealed class ActivePeriodSnapshotRow
    {
        public Guid Id { get; init; }
        public DateTimeOffset CutoffUtc { get; init; }
    }

    private sealed class InventorySummaryRawRow
    {
        public Guid ProductId { get; init; }
        public string Sku { get; init; } = string.Empty;
        public string ProductName { get; init; } = string.Empty;
        public string? CategoryName { get; init; }
        public string UnitName { get; init; } = string.Empty;
        public decimal CurrentAvgCost { get; init; }
        public decimal OpeningQty { get; init; }
        public decimal OpeningValue { get; init; }
        public decimal InQty { get; init; }
        public decimal InValue { get; init; }
        public decimal OutQty { get; init; }
        public decimal OutValue { get; init; }
    }

    private sealed class ProductMetaRow
    {
        public Guid ProductId { get; init; }
        public string Sku { get; init; } = string.Empty;
        public string ProductName { get; init; } = string.Empty;
        public string? CategoryName { get; init; }
        public string UnitName { get; init; } = string.Empty;
    }

    private sealed class OpeningTotalsRow
    {
        public decimal OpeningQty { get; init; }
        public decimal OpeningValue { get; init; }
    }

    private sealed class StockCardRawRow
    {
        public Guid Id { get; init; }
        public DateTimeOffset TransactionDate { get; init; }
        public string RefType { get; init; } = string.Empty;
        public Guid RefId { get; init; }
        public string RefCode { get; init; } = string.Empty;
        public decimal QtyChange { get; init; }
        public decimal UnitCost { get; init; }
        public decimal TotalCostChange { get; init; }
        public decimal BalanceQtyAfter { get; init; }
        public decimal AvgCostAfter { get; init; }
        public string? Notes { get; init; }
        public string CreatedBy { get; init; } = string.Empty;
    }
}
