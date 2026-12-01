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
            WITH daily_sales AS (
                SELECT TO_CHAR(si."InvoiceDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD') AS "DateKey",
                       COUNT(DISTINCT si."Id")::int AS "OrderCount",
                       COALESCE(SUM(si."TotalAmount"), 0) AS "SalesRevenue",
                       COALESCE(SUM(sii_agg."SalesCogs"), 0) AS "SalesCogs"
                FROM "SalesInvoices" si
                LEFT JOIN (
                    SELECT sii."SalesInvoiceId",
                           SUM(sii."Quantity" * sii."UnitCostSnapshot") AS "SalesCogs"
                    FROM "SalesInvoiceItems" sii
                    GROUP BY sii."SalesInvoiceId"
                ) sii_agg ON sii_agg."SalesInvoiceId" = si."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                GROUP BY 1
            ),
            daily_returns AS (
                SELECT TO_CHAR(sr."ReturnDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD') AS "DateKey",
                       COALESCE(SUM(sr."TotalAmount"), 0) AS "ReturnRevenue",
                       COALESCE(SUM(sri_agg."RetCogs"), 0) AS "ReturnedCogs"
                FROM "SalesReturns" sr
                LEFT JOIN (
                    SELECT sri."SalesReturnId",
                           SUM(sri."Quantity" * sri."UnitCostSnapshot") AS "RetCogs"
                    FROM "SalesReturnItems" sri
                    GROUP BY sri."SalesReturnId"
                ) sri_agg ON sri_agg."SalesReturnId" = sr."Id"
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                GROUP BY 1
            )
            SELECT COALESCE(s."DateKey", r."DateKey") AS "DateKey",
                   COALESCE(s."OrderCount", 0) AS "OrderCount",
                   COALESCE(s."SalesRevenue", 0) - COALESCE(r."ReturnRevenue", 0) AS "Revenue",
                   (COALESCE(s."SalesRevenue", 0) - COALESCE(r."ReturnRevenue", 0))
                     - (COALESCE(s."SalesCogs", 0) - COALESCE(r."ReturnedCogs", 0)) AS "GrossProfit"
            FROM daily_sales s
            FULL OUTER JOIN daily_returns r ON r."DateKey" = s."DateKey";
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
                FROM "Partners"
                WHERE "IsActive" = true;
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
                WHERE p."IsActive" = true
                  AND p."CurrentReceivable" > 0
                ORDER BY p."CurrentReceivable" DESC, p."Code" ASC
                LIMIT 5;
                """,
                cancellationToken: cancellationToken))).ToList();

        List<TopSellingProductDto> topSellingProducts = (await conn.QueryAsync<TopSellingProductDto>(
            new CommandDefinition(
                """
                SELECT p."Id" AS "ProductId",
                       p."Sku",
                       p."Name" AS "ProductName",
                       u."Name" AS "UnitName",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QuantitySold",
                       COALESCE(SUM(sii."TotalLineAmount"), 0) AS "Revenue"
                FROM "SalesInvoiceItems" sii
                INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
                INNER JOIN "Products" p ON sii."ProductId" = p."Id"
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                GROUP BY p."Id", p."Sku", p."Name", u."Name"
                ORDER BY SUM(sii."TotalLineAmount") DESC, SUM(sii."Quantity") DESC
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
            AccountingMath.RoundMoney(partnerTotals.TotalPayables),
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
