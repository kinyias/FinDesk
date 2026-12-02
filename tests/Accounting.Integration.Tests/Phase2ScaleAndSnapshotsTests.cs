using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Reports;
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Excel;
using Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Xunit;
using Xunit.Abstractions;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class Phase2ScaleAndSnapshotsTests(
    FinDeskWebApplicationFactory factory,
    ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task LockBoundSnapshots_ExactAcrossIncrementalLocks_MidPeriodWindow_AndUnlockRelock()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse auth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        await EnsureNoActiveLockAsync(client);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto sup = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Snap {tag}", PartnerType.Supplier, $"0981{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Snap {tag}", PartnerType.Customer, $"0982{tag}", null, null, null, null, 0m, 0m));
        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"SNP-{tag}", null, $"Sơn Snapshot {tag}", null, unitId, 200_000m, 1m, null, null, 0m, 0m));

        DateTimeOffset jan15 = new(2024, 1, 15, 10, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset jan20 = new(2024, 1, 20, 14, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset feb10 = new(2024, 2, 10, 10, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset feb20 = new(2024, 2, 20, 14, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset mar05 = new(2024, 3, 5, 10, 0, 0, TimeSpan.FromHours(7));

        // Tháng 1/2024
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup.Id, jan15, 0m, 0m, 200_000m, PaymentMethod.Cash, "PN Tháng 1",
                [new SavePurchaseInvoiceItemRequest(prod.Id, 20m, 100_000m, 0m)]));
        await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                cust.Id, jan20, null, null, null, 0m, 100_000m, PaymentMethod.BankTransfer, "HĐ Tháng 1",
                [new SaveSalesInvoiceItemRequest(prod.Id, 5m, 200_000m, 0m)]));
        await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt, VoucherCategory.OtherIncome, null, 500_000m,
                PaymentMethod.Cash, jan20.AddHours(2), $"Thu khác T1 {tag}"));

        // Tháng 2/2024
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup.Id, feb10, 0m, 0m, 0m, PaymentMethod.Cash, "PN Tháng 2",
                [new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 110_000m, 0m)]));
        await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                cust.Id, feb20, null, null, null, 0m, 300_000m, PaymentMethod.Cash, "HĐ Tháng 2",
                [new SaveSalesInvoiceItemRequest(prod.Id, 4m, 200_000m, 0m)]));

        // Tháng 3/2024
        await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                cust.Id, mar05, null, null, null, 0m, 0m, PaymentMethod.Cash, "HĐ Tháng 3",
                [new SaveSalesInvoiceItemRequest(prod.Id, 2m, 200_000m, 0m)]));

        DateTimeOffset febStart = new(2024, 2, 1, 0, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset febMid = new(2024, 2, 15, 0, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset febEnd = new(2024, 2, 29, 23, 59, 59, TimeSpan.FromHours(7));
        DateTimeOffset marStart = new(2024, 3, 1, 0, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset marEnd = new(2024, 3, 31, 23, 59, 59, TimeSpan.FromHours(7));

        // 1. Lấy baseline khi CHƯA có snapshot (tính trực tiếp từ sổ cái)
        InventorySummaryReportResponse rawFebInv;
        ProductStockCardResponse rawFebMidCard;
        DebtSummaryReportResponse rawFebDebt;
        PartnerDebtLedgerResponse rawFebMidLedger;
        CashVoucherListResponse rawFebCash;
        InventorySummaryReportResponse rawMarInv;
        DebtSummaryReportResponse rawMarDebt;
        CashVoucherListResponse rawMarCash;

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            IInventoryReportService invSvc = scope.ServiceProvider.GetRequiredService<IInventoryReportService>();
            IDebtReportService debtSvc = scope.ServiceProvider.GetRequiredService<IDebtReportService>();
            ICashVoucherService cashSvc = scope.ServiceProvider.GetRequiredService<ICashVoucherService>();

            rawFebInv = await invSvc.GetInventorySummaryAsync(new InventorySummaryFilterRequest(febStart, febEnd, ProductId: prod.Id));
            rawFebMidCard = await invSvc.GetStockCardAsync(prod.Id, febMid, febEnd);
            rawFebDebt = await debtSvc.GetDebtSummaryAsync(new DebtSummaryFilterRequest(DebtType.Receivable, febStart, febEnd, Search: cust.Code));
            rawFebMidLedger = await debtSvc.GetPartnerLedgerAsync(cust.Id, DebtType.Receivable, febMid, febEnd);
            rawFebCash = await cashSvc.GetListAsync(new CashVoucherFilterRequest(febStart, febEnd));

            rawMarInv = await invSvc.GetInventorySummaryAsync(new InventorySummaryFilterRequest(marStart, marEnd, ProductId: prod.Id));
            rawMarDebt = await debtSvc.GetDebtSummaryAsync(new DebtSummaryFilterRequest(DebtType.Receivable, marStart, marEnd, Search: cust.Code));
            rawMarCash = await cashSvc.GetListAsync(new CashVoucherFilterRequest(marStart, marEnd));
        }

        try
        {
            // 2. Khóa sổ cuối Tháng 1 (2024-01-31) -> Sinh snapshot T1
            await PostJsonAsync<PeriodLockDto>(client, "/api/period-locks/lock",
                new CreatePeriodLockRequest(new DateOnly(2024, 1, 31), $"Khóa T1 {tag}"));

            PeriodLockStatusDto? status1 = await client.GetFromJsonAsync<PeriodLockStatusDto>("/api/period-locks", WebJsonOptions);
            Assert.NotNull(status1?.LatestSnapshot);
            Assert.Equal(new DateOnly(2024, 1, 31), status1!.LatestSnapshot!.LockDate);
            Assert.True(status1.LatestSnapshot.InventoryRowCount > 0);
            Assert.True(status1.LatestSnapshot.DebtRowCount > 0);
            Assert.True(status1.LatestSnapshot.CashRowCount > 0);

            using (IServiceScope scope = factory.Services.CreateScope())
            {
                IInventoryReportService invSvc = scope.ServiceProvider.GetRequiredService<IInventoryReportService>();
                IDebtReportService debtSvc = scope.ServiceProvider.GetRequiredService<IDebtReportService>();
                ICashVoucherService cashSvc = scope.ServiceProvider.GetRequiredService<ICashVoucherService>();

                InventorySummaryReportResponse snapFebInv = await invSvc.GetInventorySummaryAsync(new InventorySummaryFilterRequest(febStart, febEnd, ProductId: prod.Id));
                ProductStockCardResponse snapFebMidCard = await invSvc.GetStockCardAsync(prod.Id, febMid, febEnd);
                DebtSummaryReportResponse snapFebDebt = await debtSvc.GetDebtSummaryAsync(new DebtSummaryFilterRequest(DebtType.Receivable, febStart, febEnd, Search: cust.Code));
                PartnerDebtLedgerResponse snapFebMidLedger = await debtSvc.GetPartnerLedgerAsync(cust.Id, DebtType.Receivable, febMid, febEnd);
                CashVoucherListResponse snapFebCash = await cashSvc.GetListAsync(new CashVoucherFilterRequest(febStart, febEnd));

                Assert.Equal(rawFebInv.TotalOpeningQty, snapFebInv.TotalOpeningQty);
                Assert.Equal(rawFebInv.TotalOpeningValue, snapFebInv.TotalOpeningValue);
                Assert.Equal(rawFebInv.TotalClosingQty, snapFebInv.TotalClosingQty);
                Assert.Equal(rawFebInv.TotalClosingValue, snapFebInv.TotalClosingValue);

                Assert.Equal(rawFebMidCard.OpeningQty, snapFebMidCard.OpeningQty);
                Assert.Equal(rawFebMidCard.ClosingQty, snapFebMidCard.ClosingQty);
                Assert.Equal(rawFebDebt.TotalOpeningDebt, snapFebDebt.TotalOpeningDebt);
                Assert.Equal(rawFebDebt.TotalClosingDebt, snapFebDebt.TotalClosingDebt);
                Assert.Equal(rawFebMidLedger.OpeningDebt, snapFebMidLedger.OpeningDebt);
                Assert.Equal(rawFebMidLedger.ClosingDebt, snapFebMidLedger.ClosingDebt);
                Assert.Equal(rawFebCash.OpeningBalance, snapFebCash.OpeningBalance);
                Assert.Equal(rawFebCash.ClosingBalance, snapFebCash.ClosingBalance);
            }

            // 3. Khóa nối tiếp cuối Tháng 2 (2024-02-29) -> Build incremental từ snapshot T1
            await PostJsonAsync<PeriodLockDto>(client, "/api/period-locks/lock",
                new CreatePeriodLockRequest(new DateOnly(2024, 2, 29), $"Khóa T2 {tag}"));

            PeriodLockStatusDto? status2 = await client.GetFromJsonAsync<PeriodLockStatusDto>("/api/period-locks", WebJsonOptions);
            Assert.Equal(new DateOnly(2024, 2, 29), status2!.LatestSnapshot!.LockDate);

            using (IServiceScope scope = factory.Services.CreateScope())
            {
                IInventoryReportService invSvc = scope.ServiceProvider.GetRequiredService<IInventoryReportService>();
                IDebtReportService debtSvc = scope.ServiceProvider.GetRequiredService<IDebtReportService>();
                ICashVoucherService cashSvc = scope.ServiceProvider.GetRequiredService<ICashVoucherService>();

                InventorySummaryReportResponse snapMarInv = await invSvc.GetInventorySummaryAsync(new InventorySummaryFilterRequest(marStart, marEnd, ProductId: prod.Id));
                DebtSummaryReportResponse snapMarDebt = await debtSvc.GetDebtSummaryAsync(new DebtSummaryFilterRequest(DebtType.Receivable, marStart, marEnd, Search: cust.Code));
                CashVoucherListResponse snapMarCash = await cashSvc.GetListAsync(new CashVoucherFilterRequest(marStart, marEnd));

                Assert.Equal(rawMarInv.TotalOpeningQty, snapMarInv.TotalOpeningQty);
                Assert.Equal(rawMarInv.TotalOpeningValue, snapMarInv.TotalOpeningValue);
                Assert.Equal(rawMarInv.TotalClosingQty, snapMarInv.TotalClosingQty);
                Assert.Equal(rawMarDebt.TotalOpeningDebt, snapMarDebt.TotalOpeningDebt);
                Assert.Equal(rawMarDebt.TotalClosingDebt, snapMarDebt.TotalClosingDebt);
                Assert.Equal(rawMarCash.OpeningBalance, snapMarCash.OpeningBalance);
                Assert.Equal(rawMarCash.ClosingBalance, snapMarCash.ClosingBalance);
            }

            // 4. Mở khóa -> Snapshot phải tự xóa (LatestSnapshot == null)
            await PostJsonAsync<PeriodLockDto>(client, "/api/period-locks/unlock",
                new UnlockPeriodRequest("Mở khóa để bổ sung phiếu T1"));

            PeriodLockStatusDto? afterUnlock = await client.GetFromJsonAsync<PeriodLockStatusDto>("/api/period-locks", WebJsonOptions);
            Assert.Null(afterUnlock!.ActiveLock);
            Assert.Null(afterUnlock.LatestSnapshot);

            // 5. Double safety guard: nếu có snapshot mồ côi khi KHÔNG có PeriodLock active -> report vẫn PHẢI bỏ qua
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                Accounting.Domain.Entities.Ledgers.PeriodSnapshot orphanSnap = new()
                {
                    LockDate = new DateOnly(2024, 2, 29),
                    CutoffUtc = marStart.ToUniversalTime(),
                    GeneratedAt = DateTimeOffset.UtcNow,
                    GeneratedBy = "test-orphan"
                };
                Guid orphanSnapId = orphanSnap.Id;
                db.PeriodSnapshots.Add(orphanSnap);
                db.PeriodInventorySnapshots.Add(new Accounting.Domain.Entities.Ledgers.PeriodInventorySnapshot
                {
                    PeriodSnapshotId = orphanSnapId,
                    ProductId = prod.Id,
                    ClosingQty = 99999m,
                    ClosingValue = 999999999m,
                    ClosingAvgCost = 10000m
                });
                await db.SaveChangesAsync();

                try
                {
                    IInventoryReportService invSvc = scope.ServiceProvider.GetRequiredService<IInventoryReportService>();
                    InventorySummaryReportResponse guarded = await invSvc.GetInventorySummaryAsync(
                        new InventorySummaryFilterRequest(marStart, marEnd, ProductId: prod.Id));
                    Assert.Equal(rawMarInv.TotalOpeningQty, guarded.TotalOpeningQty);
                }
                finally
                {
                    await db.PeriodSnapshots.Where(s => s.Id == orphanSnapId).ExecuteDeleteAsync();
                }
            }

            // 6. Bổ sung chứng từ hồi tố trong T1 (+7 đơn vị) rồi khóa lại T2 -> Tồn đầu T3 tăng đúng +7
            await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(
                    sup.Id, jan20.AddDays(1), 0m, 0m, 0m, PaymentMethod.Cash, "PN bổ sung sau mở khóa",
                    [new SavePurchaseInvoiceItemRequest(prod.Id, 7m, 100_000m, 0m)]));

            await PostJsonAsync<PeriodLockDto>(client, "/api/period-locks/lock",
                new CreatePeriodLockRequest(new DateOnly(2024, 2, 29), $"Khóa lại T2 {tag}"));

            using (IServiceScope scope = factory.Services.CreateScope())
            {
                IInventoryReportService invSvc = scope.ServiceProvider.GetRequiredService<IInventoryReportService>();
                InventorySummaryReportResponse updatedMar = await invSvc.GetInventorySummaryAsync(
                    new InventorySummaryFilterRequest(marStart, marEnd, ProductId: prod.Id));

                Assert.Equal(rawMarInv.TotalOpeningQty + 7m, updatedMar.TotalOpeningQty);
                Assert.Equal(rawMarInv.TotalOpeningValue + 700_000m, updatedMar.TotalOpeningValue);
            }
        }
        finally
        {
            await EnsureNoActiveLockAsync(client);
        }
    }

    [Fact]
    public async Task PeriodSnapshots_With150kHistoricalLedgerRows_KeepsSubsequentReportUnder1500ms()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse auth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        await EnsureNoActiveLockAsync(client);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto cust = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Scale150k {tag}", PartnerType.Customer, null, null, null, null, null, 0m, 0m));
        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"SCL2-{tag}", null, $"Sơn 150k {tag}", null, unitId, 120_000m, 0m, null, null, 0m, 0m));

        // Seed 120,000 InventoryTransactions + 30,000 DebtTransactions trong giai đoạn 2022–2023 bằng PostgreSQL binary COPY
        DateTimeOffset histStart = new(2022, 1, 1, 8, 0, 0, TimeSpan.FromHours(7));
        await using (NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString))
        {
            await conn.OpenAsync();

            using (NpgsqlBinaryImporter invWriter = conn.BeginBinaryImport(
                """
                COPY "InventoryTransactions" ("Id", "ProductId", "TransactionDate", "RefType", "RefId", "RefCode", "QtyChange", "UnitCost", "TotalCostChange", "BalanceQtyAfter", "AvgCostAfter", "IsVoided", "CreatedAt", "CreatedBy")
                FROM STDIN (FORMAT BINARY)
                """))
            {
                Guid refId = Guid.CreateVersion7();
                for (int i = 0; i < 120_000; i++)
                {
                    DateTimeOffset txDate = histStart.AddMinutes(i * 4);
                    decimal qty = 1m;
                    decimal unitCost = 50_000m;
                    decimal balance = i + 1m;
                    invWriter.StartRow();
                    invWriter.Write(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                    invWriter.Write(prod.Id, NpgsqlDbType.Uuid);
                    invWriter.Write(txDate.UtcDateTime, NpgsqlDbType.TimestampTz);
                    invWriter.Write("Purchase", NpgsqlDbType.Varchar);
                    invWriter.Write(refId, NpgsqlDbType.Uuid);
                    invWriter.Write($"SCL-{tag}", NpgsqlDbType.Varchar);
                    invWriter.Write(qty, NpgsqlDbType.Numeric);
                    invWriter.Write(unitCost, NpgsqlDbType.Numeric);
                    invWriter.Write(50_000m, NpgsqlDbType.Numeric);
                    invWriter.Write(balance, NpgsqlDbType.Numeric);
                    invWriter.Write(unitCost, NpgsqlDbType.Numeric);
                    invWriter.Write(false, NpgsqlDbType.Boolean);
                    invWriter.Write(txDate.UtcDateTime, NpgsqlDbType.TimestampTz);
                    invWriter.Write($"scale2-{tag}", NpgsqlDbType.Varchar);
                }
                await invWriter.CompleteAsync();
            }

            using (NpgsqlBinaryImporter debtWriter = conn.BeginBinaryImport(
                """
                COPY "DebtTransactions" ("Id", "PartnerId", "DebtType", "TransactionDate", "RefType", "RefId", "RefCode", "AmountChange", "BalanceAfter", "CreatedAt", "CreatedBy")
                FROM STDIN (FORMAT BINARY)
                """))
            {
                Guid refId = Guid.CreateVersion7();
                for (int i = 0; i < 30_000; i++)
                {
                    DateTimeOffset txDate = histStart.AddMinutes(i * 15);
                    decimal amt = 1_000m;
                    debtWriter.StartRow();
                    debtWriter.Write(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                    debtWriter.Write(cust.Id, NpgsqlDbType.Uuid);
                    debtWriter.Write("Receivable", NpgsqlDbType.Varchar);
                    debtWriter.Write(txDate.UtcDateTime, NpgsqlDbType.TimestampTz);
                    debtWriter.Write("SalesInvoice", NpgsqlDbType.Varchar);
                    debtWriter.Write(refId, NpgsqlDbType.Uuid);
                    debtWriter.Write($"SCLD-{tag}", NpgsqlDbType.Varchar);
                    debtWriter.Write(amt, NpgsqlDbType.Numeric);
                    debtWriter.Write((i + 1) * amt, NpgsqlDbType.Numeric);
                    debtWriter.Write(txDate.UtcDateTime, NpgsqlDbType.TimestampTz);
                    debtWriter.Write($"scale2-{tag}", NpgsqlDbType.Varchar);
                }
                await debtWriter.CompleteAsync();
            }
        }

        DateTimeOffset febStart = new(2024, 2, 1, 0, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset febEnd = new(2024, 2, 29, 23, 59, 59, TimeSpan.FromHours(7));

        try
        {
            InventorySummaryReportResponse rawInv;
            DebtSummaryReportResponse rawDebt;

            Stopwatch rawSw = Stopwatch.StartNew();
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                IInventoryReportService invSvc = scope.ServiceProvider.GetRequiredService<IInventoryReportService>();
                IDebtReportService debtSvc = scope.ServiceProvider.GetRequiredService<IDebtReportService>();
                rawInv = await invSvc.GetInventorySummaryAsync(new InventorySummaryFilterRequest(febStart, febEnd, ProductId: prod.Id));
                rawDebt = await debtSvc.GetDebtSummaryAsync(new DebtSummaryFilterRequest(DebtType.Receivable, febStart, febEnd, Search: cust.Code));
            }
            rawSw.Stop();

            Assert.Equal(120_000m, rawInv.TotalOpeningQty);
            Assert.Equal(30_000_000m, rawDebt.TotalOpeningDebt);

            // Khóa sổ cuối T1/2024 -> sinh PeriodSnapshot
            await PostJsonAsync<PeriodLockDto>(client, "/api/period-locks/lock",
                new CreatePeriodLockRequest(new DateOnly(2024, 1, 31), $"Snapshot 150k {tag}"));

            Stopwatch snapSw = Stopwatch.StartNew();
            InventorySummaryReportResponse snapInv;
            DebtSummaryReportResponse snapDebt;
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                IInventoryReportService invSvc = scope.ServiceProvider.GetRequiredService<IInventoryReportService>();
                IDebtReportService debtSvc = scope.ServiceProvider.GetRequiredService<IDebtReportService>();
                snapInv = await invSvc.GetInventorySummaryAsync(new InventorySummaryFilterRequest(febStart, febEnd, ProductId: prod.Id));
                snapDebt = await debtSvc.GetDebtSummaryAsync(new DebtSummaryFilterRequest(DebtType.Receivable, febStart, febEnd, Search: cust.Code));
            }
            snapSw.Stop();

            output.WriteLine($"150k ledger reports -> Raw: {rawSw.ElapsedMilliseconds}ms, Lock-Snapshot: {snapSw.ElapsedMilliseconds}ms");

            Assert.Equal(rawInv.TotalOpeningQty, snapInv.TotalOpeningQty);
            Assert.Equal(rawInv.TotalOpeningValue, snapInv.TotalOpeningValue);
            Assert.Equal(rawDebt.TotalOpeningDebt, snapDebt.TotalOpeningDebt);
            Assert.True(snapSw.ElapsedMilliseconds < 1500, $"Expected snapshot-backed reports < 1500ms, got {snapSw.ElapsedMilliseconds}ms");
        }
        finally
        {
            await EnsureNoActiveLockAsync(client);

            await using NpgsqlConnection cleanConn = new(FinDeskWebApplicationFactory.TestConnectionString);
            await cleanConn.OpenAsync();
            await using NpgsqlCommand cmd = cleanConn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM "InventoryTransactions" WHERE "ProductId" = @pid;
                DELETE FROM "DebtTransactions" WHERE "PartnerId" = @cid;
                """;
            cmd.Parameters.AddWithValue("pid", prod.Id);
            cmd.Parameters.AddWithValue("cid", cust.Id);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Pagination_QuickSearch_AuditLogs_Maintenance_And_ExcelGuard_WorkCorrectly()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse auth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        for (int i = 1; i <= 3; i++)
        {
            await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
                $"PGP-{tag}-{i}", null, $"Hàng phân trang {tag} #{i}", null, unitId, 50_000m * i, 0m, null, null, 0m, 0m));
            await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
                null, $"Đối tác {tag} #{i}", PartnerType.Customer, $"097{i}{tag[..5]}", null, null, null, null, 0m, 0m));
        }

        // 1. Products Paged
        PagedProductListResponse? prodPage1 = await client.GetFromJsonAsync<PagedProductListResponse>(
            $"/api/products/paged?search={Uri.EscapeDataString(tag)}&page=1&pageSize=2", WebJsonOptions);
        PagedProductListResponse? prodPage2 = await client.GetFromJsonAsync<PagedProductListResponse>(
            $"/api/products/paged?search={Uri.EscapeDataString(tag)}&page=2&pageSize=2", WebJsonOptions);

        Assert.NotNull(prodPage1);
        Assert.Equal(3, prodPage1!.TotalCount);
        Assert.Equal(2, prodPage1.Items.Count);
        Assert.Single(prodPage2!.Items);

        // 2. Partners Paged & Quick-Search
        PagedPartnerListResponse? partnerPage1 = await client.GetFromJsonAsync<PagedPartnerListResponse>(
            $"/api/partners/paged?search={Uri.EscapeDataString(tag)}&page=1&pageSize=2", WebJsonOptions);
        List<PartnerQuickSearchDto>? quickPartners = await client.GetFromJsonAsync<List<PartnerQuickSearchDto>>(
            $"/api/partners/quick-search?q={Uri.EscapeDataString(tag)}&partnerType=Customer&limit=2", WebJsonOptions);

        Assert.NotNull(partnerPage1);
        Assert.Equal(3, partnerPage1!.TotalCount);
        Assert.Equal(2, partnerPage1.Items.Count);
        Assert.NotNull(quickPartners);
        Assert.Equal(2, quickPartners!.Count);

        // 3. CashVouchers Pagination + Full KPI Aggregation
        DateTimeOffset d1 = new(2024, 4, 10, 9, 0, 0, TimeSpan.FromHours(7));
        await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Receipt, VoucherCategory.OtherIncome, null, 100_000m, PaymentMethod.Cash, d1, $"PT1 {tag}"));
        await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Receipt, VoucherCategory.OtherIncome, null, 250_000m, PaymentMethod.Cash, d1.AddMinutes(5), $"PT2 {tag}"));
        await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Payment, VoucherCategory.OperatingExpense, null, 40_000m, PaymentMethod.Cash, d1.AddMinutes(10), $"PC1 {tag}"));

        string fromIso = Uri.EscapeDataString(d1.Date.ToString("O", CultureInfo.InvariantCulture));
        string toIso = Uri.EscapeDataString(d1.AddHours(6).ToString("O", CultureInfo.InvariantCulture));
        CashVoucherListResponse? cashPaged = await client.GetFromJsonAsync<CashVoucherListResponse>(
            $"/api/cash-vouchers?fromDate={fromIso}&toDate={toIso}&search={Uri.EscapeDataString(tag)}&page=1&pageSize=2", WebJsonOptions);

        Assert.NotNull(cashPaged);
        Assert.Equal(3, cashPaged!.TotalCount);
        Assert.Equal(2, cashPaged.Items.Count);
        Assert.Equal(350_000m, cashPaged.TotalReceipt);
        Assert.Equal(40_000m, cashPaged.TotalPayment);
        Assert.Equal(2, cashPaged.ReceiptCount);
        Assert.Equal(1, cashPaged.PaymentCount);

        // 4. AuditLogs dropdown metadata (without full-table DISTINCT scans)
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            IAuditLogService auditSvc = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
            AuditLogListResponse logs = await auditSvc.GetLogsAsync(new AuditLogFilterRequest(Page: 1, PageSize: 5));
            Assert.NotEmpty(logs.AvailableUsers);
            Assert.Contains("Product", logs.AvailableEntities);
            Assert.Contains("PeriodLock", logs.AvailableEntities);
        }

        // 5. DatabaseMaintenanceService: prunes expired >30d RefreshTokens & keeps active tokens
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            IDatabaseMaintenanceService maint = scope.ServiceProvider.GetRequiredService<IDatabaseMaintenanceService>();

            User adminUser = await db.Users.AsNoTracking().FirstAsync(u => u.Username == "admin");
            RefreshToken expiredToken = new()
            {
                UserId = adminUser.Id,
                TokenHash = $"expired-{Guid.NewGuid():N}",
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-45),
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-50)
            };
            RefreshToken activeToken = new()
            {
                UserId = adminUser.Id,
                TokenHash = $"active-{Guid.NewGuid():N}",
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.RefreshTokens.AddRange(expiredToken, activeToken);
            await db.SaveChangesAsync();

            try
            {
                DatabaseMaintenanceResult result = await maint.RunMaintenanceAsync();
                Assert.True(result.DeletedRefreshTokens >= 1);
                Assert.True(result.AnalyzedDatabase);

                Assert.False(await db.RefreshTokens.AnyAsync(t => t.Id == expiredToken.Id));
                Assert.True(await db.RefreshTokens.AnyAsync(t => t.Id == activeToken.Id));
            }
            finally
            {
                await db.RefreshTokens.Where(t => t.Id == activeToken.Id || t.Id == expiredToken.Id).ExecuteDeleteAsync();
            }
        }

        // 6. ExcelExportGuard enforces 50,000 row limit
        ExcelExportGuard.EnsureRowLimit(50_000, "Sổ quỹ");
        BusinessRuleException ex = Assert.Throws<BusinessRuleException>(
            () => ExcelExportGuard.EnsureRowLimit(50_001, "Sổ quỹ"));
        Assert.Equal("EXCEL_ROW_LIMIT_EXCEEDED", ex.ErrorCode);
    }

    private static async Task EnsureNoActiveLockAsync(HttpClient client)
    {
        PeriodLockStatusDto? status = await client.GetFromJsonAsync<PeriodLockStatusDto>("/api/period-locks", WebJsonOptions);
        if (status?.ActiveLock is not null)
        {
            await PostJsonAsync<PeriodLockDto>(client, "/api/period-locks/unlock",
                new UnlockPeriodRequest("Dọn trạng thái khóa sổ trước/sau test Phase 2B"));
        }
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), WebJsonOptions);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AuthResponse>(WebJsonOptions))!;
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string url, object body)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync(url, body, WebJsonOptions);
        if (!res.IsSuccessStatusCode)
        {
            string err = await res.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"POST {url} failed ({(int)res.StatusCode}): {err}");
        }

        return (await res.Content.ReadFromJsonAsync<T>(WebJsonOptions))!;
    }
}
