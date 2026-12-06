using System.Data.Common;
using System.Globalization;
using Accounting.Application.Abstractions;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using Dapper;

namespace Accounting.Infrastructure.Persistence.Queries;

public sealed class ProfitReportRepository(
    IDbConnectionFactory connectionFactory,
    IDateTimeProvider dateTimeProvider) : IProfitReportService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<ProfitReportResponse> GetProfitReportAsync(
        ProfitReportFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        (DateTimeOffset fromUtc, DateTimeOffset toUtc) = ResolveDateWindow(filter.FromDate, filter.ToDate);

        string? rawSearch = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();
        string? searchContains = rawSearch is null ? null : $"%{rawSearch}%";
        string? normalizedContains = rawSearch is null ? null : $"%{VietnameseTextNormalizer.Normalize(rawSearch)}%";

        await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);

        // Khi không lọc thu hẹp theo Danh mục / Khách hàng / Tìm kiếm chữ, tính chính xác Chi phí hoạt động toàn kỳ
        bool includeOperatingExpenses =
            !filter.CategoryId.HasValue &&
            !filter.CustomerId.HasValue &&
            string.IsNullOrWhiteSpace(rawSearch);

        List<ProfitReportRowDto> rows = filter.Dimension switch
        {
            ProfitReportDimension.Time => await QueryByTimeAsync(
                conn, fromUtc, toUtc, filter.Granularity, filter.CategoryId, filter.CustomerId, includeOperatingExpenses, cancellationToken),
            ProfitReportDimension.Invoice => await QueryByInvoiceAsync(
                conn, fromUtc, toUtc, filter.CategoryId, filter.CustomerId, searchContains, normalizedContains, cancellationToken),
            ProfitReportDimension.Product => await QueryByProductOrCategoryAsync(
                conn, fromUtc, toUtc, filter.GroupProductsByCategory, filter.CategoryId, filter.CustomerId, searchContains, normalizedContains, cancellationToken),
            ProfitReportDimension.Customer => await QueryByCustomerAsync(
                conn, fromUtc, toUtc, filter.CategoryId, filter.CustomerId, searchContains, normalizedContains, cancellationToken),
            _ => await QueryByTimeAsync(
                conn, fromUtc, toUtc, filter.Granularity, filter.CategoryId, filter.CustomerId, includeOperatingExpenses, cancellationToken)
        };

        decimal periodOperatingExpenses = includeOperatingExpenses
            ? AccountingMath.RoundMoney(await conn.ExecuteScalarAsync<decimal>(
                new CommandDefinition(
                    """
                    SELECT COALESCE(SUM(cv."Amount"), 0)
                    FROM "CashVouchers" cv
                    WHERE cv."Status" = 'Completed'
                      AND cv."Category" = 'OperatingExpense'
                      AND cv."VoucherDate" >= @FromUtc
                      AND cv."VoucherDate" <= @ToUtc;
                    """,
                    new { FromUtc = fromUtc, ToUtc = toUtc },
                    cancellationToken: cancellationToken)))
            : 0m;

        int totalInvoiceCount = filter.Dimension == ProfitReportDimension.Product
            ? await CountFilteredInvoicesForProductDimensionAsync(
                conn, fromUtc, toUtc, filter.GroupProductsByCategory, filter.CategoryId, filter.CustomerId, searchContains, normalizedContains, cancellationToken)
            : rows.Sum(r => r.DocumentCount);

        int returnCount = await CountFilteredReturnsAsync(
            conn, filter.Dimension, filter.GroupProductsByCategory, fromUtc, toUtc, filter.CategoryId, filter.CustomerId, searchContains, normalizedContains, cancellationToken);

        decimal grossSales = AccountingMath.RoundMoney(rows.Sum(r => r.GrossSales));
        decimal invoiceDiscount = AccountingMath.RoundMoney(rows.Sum(r => r.InvoiceDiscount));
        decimal returnsAmount = AccountingMath.RoundMoney(rows.Sum(r => r.ReturnsAmount));
        decimal netRevenue = AccountingMath.RoundMoney(grossSales - invoiceDiscount - returnsAmount);
        decimal salesCogs = AccountingMath.RoundMoney(rows.Sum(r => r.SalesCogs));
        decimal returnedCogs = AccountingMath.RoundMoney(rows.Sum(r => r.ReturnedCogs));
        decimal netCogs = AccountingMath.RoundMoney(salesCogs - returnedCogs);
        decimal grossProfit = AccountingMath.RoundMoney(netRevenue - netCogs);
        decimal grossMargin = netRevenue > 0m
            ? AccountingMath.RoundMoney((grossProfit / netRevenue) * 100m)
            : 0m;
        decimal netProfit = AccountingMath.RoundMoney(grossProfit - periodOperatingExpenses);

        ProfitKpiSummaryDto summary = new(
            totalInvoiceCount,
            returnCount,
            grossSales,
            invoiceDiscount,
            returnsAmount,
            netRevenue,
            salesCogs,
            returnedCogs,
            netCogs,
            grossProfit,
            grossMargin,
            periodOperatingExpenses,
            netProfit);

        return new ProfitReportResponse(
            filter.Dimension,
            filter.Granularity,
            filter.GroupProductsByCategory,
            fromUtc,
            toUtc,
            summary,
            rows);
    }

    private static async Task<List<ProfitReportRowDto>> QueryByTimeAsync(
        DbConnection conn,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        ProfitTimeGranularity granularity,
        Guid? categoryId,
        Guid? customerId,
        bool includeOperatingExpenses,
        CancellationToken cancellationToken)
    {
        string bucketFormat = granularity == ProfitTimeGranularity.Month ? "YYYY-MM" : "YYYY-MM-DD";

        // Khi không lọc theo Nhóm hàng, tách tổng hợp header hóa đơn và tổng hợp dòng hàng (tránh join 100k dòng theo từng InvoiceId)
        string unfilteredSql = $"""
            WITH inv_header_agg AS (
                SELECT TO_CHAR(si."InvoiceDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', '{bucketFormat}') AS "Bucket",
                       COUNT(*)::int AS "DocumentCount",
                       COALESCE(SUM(si."SubTotal"), 0) AS "GrossSales",
                       COALESCE(SUM(si."Discount"), 0) AS "InvoiceDiscount"
                FROM "SalesInvoices" si
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY 1
            ),
            inv_item_agg AS (
                SELECT TO_CHAR(si."InvoiceDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', '{bucketFormat}') AS "Bucket",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM "SalesInvoices" si
                INNER JOIN "SalesInvoiceItems" sii ON sii."SalesInvoiceId" = si."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY 1
            ),
            ret_header_agg AS (
                SELECT TO_CHAR(sr."ReturnDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', '{bucketFormat}') AS "Bucket",
                       COALESCE(SUM(sr."TotalAmount"), 0) AS "ReturnsAmount"
                FROM "SalesReturns" sr
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY 1
            ),
            ret_item_agg AS (
                SELECT TO_CHAR(sr."ReturnDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', '{bucketFormat}') AS "Bucket",
                       COALESCE(SUM(sri."Quantity"), 0) AS "QtyReturned",
                       COALESCE(SUM(sri."Quantity" * sri."UnitCostSnapshot"), 0) AS "ReturnedCogs"
                FROM "SalesReturns" sr
                INNER JOIN "SalesReturnItems" sri ON sri."SalesReturnId" = sr."Id"
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY 1
            ),
            exp_agg AS (
                SELECT TO_CHAR(cv."VoucherDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', '{bucketFormat}') AS "Bucket",
                       COALESCE(SUM(cv."Amount"), 0) AS "OperatingExpenses"
                FROM "CashVouchers" cv
                WHERE @IncludeOperatingExpenses = true
                  AND CAST(@CustomerId AS uuid) IS NULL
                  AND cv."Status" = 'Completed'
                  AND cv."Category" = 'OperatingExpense'
                  AND cv."VoucherDate" >= @FromUtc
                  AND cv."VoucherDate" <= @ToUtc
                GROUP BY 1
            ),
            buckets AS (
                SELECT "Bucket" FROM inv_header_agg
                UNION
                SELECT "Bucket" FROM ret_header_agg
                UNION
                SELECT "Bucket" FROM exp_agg
            )
            SELECT b."Bucket" AS "Key",
                   COALESCE(ih."DocumentCount", 0) AS "DocumentCount",
                   COALESCE(ii."QtySold", 0) - COALESCE(ri."QtyReturned", 0) AS "QtySold",
                   COALESCE(ih."GrossSales", 0) AS "GrossSales",
                   COALESCE(ih."InvoiceDiscount", 0) AS "InvoiceDiscount",
                   COALESCE(rh."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(ii."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(ri."ReturnedCogs", 0) AS "ReturnedCogs",
                   COALESCE(e."OperatingExpenses", 0) AS "OperatingExpenses"
            FROM buckets b
            LEFT JOIN inv_header_agg ih ON ih."Bucket" = b."Bucket"
            LEFT JOIN inv_item_agg ii ON ii."Bucket" = b."Bucket"
            LEFT JOIN ret_header_agg rh ON rh."Bucket" = b."Bucket"
            LEFT JOIN ret_item_agg ri ON ri."Bucket" = b."Bucket"
            LEFT JOIN exp_agg e ON e."Bucket" = b."Bucket"
            ORDER BY b."Bucket" DESC;
            """;

        string categoryFilteredSql = $"""
            WITH RECURSIVE cat_tree AS (
                SELECT c."Id"
                FROM "Categories" c
                WHERE c."Id" = CAST(@CategoryId AS uuid)
                UNION ALL
                SELECT c."Id"
                FROM "Categories" c
                INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
            ),
            inv_agg AS (
                SELECT TO_CHAR(si."InvoiceDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', '{bucketFormat}') AS "Bucket",
                       COUNT(DISTINCT si."Id")::int AS "DocumentCount",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."TotalLineAmount"), 0) AS "GrossSales",
                       COALESCE(SUM(
                           CASE WHEN si."SubTotal" > 0 THEN (sii."TotalLineAmount" * si."Discount" / si."SubTotal") ELSE 0 END
                       ), 0) AS "InvoiceDiscount",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM "SalesInvoiceItems" sii
                INNER JOIN "Products" p ON sii."ProductId" = p."Id"
                INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
                WHERE p."CategoryId" IN (SELECT "Id" FROM cat_tree)
                  AND si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY 1
            ),
            ret_agg AS (
                SELECT TO_CHAR(sr."ReturnDate" AT TIME ZONE 'Asia/Ho_Chi_Minh', '{bucketFormat}') AS "Bucket",
                       COALESCE(SUM(sri."Quantity"), 0) AS "QtyReturned",
                       COALESCE(SUM(sri."TotalLineAmount"), 0) AS "ReturnsAmount",
                       COALESCE(SUM(sri."Quantity" * sri."UnitCostSnapshot"), 0) AS "ReturnedCogs"
                FROM "SalesReturnItems" sri
                INNER JOIN "Products" p ON sri."ProductId" = p."Id"
                INNER JOIN "SalesReturns" sr ON sri."SalesReturnId" = sr."Id"
                WHERE p."CategoryId" IN (SELECT "Id" FROM cat_tree)
                  AND sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY 1
            ),
            buckets AS (
                SELECT "Bucket" FROM inv_agg
                UNION
                SELECT "Bucket" FROM ret_agg
            )
            SELECT b."Bucket" AS "Key",
                   COALESCE(i."DocumentCount", 0) AS "DocumentCount",
                   COALESCE(i."QtySold", 0) - COALESCE(r."QtyReturned", 0) AS "QtySold",
                   COALESCE(i."GrossSales", 0) AS "GrossSales",
                   COALESCE(i."InvoiceDiscount", 0) AS "InvoiceDiscount",
                   COALESCE(r."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(i."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(r."ReturnedCogs", 0) AS "ReturnedCogs",
                   0::numeric AS "OperatingExpenses"
            FROM buckets b
            LEFT JOIN inv_agg i ON i."Bucket" = b."Bucket"
            LEFT JOIN ret_agg r ON r."Bucket" = b."Bucket"
            ORDER BY b."Bucket" DESC;
            """;

        string sql = categoryId.HasValue ? categoryFilteredSql : unfilteredSql;

        List<ProfitRawRow> rawRows = (await conn.QueryAsync<ProfitRawRow>(
            new CommandDefinition(
                sql,
                new
                {
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    CategoryId = categoryId,
                    CustomerId = customerId,
                    IncludeOperatingExpenses = includeOperatingExpenses
                },
                cancellationToken: cancellationToken))).ToList();

        string subLabel = granularity == ProfitTimeGranularity.Month ? "Tổng hợp tháng" : "Tổng hợp ngày";
        return BuildRowsWithReconciledDiscount(
            rawRows,
            r => (r.Key, FormatTimeBucketLabel(r.Key, granularity), subLabel, null));
    }

    private static async Task<List<ProfitReportRowDto>> QueryByInvoiceAsync(
        DbConnection conn,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        Guid? categoryId,
        Guid? customerId,
        string? searchContains,
        string? normalizedContains,
        CancellationToken cancellationToken)
    {
        const string unfilteredSql = """
            WITH inv_scope AS (
                SELECT si."Id" AS "InvoiceId",
                       si."Code",
                       si."CustomerId",
                       si."InvoiceDate",
                       si."SubTotal",
                       si."Discount",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM "SalesInvoices" si
                LEFT JOIN "SalesInvoiceItems" sii ON sii."SalesInvoiceId" = si."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY si."Id", si."Code", si."CustomerId", si."InvoiceDate", si."SubTotal", si."Discount"
            ),
            filtered_returns AS (
                SELECT sr."Id" AS "ReturnId",
                       sr."SalesInvoiceId" AS "InvoiceId",
                       sr."ReturnDate",
                       sr."TotalAmount"
                FROM "SalesReturns" sr
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
            ),
            ret_items_agg AS (
                SELECT fr."ReturnId",
                       SUM(sri."TotalLineAmount") AS "LineAmount",
                       SUM(sri."Quantity") AS "QtyReturned",
                       SUM(sri."Quantity" * sri."UnitCostSnapshot") AS "RetCogs"
                FROM filtered_returns fr
                INNER JOIN "SalesReturnItems" sri ON sri."SalesReturnId" = fr."ReturnId"
                GROUP BY fr."ReturnId"
            ),
            ret_by_inv AS (
                SELECT fr."InvoiceId",
                       SUM(COALESCE(ria."LineAmount", fr."TotalAmount")) AS "ReturnsAmount",
                       COALESCE(SUM(ria."QtyReturned"), 0) AS "QtyReturned",
                       COALESCE(SUM(ria."RetCogs"), 0) AS "ReturnedCogs",
                       MAX(fr."ReturnDate") AS "LastReturnDate"
                FROM filtered_returns fr
                LEFT JOIN ret_items_agg ria ON ria."ReturnId" = fr."ReturnId"
                GROUP BY fr."InvoiceId"
            )
            SELECT COALESCE(i."InvoiceId", r."InvoiceId")::text AS "Key",
                   si_meta."Code" AS "Label",
                   CONCAT(p."Code", ' — ', p."Name") AS "SubLabel",
                   COALESCE(i."InvoiceDate", r."LastReturnDate") AS "DocumentDate",
                   CASE WHEN i."InvoiceId" IS NOT NULL THEN 1 ELSE 0 END AS "DocumentCount",
                   COALESCE(i."QtySold", 0) - COALESCE(r."QtyReturned", 0) AS "QtySold",
                   COALESCE(i."SubTotal", 0) AS "GrossSales",
                   COALESCE(i."Discount", 0) AS "InvoiceDiscount",
                   COALESCE(r."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(i."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(r."ReturnedCogs", 0) AS "ReturnedCogs",
                   0::numeric AS "OperatingExpenses"
            FROM inv_scope i
            FULL OUTER JOIN ret_by_inv r ON r."InvoiceId" = i."InvoiceId"
            INNER JOIN "SalesInvoices" si_meta ON si_meta."Id" = COALESCE(i."InvoiceId", r."InvoiceId")
            INNER JOIN "Partners" p ON p."Id" = si_meta."CustomerId"
            WHERE (
                CAST(@SearchContains AS text) IS NULL
                OR si_meta."Code" ILIKE @SearchContains
                OR p."Code" ILIKE @SearchContains
                OR p."NormalizedName" ILIKE @NormalizedContains
            )
            ORDER BY COALESCE(i."InvoiceDate", r."LastReturnDate") DESC, si_meta."Code" DESC;
            """;

        const string categoryFilteredSql = """
            WITH RECURSIVE cat_tree AS (
                SELECT c."Id"
                FROM "Categories" c
                WHERE c."Id" = CAST(@CategoryId AS uuid)
                UNION ALL
                SELECT c."Id"
                FROM "Categories" c
                INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
            ),
            inv_scope AS (
                SELECT si."Id" AS "InvoiceId",
                       si."Code",
                       si."CustomerId",
                       si."InvoiceDate",
                       COALESCE(SUM(sii."TotalLineAmount"), 0) AS "SubTotal",
                       COALESCE(SUM(CASE WHEN si."SubTotal" > 0 THEN sii."TotalLineAmount" * si."Discount" / si."SubTotal" ELSE 0 END), 0) AS "Discount",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM "SalesInvoices" si
                INNER JOIN "SalesInvoiceItems" sii ON sii."SalesInvoiceId" = si."Id"
                INNER JOIN "Products" pr ON sii."ProductId" = pr."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                  AND pr."CategoryId" IN (SELECT "Id" FROM cat_tree)
                GROUP BY si."Id", si."Code", si."CustomerId", si."InvoiceDate"
            ),
            filtered_returns AS (
                SELECT sr."Id" AS "ReturnId",
                       sr."SalesInvoiceId" AS "InvoiceId",
                       sr."ReturnDate"
                FROM "SalesReturns" sr
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
            ),
            ret_items_agg AS (
                SELECT fr."ReturnId",
                       SUM(sri."TotalLineAmount") AS "LineAmount",
                       SUM(sri."Quantity") AS "QtyReturned",
                       SUM(sri."Quantity" * sri."UnitCostSnapshot") AS "RetCogs"
                FROM filtered_returns fr
                INNER JOIN "SalesReturnItems" sri ON sri."SalesReturnId" = fr."ReturnId"
                INNER JOIN "Products" pr ON sri."ProductId" = pr."Id"
                WHERE pr."CategoryId" IN (SELECT "Id" FROM cat_tree)
                GROUP BY fr."ReturnId"
            ),
            ret_by_inv AS (
                SELECT fr."InvoiceId",
                       SUM(ria."LineAmount") AS "ReturnsAmount",
                       COALESCE(SUM(ria."QtyReturned"), 0) AS "QtyReturned",
                       COALESCE(SUM(ria."RetCogs"), 0) AS "ReturnedCogs",
                       MAX(fr."ReturnDate") AS "LastReturnDate"
                FROM filtered_returns fr
                INNER JOIN ret_items_agg ria ON ria."ReturnId" = fr."ReturnId"
                GROUP BY fr."InvoiceId"
            )
            SELECT COALESCE(i."InvoiceId", r."InvoiceId")::text AS "Key",
                   si_meta."Code" AS "Label",
                   CONCAT(p."Code", ' — ', p."Name") AS "SubLabel",
                   COALESCE(i."InvoiceDate", r."LastReturnDate") AS "DocumentDate",
                   CASE WHEN i."InvoiceId" IS NOT NULL THEN 1 ELSE 0 END AS "DocumentCount",
                   COALESCE(i."QtySold", 0) - COALESCE(r."QtyReturned", 0) AS "QtySold",
                   COALESCE(i."SubTotal", 0) AS "GrossSales",
                   COALESCE(i."Discount", 0) AS "InvoiceDiscount",
                   COALESCE(r."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(i."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(r."ReturnedCogs", 0) AS "ReturnedCogs",
                   0::numeric AS "OperatingExpenses"
            FROM inv_scope i
            FULL OUTER JOIN ret_by_inv r ON r."InvoiceId" = i."InvoiceId"
            INNER JOIN "SalesInvoices" si_meta ON si_meta."Id" = COALESCE(i."InvoiceId", r."InvoiceId")
            INNER JOIN "Partners" p ON p."Id" = si_meta."CustomerId"
            WHERE (
                CAST(@SearchContains AS text) IS NULL
                OR si_meta."Code" ILIKE @SearchContains
                OR p."Code" ILIKE @SearchContains
                OR p."NormalizedName" ILIKE @NormalizedContains
            )
            ORDER BY COALESCE(i."InvoiceDate", r."LastReturnDate") DESC, si_meta."Code" DESC;
            """;

        List<ProfitRawRow> rawRows = (await conn.QueryAsync<ProfitRawRow>(
            new CommandDefinition(
                categoryId.HasValue ? categoryFilteredSql : unfilteredSql,
                new
                {
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    CategoryId = categoryId,
                    CustomerId = customerId,
                    SearchContains = searchContains,
                    NormalizedContains = normalizedContains
                },
                cancellationToken: cancellationToken))).ToList();

        return BuildRowsWithReconciledDiscount(
            rawRows,
            r => (r.Key, r.Label ?? r.Key, r.SubLabel, r.DocumentDate));
    }

    private static async Task<List<ProfitReportRowDto>> QueryByProductOrCategoryAsync(
        DbConnection conn,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        bool groupByCategory,
        Guid? categoryId,
        Guid? customerId,
        string? searchContains,
        string? normalizedContains,
        CancellationToken cancellationToken)
    {
        const string productSql = """
            WITH RECURSIVE cat_tree AS (
                SELECT c."Id"
                FROM "Categories" c
                WHERE c."Id" = CAST(@CategoryId AS uuid)
                UNION ALL
                SELECT c."Id"
                FROM "Categories" c
                INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
            ),
            sales_by_prod AS (
                SELECT sii."ProductId",
                       COUNT(DISTINCT si."Id")::int AS "DocCount",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."TotalLineAmount"), 0) AS "GrossSales",
                       COALESCE(SUM(
                           CASE WHEN si."SubTotal" > 0 THEN (sii."TotalLineAmount" * si."Discount" / si."SubTotal") ELSE 0 END
                       ), 0) AS "InvoiceDiscount",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM "SalesInvoiceItems" sii
                INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY sii."ProductId"
            ),
            ret_by_prod AS (
                SELECT sri."ProductId",
                       COALESCE(SUM(sri."Quantity"), 0) AS "QtyReturned",
                       COALESCE(SUM(sri."TotalLineAmount"), 0) AS "ReturnsAmount",
                       COALESCE(SUM(sri."Quantity" * sri."UnitCostSnapshot"), 0) AS "ReturnedCogs"
                FROM "SalesReturnItems" sri
                INNER JOIN "SalesReturns" sr ON sri."SalesReturnId" = sr."Id"
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
                GROUP BY sri."ProductId"
            ),
            prod_keys AS (
                SELECT "ProductId" FROM sales_by_prod
                UNION
                SELECT "ProductId" FROM ret_by_prod
            )
            SELECT p."Id"::text AS "Key",
                   p."Name" AS "Label",
                   CONCAT(p."Sku", ' · ', COALESCE(c."Name", 'Chưa phân nhóm'), ' (', u."Name", ')') AS "SubLabel",
                   COALESCE(s."DocCount", 0) AS "DocumentCount",
                   COALESCE(s."QtySold", 0) - COALESCE(r."QtyReturned", 0) AS "QtySold",
                   COALESCE(s."GrossSales", 0) AS "GrossSales",
                   COALESCE(s."InvoiceDiscount", 0) AS "InvoiceDiscount",
                   COALESCE(r."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(s."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(r."ReturnedCogs", 0) AS "ReturnedCogs",
                   0::numeric AS "OperatingExpenses"
            FROM prod_keys pk
            INNER JOIN "Products" p ON pk."ProductId" = p."Id"
            INNER JOIN "Units" u ON p."UnitId" = u."Id"
            LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
            LEFT JOIN sales_by_prod s ON s."ProductId" = p."Id"
            LEFT JOIN ret_by_prod r ON r."ProductId" = p."Id"
            WHERE (CAST(@CategoryId AS uuid) IS NULL OR p."CategoryId" IN (SELECT "Id" FROM cat_tree))
              AND (
                  CAST(@SearchContains AS text) IS NULL
                  OR p."Sku" ILIKE @SearchContains
                  OR COALESCE(p."Barcode", '') ILIKE @SearchContains
                  OR p."NormalizedName" ILIKE @NormalizedContains
              )
            ORDER BY (COALESCE(s."GrossSales", 0) - COALESCE(s."InvoiceDiscount", 0) - COALESCE(r."ReturnsAmount", 0) - (COALESCE(s."SalesCogs", 0) - COALESCE(r."ReturnedCogs", 0))) DESC, p."Sku";
            """;

        const string categorySql = """
            WITH RECURSIVE cat_tree AS (
                SELECT c."Id"
                FROM "Categories" c
                WHERE c."Id" = CAST(@CategoryId AS uuid)
                UNION ALL
                SELECT c."Id"
                FROM "Categories" c
                INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
            ),
            sales_by_cat AS (
                SELECT COALESCE(p."CategoryId"::text, 'UNCATEGORIZED') AS "CatKey",
                       COALESCE(c."Name", 'Chưa phân nhóm') AS "CatName",
                       COUNT(DISTINCT si."Id")::int AS "DocCount",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."TotalLineAmount"), 0) AS "GrossSales",
                       COALESCE(SUM(
                           CASE WHEN si."SubTotal" > 0 THEN (sii."TotalLineAmount" * si."Discount" / si."SubTotal") ELSE 0 END
                       ), 0) AS "InvoiceDiscount",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM "SalesInvoiceItems" sii
                INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
                INNER JOIN "Products" p ON sii."ProductId" = p."Id"
                LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CategoryId AS uuid) IS NULL OR p."CategoryId" IN (SELECT "Id" FROM cat_tree))
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                  AND (
                      CAST(@SearchContains AS text) IS NULL
                      OR COALESCE(c."NormalizedName", '') ILIKE @NormalizedContains
                      OR p."Sku" ILIKE @SearchContains
                      OR p."NormalizedName" ILIKE @NormalizedContains
                  )
                GROUP BY COALESCE(p."CategoryId"::text, 'UNCATEGORIZED'), COALESCE(c."Name", 'Chưa phân nhóm')
            ),
            ret_by_cat AS (
                SELECT COALESCE(p."CategoryId"::text, 'UNCATEGORIZED') AS "CatKey",
                       COALESCE(c."Name", 'Chưa phân nhóm') AS "CatName",
                       COALESCE(SUM(sri."Quantity"), 0) AS "QtyReturned",
                       COALESCE(SUM(sri."TotalLineAmount"), 0) AS "ReturnsAmount",
                       COALESCE(SUM(sri."Quantity" * sri."UnitCostSnapshot"), 0) AS "ReturnedCogs"
                FROM "SalesReturnItems" sri
                INNER JOIN "SalesReturns" sr ON sri."SalesReturnId" = sr."Id"
                INNER JOIN "Products" p ON sri."ProductId" = p."Id"
                LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CategoryId AS uuid) IS NULL OR p."CategoryId" IN (SELECT "Id" FROM cat_tree))
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
                  AND (
                      CAST(@SearchContains AS text) IS NULL
                      OR COALESCE(c."NormalizedName", '') ILIKE @NormalizedContains
                      OR p."Sku" ILIKE @SearchContains
                      OR p."NormalizedName" ILIKE @NormalizedContains
                  )
                GROUP BY COALESCE(p."CategoryId"::text, 'UNCATEGORIZED'), COALESCE(c."Name", 'Chưa phân nhóm')
            )
            SELECT COALESCE(s."CatKey", r."CatKey") AS "Key",
                   COALESCE(s."CatName", r."CatName") AS "Label",
                   'Nhóm hàng hóa' AS "SubLabel",
                   COALESCE(s."DocCount", 0) AS "DocumentCount",
                   COALESCE(s."QtySold", 0) - COALESCE(r."QtyReturned", 0) AS "QtySold",
                   COALESCE(s."GrossSales", 0) AS "GrossSales",
                   COALESCE(s."InvoiceDiscount", 0) AS "InvoiceDiscount",
                   COALESCE(r."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(s."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(r."ReturnedCogs", 0) AS "ReturnedCogs",
                   0::numeric AS "OperatingExpenses"
            FROM sales_by_cat s
            FULL OUTER JOIN ret_by_cat r ON r."CatKey" = s."CatKey"
            ORDER BY (COALESCE(s."GrossSales", 0) - COALESCE(s."InvoiceDiscount", 0) - COALESCE(r."ReturnsAmount", 0) - (COALESCE(s."SalesCogs", 0) - COALESCE(r."ReturnedCogs", 0))) DESC;
            """;

        List<ProfitRawRow> rawRows = (await conn.QueryAsync<ProfitRawRow>(
            new CommandDefinition(
                groupByCategory ? categorySql : productSql,
                new
                {
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    CategoryId = categoryId,
                    CustomerId = customerId,
                    SearchContains = searchContains,
                    NormalizedContains = normalizedContains
                },
                cancellationToken: cancellationToken))).ToList();

        return BuildRowsWithReconciledDiscount(
            rawRows,
            r => (r.Key, r.Label ?? r.Key, r.SubLabel, null));
    }

    private static async Task<List<ProfitReportRowDto>> QueryByCustomerAsync(
        DbConnection conn,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        Guid? categoryId,
        Guid? customerId,
        string? searchContains,
        string? normalizedContains,
        CancellationToken cancellationToken)
    {
        const string unfilteredSql = """
            WITH filtered_sales AS (
                SELECT si."Id",
                       si."CustomerId",
                       si."SubTotal",
                       si."Discount"
                FROM "SalesInvoices" si
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
            ),
            sales_header_by_cust AS (
                SELECT fs."CustomerId",
                       COUNT(*)::int AS "DocCount",
                       COALESCE(SUM(fs."SubTotal"), 0) AS "GrossSales",
                       COALESCE(SUM(fs."Discount"), 0) AS "InvoiceDiscount"
                FROM filtered_sales fs
                GROUP BY fs."CustomerId"
            ),
            sales_items_by_cust AS (
                SELECT fs."CustomerId",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM filtered_sales fs
                INNER JOIN "SalesInvoiceItems" sii ON sii."SalesInvoiceId" = fs."Id"
                GROUP BY fs."CustomerId"
            ),
            filtered_returns AS (
                SELECT sr."Id",
                       sr."CustomerId",
                       sr."TotalAmount"
                FROM "SalesReturns" sr
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
            ),
            ret_header_by_cust AS (
                SELECT fr."CustomerId",
                       COALESCE(SUM(fr."TotalAmount"), 0) AS "ReturnsAmount"
                FROM filtered_returns fr
                GROUP BY fr."CustomerId"
            ),
            ret_items_by_cust AS (
                SELECT fr."CustomerId",
                       COALESCE(SUM(sri."Quantity"), 0) AS "QtyReturned",
                       COALESCE(SUM(sri."Quantity" * sri."UnitCostSnapshot"), 0) AS "ReturnedCogs"
                FROM filtered_returns fr
                INNER JOIN "SalesReturnItems" sri ON sri."SalesReturnId" = fr."Id"
                GROUP BY fr."CustomerId"
            ),
            cust_keys AS (
                SELECT "CustomerId" FROM sales_header_by_cust
                UNION
                SELECT "CustomerId" FROM ret_header_by_cust
            )
            SELECT p."Id"::text AS "Key",
                   p."Name" AS "Label",
                   CONCAT(p."Code", CASE WHEN p."Phone" IS NOT NULL THEN CONCAT(' · ', p."Phone") ELSE '' END) AS "SubLabel",
                   COALESCE(sh."DocCount", 0) AS "DocumentCount",
                   COALESCE(si."QtySold", 0) - COALESCE(ri."QtyReturned", 0) AS "QtySold",
                   COALESCE(sh."GrossSales", 0) AS "GrossSales",
                   COALESCE(sh."InvoiceDiscount", 0) AS "InvoiceDiscount",
                   COALESCE(rh."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(si."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(ri."ReturnedCogs", 0) AS "ReturnedCogs",
                   0::numeric AS "OperatingExpenses"
            FROM cust_keys ck
            INNER JOIN "Partners" p ON ck."CustomerId" = p."Id"
            LEFT JOIN sales_header_by_cust sh ON sh."CustomerId" = p."Id"
            LEFT JOIN sales_items_by_cust si ON si."CustomerId" = p."Id"
            LEFT JOIN ret_header_by_cust rh ON rh."CustomerId" = p."Id"
            LEFT JOIN ret_items_by_cust ri ON ri."CustomerId" = p."Id"
            WHERE (
                CAST(@SearchContains AS text) IS NULL
                OR p."Code" ILIKE @SearchContains
                OR p."NormalizedName" ILIKE @NormalizedContains
                OR COALESCE(p."Phone", '') ILIKE @SearchContains
            )
            ORDER BY (COALESCE(sh."GrossSales", 0) - COALESCE(sh."InvoiceDiscount", 0) - COALESCE(rh."ReturnsAmount", 0) - (COALESCE(si."SalesCogs", 0) - COALESCE(ri."ReturnedCogs", 0))) DESC, p."Code";
            """;

        const string categoryFilteredSql = """
            WITH RECURSIVE cat_tree AS (
                SELECT c."Id"
                FROM "Categories" c
                WHERE c."Id" = CAST(@CategoryId AS uuid)
                UNION ALL
                SELECT c."Id"
                FROM "Categories" c
                INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
            ),
            sales_by_cust AS (
                SELECT si."CustomerId",
                       COUNT(DISTINCT si."Id")::int AS "DocCount",
                       COALESCE(SUM(sii."Quantity"), 0) AS "QtySold",
                       COALESCE(SUM(sii."TotalLineAmount"), 0) AS "GrossSales",
                       COALESCE(SUM(
                           CASE WHEN si."SubTotal" > 0 THEN (sii."TotalLineAmount" * si."Discount" / si."SubTotal") ELSE 0 END
                       ), 0) AS "InvoiceDiscount",
                       COALESCE(SUM(sii."Quantity" * sii."UnitCostSnapshot"), 0) AS "SalesCogs"
                FROM "SalesInvoiceItems" sii
                INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
                INNER JOIN "Products" pr ON sii."ProductId" = pr."Id"
                WHERE si."Status" = 'Completed'
                  AND si."InvoiceDate" >= @FromUtc
                  AND si."InvoiceDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                  AND pr."CategoryId" IN (SELECT "Id" FROM cat_tree)
                GROUP BY si."CustomerId"
            ),
            ret_by_cust AS (
                SELECT sr."CustomerId",
                       COALESCE(SUM(sri."Quantity"), 0) AS "QtyReturned",
                       COALESCE(SUM(sri."TotalLineAmount"), 0) AS "ReturnsAmount",
                       COALESCE(SUM(sri."Quantity" * sri."UnitCostSnapshot"), 0) AS "ReturnedCogs"
                FROM "SalesReturnItems" sri
                INNER JOIN "SalesReturns" sr ON sri."SalesReturnId" = sr."Id"
                INNER JOIN "Products" pr ON sri."ProductId" = pr."Id"
                WHERE sr."Status" = 'Completed'
                  AND sr."ReturnDate" >= @FromUtc
                  AND sr."ReturnDate" <= @ToUtc
                  AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
                  AND pr."CategoryId" IN (SELECT "Id" FROM cat_tree)
                GROUP BY sr."CustomerId"
            ),
            cust_keys AS (
                SELECT "CustomerId" FROM sales_by_cust
                UNION
                SELECT "CustomerId" FROM ret_by_cust
            )
            SELECT p."Id"::text AS "Key",
                   p."Name" AS "Label",
                   CONCAT(p."Code", CASE WHEN p."Phone" IS NOT NULL THEN CONCAT(' · ', p."Phone") ELSE '' END) AS "SubLabel",
                   COALESCE(s."DocCount", 0) AS "DocumentCount",
                   COALESCE(s."QtySold", 0) - COALESCE(r."QtyReturned", 0) AS "QtySold",
                   COALESCE(s."GrossSales", 0) AS "GrossSales",
                   COALESCE(s."InvoiceDiscount", 0) AS "InvoiceDiscount",
                   COALESCE(r."ReturnsAmount", 0) AS "ReturnsAmount",
                   COALESCE(s."SalesCogs", 0) AS "SalesCogs",
                   COALESCE(r."ReturnedCogs", 0) AS "ReturnedCogs",
                   0::numeric AS "OperatingExpenses"
            FROM cust_keys ck
            INNER JOIN "Partners" p ON ck."CustomerId" = p."Id"
            LEFT JOIN sales_by_cust s ON s."CustomerId" = p."Id"
            LEFT JOIN ret_by_cust r ON r."CustomerId" = p."Id"
            WHERE (
                CAST(@SearchContains AS text) IS NULL
                OR p."Code" ILIKE @SearchContains
                OR p."NormalizedName" ILIKE @NormalizedContains
                OR COALESCE(p."Phone", '') ILIKE @SearchContains
            )
            ORDER BY (COALESCE(s."GrossSales", 0) - COALESCE(s."InvoiceDiscount", 0) - COALESCE(r."ReturnsAmount", 0) - (COALESCE(s."SalesCogs", 0) - COALESCE(r."ReturnedCogs", 0))) DESC, p."Code";
            """;

        List<ProfitRawRow> rawRows = (await conn.QueryAsync<ProfitRawRow>(
            new CommandDefinition(
                categoryId.HasValue ? categoryFilteredSql : unfilteredSql,
                new
                {
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    CategoryId = categoryId,
                    CustomerId = customerId,
                    SearchContains = searchContains,
                    NormalizedContains = normalizedContains
                },
                cancellationToken: cancellationToken))).ToList();

        return BuildRowsWithReconciledDiscount(
            rawRows,
            r => (r.Key, r.Label ?? r.Key, r.SubLabel, null));
    }

    private static async Task<int> CountFilteredInvoicesForProductDimensionAsync(
        DbConnection conn,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        bool groupByCategory,
        Guid? categoryId,
        Guid? customerId,
        string? searchContains,
        string? normalizedContains,
        CancellationToken cancellationToken)
    {
        if (!categoryId.HasValue && string.IsNullOrWhiteSpace(searchContains))
        {
            return await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    """
                    SELECT COUNT(1)
                    FROM "SalesInvoices" si
                    WHERE si."Status" = 'Completed'
                      AND si."InvoiceDate" >= @FromUtc
                      AND si."InvoiceDate" <= @ToUtc
                      AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid));
                    """,
                    new { FromUtc = fromUtc, ToUtc = toUtc, CustomerId = customerId },
                    cancellationToken: cancellationToken));
        }

        string sql = groupByCategory
            ? """
              WITH RECURSIVE cat_tree AS (
                  SELECT c."Id" FROM "Categories" c WHERE c."Id" = CAST(@CategoryId AS uuid)
                  UNION ALL
                  SELECT c."Id" FROM "Categories" c INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
              )
              SELECT COUNT(DISTINCT si."Id")::int
              FROM "SalesInvoiceItems" sii
              INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
              INNER JOIN "Products" p ON sii."ProductId" = p."Id"
              LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
              WHERE si."Status" = 'Completed'
                AND si."InvoiceDate" >= @FromUtc
                AND si."InvoiceDate" <= @ToUtc
                AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                AND (CAST(@CategoryId AS uuid) IS NULL OR p."CategoryId" IN (SELECT "Id" FROM cat_tree))
                AND (
                    CAST(@SearchContains AS text) IS NULL
                    OR COALESCE(c."NormalizedName", '') ILIKE @NormalizedContains
                    OR p."Sku" ILIKE @SearchContains
                    OR p."NormalizedName" ILIKE @NormalizedContains
                );
              """
            : """
              WITH RECURSIVE cat_tree AS (
                  SELECT c."Id" FROM "Categories" c WHERE c."Id" = CAST(@CategoryId AS uuid)
                  UNION ALL
                  SELECT c."Id" FROM "Categories" c INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
              )
              SELECT COUNT(DISTINCT si."Id")::int
              FROM "SalesInvoiceItems" sii
              INNER JOIN "SalesInvoices" si ON sii."SalesInvoiceId" = si."Id"
              INNER JOIN "Products" p ON sii."ProductId" = p."Id"
              WHERE si."Status" = 'Completed'
                AND si."InvoiceDate" >= @FromUtc
                AND si."InvoiceDate" <= @ToUtc
                AND (CAST(@CustomerId AS uuid) IS NULL OR si."CustomerId" = CAST(@CustomerId AS uuid))
                AND (CAST(@CategoryId AS uuid) IS NULL OR p."CategoryId" IN (SELECT "Id" FROM cat_tree))
                AND (
                    CAST(@SearchContains AS text) IS NULL
                    OR p."Sku" ILIKE @SearchContains
                    OR COALESCE(p."Barcode", '') ILIKE @SearchContains
                    OR p."NormalizedName" ILIKE @NormalizedContains
                );
              """;

        return await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                sql,
                new
                {
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    CategoryId = categoryId,
                    CustomerId = customerId,
                    SearchContains = searchContains,
                    NormalizedContains = normalizedContains
                },
                cancellationToken: cancellationToken));
    }

    private static async Task<int> CountFilteredReturnsAsync(
        DbConnection conn,
        ProfitReportDimension dimension,
        bool groupByCategory,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        Guid? categoryId,
        Guid? customerId,
        string? searchContains,
        string? normalizedContains,
        CancellationToken cancellationToken)
    {
        if (!categoryId.HasValue && string.IsNullOrWhiteSpace(searchContains))
        {
            return await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    """
                    SELECT COUNT(1)
                    FROM "SalesReturns" sr
                    WHERE sr."Status" = 'Completed'
                      AND sr."ReturnDate" >= @FromUtc
                      AND sr."ReturnDate" <= @ToUtc
                      AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid));
                    """,
                    new { FromUtc = fromUtc, ToUtc = toUtc, CustomerId = customerId },
                    cancellationToken: cancellationToken));
        }

        string searchPredicate = dimension switch
        {
            ProfitReportDimension.Invoice => """
                AND (
                    CAST(@SearchContains AS text) IS NULL
                    OR si."Code" ILIKE @SearchContains
                    OR cust."Code" ILIKE @SearchContains
                    OR cust."NormalizedName" ILIKE @NormalizedContains
                )
                """,
            ProfitReportDimension.Customer => """
                AND (
                    CAST(@SearchContains AS text) IS NULL
                    OR cust."Code" ILIKE @SearchContains
                    OR cust."NormalizedName" ILIKE @NormalizedContains
                    OR COALESCE(cust."Phone", '') ILIKE @SearchContains
                )
                """,
            ProfitReportDimension.Product when groupByCategory => """
                AND (
                    CAST(@SearchContains AS text) IS NULL
                    OR COALESCE(cat."NormalizedName", '') ILIKE @NormalizedContains
                    OR prod."Sku" ILIKE @SearchContains
                    OR prod."NormalizedName" ILIKE @NormalizedContains
                )
                """,
            ProfitReportDimension.Product => """
                AND (
                    CAST(@SearchContains AS text) IS NULL
                    OR prod."Sku" ILIKE @SearchContains
                    OR COALESCE(prod."Barcode", '') ILIKE @SearchContains
                    OR prod."NormalizedName" ILIKE @NormalizedContains
                )
                """,
            _ => string.Empty
        };

        bool needsItemJoin = categoryId.HasValue || dimension == ProfitReportDimension.Product;
        string sql = $"""
            WITH RECURSIVE cat_tree AS (
                SELECT c."Id" FROM "Categories" c WHERE c."Id" = CAST(@CategoryId AS uuid)
                UNION ALL
                SELECT c."Id" FROM "Categories" c INNER JOIN cat_tree ct ON c."ParentId" = ct."Id"
            )
            SELECT COUNT(DISTINCT sr."Id")::int
            FROM "SalesReturns" sr
            {(dimension == ProfitReportDimension.Invoice ? """INNER JOIN "SalesInvoices" si ON sr."SalesInvoiceId" = si."Id" """ : string.Empty)}
            {(dimension is ProfitReportDimension.Invoice or ProfitReportDimension.Customer ? """INNER JOIN "Partners" cust ON sr."CustomerId" = cust."Id" """ : string.Empty)}
            {(needsItemJoin ? """
                INNER JOIN "SalesReturnItems" sri ON sri."SalesReturnId" = sr."Id"
                INNER JOIN "Products" prod ON sri."ProductId" = prod."Id"
                LEFT JOIN "Categories" cat ON prod."CategoryId" = cat."Id"
                """ : string.Empty)}
            WHERE sr."Status" = 'Completed'
              AND sr."ReturnDate" >= @FromUtc
              AND sr."ReturnDate" <= @ToUtc
              AND (CAST(@CustomerId AS uuid) IS NULL OR sr."CustomerId" = CAST(@CustomerId AS uuid))
              {(categoryId.HasValue ? """AND prod."CategoryId" IN (SELECT "Id" FROM cat_tree)""" : string.Empty)}
              {searchPredicate};
            """;

        return await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                sql,
                new
                {
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    CategoryId = categoryId,
                    CustomerId = customerId,
                    SearchContains = searchContains,
                    NormalizedContains = normalizedContains
                },
                cancellationToken: cancellationToken));
    }

    private static List<ProfitReportRowDto> BuildRowsWithReconciledDiscount(
        List<ProfitRawRow> rawRows,
        Func<ProfitRawRow, (string Key, string Label, string? SubLabel, DateTimeOffset? DocumentDate)> metaSelector)
    {
        decimal targetTotalDiscount = AccountingMath.RoundMoney(rawRows.Sum(r => r.InvoiceDiscount));
        decimal[] rowDiscounts = rawRows.Select(r => AccountingMath.RoundMoney(r.InvoiceDiscount)).ToArray();
        decimal roundedSum = AccountingMath.RoundMoney(rowDiscounts.Sum());
        decimal residual = AccountingMath.RoundMoney(targetTotalDiscount - roundedSum);

        if (residual != 0m && rowDiscounts.Length > 0)
        {
            int adjustIdx = -1;
            decimal maxPositive = 0m;
            for (int i = 0; i < rowDiscounts.Length; i++)
            {
                if (rowDiscounts[i] > maxPositive)
                {
                    maxPositive = rowDiscounts[i];
                    adjustIdx = i;
                }
            }

            if (adjustIdx < 0)
            {
                adjustIdx = rowDiscounts.Length - 1;
            }

            rowDiscounts[adjustIdx] = AccountingMath.RoundMoney(rowDiscounts[adjustIdx] + residual);
        }

        List<ProfitReportRowDto> result = new(rawRows.Count);
        for (int i = 0; i < rawRows.Count; i++)
        {
            ProfitRawRow r = rawRows[i];
            (string key, string label, string? subLabel, DateTimeOffset? documentDate) = metaSelector(r);
            result.Add(BuildRowDto(key, label, subLabel, documentDate, r, rowDiscounts[i]));
        }

        return result;
    }

    private static ProfitReportRowDto BuildRowDto(
        string key,
        string label,
        string? subLabel,
        DateTimeOffset? documentDate,
        ProfitRawRow r,
        decimal reconciledInvoiceDiscount)
    {
        decimal grossSales = AccountingMath.RoundMoney(r.GrossSales);
        decimal invoiceDiscount = reconciledInvoiceDiscount;
        decimal returnsAmount = AccountingMath.RoundMoney(r.ReturnsAmount);
        decimal netRevenue = AccountingMath.RoundMoney(grossSales - invoiceDiscount - returnsAmount);
        decimal salesCogs = AccountingMath.RoundMoney(r.SalesCogs);
        decimal returnedCogs = AccountingMath.RoundMoney(r.ReturnedCogs);
        decimal netCogs = AccountingMath.RoundMoney(salesCogs - returnedCogs);
        decimal grossProfit = AccountingMath.RoundMoney(netRevenue - netCogs);
        decimal grossMargin = netRevenue > 0m
            ? AccountingMath.RoundMoney((grossProfit / netRevenue) * 100m)
            : 0m;
        decimal opEx = AccountingMath.RoundMoney(r.OperatingExpenses);
        decimal netProfit = AccountingMath.RoundMoney(grossProfit - opEx);

        return new ProfitReportRowDto(
            key,
            label,
            subLabel,
            documentDate,
            r.DocumentCount,
            AccountingMath.RoundQuantity(r.QtySold),
            grossSales,
            invoiceDiscount,
            returnsAmount,
            netRevenue,
            salesCogs,
            returnedCogs,
            netCogs,
            grossProfit,
            grossMargin,
            opEx,
            netProfit);
    }

    private static string FormatTimeBucketLabel(string key, ProfitTimeGranularity granularity)
    {
        if (granularity == ProfitTimeGranularity.Month &&
            DateTime.TryParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime monthDate))
        {
            return $"Tháng {monthDate.ToString("MM/yyyy", CultureInfo.InvariantCulture)}";
        }

        if (DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dayDate))
        {
            return dayDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        }

        return key;
    }

    private (DateTimeOffset FromUtc, DateTimeOffset ToUtc) ResolveDateWindow(DateTimeOffset? fromDate, DateTimeOffset? toDate)
    {
        DateTimeOffset nowVn = dateTimeProvider.UtcNow.ToOffset(VietnamOffset);
        DateTimeOffset defaultFrom = new DateTimeOffset(nowVn.Year, nowVn.Month, 1, 0, 0, 0, VietnamOffset);

        DateTimeOffset fromUtc = (fromDate ?? defaultFrom).ToUniversalTime();
        DateTimeOffset toUtc = (toDate ?? dateTimeProvider.UtcNow).ToUniversalTime();
        if (toUtc < fromUtc)
        {
            toUtc = fromUtc.AddDays(1).AddTicks(-1);
        }

        return (fromUtc, toUtc);
    }

    private sealed class ProfitRawRow
    {
        public string Key { get; init; } = string.Empty;
        public string? Label { get; init; }
        public string? SubLabel { get; init; }
        public DateTimeOffset? DocumentDate { get; init; }
        public int DocumentCount { get; init; }
        public decimal QtySold { get; init; }
        public decimal GrossSales { get; init; }
        public decimal InvoiceDiscount { get; init; }
        public decimal ReturnsAmount { get; init; }
        public decimal SalesCogs { get; init; }
        public decimal ReturnedCogs { get; init; }
        public decimal OperatingExpenses { get; init; }
    }
}
