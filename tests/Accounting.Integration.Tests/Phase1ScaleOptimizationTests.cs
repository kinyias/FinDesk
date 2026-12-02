using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Abstractions;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Xunit;
using Xunit.Abstractions;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class Phase1ScaleOptimizationTests(
    FinDeskWebApplicationFactory factory,
    ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task DocumentSequences_ConcurrentIncrementsAndManualFloorSync_PreventCollisions()
    {
        string testPrefix = $"TST-{Guid.NewGuid():N}"[..12].ToUpperInvariant() + "-";
        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<Guid> createdProductIds = [];
        int? previousSpLastNumber = null;

        try
        {
            // 1. 20 concurrent increments on the same prefix must produce 20 unique sequential numbers 1..20
            Task<int>[] seqTasks = Enumerable.Range(0, 20)
                .Select(async _ =>
                {
                    using IServiceScope scope = factory.Services.CreateScope();
                    AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                    await using var tx = await db.BeginTransactionAsync();
                    int num = await db.GetNextDocumentSequenceAsync(testPrefix, 1);
                    await db.CommitTransactionAsync();
                    return num;
                })
                .ToArray();

            int[] numbers = await Task.WhenAll(seqTasks);
            Assert.Equal(20, numbers.Distinct().Count());
            Assert.Equal(Enumerable.Range(1, 20), numbers.OrderBy(n => n));

            // 2. Manual SKU SP-90500 bumps DocumentSequences floor so next auto-SKU is >= SP-90501
            await using (NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString))
            {
                await conn.OpenAsync();
                await using NpgsqlCommand getPrev = new(
                    """SELECT "LastNumber" FROM "DocumentSequences" WHERE "PrefixKey" = 'SP-'""",
                    conn);
                object? prevObj = await getPrev.ExecuteScalarAsync();
                previousSpLastNumber = prevObj is null or DBNull ? null : Convert.ToInt32(prevObj, CultureInfo.InvariantCulture);
            }

            using HttpClient adminClient = factory.CreateClient();
            AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

            List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
            Guid unitId = units![0].Id;

            ProductSummaryDto manualProd = await PostJsonAsync<ProductSummaryDto>(
                adminClient,
                "/api/products",
                new CreateProductRequest(
                    "SP-90500",
                    null,
                    $"Manual Floor Product {tag}",
                    null,
                    unitId,
                    100_000m,
                    1m,
                    null,
                    null,
                    0m,
                    0m));
            createdProductIds.Add(manualProd.Id);
            Assert.Equal("SP-90500", manualProd.Sku);

            ProductSummaryDto autoProd = await PostJsonAsync<ProductSummaryDto>(
                adminClient,
                "/api/products",
                new CreateProductRequest(
                    null,
                    null,
                    $"Auto Floor Product {tag}",
                    null,
                    unitId,
                    100_000m,
                    1m,
                    null,
                    null,
                    0m,
                    0m));
            createdProductIds.Add(autoProd.Id);

            Assert.StartsWith("SP-", autoProd.Sku, StringComparison.Ordinal);
            int autoNum = int.Parse(autoProd.Sku["SP-".Length..], CultureInfo.InvariantCulture);
            Assert.True(autoNum >= 90501, $"Expected auto SKU >= SP-90501, got {autoProd.Sku}");
        }
        finally
        {
            await using NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString);
            await conn.OpenAsync();

            if (createdProductIds.Count > 0)
            {
                await using NpgsqlCommand delProd = new(
                    """DELETE FROM "Products" WHERE "Id" = ANY(@p_ids)""",
                    conn);
                delProd.Parameters.Add("p_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = createdProductIds.ToArray();
                await delProd.ExecuteNonQueryAsync();
            }

            await using NpgsqlCommand delSeq = new(
                """DELETE FROM "DocumentSequences" WHERE "PrefixKey" = @p_key""",
                conn);
            delSeq.Parameters.Add("p_key", NpgsqlDbType.Varchar).Value = testPrefix;
            await delSeq.ExecuteNonQueryAsync();

            if (previousSpLastNumber.HasValue)
            {
                await using NpgsqlCommand restoreSeq = new(
                    """UPDATE "DocumentSequences" SET "LastNumber" = @p_num WHERE "PrefixKey" = 'SP-'""",
                    conn);
                restoreSeq.Parameters.Add("p_num", NpgsqlDbType.Integer).Value = previousSpLastNumber.Value;
                await restoreSeq.ExecuteNonQueryAsync();
            }
            else
            {
                await using NpgsqlCommand resetSeq = new(
                    """
                    UPDATE "DocumentSequences"
                    SET "LastNumber" = COALESCE((
                        SELECT MAX(substring("Sku" FROM '^SP-([0-9]+)$')::int)
                        FROM "Products"
                        WHERE "Sku" ~ '^SP-[0-9]+$'
                    ), 0)
                    WHERE "PrefixKey" = 'SP-';
                    """,
                    conn);
                await resetSeq.ExecuteNonQueryAsync();
            }
        }
    }

    [Fact]
    public async Task MultiYearScale_150kInventoryRows_LateralSnapshotAndRecalculateCostEngine_UsePartialIndexAndCompleteFast()
    {
        string benchTag = $"P1INV_{Guid.NewGuid():N}"[..14];
        List<Guid> productIds = [];
        DateTimeOffset startUtc = new(2021, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset endUtc = new(2025, 12, 31, 23, 0, 0, TimeSpan.Zero);
        DateTimeOffset backdateCutoff = endUtc.AddDays(-7);

        try
        {
            using (IServiceScope seedScope = factory.Services.CreateScope())
            {
                AccountingDbContext db = seedScope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                Guid unitId = await db.Units.Select(u => u.Id).FirstAsync();

                List<Product> products = new(30);
                for (int i = 0; i < 30; i++)
                {
                    Product p = new()
                    {
                        Sku = $"{benchTag}-SP-{i:D3}",
                        Name = $"Vật tư 5 năm {i:D3} {benchTag}",
                        NormalizedName = VietnameseTextNormalizer.Normalize($"Vật tư 5 năm {i:D3} {benchTag}"),
                        UnitId = unitId,
                        DefaultSalePrice = 150_000m,
                        CurrentAvgCost = 100_000m,
                        CurrentStock = 500m,
                        MinStock = 5m,
                        CreatedBy = benchTag
                    };
                    products.Add(p);
                    productIds.Add(p.Id);
                }

                await db.Products.AddRangeAsync(products);
                await db.SaveChangesAsync();
            }

            // Bulk-COPY 150,000 rows spanning 5 years (2021-01-01 .. 2025-12-31)
            await using (NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString))
            {
                await conn.OpenAsync();
                await using (NpgsqlBinaryImporter importer = await conn.BeginBinaryImportAsync(
                    """COPY "InventoryTransactions" ("Id", "ProductId", "TransactionDate", "RefType", "RefId", "RefCode", "QtyChange", "UnitCost", "TotalCostChange", "BalanceQtyAfter", "AvgCostAfter", "Notes", "IsVoided", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    double totalMinutes = (endUtc - startUtc).TotalMinutes;
                    for (int i = 0; i < 150_000; i++)
                    {
                        Guid prodId = productIds[i % productIds.Count];
                        DateTimeOffset txDate = startUtc.AddMinutes((totalMinutes * i) / 150_000.0);
                        bool isPurchase = i % 2 == 0;
                        decimal qtyChange = isPurchase ? 10m : -5m;
                        decimal unitCost = 100_000m;
                        decimal totalCost = qtyChange * unitCost;

                        await importer.StartRowAsync();
                        await importer.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await importer.WriteAsync(prodId, NpgsqlDbType.Uuid);
                        await importer.WriteAsync(txDate, NpgsqlDbType.TimestampTz);
                        await importer.WriteAsync(isPurchase ? "Purchase" : "Sale", NpgsqlDbType.Varchar);
                        await importer.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await importer.WriteAsync(
                            string.Create(CultureInfo.InvariantCulture, $"{(isPurchase ? "PN" : "HD")}-5Y-{i:D6}"),
                            NpgsqlDbType.Varchar);
                        await importer.WriteAsync(qtyChange, NpgsqlDbType.Numeric);
                        await importer.WriteAsync(unitCost, NpgsqlDbType.Numeric);
                        await importer.WriteAsync(totalCost, NpgsqlDbType.Numeric);
                        await importer.WriteAsync(500m, NpgsqlDbType.Numeric);
                        await importer.WriteAsync(unitCost, NpgsqlDbType.Numeric);
                        await importer.WriteNullAsync();
                        await importer.WriteAsync(false, NpgsqlDbType.Boolean);
                        await importer.WriteAsync(txDate, NpgsqlDbType.TimestampTz);
                        await importer.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }

                    await importer.CompleteAsync();
                }

                await using (NpgsqlCommand analyzeCmd = new("""ANALYZE "InventoryTransactions"; ANALYZE "Products";""", conn))
                {
                    await analyzeCmd.ExecuteNonQueryAsync();
                }

                Guid[] sampleIds = productIds.Take(5).ToArray();

                Stopwatch lateralSw = Stopwatch.StartNew();
                List<string> snapshotPlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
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
                    cmd =>
                    {
                        cmd.Parameters.Add("p_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = sampleIds;
                        cmd.Parameters.Add("p_before", NpgsqlDbType.TimestampTz).Value = backdateCutoff;
                    });
                lateralSw.Stop();

                List<string> latestDatePlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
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
                    cmd =>
                    {
                        cmd.Parameters.Add("p_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = sampleIds;
                    });

                output.WriteLine($"=== EXPLAIN LATERAL Opening Snapshot ({lateralSw.ElapsedMilliseconds}ms) ===");
                output.WriteLine(string.Join(Environment.NewLine, snapshotPlan));
                output.WriteLine("=== EXPLAIN LATERAL Latest Date ===");
                output.WriteLine(string.Join(Environment.NewLine, latestDatePlan));

                Assert.Contains(snapshotPlan, line => line.Contains("IX_InventoryTransactions_Active_Product_Date_Desc", StringComparison.Ordinal));
                Assert.DoesNotContain(snapshotPlan, line => line.Contains("Seq Scan on \"InventoryTransactions\"", StringComparison.Ordinal));
                Assert.Contains(latestDatePlan, line => line.Contains("IX_InventoryTransactions_Active_Product_Date_Desc", StringComparison.Ordinal));
                Assert.DoesNotContain(latestDatePlan, line => line.Contains("Seq Scan on \"InventoryTransactions\"", StringComparison.Ordinal));
                Assert.True(lateralSw.ElapsedMilliseconds < 50, $"LATERAL snapshot query took {lateralSw.ElapsedMilliseconds}ms (>= 50ms).");
            }

            // Benchmark RecalculateCostEngine for 5 products backdated 7 days before 2025-12-31
            using IServiceScope recalcScope = factory.Services.CreateScope();
            IRecalculateCostEngine engine = recalcScope.ServiceProvider.GetRequiredService<IRecalculateCostEngine>();

            // Warm up EF query plan cache once, then measure
            Stopwatch recalcSw = Stopwatch.StartNew();
            IReadOnlyList<ProductRecalculatedState> recalcResult = await engine.RecalculateProductsAsync(
                productIds.Take(5).ToList(),
                backdateCutoff);
            recalcSw.Stop();

            output.WriteLine($"RecalculateCostEngine (5 products over 5-year 150k history, backdated 7 days) took {recalcSw.ElapsedMilliseconds}ms");
            Assert.Equal(5, recalcResult.Count);
            Assert.All(recalcResult, r => Assert.True(r.ReplayedTransactionCount > 0));
            Assert.True(recalcSw.ElapsedMilliseconds < 500, $"RecalculateCostEngine took {recalcSw.ElapsedMilliseconds}ms (>= 500ms).");
        }
        finally
        {
            await using NpgsqlConnection cleanupConn = new(FinDeskWebApplicationFactory.TestConnectionString);
            await cleanupConn.OpenAsync();
            await using NpgsqlCommand cleanupCmd = new(
                """
                DELETE FROM "InventoryTransactions" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Products" WHERE "CreatedBy" = @Tag;
                """,
                cleanupConn);
            cleanupCmd.Parameters.Add("Tag", NpgsqlDbType.Varchar).Value = benchTag;
            await cleanupCmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task MultiYearScale_DashboardProfitAndCashVoucherLookups_AvoidUnfilteredItemSeqScans()
    {
        string benchTag = $"P1RPT_{Guid.NewGuid():N}"[..14];
        Guid productId = Guid.Empty;
        Guid customerId = Guid.Empty;
        List<Guid> sampleInvoiceIds = [];
        DateTimeOffset startUtc = new(2021, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset endUtc = DateTimeOffset.UtcNow;

        try
        {
            using (IServiceScope seedScope = factory.Services.CreateScope())
            {
                AccountingDbContext db = seedScope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                Guid unitId = await db.Units.Select(u => u.Id).FirstAsync();

                Product prod = new()
                {
                    Sku = $"{benchTag}-SP-001",
                    Name = $"SP Báo Cáo 5 năm {benchTag}",
                    NormalizedName = VietnameseTextNormalizer.Normalize($"SP Báo Cáo 5 năm {benchTag}"),
                    UnitId = unitId,
                    DefaultSalePrice = 200_000m,
                    CurrentAvgCost = 120_000m,
                    CurrentStock = 1000m,
                    MinStock = 5m,
                    CreatedBy = benchTag
                };
                Partner cust = new()
                {
                    Code = $"{benchTag}-KH-001",
                    Name = $"KH Báo Cáo 5 năm {benchTag}",
                    NormalizedName = VietnameseTextNormalizer.Normalize($"KH Báo Cáo 5 năm {benchTag}"),
                    PartnerType = PartnerType.Customer,
                    CreatedBy = benchTag
                };

                await db.Products.AddAsync(prod);
                await db.Partners.AddAsync(cust);
                await db.SaveChangesAsync();

                productId = prod.Id;
                customerId = cust.Id;
            }

            // Bulk-COPY 20,000 SalesInvoices + 40,000 SalesInvoiceItems + 5,000 CashVouchers spanning 2021..now
            await using (NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString))
            {
                await conn.OpenAsync();
                List<(Guid Id, string Code, DateTimeOffset Date)> invoices = new(20_000);
                double totalMinutes = (endUtc - startUtc).TotalMinutes;

                for (int i = 0; i < 20_000; i++)
                {
                    Guid invId = Guid.CreateVersion7();
                    DateTimeOffset invDate = startUtc.AddMinutes((totalMinutes * i) / 20_000.0);
                    string code = $"{benchTag}-HD-{i:D6}";
                    invoices.Add((invId, code, invDate));
                }
                sampleInvoiceIds.Add(invoices[^1].Id);

                await using (NpgsqlBinaryImporter invImp = await conn.BeginBinaryImportAsync(
                    """COPY "SalesInvoices" ("Id", "Code", "CustomerId", "InvoiceDate", "SubTotal", "Discount", "TotalAmount", "PaidAmount", "Status", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    foreach (var inv in invoices)
                    {
                        await invImp.StartRowAsync();
                        await invImp.WriteAsync(inv.Id, NpgsqlDbType.Uuid);
                        await invImp.WriteAsync(inv.Code, NpgsqlDbType.Varchar);
                        await invImp.WriteAsync(customerId, NpgsqlDbType.Uuid);
                        await invImp.WriteAsync(inv.Date, NpgsqlDbType.TimestampTz);
                        await invImp.WriteAsync(400_000m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync(0m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync(400_000m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync(400_000m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync("Completed", NpgsqlDbType.Varchar);
                        await invImp.WriteAsync(inv.Date, NpgsqlDbType.TimestampTz);
                        await invImp.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }
                    await invImp.CompleteAsync();
                }

                await using (NpgsqlBinaryImporter itemImp = await conn.BeginBinaryImportAsync(
                    """COPY "SalesInvoiceItems" ("Id", "SalesInvoiceId", "ProductId", "Quantity", "UnitPrice", "DiscountAmount", "UnitCostSnapshot", "TotalLineAmount") FROM STDIN (FORMAT BINARY)"""))
                {
                    foreach (var inv in invoices)
                    {
                        for (int line = 0; line < 2; line++)
                        {
                            await itemImp.StartRowAsync();
                            await itemImp.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                            await itemImp.WriteAsync(inv.Id, NpgsqlDbType.Uuid);
                            await itemImp.WriteAsync(productId, NpgsqlDbType.Uuid);
                            await itemImp.WriteAsync(1m, NpgsqlDbType.Numeric);
                            await itemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                            await itemImp.WriteAsync(0m, NpgsqlDbType.Numeric);
                            await itemImp.WriteAsync(120_000m, NpgsqlDbType.Numeric);
                            await itemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                        }
                    }
                    await itemImp.CompleteAsync();
                }

                await using (NpgsqlBinaryImporter voucherImp = await conn.BeginBinaryImportAsync(
                    """COPY "CashVouchers" ("Id", "Code", "VoucherType", "Category", "PartnerId", "ReferenceInvoiceId", "ReferenceInvoiceCode", "Amount", "PaymentMethod", "VoucherDate", "Status", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < 5_000; i++)
                    {
                        var inv = invoices[i * 4];
                        await voucherImp.StartRowAsync();
                        await voucherImp.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await voucherImp.WriteAsync($"{benchTag}-PT-{i:D6}", NpgsqlDbType.Varchar);
                        await voucherImp.WriteAsync("Receipt", NpgsqlDbType.Varchar);
                        await voucherImp.WriteAsync("CustomerDebtCollection", NpgsqlDbType.Varchar);
                        await voucherImp.WriteAsync(customerId, NpgsqlDbType.Uuid);
                        await voucherImp.WriteAsync(inv.Id, NpgsqlDbType.Uuid);
                        await voucherImp.WriteAsync(inv.Code, NpgsqlDbType.Varchar);
                        await voucherImp.WriteAsync(400_000m, NpgsqlDbType.Numeric);
                        await voucherImp.WriteAsync("Cash", NpgsqlDbType.Varchar);
                        await voucherImp.WriteAsync(inv.Date, NpgsqlDbType.TimestampTz);
                        await voucherImp.WriteAsync("Completed", NpgsqlDbType.Varchar);
                        await voucherImp.WriteAsync(inv.Date, NpgsqlDbType.TimestampTz);
                        await voucherImp.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }
                    await voucherImp.CompleteAsync();
                }

                await using (NpgsqlCommand analyzeCmd = new(
                    """ANALYZE "SalesInvoices"; ANALYZE "SalesInvoiceItems"; ANALYZE "SalesReturns"; ANALYZE "SalesReturnItems"; ANALYZE "CashVouchers";""",
                    conn))
                {
                    await analyzeCmd.ExecuteNonQueryAsync();
                }

                DateTimeOffset from7d = endUtc.AddDays(-7);

                List<string> dashboardPlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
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
                    )
                    SELECT sh."DateKey", sh."OrderCount", sh."SalesRevenue", COALESCE(sc."SalesCogs", 0) AS "SalesCogs"
                    FROM daily_sales_header sh
                    LEFT JOIN daily_sales_cogs sc ON sc."DateKey" = sh."DateKey";
                    """,
                    cmd =>
                    {
                        cmd.Parameters.Add("FromUtc", NpgsqlDbType.TimestampTz).Value = from7d;
                        cmd.Parameters.Add("ToUtc", NpgsqlDbType.TimestampTz).Value = endUtc;
                    });

                List<string> cashVoucherPlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
                    SELECT cv."Id", cv."Code", cv."Amount"
                    FROM "CashVouchers" cv
                    WHERE cv."ReferenceInvoiceId" = @InvId;
                    """,
                    cmd =>
                    {
                        cmd.Parameters.Add("InvId", NpgsqlDbType.Uuid).Value = sampleInvoiceIds[0];
                    });

                output.WriteLine("=== EXPLAIN Dashboard 7d Trend (20k invoices / 40k items) ===");
                output.WriteLine(string.Join(Environment.NewLine, dashboardPlan));
                output.WriteLine("=== EXPLAIN CashVouchers by ReferenceInvoiceId ===");
                output.WriteLine(string.Join(Environment.NewLine, cashVoucherPlan));

                Assert.DoesNotContain(dashboardPlan, line => line.Contains("Seq Scan on \"SalesInvoiceItems\"", StringComparison.Ordinal));
                Assert.Contains(cashVoucherPlan, line => line.Contains("IX_CashVouchers_ReferenceInvoiceId", StringComparison.Ordinal));
                Assert.DoesNotContain(cashVoucherPlan, line => line.Contains("Seq Scan on \"CashVouchers\"", StringComparison.Ordinal));
            }

            // Execute actual Dashboard & ProfitReport APIs to confirm fast execution and valid results
            using HttpClient adminClient = factory.CreateClient();
            AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

            Stopwatch dashSw = Stopwatch.StartNew();
            OverviewDashboardResponse? overview = await adminClient.GetFromJsonAsync<OverviewDashboardResponse>(
                "/api/reports/overview?trendDays=7", WebJsonOptions);
            dashSw.Stop();

            string fromQs = Uri.EscapeDataString(endUtc.AddDays(-30).ToString("O", CultureInfo.InvariantCulture));
            string toQs = Uri.EscapeDataString(endUtc.ToString("O", CultureInfo.InvariantCulture));

            Stopwatch profitSw = Stopwatch.StartNew();
            ProfitReportResponse? custProfit = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension=Customer&fromDate={fromQs}&toDate={toQs}&customerId={customerId}",
                WebJsonOptions);
            ProfitReportResponse? invProfit = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension=Invoice&fromDate={fromQs}&toDate={toQs}&customerId={customerId}",
                WebJsonOptions);
            profitSw.Stop();

            output.WriteLine($"Dashboard 7d: {dashSw.ElapsedMilliseconds}ms, Profit Customer+Invoice (30d): {profitSw.ElapsedMilliseconds}ms");
            Assert.NotNull(overview);
            Assert.NotNull(custProfit);
            Assert.NotNull(invProfit);
            Assert.NotEmpty(custProfit.Items);
            Assert.NotEmpty(invProfit.Items);
            Assert.True(dashSw.ElapsedMilliseconds < 1000, $"Dashboard took {dashSw.ElapsedMilliseconds}ms");
            Assert.True(profitSw.ElapsedMilliseconds < 1000, $"ProfitReport took {profitSw.ElapsedMilliseconds}ms");
        }
        finally
        {
            await using NpgsqlConnection cleanupConn = new(FinDeskWebApplicationFactory.TestConnectionString);
            await cleanupConn.OpenAsync();
            await using NpgsqlCommand cleanupCmd = new(
                """
                DELETE FROM "CashVouchers" WHERE "CreatedBy" = @Tag;
                DELETE FROM "SalesInvoiceItems" WHERE "SalesInvoiceId" IN (SELECT "Id" FROM "SalesInvoices" WHERE "CreatedBy" = @Tag);
                DELETE FROM "SalesInvoices" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Products" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Partners" WHERE "CreatedBy" = @Tag;
                """,
                cleanupConn);
            cleanupCmd.Parameters.Add("Tag", NpgsqlDbType.Varchar).Value = benchTag;
            await cleanupCmd.ExecuteNonQueryAsync();
        }
    }

    private static async Task<List<string>> RunExplainAnalyzeAsync(
        NpgsqlConnection conn,
        string sql,
        Action<NpgsqlCommand> configureParams)
    {
        List<string> lines = [];
        await using NpgsqlCommand cmd = new(sql, conn);
        configureParams(cmd);
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            lines.Add(reader.GetString(0));
        }
        return lines;
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>(WebJsonOptions))!;
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string uri, object payload)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(uri, payload, WebJsonOptions);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"POST {uri} failed ({resp.StatusCode}): {body}");
        }
        return (await resp.Content.ReadFromJsonAsync<T>(WebJsonOptions))!;
    }
}
