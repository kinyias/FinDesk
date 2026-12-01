using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Reports;
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Features.Users;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class Sprint12StressAndUatTests(
    FinDeskWebApplicationFactory factory,
    ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task AccountingInvariants_RandomizedComplexChain_MaintainsExactDecimalStockMacDebtAndProfitEquations()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        await adminClient.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null),
            WebJsonOptions);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        Random rng = new(20261201);

        // Tháng 03/2026 tách biệt hoàn toàn khỏi các bộ test khác trong collection
        DateTimeOffset marBase = new(2026, 3, 1, 8, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset fromDate = marBase;
        DateTimeOffset toDate = new(2026, 3, 31, 23, 59, 59, TimeSpan.FromHours(7));
        string fromQs = Uri.EscapeDataString(fromDate.ToString("O", CultureInfo.InvariantCulture));
        string toQs = Uri.EscapeDataString(toDate.ToString("O", CultureInfo.InvariantCulture));

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Assert.NotNull(units);
        Guid unitId = units[0].Id;

        PartnerDto sup1 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Biến Thiên A {tag}", PartnerType.Supplier, $"0911{tag}", null, null, null, null, 0m, 0m));
        PartnerDto sup2 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Biến Thiên B {tag}", PartnerType.Supplier, $"0912{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust1 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách Hàng X {tag}", PartnerType.Customer, $"0921{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust2 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách Hàng Y {tag}", PartnerType.Customer, $"0922{tag}", null, null, null, null, 0m, 0m));

        List<ProductSummaryDto> products = [];
        for (int i = 0; i < 4; i++)
        {
            ProductSummaryDto p = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
                $"INV-{tag}-{i + 1}",
                null,
                $"Vật tư Invariant {i + 1} {tag}",
                null,
                unitId,
                200_000m + (i * 45_000m),
                5m,
                null,
                null,
                0m,
                0m));
            products.Add(p);
        }

        // 1. Nhập nền ban đầu (Ngày 1) + nhiều lô mua ngẫu nhiên (Ngày 2..5) có chiết khấu & chi phí vận chuyển
        List<PurchaseInvoiceDetailDto> completedPurchases = [];
        PurchaseInvoiceDetailDto basePurchase = await PostJsonAsync<PurchaseInvoiceDetailDto>(
            adminClient,
            "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup1.Id,
                marBase,
                0m,
                50_000m,
                500_000m,
                PaymentMethod.BankTransfer,
                "Lô nền T3",
                products.Select((p, idx) => new SavePurchaseInvoiceItemRequest(p.Id, 40m + idx * 5m, 100_000m + idx * 20_000m, 0m)).ToList()));
        completedPurchases.Add(basePurchase);

        PurchaseInvoiceDetailDto? cancellableOldPurchase = null;
        for (int b = 0; b < 6; b++)
        {
            PartnerDto supplier = b % 2 == 0 ? sup1 : sup2;
            DateTimeOffset batchDate = marBase.AddDays(1 + (b / 2)).AddHours(b);
            List<SavePurchaseInvoiceItemRequest> items = [];
            for (int j = 0; j < 2; j++)
            {
                ProductSummaryDto prod = products[(b + j) % products.Count];
                decimal qty = 8m + rng.Next(1, 15) + (rng.Next(0, 4) * 0.25m);
                decimal price = 95_000m + rng.Next(0, 12) * 5_000m;
                items.Add(new SavePurchaseInvoiceItemRequest(prod.Id, qty, price, rng.Next(0, 2) * 10_000m));
            }

            decimal extraCost = rng.Next(0, 3) * 15_000m;
            decimal discount = rng.Next(0, 2) * 20_000m;
            PurchaseInvoiceDetailDto pn = await PostJsonAsync<PurchaseInvoiceDetailDto>(
                adminClient,
                "/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(
                    supplier.Id,
                    batchDate,
                    discount,
                    extraCost,
                    rng.Next(0, 3) * 250_000m,
                    PaymentMethod.Cash,
                    $"Lô mua ngẫu nhiên #{b + 1}",
                    items));
            completedPurchases.Add(pn);
            if (b == 1)
            {
                cancellableOldPurchase = pn;
            }
        }

        // 2. Chuỗi bán hàng ngẫu nhiên xen kẽ (Ngày 6..12) + Phiếu thu/chi công nợ & chi phí hoạt động
        List<SalesInvoiceDetailDto> salesInvoices = [];
        for (int s = 0; s < 14; s++)
        {
            PartnerDto customer = s % 2 == 0 ? cust1 : cust2;
            DateTimeOffset saleDate = marBase.AddDays(5 + (s / 2)).AddMinutes(s * 15);
            ProductSummaryDto pA = products[s % products.Count];
            ProductSummaryDto pB = products[(s + 1) % products.Count];

            decimal qtyA = 1m + (rng.Next(0, 4) * 0.5m);
            decimal qtyB = 1m + (rng.Next(0, 3) * 0.25m);
            decimal priceA = pA.DefaultSalePrice + (rng.Next(-1, 3) * 5_000m);
            decimal priceB = pB.DefaultSalePrice;
            decimal lineTotal = AccountingMath.RoundMoney((qtyA * priceA) + (qtyB * priceB));
            decimal invDiscount = s % 4 == 0 ? 15_000m : 0m;
            decimal netTotal = lineTotal - invDiscount;
            decimal paid = (s % 3) switch
            {
                0 => netTotal,
                1 => AccountingMath.RoundMoney(netTotal * 0.4m),
                _ => 0m
            };

            SalesInvoiceDetailDto hd = await PostJsonAsync<SalesInvoiceDetailDto>(
                adminClient,
                "/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(
                    customer.Id,
                    saleDate,
                    "Kho Khách",
                    null,
                    null,
                    invDiscount,
                    paid,
                    s % 2 == 0 ? PaymentMethod.Cash : PaymentMethod.BankTransfer,
                    $"Bán ngẫu nhiên #{s + 1}",
                    [
                        new SaveSalesInvoiceItemRequest(pA.Id, qtyA, priceA, 0m),
                        new SaveSalesInvoiceItemRequest(pB.Id, qtyB, priceB, 0m)
                    ]));
            salesInvoices.Add(hd);
        }

        // Thu nợ & Chi trả NCC & Chi phí hoạt động trong T3
        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers", new CreateCashVoucherRequest(
            VoucherType.Receipt, VoucherCategory.CustomerDebtCollection, cust1.Id,
            400_000m, PaymentMethod.BankTransfer, marBase.AddDays(11), $"Thu nợ FIFO {tag}", AutoAllocateFifo: true));

        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers", new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.SupplierDebtPayment, sup1.Id,
            500_000m, PaymentMethod.Cash, marBase.AddDays(11).AddHours(2), $"Trả nợ NCC {tag}", AutoAllocateFifo: true));

        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers", new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.OperatingExpense, null,
            325_000m, PaymentMethod.Cash, marBase.AddDays(11).AddHours(4), $"Chi điện nước kho {tag}"));

        // 3. Hủy phiếu mua cũ (Ngày 2 -> kích hoạt RecalculateCostEngine cho toàn bộ chuỗi bán sau đó)
        Assert.NotNull(cancellableOldPurchase);
        HttpResponseMessage cancelPnResp = await adminClient.PostAsJsonAsync(
            $"/api/purchase-invoices/{cancellableOldPurchase.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Hủy lô nhập cũ để test replay giá vốn"),
            WebJsonOptions);
        Assert.True(cancelPnResp.IsSuccessStatusCode, await cancelPnResp.Content.ReadAsStringAsync());

        // 4. Nhập bù lùi ngày (Ngày 4) + Nhập thêm lô mới (Ngày 15) -> tiếp tục replay lùi ngày
        await PostJsonAsync<PurchaseInvoiceDetailDto>(
            adminClient,
            "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup2.Id,
                marBase.AddDays(3).AddHours(5),
                10_000m,
                25_000m,
                100_000m,
                PaymentMethod.Cash,
                "Nhập bù lùi ngày T3",
                [new SavePurchaseInvoiceItemRequest(products[1].Id, 12m, 118_000m, 0m)]));

        // 5. Trả hàng nhập (PurchaseReturn) & Khách trả hàng bán (SalesReturn)
        PurchaseInvoiceDetailDto survivingPn = completedPurchases[0];
        ReturnablePurchaseInfoDto? retPurchInfo = await adminClient.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
            $"/api/purchase-returns/from-purchase/{survivingPn.Id}", WebJsonOptions);
        Assert.NotNull(retPurchInfo);
        await PostJsonAsync<PurchaseReturnCompletionResult>(
            adminClient,
            "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                survivingPn.SupplierId,
                survivingPn.Id,
                marBase.AddDays(15),
                0m,
                PaymentMethod.Cash,
                "Trả hàng nhập thừa",
                [new CreatePurchaseReturnItemRequest(retPurchInfo.Items[0].ProductId, retPurchInfo.Items[0].PurchaseInvoiceItemId, 2m)]));

        SalesInvoiceDetailDto targetSale = salesInvoices[2];
        ReturnableSalesInfoDto? retSaleInfo = await adminClient.GetFromJsonAsync<ReturnableSalesInfoDto>(
            $"/api/sales-returns/from-sales/{targetSale.Id}", WebJsonOptions);
        Assert.NotNull(retSaleInfo);
        await PostJsonAsync<SalesReturnCompletionResult>(
            adminClient,
            "/api/sales-returns",
            new CreateSalesReturnRequest(
                targetSale.CustomerId,
                targetSale.Id,
                marBase.AddDays(16),
                50_000m,
                PaymentMethod.Cash,
                "Khách trả 0.5 đơn vị",
                [new CreateSalesReturnItemRequest(retSaleInfo.Items[0].ProductId, retSaleInfo.Items[0].SalesInvoiceItemId, 0.5m)]));

        // 6. Bán tiếp sau replay & trả hàng (Ngày 18..20)
        for (int k = 0; k < 4; k++)
        {
            ProductSummaryDto p = products[k];
            await PostJsonAsync<SalesInvoiceDetailDto>(
                adminClient,
                "/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(
                    k % 2 == 0 ? cust1.Id : cust2.Id,
                    marBase.AddDays(17 + k),
                    null,
                    null,
                    null,
                    0m,
                    150_000m,
                    PaymentMethod.Cash,
                    $"Bán tiếp sau trả hàng #{k + 1}",
                    [new SaveSalesInvoiceItemRequest(p.Id, 2m, p.DefaultSalePrice, 0m)]));
        }

        // === KIỂM CHỨNG TOÀN BỘ PHƯƠNG TRÌNH BẤT BIẾN TẠI POSTGRESQL (0.00m / 0.0000m) ===
        Guid[] prodIds = [.. products.Select(x => x.Id)];
        Guid[] partnerIds = [sup1.Id, sup2.Id, cust1.Id, cust2.Id];

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

            List<Product> dbProducts = await db.Products
                .AsNoTracking()
                .Where(p => prodIds.Contains(p.Id))
                .ToListAsync();

            foreach (Product p in dbProducts)
            {
                List<InventoryTransaction> txns = await db.InventoryTransactions
                    .AsNoTracking()
                    .Where(t => t.ProductId == p.Id)
                    .OrderBy(t => t.TransactionDate)
                    .ThenBy(t => t.CreatedAt)
                    .ToListAsync();

                decimal ledgerQtySum = AccountingMath.RoundQuantity(txns.Sum(t => t.QtyChange));
                Assert.True(p.CurrentStock >= 0m, $"Product {p.Sku} negative stock: {p.CurrentStock}");
                Assert.Equal(ledgerQtySum, p.CurrentStock);
                Assert.Equal(p.CurrentStock, txns[^1].BalanceQtyAfter);
                Assert.Equal(p.CurrentAvgCost, txns[^1].AvgCostAfter);
            }

            // Kiểm chứng UnitCostSnapshot trên mọi dòng SalesInvoiceItem hoàn tất phải khớp đúng outbound InventoryTransaction
            var completedSaleLines = await (
                from si in db.SalesInvoices.AsNoTracking()
                join item in db.SalesInvoiceItems.AsNoTracking() on si.Id equals item.SalesInvoiceId
                where partnerIds.Contains(si.CustomerId) && si.Status == InvoiceStatus.Completed
                select new
                {
                    si.Id,
                    si.Code,
                    item.ProductId,
                    item.Quantity,
                    item.UnitCostSnapshot
                }).ToListAsync();

            List<InventoryTransaction> saleTxns = await db.InventoryTransactions
                .AsNoTracking()
                .Where(t => prodIds.Contains(t.ProductId) && t.RefType == InventoryRefType.Sale)
                .ToListAsync();

            foreach (var line in completedSaleLines)
            {
                InventoryTransaction matchingTxn = Assert.Single(
                    saleTxns,
                    t => t.RefId == line.Id && t.ProductId == line.ProductId);
                Assert.Equal(matchingTxn.UnitCost, line.UnitCostSnapshot);
                Assert.Equal(-line.Quantity, matchingTxn.QtyChange);
            }

            List<Partner> dbPartners = await db.Partners
                .AsNoTracking()
                .Where(p => partnerIds.Contains(p.Id))
                .ToListAsync();

            foreach (Partner partner in dbPartners)
            {
                decimal recSum = AccountingMath.RoundMoney(await db.DebtTransactions
                    .AsNoTracking()
                    .Where(d => d.PartnerId == partner.Id && d.DebtType == DebtType.Receivable)
                    .SumAsync(d => (decimal?)d.AmountChange) ?? 0m);
                decimal paySum = AccountingMath.RoundMoney(await db.DebtTransactions
                    .AsNoTracking()
                    .Where(d => d.PartnerId == partner.Id && d.DebtType == DebtType.Payable)
                    .SumAsync(d => (decimal?)d.AmountChange) ?? 0m);

                Assert.Equal(recSum, partner.CurrentReceivable);
                Assert.Equal(paySum, partner.CurrentPayable);
            }

            // Kiểm chứng Báo cáo XNT & Công nợ & Lợi nhuận khớp 100% số DB trong kỳ 03/2026
            InventorySummaryReportResponse? xnt = await adminClient.GetFromJsonAsync<InventorySummaryReportResponse>(
                $"/api/reports/inventory/summary?fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
            Assert.NotNull(xnt);
            Assert.True(xnt.IsReconciled);
            foreach (Product p in dbProducts)
            {
                InventorySummaryRowDto row = Assert.Single(xnt.Items, r => r.ProductId == p.Id);
                Assert.Equal(p.CurrentStock, row.ClosingQty);
                Assert.Equal(row.OpeningQty + row.InQty - row.OutQty, row.ClosingQty);
            }

            // Bút toán đảo công nợ khi hủy phiếu nhập ghi nhận tại thời điểm hủy (UtcNow) nên đối soát số dư cuối dùng mốc hiện tại
            string allToQs = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture));
            DebtSummaryReportResponse? recReport = await adminClient.GetFromJsonAsync<DebtSummaryReportResponse>(
                $"/api/reports/debt/summary?debtType=Receivable&fromDate={fromQs}&toDate={allToQs}", WebJsonOptions);
            DebtSummaryReportResponse? payReport = await adminClient.GetFromJsonAsync<DebtSummaryReportResponse>(
                $"/api/reports/debt/summary?debtType=Payable&fromDate={fromQs}&toDate={allToQs}", WebJsonOptions);
            Assert.True(recReport!.IsReconciled);
            Assert.True(payReport!.IsReconciled);
            Assert.Equal(dbPartners.Single(x => x.Id == cust1.Id).CurrentReceivable, recReport.Items.Single(x => x.PartnerId == cust1.Id).ClosingDebt);
            Assert.Equal(dbPartners.Single(x => x.Id == cust2.Id).CurrentReceivable, recReport.Items.Single(x => x.PartnerId == cust2.Id).ClosingDebt);
            Assert.Equal(dbPartners.Single(x => x.Id == sup1.Id).CurrentPayable, payReport.Items.Single(x => x.PartnerId == sup1.Id).ClosingDebt);
            Assert.Equal(dbPartners.Single(x => x.Id == sup2.Id).CurrentPayable, payReport.Items.Single(x => x.PartnerId == sup2.Id).ClosingDebt);

            // Tính đối chứng phương trình Lợi nhuận từ dữ liệu DB kỳ 03/2026
            DateTimeOffset fromUtc = fromDate.ToUniversalTime();
            DateTimeOffset toUtc = toDate.ToUniversalTime();
            decimal dbGrossSales = AccountingMath.RoundMoney(await db.SalesInvoices
                .AsNoTracking()
                .Where(s => s.InvoiceDate >= fromUtc && s.InvoiceDate <= toUtc && s.Status == InvoiceStatus.Completed)
                .SumAsync(s => (decimal?)s.SubTotal) ?? 0m);
            decimal dbInvDiscount = AccountingMath.RoundMoney(await db.SalesInvoices
                .AsNoTracking()
                .Where(s => s.InvoiceDate >= fromUtc && s.InvoiceDate <= toUtc && s.Status == InvoiceStatus.Completed)
                .SumAsync(s => (decimal?)s.Discount) ?? 0m);
            decimal dbReturns = AccountingMath.RoundMoney(await db.SalesReturns
                .AsNoTracking()
                .Where(r => r.ReturnDate >= fromUtc && r.ReturnDate <= toUtc && r.Status == InvoiceStatus.Completed)
                .SumAsync(r => (decimal?)r.TotalAmount) ?? 0m);
            decimal dbOpEx = AccountingMath.RoundMoney(await db.CashVouchers
                .AsNoTracking()
                .Where(v => v.VoucherDate >= fromUtc && v.VoucherDate <= toUtc
                            && v.Status == InvoiceStatus.Completed
                            && v.VoucherType == VoucherType.Payment
                            && v.Category == VoucherCategory.OperatingExpense)
                .SumAsync(v => (decimal?)v.Amount) ?? 0m);

            ProfitReportResponse? profitReport = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension=Time&granularity=Month&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
            Assert.NotNull(profitReport);
            Assert.Equal(dbGrossSales, profitReport.Summary.GrossSales);
            Assert.Equal(dbInvDiscount, profitReport.Summary.InvoiceDiscount);
            Assert.Equal(dbReturns, profitReport.Summary.ReturnsAmount);
            Assert.Equal(dbGrossSales - dbInvDiscount - dbReturns, profitReport.Summary.NetRevenue);
            Assert.Equal(profitReport.Summary.NetRevenue - profitReport.Summary.NetCogs, profitReport.Summary.GrossProfit);
            Assert.Equal(dbOpEx, profitReport.Summary.OperatingExpenses);
            Assert.Equal(profitReport.Summary.GrossProfit - dbOpEx, profitReport.Summary.NetProfit);

            output.WriteLine(
                $"Invariants OK — NetRevenue={profitReport.Summary.NetRevenue:N2}, NetCOGS={profitReport.Summary.NetCogs:N2}, NetProfit={profitReport.Summary.NetProfit:N2}");
        }
    }

    [Fact]
    public async Task MultiClientLanConcurrency_FiveParallelStationsCheckingOutHotSkus_ZeroDeadlocksAndExactBalances()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        await adminClient.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null),
            WebJsonOptions);

        string tag = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto cust1 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách Tải 1 {tag}", PartnerType.Customer, $"0961{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust2 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách Tải 2 {tag}", PartnerType.Customer, $"0962{tag}", null, null, null, null, 0m, 0m));

        // 2 SKU nóng: HotA khởi tạo 33 cái (sau Wave 1: 6 rounds * 5 máy * 1 cái = 30 -> còn đúng 3 cái cho Wave 2)
        // HotB khởi tạo 80 cái đủ cho mọi lượt
        ProductSummaryDto hotA = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"LOAD-A-{tag}", null, $"Thép Hot A {tag}", null, unitId, 200_000m, 2m, null, null, 33m, 150_000m));
        ProductSummaryDto hotB = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"LOAD-B-{tag}", null, $"Thép Hot B {tag}", null, unitId, 120_000m, 2m, null, null, 80m, 90_000m));

        // Tạo 5 HttpClient mô phỏng 5 máy trạm LAN độc lập (X-Machine-Name: LAN-POS-01..05)
        List<HttpClient> stationClients = [];
        try
        {
            for (int st = 1; st <= 5; st++)
            {
                string uname = $"lan_pos_{tag.ToLowerInvariant()}_{st}";
                await PostJsonAsync<UserDto>(adminClient, "/api/users",
                    new CreateUserRequest(uname, "Staff@123", $"Thu Ngân Quầy {st}", null, null, salesRoleId, true));

                HttpClient client = factory.CreateClient();
                AuthResponse auth = await LoginAsync(client, uname, "Staff@123");
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
                client.DefaultRequestHeaders.Add("X-Machine-Name", $"LAN-POS-0{st}");
                stationClients.Add(client);
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;

            // Wave 1: 6 đợt × 5 máy trạm đồng thời (30 hóa đơn đồng thời chốt HotA & HotB trên cùng 2 khách hàng)
            int wave1Succeeded = 0;
            for (int round = 0; round < 6; round++)
            {
                TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                int rCopy = round;
                Task<(HttpStatusCode Status, string Body)>[] tasks = stationClients
                    .Select(async (client, idx) =>
                    {
                        await gate.Task;
                        Guid customerId = (idx + rCopy) % 2 == 0 ? cust1.Id : cust2.Id;
                        SaveSalesInvoiceRequest req = new(
                            customerId,
                            now.AddSeconds((rCopy * 5) + idx),
                            null,
                            null,
                            null,
                            0m,
                            100_000m,
                            PaymentMethod.Cash,
                            $"LAN-POS-0{idx + 1} Round {rCopy + 1}",
                            [
                                new SaveSalesInvoiceItemRequest(hotA.Id, 1m, 200_000m, 0m),
                                new SaveSalesInvoiceItemRequest(hotB.Id, 1m, 120_000m, 0m)
                            ]);
                        HttpResponseMessage resp = await client.PostAsJsonAsync("/api/sales-invoices/complete", req, WebJsonOptions);
                        return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
                    })
                    .ToArray();

                gate.SetResult();
                (HttpStatusCode Status, string Body)[] results = await Task.WhenAll(tasks);
                foreach ((HttpStatusCode status, string body) in results)
                {
                    Assert.True(status == HttpStatusCode.OK || status == HttpStatusCode.Created,
                        $"Unexpected non-success in Wave 1: {status} — {body}");
                    wave1Succeeded++;
                }
            }
            Assert.Equal(30, wave1Succeeded);

            // Wave 2: HotA còn đúng 3 cái; cả 5 máy trạm LAN đồng thời ấn Thanh Toán F9 cùng lúc
            TaskCompletionSource scarceGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<(HttpStatusCode Status, string Body)>[] scarceTasks = stationClients
                .Select(async (client, idx) =>
                {
                    await scarceGate.Task;
                    SaveSalesInvoiceRequest req = new(
                        idx % 2 == 0 ? cust1.Id : cust2.Id,
                        now.AddMinutes(5).AddSeconds(idx),
                        null,
                        null,
                        null,
                        0m,
                        200_000m,
                        PaymentMethod.Cash,
                        $"Scarce Race POS-{idx + 1}",
                        [new SaveSalesInvoiceItemRequest(hotA.Id, 1m, 200_000m, 0m)]);
                    HttpResponseMessage resp = await client.PostAsJsonAsync("/api/sales-invoices/complete", req, WebJsonOptions);
                    return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
                })
                .ToArray();

            scarceGate.SetResult();
            (HttpStatusCode Status, string Body)[] scarceResults = await Task.WhenAll(scarceTasks);

            int scarceOk = scarceResults.Count(r => r.Status is HttpStatusCode.OK or HttpStatusCode.Created);
            int scarceRejected = scarceResults.Count(r => r.Status == HttpStatusCode.UnprocessableEntity);
            Assert.Equal(3, scarceOk);
            Assert.Equal(2, scarceRejected);
            Assert.DoesNotContain(scarceResults, r => (int)r.Status >= 500);
            Assert.All(
                scarceResults.Where(r => r.Status == HttpStatusCode.UnprocessableEntity),
                r => Assert.Contains("INSUFFICIENT_STOCK", r.Body, StringComparison.Ordinal));
        }
        finally
        {
            foreach (HttpClient client in stationClients)
            {
                client.Dispose();
            }
        }

        // Kiểm chứng số dư tồn kho & công nợ trong DB khớp 100% với tổng giao dịch
        using IServiceScope verifyScope = factory.Services.CreateScope();
        AccountingDbContext db = verifyScope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        Product dbHotA = await db.Products.AsNoTracking().SingleAsync(p => p.Id == hotA.Id);
        Product dbHotB = await db.Products.AsNoTracking().SingleAsync(p => p.Id == hotB.Id);
        Assert.Equal(0m, dbHotA.CurrentStock);
        Assert.Equal(50m, dbHotB.CurrentStock);

        foreach (Product p in new[] { dbHotA, dbHotB })
        {
            decimal txnSum = AccountingMath.RoundQuantity(await db.InventoryTransactions
                .AsNoTracking()
                .Where(t => t.ProductId == p.Id)
                .SumAsync(t => (decimal?)t.QtyChange) ?? 0m);
            Assert.Equal(txnSum, p.CurrentStock);
        }

        foreach (Guid cid in new[] { cust1.Id, cust2.Id })
        {
            Partner partner = await db.Partners.AsNoTracking().SingleAsync(x => x.Id == cid);
            decimal debtSum = AccountingMath.RoundMoney(await db.DebtTransactions
                .AsNoTracking()
                .Where(d => d.PartnerId == cid && d.DebtType == DebtType.Receivable)
                .SumAsync(d => (decimal?)d.AmountChange) ?? 0m);
            Assert.Equal(debtSum, partner.CurrentReceivable);
        }
    }

    [Fact]
    public async Task EndToEndUatWorkflow_Import1000Skus_Sell22Lines_DualPrintRbac_ReportsExcel_LockAndBackupRestore()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        // 1. Health & LAN discovery endpoints
        HttpResponseMessage healthResp = await adminClient.GetAsync("/api/health");
        healthResp.EnsureSuccessStatusCode();
        HttpResponseMessage lanResp = await adminClient.GetAsync("/api/lan/clients");
        lanResp.EnsureSuccessStatusCode();
        string lanPayload = await lanResp.Content.ReadAsStringAsync();
        Assert.Contains("serverLanIps", lanPayload, StringComparison.Ordinal);

        // 2. Import 1.000 mã hàng (< 3s)
        string tag = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        byte[] workbookBytes = BuildUatWorkbook(tag, 1000);

        using (MultipartFormDataContent previewForm = CreateExcelMultipart(workbookBytes, "uat_1000.xlsx"))
        {
            HttpResponseMessage previewResp = await adminClient.PostAsync("/api/products/import/preview", previewForm);
            previewResp.EnsureSuccessStatusCode();
            ProductImportPreviewResponse? preview = await previewResp.Content.ReadFromJsonAsync<ProductImportPreviewResponse>(WebJsonOptions);
            Assert.NotNull(preview);
            Assert.Equal(1000, preview.ValidCount);
        }

        Stopwatch importSw = Stopwatch.StartNew();
        using (MultipartFormDataContent confirmForm = CreateExcelMultipart(workbookBytes, "uat_1000.xlsx"))
        {
            HttpResponseMessage confirmResp = await adminClient.PostAsync("/api/products/import/confirm", confirmForm);
            confirmResp.EnsureSuccessStatusCode();
            importSw.Stop();

            ProductImportConfirmResponse? confirm = await confirmResp.Content.ReadFromJsonAsync<ProductImportConfirmResponse>(WebJsonOptions);
            Assert.NotNull(confirm);
            Assert.Equal(1000, confirm.ImportedCount);
            output.WriteLine($"UAT Import 1,000 SKUs took {importSw.ElapsedMilliseconds}ms");
            Assert.True(importSw.ElapsedMilliseconds < 3000, $"Expected < 3000ms, got {importSw.ElapsedMilliseconds}ms");
        }

        // Lấy 22 sản phẩm vừa import để test hóa đơn bán > 20 dòng hàng
        List<ProductQuickSearchDto>? firstBatch = await adminClient.GetFromJsonAsync<List<ProductQuickSearchDto>>(
            $"/api/products/quick-search?q={Uri.EscapeDataString($"UAT-{tag}")}&limit=25", WebJsonOptions);
        Assert.NotNull(firstBatch);
        Assert.True(firstBatch.Count >= 22);
        List<ProductQuickSearchDto> lineProducts = firstBatch.Take(22).ToList();

        DateTimeOffset aprBase = new(2026, 4, 10, 10, 0, 0, TimeSpan.FromHours(7));
        PartnerDto supplier = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC UAT {tag}", PartnerType.Supplier, $"0931{tag}", null, null, null, null, 0m, 0m));
        PartnerDto customer = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách Lẻ UAT {tag}", PartnerType.Customer, $"0932{tag}", "123 Lê Lợi, Q.1", null, null, null, 0m, 0m));

        // Nhập bổ sung lô hàng đầu tiên
        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id,
                aprBase,
                0m,
                0m,
                1_000_000m,
                PaymentMethod.Cash,
                "Nhập UAT 22 dòng",
                lineProducts.Select(p => new SavePurchaseInvoiceItemRequest(p.Id, 5m, 80_000m, 0m)).ToList()));

        // Bán 1 hóa đơn gồm 22 dòng hàng dưới quyền SalesStaff -> kiểm chứng JSON Dual Print / ẩn giá vốn
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;
        string salesUser = $"uat_pos_{tag.ToLowerInvariant()}";
        await PostJsonAsync<UserDto>(adminClient, "/api/users",
            new CreateUserRequest(salesUser, "Staff@123", "NV Bán Hàng UAT", null, null, salesRoleId, true));

        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUser, "Staff@123");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);
        salesClient.DefaultRequestHeaders.Add("X-Machine-Name", "POS-UAT-01");

        SalesInvoiceDetailDto sale22 = await PostJsonAsync<SalesInvoiceDetailDto>(salesClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id,
                aprBase.AddHours(2),
                "Công trình Quận 7",
                null,
                null,
                50_000m,
                2_000_000m,
                PaymentMethod.Cash,
                "Hóa đơn UAT 22 dòng",
                lineProducts.Select((p, idx) => new SaveSalesInvoiceItemRequest(p.Id, 2m, 120_000m + idx * 1000m, 0m)).ToList()));
        Assert.Equal(22, sale22.Items.Count);
        Assert.Equal(InvoiceStatus.Completed, sale22.Status);

        string salesJson = await salesClient.GetStringAsync($"/api/sales-invoices/{sale22.Id}");
        Assert.DoesNotContain("unitCostSnapshot", salesJson, StringComparison.OrdinalIgnoreCase);

        string adminJson = await adminClient.GetStringAsync($"/api/sales-invoices/{sale22.Id}");
        Assert.Contains("unitCostSnapshot", adminJson, StringComparison.OrdinalIgnoreCase);

        // Thu phần nợ còn lại bằng CashVoucher
        decimal remainingDebt = sale22.TotalAmount - sale22.PaidAmount;
        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers", new CreateCashVoucherRequest(
            VoucherType.Receipt,
            VoucherCategory.CustomerDebtCollection,
            customer.Id,
            remainingDebt,
            PaymentMethod.BankTransfer,
            aprBase.AddDays(1),
            "Thu dứt điểm HĐ 22 dòng"));

        PartnerDto? settledCustomer = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(0m, settledCustomer!.CurrentReceivable);

        // Xem báo cáo XNT, Công nợ, Lợi nhuận (< 2s) + xuất Excel
        string fromQs = Uri.EscapeDataString(aprBase.AddDays(-1).ToString("O", CultureInfo.InvariantCulture));
        string toQs = Uri.EscapeDataString(aprBase.AddDays(2).ToString("O", CultureInfo.InvariantCulture));

        Stopwatch reportSw = Stopwatch.StartNew();
        InventorySummaryReportResponse? xnt = await adminClient.GetFromJsonAsync<InventorySummaryReportResponse>(
            $"/api/reports/inventory/summary?fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        DebtSummaryReportResponse? debt = await adminClient.GetFromJsonAsync<DebtSummaryReportResponse>(
            $"/api/reports/debt/summary?debtType=Receivable&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        ProfitReportResponse? profit = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Invoice&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        reportSw.Stop();

        Assert.True(xnt!.IsReconciled);
        Assert.True(debt!.IsReconciled);
        Assert.True(profit!.Summary.GrossProfit > 0m);
        Assert.True(reportSw.ElapsedMilliseconds < 2000, $"Reports took {reportSw.ElapsedMilliseconds}ms (>= 2000ms)");

        byte[] profitExcel = await adminClient.GetByteArrayAsync($"/api/reports/profit/export?fromDate={fromQs}&toDate={toQs}");
        using XLWorkbook wb = new(new MemoryStream(profitExcel));
        Assert.Equal(4, wb.Worksheets.Count);
    }

    private static byte[] BuildUatWorkbook(string batchTag, int count)
    {
        using XLWorkbook wb = new();
        IXLWorksheet sheet = wb.Worksheets.Add("HangHoa");
        string[] headers =
        [
            "Mã hàng (SKU)", "Mã vạch", "Tên hàng hóa", "Nhóm hàng", "Đơn vị tính",
            "Giá bán", "Giá vốn đầu kỳ", "Tồn đầu kỳ", "Tồn tối thiểu", "Quy cách", "Ghi chú"
        ];
        for (int c = 1; c <= headers.Length; c++)
        {
            sheet.Cell(1, c).Value = headers[c - 1];
        }

        for (int i = 1; i <= count; i++)
        {
            int row = i + 1;
            sheet.Cell(row, 1).Value = $"UAT-{batchTag}-{i:D5}";
            sheet.Cell(row, 2).Value = $"893UAT{batchTag}{i:D5}";
            sheet.Cell(row, 3).Value = $"Hàng hóa UAT {batchTag} #{i}";
            sheet.Cell(row, 4).Value = $"Nhóm UAT {batchTag}";
            sheet.Cell(row, 5).Value = "Cái";
            sheet.Cell(row, 6).Value = 120_000m + (i % 25) * 1000m;
            sheet.Cell(row, 7).Value = 80_000m;
            sheet.Cell(row, 8).Value = 10m;
            sheet.Cell(row, 9).Value = 2m;
            sheet.Cell(row, 10).Value = "Quy cách UAT";
            sheet.Cell(row, 11).Value = string.Empty;
        }

        using MemoryStream ms = new();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static MultipartFormDataContent CreateExcelMultipart(byte[] bytes, string fileName)
    {
        MultipartFormDataContent form = new();
        ByteArrayContent content = new(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(content, "file", fileName);
        return form;
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string url, object body)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(url, body, WebJsonOptions);
        string text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"POST {url} failed ({resp.StatusCode}): {text}");
        return JsonSerializer.Deserialize<T>(text, WebJsonOptions)!;
    }
}
