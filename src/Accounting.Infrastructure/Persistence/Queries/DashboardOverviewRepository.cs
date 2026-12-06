using System.Data.Common;
using System.Globalization;
using Accounting.Application.Abstractions;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using Dapper;

namespace Accounting.Infrastructure.Persistence.Queries;

public sealed class DashboardOverviewRepository(
    IDbConnectionFactory connectionFactory,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider) : IDashboardOverviewService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<OverviewDashboardResponse> GetOverviewAsync(
        int trendDays = 7,
        CancellationToken cancellationToken = default)
    {
        int clampedDays = trendDays >= 30 ? 30 : 7;
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        DateTimeOffset nowUtc = dateTimeProvider.UtcNow;
        DateTimeOffset nowVn = nowUtc.ToOffset(VietnamOffset);
        DateTime todayVnDate = nowVn.Date;
        DateTime startVnDate = todayVnDate.AddDays(-(clampedDays - 1));

        DateTimeOffset trendFromUtc = new DateTimeOffset(startVnDate, VietnamOffset).ToUniversalTime();
        DateTimeOffset trendToUtc = new DateTimeOffset(todayVnDate.AddDays(1).AddTicks(-1), VietnamOffset).ToUniversalTime();
        DateTimeOffset topSellingFromUtc = new DateTimeOffset(todayVnDate.AddDays(-29), VietnamOffset).ToUniversalTime();

        await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);

        const string trendSql = """
            WITH filtered_sales AS (
                SELECT si."Id",
                       TO_CHAR(si."InvoiceDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD') AS "DateKey",
                       si."TotalAmount"
                FROM "SalesInvoices" si
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
            ),
            daily_sales_header AS (
                SELECT fs."DateKey",
                       COUNT(*)::int AS "OrderCount",
                       COALESCE(SUM(fs."TotalAmount"), 0) AS "SalesRevenue"
                FROM filtered_sales fs
                GROUP BY fs."DateKey"
            ),
            daily_sales_cogs AS (
                SELECT fs."DateKey",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM filtered_sales fs
                INNER JOIN "SalesInvoiceItems" sii ON sii."SalesInvoiceId" = fs."Id"
                GROUP BY fs."DateKey"
            ),
            filtered_returns AS (
                SELECT sr."Id",
                       TO_CHAR(sr."ReturnDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD') AS "DateKey",
                       sr."TotalAmount"
                FROM "SalesReturns" sr
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
            ),
            daily_returns_header AS (
                SELECT fr."DateKey",
                       COALESCE(SUM(fr."TotalAmount"), 0) AS "ReturnRevenue"
                FROM filtered_returns fr
                GROUP BY fr."DateKey"
            ),
            daily_returns_cogs AS (
                SELECT fr."DateKey",
                       COALESCE(SUM(sri."Quantity" * sri."UnitCostSnapshot"), 0) AS "ReturnedCogs"
                FROM filtered_returns fr
                INNER JOIN "SalesReturnItems" sri ON sri."SalesReturnId" = fr."Id"
                GROUP BY fr."DateKey"
            ),
            all_dates AS (
                SELECT "DateKey" FROM daily_sales_header
                UNION
                SELECT "DateKey" FROM daily_returns_header
            )
            SELECT d."DateKey",
                   COALESCE(sh."OrderCount", 0) AS "OrderCount",
                   COALESCE(sh."SalesRevenue", 0) - COALESCE(rh."ReturnRevenue", 0) AS "Revenue",
                   (COALESCE(sh."SalesRevenue", 0) - COALESCE(rh."ReturnRevenue", 0))
                     - (COALESCE(sc."SalesCogs", 0) - COALESCE(rc."ReturnedCogs", 0)) AS "GrossProfit"
            FROM all_dates d
            LEFT JOIN daily_sales_header sh ON sh."DateKey" = d."DateKey"
            LEFT JOIN daily_sales_cogs sc ON sc."DateKey" = d."DateKey"
            LEFT JOIN daily_returns_header rh ON rh."DateKey" = d."DateKey"
            LEFT JOIN daily_returns_cogs rc ON rc."DateKey" = d."DateKey";
            """;

        Dictionary<string, TrendRawRow> byDate = (await conn.QueryAsync<TrendRawRow>(
                new CommandDefinition(
                    trendSql,
                    new { FromUtc = trendFromUtc, ToUtc = trendToUtc },
                    cancellationToken: cancellationToken)))
            .ToDictionary(x => x.DateKey, StringComparer.Ordinal);

        List<OverviewDailyPointDto> trend = new(clampedDays);
        for (int i = 0; i < clampedDays; i++)
        {
            DateTime d = startVnDate.AddDays(i);
            string key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string label = d.ToString("dd/MM", CultureInfo.InvariantCulture);
            byDate.TryGetValue(key, out TrendRawRow? row);

            decimal revenue = AccountingMath.RoundMoney(row?.Revenue ?? 0m);
            decimal? grossProfit = canViewCost ? AccountingMath.RoundMoney(row?.GrossProfit ?? 0m) : null;

            trend.Add(new OverviewDailyPointDto(
                key,
                label,
                row?.OrderCount ?? 0,
                revenue,
                grossProfit));
        }

        string todayKey = todayVnDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        byDate.TryGetValue(todayKey, out TrendRawRow? todayRow);

        PartnerTotalsRaw partnerTotals = await conn.QueryFirstAsync<PartnerTotalsRaw>(
            new CommandDefinition(
                """
                SELECT COALESCE(SUM("CurrentReceivable"), 0) AS "TotalReceivables",
                       COALESCE(SUM("CurrentPayable"), 0) AS "TotalPayables"
                FROM "Partners";
                """,
                cancellationToken: cancellationToken));

        int lowStockCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                """
                SELECT COUNT(1)
                FROM "Products"
                WHERE "IsActive" = true
                  AND "CurrentStock" <= "MinStock";
                """,
                cancellationToken: cancellationToken));

        List<LowStockAlertDto> lowStockProducts = (await conn.QueryAsync<LowStockAlertDto>(
            new CommandDefinition(
                """
                SELECT p."Id" AS "ProductId",
                       p."Sku",
                       p."Name" AS "ProductName",
                       u."Name" AS "UnitName",
                       p."CurrentStock",
                       p."MinStock",
                       GREATEST(p."MinStock" - p."CurrentStock", 0) AS "ShortageQty"
                FROM "Products" p
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                WHERE p."IsActive" = true
                  AND p."CurrentStock" <= p."MinStock"
                ORDER BY (p."MinStock" - p."CurrentStock") DESC, p."CurrentStock" ASC, p."Sku" ASC
                LIMIT 10;
                """,
                cancellationToken: cancellationToken))).ToList();

        List<TopDebtCustomerDto> topDebtCustomers = (await conn.QueryAsync<TopDebtCustomerDto>(
            new CommandDefinition(
                """
                SELECT p."Id" AS "PartnerId",
                       p."Code",
                       p."Name",
                       p."Phone",
                       p."CurrentReceivable"
                FROM "Partners" p
                WHERE p."CurrentReceivable" > 0
                ORDER BY p."CurrentReceivable" DESC, p."Code" ASC
                LIMIT 5;
                """,
                cancellationToken: cancellationToken))).ToList();

        List<TopSellingProductDto> topSellingProducts = (await conn.QueryAsync<TopSellingProductDto>(
            new CommandDefinition(
                """
                WITH net_sales AS (
                    SELECT sii."ProductId",
                           SUM(sii."Quantity") AS "Qty",
                           SUM(
                               CASE WHEN si."SubTotal" > 0
                                   THEN sii."TotalLineAmount" * (si."SubTotal" - si."Discount") / si."SubTotal"
                                   ELSE sii."TotalLineAmount"
                               END
                           ) AS "Amount"
                    FROM "SalesInvoiceItems" sii
                    INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
                    WHERE si."Status" = 'Completed'
                      AND si."InvoiceDate" >= @FromUtc
                      AND si."InvoiceDate" <= @ToUtc
                    GROUP BY sii."ProductId"
                ),
                net_returns AS (
                    SELECT sri."ProductId",
                           SUM(sri."Quantity") AS "Qty",
                           SUM(sri."TotalLineAmount") AS "Amount"
                    FROM "SalesReturnItems" sri
                    INNER JOIN "SalesReturns" sr ON sri."SalesReturnId" = sr."Id"
                    WHERE sr."Status" = 'Completed'
                      AND sr."ReturnDate" >= @FromUtc
                      AND sr."ReturnDate" <= @ToUtc
                    GROUP BY sri."ProductId"
                ),
                prod_keys AS (
                    SELECT "ProductId" FROM net_sales
                    UNION
                    SELECT "ProductId" FROM net_returns
                )
                SELECT p."Id" AS "ProductId",
                       p."Sku",
                       p."Name" AS "ProductName",
                       u."Name" AS "UnitName",
                       COALESCE(ns."Qty", 0) - COALESCE(nr."Qty", 0) AS "QuantitySold",
                       COALESCE(ns."Amount", 0) - COALESCE(nr."Amount", 0) AS "Revenue"
                FROM prod_keys pk
                INNER JOIN "Products" p ON pk."ProductId" = p."Id"
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                LEFT JOIN net_sales ns ON ns."ProductId" = p."Id"
                LEFT JOIN net_returns nr ON nr."ProductId" = p."Id"
                WHERE (COALESCE(ns."Amount", 0) - COALESCE(nr."Amount", 0)) > 0
                   OR (COALESCE(ns."Qty", 0) - COALESCE(nr."Qty", 0)) > 0
                ORDER BY "Revenue" DESC, "QuantitySold" DESC
                LIMIT 5;
                """,
                new { FromUtc = topSellingFromUtc, ToUtc = trendToUtc },
                cancellationToken: cancellationToken))).ToList();

        return new OverviewDashboardResponse(
            nowUtc,
            clampedDays,
            todayRow?.OrderCount ?? 0,
            AccountingMath.RoundMoney(todayRow?.Revenue ?? 0m),
            canViewCost ? AccountingMath.RoundMoney(todayRow?.GrossProfit ?? 0m) : null,
            AccountingMath.RoundMoney(partnerTotals.TotalReceivables),
            canViewCost ? AccountingMath.RoundMoney(partnerTotals.TotalPayables) : null,
            lowStockCount,
            trend,
            lowStockProducts,
            topDebtCustomers,
            topSellingProducts);
    }

    private sealed class TrendRawRow
    {
        public string DateKey { get; init; } = string.Empty;
        public int OrderCount { get; init; }
        public decimal Revenue { get; init; }
        public decimal GrossProfit { get; init; }
    }

    private sealed class PartnerTotalsRaw
    {
        public decimal TotalReceivables { get; init; }
        public decimal TotalPayables { get; init; }
    }
}
