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
using Accounting.Application.Features.Documents;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Reports;
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.Users;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Xunit;
using Xunit.Abstractions;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class LedgerReconciliationTests(
    FinDeskWebApplicationFactory factory,
    ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task ProfitAndLedgerReconciliation_MixedMultiProductTransactions_MatchesXntStockCardDebtAnd4DimensionsWithRbac()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        // Mốc tách biệt hoàn toàn tháng 09/2026 cho đối soát Lợi nhuận chính xác tuyệt đối không lẫn dữ liệu test khác,
        // đồng thời phát sinh thêm 1 giao dịch hôm nay (UtcNow) cho kiểm thử OverviewDashboard.
        DateTimeOffset sepBase = new(2026, 9, 1, 9, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset fromDate = sepBase;
        DateTimeOffset toDate = new(2026, 9, 20, 23, 59, 59, TimeSpan.FromHours(7));
        DateTimeOffset now = DateTimeOffset.UtcNow;

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Assert.NotNull(units);
        Guid unitId = units[0].Id;

        CategoryDto cat1 = await PostJsonAsync<CategoryDto>(adminClient, "/api/categories",
            new CreateCategoryRequest($"Vật liệu X {tag}", null, null));
        CategoryDto cat2 = await PostJsonAsync<CategoryDto>(adminClient, "/api/categories",
            new CreateCategoryRequest($"Phụ kiện Y {tag}", null, null));

        PartnerDto sup1 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Một {tag}", PartnerType.Supplier, $"0901{tag}", null, null, null, null, 0m, 0m));
        PartnerDto sup2 = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Hai {tag}", PartnerType.Supplier, $"0902{tag}", null, null, null, null, 0m, 0m));

        PartnerDto custA = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách A {tag}", PartnerType.Customer, $"0903{tag}", null, null, null, null, 0m, 0m));
        PartnerDto custB = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách B {tag}", PartnerType.Customer, $"0904{tag}", null, null, null, null, 0m, 0m));

        // sp1 có MinStock = 15 để sau bán + trả vẫn <= 15 và xuất hiện trong LowStockAlerts trên Overview!
        ProductSummaryDto sp1 = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"RECON-{tag}-1", null, $"Thép A {tag}", cat1.Id, unitId, 150_000m, 15m, null, null, 0m, 0m));
        ProductSummaryDto sp2 = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"RECON-{tag}-2", null, $"Van B {tag}", cat2.Id, unitId, 300_000m, 2m, null, null, 0m, 0m));

        // 1. PN-1 (02/09): sp1: 10 @ 100.000, sp2: 10 @ 200.000 = 3.000.000, trả 500.000 TM -> nợ sup1 = 2.500.000
        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup1.Id, sepBase.AddDays(1), 0m, 0m, 500_000m, PaymentMethod.Cash, "PN 1",
                [
                    new SavePurchaseInvoiceItemRequest(sp1.Id, 10m, 100_000m, 0m),
                    new SavePurchaseInvoiceItemRequest(sp2.Id, 10m, 200_000m, 0m)
                ]));

        // 2. PN-2 (03/09): sp1: 10 @ 120.000 = 1.200.000 -> sp1 tồn 20, MAC = 110.000; nợ sup2 = 1.200.000
        PurchaseInvoiceDetailDto pn2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup2.Id, sepBase.AddDays(2), 0m, 0m, 0m, PaymentMethod.Cash, "PN 2",
                [new SavePurchaseInvoiceItemRequest(sp1.Id, 10m, 120_000m, 0m)]));

        // 3. HD-1 (04/09): bán cho custA: sp1: 4 @ 150k (600k), sp2: 2 @ 300k (600k), SubTotal=1.200k, CK=100k -> Total=1.100k, trả 300k CK
        // Giá vốn: sp1 = 4 * 110k = 440k, sp2 = 2 * 200k = 400k -> COGS = 840k. Nợ custA = 800k.
        SalesInvoiceDetailDto hd1 = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                custA.Id, sepBase.AddDays(3), null, null, null, 100_000m, 300_000m, PaymentMethod.BankTransfer, "HD 1",
                [
                    new SaveSalesInvoiceItemRequest(sp1.Id, 4m, 150_000m, 0m),
                    new SaveSalesInvoiceItemRequest(sp2.Id, 2m, 300_000m, 0m)
                ]));

        // 4. HD-2 (05/09): bán cho custB: sp1: 2 @ 155k = 310k, trả 100k TM -> COGS = 220k, nợ custB = 210k.
        await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                custB.Id, sepBase.AddDays(4), null, null, null, 0m, 100_000m, PaymentMethod.Cash, "HD 2",
                [new SaveSalesInvoiceItemRequest(sp1.Id, 2m, 155_000m, 0m)]));

        // 5. HD-CANCEL (06/09): bán sp2 rồi hủy ngay -> không ảnh hưởng Doanh thu, COGS hay tồn cuối
        SalesInvoiceDetailDto hdCancel = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                custB.Id, sepBase.AddDays(5), null, null, null, 0m, 0m, PaymentMethod.Cash, "HD sẽ hủy",
                [new SaveSalesInvoiceItemRequest(sp2.Id, 1m, 300_000m, 0m)]));
        await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, $"/api/sales-invoices/{hdCancel.Id}/cancel",
            new CancelSalesInvoiceRequest("Khách đổi ý"));

        // 6. THB-1 (07/09): custA trả 1 sp1 từ HD-1 (CK phân bổ 100k/1200k => 600k*(11/12)/4 = 137.500), hoàn tiền mặt 50.000
        await PostJsonAsync<SalesReturnDetailDto>(adminClient, "/api/sales-returns",
            new CreateSalesReturnRequest(
                custA.Id, hd1.Id, sepBase.AddDays(6), 50_000m, PaymentMethod.Cash, "Trả 1 sp1",
                [new CreateSalesReturnItemRequest(sp1.Id, hd1.Items.First(i => i.ProductId == sp1.Id).Id, 1m, null)]));

        // 7. THN-1 (08/09): trả 2 sp1 từ PN-2 (@ 120k = 240k) cho sup2 -> sp1 còn 13, nợ sup2 = 960k
        ReturnablePurchaseInfoDto? retPn2 = await adminClient.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
            $"/api/purchase-returns/from-purchase/{pn2.Id}", WebJsonOptions);
        await PostJsonAsync<PurchaseReturnDetailDto>(adminClient, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                sup2.Id, pn2.Id, sepBase.AddDays(7), 0m, PaymentMethod.Cash, "Trả NCC 2 cái",
                [new CreatePurchaseReturnItemRequest(sp1.Id, retPn2!.Items[0].PurchaseInvoiceItemId, 2m)]));

        // 8. Thu nợ custA 200k + Chi phí hoạt động 200k (150k + 50k) trong kỳ 09/2026
        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt, VoucherCategory.CustomerDebtCollection, custA.Id,
                200_000m, PaymentMethod.Cash, sepBase.AddDays(8), $"Thu nợ {tag}", AutoAllocateFifo: true));

        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment, VoucherCategory.OperatingExpense, null,
                150_000m, PaymentMethod.Cash, sepBase.AddDays(8), $"Cước vận chuyển {tag}"));

        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment, VoucherCategory.OperatingExpense, null,
                50_000m, PaymentMethod.BankTransfer, sepBase.AddDays(9), $"Tiền điện {tag}"));

        // 9. HD-TODAY (thời điểm hiện tại): bán thêm 1 sp1 @ 150k + 1 sp2 @ 300k = 450k -> sp1 tồn 12 (<=15), sp2 tồn 7
        await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                custB.Id, now.AddMinutes(-1), null, null, null, 0m, 0m, PaymentMethod.Cash, "Đơn hôm nay",
                [
                    new SaveSalesInvoiceItemRequest(sp1.Id, 1m, 150_000m, 0m),
                    new SaveSalesInvoiceItemRequest(sp2.Id, 1m, 300_000m, 0m)
                ]));

        string fromQs = Uri.EscapeDataString(fromDate.ToString("O", CultureInfo.InvariantCulture));
        string toQs = Uri.EscapeDataString(toDate.ToString("O", CultureInfo.InvariantCulture));
        string allFromQs = Uri.EscapeDataString(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero).ToString("O", CultureInfo.InvariantCulture));
        string allToQs = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(30).ToString("O", CultureInfo.InvariantCulture));

        // === A. ĐỐI SOÁT TOÀN BỘ TỒN KHO: XNT == THẺ KHO == Products.CurrentStock ===
        ProductSummaryDto? sp1Entity = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{sp1.Id}", WebJsonOptions);
        ProductSummaryDto? sp2Entity = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{sp2.Id}", WebJsonOptions);
        Assert.Equal(12m, sp1Entity!.CurrentStock);
        Assert.Equal(7m, sp2Entity!.CurrentStock);

        List<ProductSummaryDto>? allProducts = await adminClient.GetFromJsonAsync<List<ProductSummaryDto>>("/api/products", WebJsonOptions);
        InventorySummaryReportResponse? xntAll = await adminClient.GetFromJsonAsync<InventorySummaryReportResponse>(
            $"/api/reports/inventory/summary?fromDate={allFromQs}&toDate={allToQs}",
            WebJsonOptions);
        Assert.NotNull(xntAll);
        Assert.True(xntAll.IsReconciled);

        using (IServiceScope verifyScope = factory.Services.CreateScope())
        {
            AccountingDbContext db = verifyScope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            decimal dbStockSum = AccountingMath.RoundQuantity(await db.Products.SumAsync(p => p.CurrentStock));
            Assert.Equal(dbStockSum, xntAll.TotalClosingQty);
        }
        Assert.NotNull(allProducts);

        InventorySummaryRowDto xntSp1 = xntAll.Items.Single(x => x.ProductId == sp1.Id);
        InventorySummaryRowDto xntSp2 = xntAll.Items.Single(x => x.ProductId == sp2.Id);
        Assert.Equal(12m, xntSp1.ClosingQty);
        Assert.Equal(7m, xntSp2.ClosingQty);

        decimal expectedTwoProdValue = AccountingMath.RoundMoney(
            (sp1Entity.CurrentStock * sp1Entity.CurrentAvgCost!.Value) +
            (sp2Entity.CurrentStock * sp2Entity.CurrentAvgCost!.Value));
        Assert.InRange(Math.Abs(((xntSp1.ClosingValue ?? 0m) + (xntSp2.ClosingValue ?? 0m)) - expectedTwoProdValue), 0m, 1m);

        foreach (InventorySummaryRowDto row in new[] { xntSp1, xntSp2 })
        {
            ProductStockCardResponse? card = await adminClient.GetFromJsonAsync<ProductStockCardResponse>(
                $"/api/reports/inventory/stock-card/{row.ProductId}?fromDate={allFromQs}&toDate={allToQs}",
                WebJsonOptions);
            Assert.NotNull(card);
            Assert.True(card.IsReconciled);
            Assert.Equal(row.ClosingQty, card.ClosingQty);
            Assert.Equal(row.ClosingValue, card.ClosingValue);
        }

        // === B. ĐỐI SOÁT CÔNG NỢ TOÀN HỆ THỐNG ===
        DebtSummaryReportResponse? recSummary = await adminClient.GetFromJsonAsync<DebtSummaryReportResponse>(
            $"/api/reports/debt/summary?debtType=Receivable&fromDate={allFromQs}&toDate={allToQs}", WebJsonOptions);
        DebtSummaryReportResponse? paySummary = await adminClient.GetFromJsonAsync<DebtSummaryReportResponse>(
            $"/api/reports/debt/summary?debtType=Payable&fromDate={allFromQs}&toDate={allToQs}", WebJsonOptions);

        Assert.True(recSummary!.IsReconciled);
        Assert.True(paySummary!.IsReconciled);

        PartnerDto? custAEntity = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{custA.Id}", WebJsonOptions);
        PartnerDto? custBEntity = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{custB.Id}", WebJsonOptions);
        PartnerDto? sup1Entity = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{sup1.Id}", WebJsonOptions);
        PartnerDto? sup2Entity = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{sup2.Id}", WebJsonOptions);

        Assert.Equal(custAEntity!.CurrentReceivable, recSummary.Items.Single(x => x.PartnerId == custA.Id).ClosingDebt);
        Assert.Equal(custBEntity!.CurrentReceivable, recSummary.Items.Single(x => x.PartnerId == custB.Id).ClosingDebt);
        Assert.Equal(sup1Entity!.CurrentPayable!.Value, paySummary.Items.Single(x => x.PartnerId == sup1.Id).ClosingDebt);
        Assert.Equal(sup2Entity!.CurrentPayable!.Value, paySummary.Items.Single(x => x.PartnerId == sup2.Id).ClosingDebt);

        List<PartnerDto>? allPartners = await adminClient.GetFromJsonAsync<List<PartnerDto>>("/api/partners", WebJsonOptions);
        Assert.Equal(AccountingMath.RoundMoney(allPartners!.Sum(c => c.CurrentReceivable)), recSummary.TotalClosingDebt);
        Assert.Equal(AccountingMath.RoundMoney(allPartners!.Sum(s => s.CurrentPayable ?? 0m)), paySummary.TotalClosingDebt);

        // === C. KIỂM CHỨNG BÁO CÁO LỢI NHUẬN ĐA CHIỀU (4 GÓC NHÌN + EXCEL 4 TAB) TRONG KỲ 09/2026 ===
        // GrossSales = 1.200.000 + 310.000 = 1.510.000; InvoiceDiscount = 100.000; ReturnsAmount = 137.500 -> NetRevenue = 1.272.500
        // SalesCogs = 840.000 + 220.000 = 1.060.000; ReturnedCogs = 110.000 -> NetCogs = 950.000
        // GrossProfit = 1.272.500 - 950.000 = 322.500; OperatingExpenses = 200.000 -> NetProfit = 122.500
        ProfitReportResponse? timeDay = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Time&granularity=Day&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        ProfitReportResponse? timeMonth = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Time&granularity=Month&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        ProfitReportResponse? byInvoice = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Invoice&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        ProfitReportResponse? byProduct = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Product&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        ProfitReportResponse? byCategory = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Product&groupProductsByCategory=true&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        ProfitReportResponse? byCustomer = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Customer&fromDate={fromQs}&toDate={toQs}", WebJsonOptions);

        Assert.Equal(1_510_000m, timeDay!.Summary.GrossSales);
        Assert.Equal(100_000m, timeDay.Summary.InvoiceDiscount);
        Assert.Equal(137_500m, timeDay.Summary.ReturnsAmount);
        Assert.Equal(1_272_500m, timeDay.Summary.NetRevenue);
        Assert.Equal(950_000m, timeDay.Summary.NetCogs);
        Assert.Equal(322_500m, timeDay.Summary.GrossProfit);
        Assert.Equal(200_000m, timeDay.Summary.OperatingExpenses);
        Assert.Equal(122_500m, timeDay.Summary.NetProfit);
        Assert.Equal(AccountingMath.RoundMoney((322_500m / 1_272_500m) * 100m), timeDay.Summary.GrossMarginPercent);

        foreach (ProfitReportResponse? view in new[] { timeMonth, byInvoice, byProduct, byCategory, byCustomer })
        {
            Assert.NotNull(view);
            Assert.Equal(timeDay.Summary.NetRevenue, view!.Summary.NetRevenue);
            Assert.Equal(timeDay.Summary.NetCogs, view.Summary.NetCogs);
            Assert.Equal(timeDay.Summary.GrossProfit, view.Summary.GrossProfit);
            Assert.Equal(timeDay.Summary.OperatingExpenses, view.Summary.OperatingExpenses);
            Assert.Equal(timeDay.Summary.NetProfit, view.Summary.NetProfit);
            Assert.Equal(view.Summary.NetRevenue, AccountingMath.RoundMoney(view.Items.Sum(x => x.NetRevenue)));
            Assert.Equal(view.Summary.GrossProfit, AccountingMath.RoundMoney(view.Items.Sum(x => x.GrossProfit)));
        }

        // Kiểm tra Excel 4 tab Báo cáo lợi nhuận
        byte[] profitXlsx = await adminClient.GetByteArrayAsync(
            $"/api/reports/profit/export?granularity=Day&fromDate={fromQs}&toDate={toQs}");
        using (XLWorkbook wb = new(new MemoryStream(profitXlsx)))
        {
            Assert.Equal(4, wb.Worksheets.Count);
            Assert.True(wb.TryGetWorksheet("TheoThoiGian", out IXLWorksheet? wsTime));
            Assert.True(wb.TryGetWorksheet("TheoHoaDon", out _));
            Assert.True(wb.TryGetWorksheet("TheoSanPham", out _));
            Assert.True(wb.TryGetWorksheet("TheoKhachHang", out _));
            Assert.Contains("1,272,500", wsTime!.Cell(3, 1).GetString(), StringComparison.Ordinal);
        }

        // === D. KIỂM CHỨNG OVERVIEW DASHBOARD + RBAC SALESSTAFF ===
        OverviewDashboardResponse? adminOverview = await adminClient.GetFromJsonAsync<OverviewDashboardResponse>(
            "/api/reports/overview?trendDays=7", WebJsonOptions);
        Assert.NotNull(adminOverview);
        Assert.Equal(7, adminOverview.DailyTrend.Count);
        Assert.True(adminOverview.TodayOrderCount >= 1);
        Assert.True(adminOverview.TodayRevenue >= 450_000m);
        Assert.NotNull(adminOverview.TodayGrossProfit);
        Assert.Contains(adminOverview.LowStockProducts, x => x.ProductId == sp1.Id && x.CurrentStock == 12m);
        Assert.NotEmpty(adminOverview.TopDebtCustomers);
        Assert.NotEmpty(adminOverview.TopSellingProducts);

        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;
        string salesUser = $"s10_sales_{tag.ToLowerInvariant()}";
        HttpResponseMessage createSales = await adminClient.PostAsJsonAsync("/api/users",
            new CreateUserRequest(salesUser, "Staff@123", "NV Thu Ngân", null, null, salesRoleId, true),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.Created, createSales.StatusCode);

        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUser, "Staff@123");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        // Chặn tuyệt đối Báo cáo Lợi nhuận & Export Excel đối với SalesStaff (403 Forbidden)
        HttpResponseMessage forbiddenProfit = await salesClient.GetAsync(
            $"/api/reports/profit?dimension=Time&fromDate={fromQs}&toDate={toQs}");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenProfit.StatusCode);

        HttpResponseMessage forbiddenProfitExport = await salesClient.GetAsync(
            $"/api/reports/profit/export?fromDate={fromQs}&toDate={toQs}");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenProfitExport.StatusCode);

        // Overview cho SalesStaff hoạt động bình thường nhưng ẩn tuyệt đối TodayGrossProfit & GrossProfit khỏi JSON
        string salesOverviewJson = await salesClient.GetStringAsync("/api/reports/overview?trendDays=7");
        Assert.Contains("todayRevenue", salesOverviewJson, StringComparison.Ordinal);
        Assert.DoesNotContain("todayGrossProfit", salesOverviewJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("grossProfit", salesOverviewJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProfitAndOverviewReports_1YearScaleData_ExecutesUnder2Seconds_WithIndexScan()
    {
        string benchTag = $"PROFIT_{Guid.NewGuid():N}"[..16];
        List<Guid> productIds = [];
        List<Guid> customerIds = [];
        Guid categoryId = Guid.Empty;

        DateTimeOffset yearStart = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset yearEnd = new(2025, 12, 31, 23, 59, 59, TimeSpan.Zero);

        try
        {
            using (IServiceScope seedScope = factory.Services.CreateScope())
            {
                AccountingDbContext db = seedScope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                Guid unitId = await db.Units.Select(u => u.Id).FirstAsync();

                Category benchCat = new()
                {
                    Name = $"Profit Bench Cat {benchTag}",
                    NormalizedName = VietnameseTextNormalizer.Normalize($"Profit Bench Cat {benchTag}"),
                    CreatedBy = benchTag
                };
                await db.Categories.AddAsync(benchCat);
                categoryId = benchCat.Id;

                List<Product> products = new(40);
                for (int i = 0; i < 40; i++)
                {
                    Product p = new()
                    {
                        Sku = $"{benchTag}-SP-{i:D3}",
                        Name = $"SP Profit Bench {i:D3} {benchTag}",
                        NormalizedName = VietnameseTextNormalizer.Normalize($"SP Profit Bench {i:D3} {benchTag}"),
                        CategoryId = categoryId,
                        UnitId = unitId,
                        DefaultSalePrice = 200_000m,
                        CurrentAvgCost = 140_000m,
                        CurrentStock = 500m,
                        MinStock = 5m,
                        CreatedBy = benchTag
                    };
                    products.Add(p);
                    productIds.Add(p.Id);
                }

                List<Partner> customers = new(40);
                for (int i = 0; i < 40; i++)
                {
                    Partner c = new()
                    {
                        Code = $"{benchTag}-KH-{i:D3}",
                        Name = $"KH Profit Bench {i:D3} {benchTag}",
                        NormalizedName = VietnameseTextNormalizer.Normalize($"KH Profit Bench {i:D3} {benchTag}"),
                        PartnerType = PartnerType.Customer,
                        Phone = $"0910{i:D6}",
                        CreatedBy = benchTag
                    };
                    customers.Add(c);
                    customerIds.Add(c.Id);
                }

                await db.Products.AddRangeAsync(products);
                await db.Partners.AddRangeAsync(customers);
                await db.SaveChangesAsync();
            }

            // Bulk COPY dữ liệu giả lập 1 năm: 50.000 hóa đơn + 100.000 dòng chi tiết + 5.000 phiếu trả + 10.000 phiếu chi HĐ
            List<(Guid InvoiceId, Guid FirstItemId, Guid CustomerId, Guid ProductId, DateTimeOffset Date)> returnSeedRefs = new(5_000);

            await using (NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString))
            {
                await conn.OpenAsync();

                List<(Guid Id, DateTimeOffset Date, Guid CustomerId)> invoices = new(50_000);
                for (int i = 0; i < 50_000; i++)
                {
                    invoices.Add((Guid.CreateVersion7(), yearStart.AddMinutes(i * 10.4), customerIds[i % customerIds.Count]));
                }

                await using (NpgsqlBinaryImporter invImp = await conn.BeginBinaryImportAsync(
                    """COPY "SalesInvoices" ("Id", "Code", "CustomerId", "InvoiceDate", "SubTotal", "Discount", "TotalAmount", "PaidAmount", "Status", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < invoices.Count; i++)
                    {
                        (Guid invId, DateTimeOffset dt, Guid custId) = invoices[i];
                        await invImp.StartRowAsync();
                        await invImp.WriteAsync(invId, NpgsqlDbType.Uuid);
                        await invImp.WriteAsync(string.Create(CultureInfo.InvariantCulture, $"{benchTag}-H{i:D6}"), NpgsqlDbType.Varchar);
                        await invImp.WriteAsync(custId, NpgsqlDbType.Uuid);
                        await invImp.WriteAsync(dt, NpgsqlDbType.TimestampTz);
                        await invImp.WriteAsync(400_000m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync(0m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync(400_000m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync(400_000m, NpgsqlDbType.Numeric);
                        await invImp.WriteAsync("Completed", NpgsqlDbType.Varchar);
                        await invImp.WriteAsync(dt, NpgsqlDbType.TimestampTz);
                        await invImp.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }
                    await invImp.CompleteAsync();
                }

                await using (NpgsqlBinaryImporter itemImp = await conn.BeginBinaryImportAsync(
                    """COPY "SalesInvoiceItems" ("Id", "SalesInvoiceId", "ProductId", "Quantity", "UnitPrice", "DiscountAmount", "UnitCostSnapshot", "TotalLineAmount") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < invoices.Count; i++)
                    {
                        (Guid invId, DateTimeOffset dt, Guid custId) = invoices[i];
                        Guid prod1 = productIds[i % productIds.Count];
                        Guid prod2 = productIds[(i + 7) % productIds.Count];
                        Guid firstItemId = Guid.CreateVersion7();

                        if (i < 5_000)
                        {
                            returnSeedRefs.Add((invId, firstItemId, custId, prod1, dt.AddHours(2)));
                        }

                        await itemImp.StartRowAsync();
                        await itemImp.WriteAsync(firstItemId, NpgsqlDbType.Uuid);
                        await itemImp.WriteAsync(invId, NpgsqlDbType.Uuid);
                        await itemImp.WriteAsync(prod1, NpgsqlDbType.Uuid);
                        await itemImp.WriteAsync(1m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(0m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(140_000m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);

                        await itemImp.StartRowAsync();
                        await itemImp.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await itemImp.WriteAsync(invId, NpgsqlDbType.Uuid);
                        await itemImp.WriteAsync(prod2, NpgsqlDbType.Uuid);
                        await itemImp.WriteAsync(1m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(0m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(140_000m, NpgsqlDbType.Numeric);
                        await itemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                    }
                    await itemImp.CompleteAsync();
                }

                List<Guid> returnIds = new(returnSeedRefs.Count);
                await using (NpgsqlBinaryImporter retImp = await conn.BeginBinaryImportAsync(
                    """COPY "SalesReturns" ("Id", "Code", "CustomerId", "SalesInvoiceId", "ReturnDate", "TotalAmount", "RefundedAmount", "Status", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < returnSeedRefs.Count; i++)
                    {
                        (Guid invId, _, Guid custId, _, DateTimeOffset dt) = returnSeedRefs[i];
                        Guid retId = Guid.CreateVersion7();
                        returnIds.Add(retId);
                        await retImp.StartRowAsync();
                        await retImp.WriteAsync(retId, NpgsqlDbType.Uuid);
                        await retImp.WriteAsync(string.Create(CultureInfo.InvariantCulture, $"{benchTag}-T{i:D5}"), NpgsqlDbType.Varchar);
                        await retImp.WriteAsync(custId, NpgsqlDbType.Uuid);
                        await retImp.WriteAsync(invId, NpgsqlDbType.Uuid);
                        await retImp.WriteAsync(dt, NpgsqlDbType.TimestampTz);
                        await retImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                        await retImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                        await retImp.WriteAsync("Completed", NpgsqlDbType.Varchar);
                        await retImp.WriteAsync(dt, NpgsqlDbType.TimestampTz);
                        await retImp.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }
                    await retImp.CompleteAsync();
                }

                await using (NpgsqlBinaryImporter retItemImp = await conn.BeginBinaryImportAsync(
                    """COPY "SalesReturnItems" ("Id", "SalesReturnId", "ProductId", "SalesInvoiceItemId", "Quantity", "UnitPrice", "UnitCostSnapshot", "TotalLineAmount") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < returnSeedRefs.Count; i++)
                    {
                        (_, Guid itemId, _, Guid prodId, _) = returnSeedRefs[i];
                        await retItemImp.StartRowAsync();
                        await retItemImp.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await retItemImp.WriteAsync(returnIds[i], NpgsqlDbType.Uuid);
                        await retItemImp.WriteAsync(prodId, NpgsqlDbType.Uuid);
                        await retItemImp.WriteAsync(itemId, NpgsqlDbType.Uuid);
                        await retItemImp.WriteAsync(1m, NpgsqlDbType.Numeric);
                        await retItemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                        await retItemImp.WriteAsync(140_000m, NpgsqlDbType.Numeric);
                        await retItemImp.WriteAsync(200_000m, NpgsqlDbType.Numeric);
                    }
                    await retItemImp.CompleteAsync();
                }

                await using (NpgsqlBinaryImporter expImp = await conn.BeginBinaryImportAsync(
                    """COPY "CashVouchers" ("Id", "Code", "VoucherType", "Category", "Amount", "PaymentMethod", "VoucherDate", "Status", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < 10_000; i++)
                    {
                        DateTimeOffset dt = yearStart.AddMinutes(i * 50.0);
                        await expImp.StartRowAsync();
                        await expImp.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await expImp.WriteAsync(string.Create(CultureInfo.InvariantCulture, $"{benchTag}-P{i:D5}"), NpgsqlDbType.Varchar);
                        await expImp.WriteAsync("Payment", NpgsqlDbType.Varchar);
                        await expImp.WriteAsync("OperatingExpense", NpgsqlDbType.Varchar);
                        await expImp.WriteAsync(25_000m, NpgsqlDbType.Numeric);
                        await expImp.WriteAsync("Cash", NpgsqlDbType.Varchar);
                        await expImp.WriteAsync(dt, NpgsqlDbType.TimestampTz);
                        await expImp.WriteAsync("Completed", NpgsqlDbType.Varchar);
                        await expImp.WriteAsync(dt, NpgsqlDbType.TimestampTz);
                        await expImp.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }
                    await expImp.CompleteAsync();
                }

                await using (NpgsqlCommand analyzeCmd = new(
                    """ANALYZE "SalesInvoices"; ANALYZE "SalesInvoiceItems"; ANALYZE "SalesReturns"; ANALYZE "SalesReturnItems"; ANALYZE "CashVouchers";""",
                    conn))
                {
                    await analyzeCmd.ExecuteNonQueryAsync();
                }

                // Kiểm tra EXPLAIN ANALYZE sử dụng composite index mới cho CashVouchers & SalesInvoices
                List<string> invoiceWindowPlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
                    SELECT si."Id", si."TotalAmount"
                    FROM "SalesInvoices" si
                    WHERE si."Status" = 'Completed'
                      AND si."InvoiceDate" >= @FromUtc
                      AND si."InvoiceDate" <= @ToUtc;
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("FromUtc", yearStart.AddMonths(11));
                        cmd.Parameters.AddWithValue("ToUtc", yearEnd);
                    });

                List<string> opExWindowPlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
                    SELECT COALESCE(SUM(cv."Amount"), 0)
                    FROM "CashVouchers" cv
                    WHERE cv."Status" = 'Completed'
                      AND cv."Category" = 'OperatingExpense'
                      AND cv."VoucherDate" >= @FromUtc
                      AND cv."VoucherDate" <= @ToUtc;
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("FromUtc", yearStart.AddMonths(11));
                        cmd.Parameters.AddWithValue("ToUtc", yearEnd);
                    });

                output.WriteLine("=== EXPLAIN ANALYZE Profit Window SalesInvoices ===");
                output.WriteLine(string.Join(Environment.NewLine, invoiceWindowPlan));
                output.WriteLine("=== EXPLAIN ANALYZE OperatingExpense CashVouchers ===");
                output.WriteLine(string.Join(Environment.NewLine, opExWindowPlan));

                Assert.Contains(invoiceWindowPlan, l => l.Contains("Index", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(opExWindowPlan, l => l.Contains("Index", StringComparison.OrdinalIgnoreCase));
            }

            using HttpClient client = factory.CreateClient();
            AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

            string fullYearFrom = Uri.EscapeDataString(yearStart.ToString("O", CultureInfo.InvariantCulture));
            string fullYearTo = Uri.EscapeDataString(yearEnd.ToString("O", CultureInfo.InvariantCulture));

            // Warm up
            _ = await client.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension=Time&granularity=Month&fromDate={fullYearFrom}&toDate={fullYearTo}",
                WebJsonOptions);

            Stopwatch timeSw = Stopwatch.StartNew();
            ProfitReportResponse? yearTimeReport = await client.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension=Time&granularity=Month&fromDate={fullYearFrom}&toDate={fullYearTo}",
                WebJsonOptions);
            timeSw.Stop();

            Stopwatch prodSw = Stopwatch.StartNew();
            ProfitReportResponse? yearProdReport = await client.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension=Product&fromDate={fullYearFrom}&toDate={fullYearTo}&categoryId={categoryId}",
                WebJsonOptions);
            prodSw.Stop();

            Stopwatch custSw = Stopwatch.StartNew();
            ProfitReportResponse? yearCustReport = await client.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension=Customer&fromDate={fullYearFrom}&toDate={fullYearTo}&search={benchTag}",
                WebJsonOptions);
            custSw.Stop();

            Stopwatch overviewSw = Stopwatch.StartNew();
            OverviewDashboardResponse? overview = await client.GetFromJsonAsync<OverviewDashboardResponse>(
                "/api/reports/overview?trendDays=30",
                WebJsonOptions);
            overviewSw.Stop();

            output.WriteLine($"Benchmark 1-Year (50k Inv / 100k Lines / 10k OpEx) -> Time: {timeSw.ElapsedMilliseconds}ms, Product: {prodSw.ElapsedMilliseconds}ms, Customer: {custSw.ElapsedMilliseconds}ms, Overview30d: {overviewSw.ElapsedMilliseconds}ms");

            Assert.NotNull(yearTimeReport);
            Assert.NotNull(yearProdReport);
            Assert.NotNull(yearCustReport);
            Assert.NotNull(overview);
            Assert.Equal(40, yearProdReport!.Items.Count);
            Assert.Equal(40, yearCustReport!.Items.Count);

            Assert.True(timeSw.ElapsedMilliseconds < 2000, $"Profit Time took {timeSw.ElapsedMilliseconds}ms (>= 2000ms).");
            Assert.True(prodSw.ElapsedMilliseconds < 2000, $"Profit Product took {prodSw.ElapsedMilliseconds}ms (>= 2000ms).");
            Assert.True(custSw.ElapsedMilliseconds < 2000, $"Profit Customer took {custSw.ElapsedMilliseconds}ms (>= 2000ms).");
            Assert.True(overviewSw.ElapsedMilliseconds < 2000, $"Overview30d took {overviewSw.ElapsedMilliseconds}ms (>= 2000ms).");
        }
        finally
        {
            await using NpgsqlConnection cleanupConn = new(FinDeskWebApplicationFactory.TestConnectionString);
            await cleanupConn.OpenAsync();
            await using NpgsqlCommand cleanupCmd = new(
                """
                DELETE FROM "SalesReturnItems" WHERE "SalesReturnId" IN (SELECT "Id" FROM "SalesReturns" WHERE "CreatedBy" = @Tag);
                DELETE FROM "SalesReturns" WHERE "CreatedBy" = @Tag;
                DELETE FROM "SalesInvoiceItems" WHERE "SalesInvoiceId" IN (SELECT "Id" FROM "SalesInvoices" WHERE "CreatedBy" = @Tag);
                DELETE FROM "SalesInvoices" WHERE "CreatedBy" = @Tag;
                DELETE FROM "CashVouchers" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Products" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Partners" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Categories" WHERE "CreatedBy" = @Tag;
                """,
                cleanupConn);
            cleanupCmd.Parameters.AddWithValue("Tag", benchTag);
            await cleanupCmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task DashboardProfitInventoryAndInvoiceProfit_ReconcileCategoryTreesInactiveDebtReturnsAndDiscounts()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset txDate = now.AddMinutes(-10);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        CategoryDto parentCat = await PostJsonAsync<CategoryDto>(adminClient, "/api/categories",
            new CreateCategoryRequest($"Cha {tag}", null, null));
        CategoryDto childCat = await PostJsonAsync<CategoryDto>(adminClient, "/api/categories",
            new CreateCategoryRequest($"Con {tag}", parentCat.Id, null));

        ProductSummaryDto childProd = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products",
            new CreateProductRequest($"REC5-{tag}", null, $"Hàng nhóm con {tag}", childCat.Id, unitId, 200_000m, 1m, null, null, 0m, 0m));

        PartnerDto sup = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners",
            new CreatePartnerRequest(null, $"NCC Rec5 {tag}", PartnerType.Supplier, $"0951{tag}", null, null, null, null, 0m, 0m));

        // 1 KH tạm ngừng hoạt động nhưng vẫn còn nợ rất cao -> Overview TotalReceivables & TopDebtCustomers phải tính cả KH này
        PartnerDto inactiveCust = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners",
            new CreatePartnerRequest(null, $"KH Ẩn Nợ {tag}", PartnerType.Customer, $"0952{tag}", null, null, null, null, 999_000_000m, 0m));
        HttpResponseMessage deactivateCustResp = await adminClient.PutAsJsonAsync($"/api/partners/{inactiveCust.Id}",
            new UpdatePartnerRequest(inactiveCust.Code, inactiveCust.Name, PartnerType.Customer, inactiveCust.Phone, null, null, null, null, false),
            WebJsonOptions);
        deactivateCustResp.EnsureSuccessStatusCode();

        PartnerDto activeCust = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners",
            new CreatePartnerRequest(null, $"KH Hoạt Động {tag}", PartnerType.Customer, $"0953{tag}", null, null, null, null, 0m, 0m));

        // Nhập 10 @ 100k, lập Draft (kiểm tra Profit == null), sau đó tạo Completed có chiết khấu + trả 1 phần hàng
        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(sup.Id, txDate.AddMinutes(-5), 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(childProd.Id, 10m, 100_000m, 0m)]));

        SalesInvoiceDetailDto draftSale = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices",
            new SaveSalesInvoiceRequest(activeCust.Id, txDate, null, null, null, 0m, 0m, PaymentMethod.Cash, "Draft",
                [new SaveSalesInvoiceItemRequest(childProd.Id, 2m, 200_000m, 0m)]));
        Assert.Null(draftSale.Profit);
        Assert.All(draftSale.Items, it => Assert.Null(it.Profit));

        // Bán 4 @ 200k = 800k, giảm giá HĐ 80k -> Total = 720k, COGS = 400k -> Profit = 320k
        SalesInvoiceDetailDto completedSale = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(activeCust.Id, txDate, null, null, null, 80_000m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(childProd.Id, 4m, 200_000m, 0m)]));
        Assert.Equal(320_000m, completedSale.Profit);
        Assert.Equal(completedSale.Profit, AccountingMath.RoundMoney(completedSale.Items.Sum(i => i.Profit ?? 0m)));

        // Khách trả 1 cây (đơn giá net = 180k, COGS = 100k) -> QtySold ròng = 3, NetRevenue = 540k, NetCogs = 300k, GrossProfit = 240k
        await PostJsonAsync<SalesReturnDetailDto>(adminClient, "/api/sales-returns",
            new CreateSalesReturnRequest(activeCust.Id, completedSale.Id, txDate.AddMinutes(1), 0m, PaymentMethod.Cash, null,
                [new CreateSalesReturnItemRequest(childProd.Id, completedSale.Items[0].Id, 1m)]));

        // Kiểm tra Overview Dashboard gồm cả KH ngừng hoạt động và trừ chiết khấu + trả hàng trên TopSellingProducts
        OverviewDashboardResponse? overview = await adminClient.GetFromJsonAsync<OverviewDashboardResponse>(
            "/api/reports/overview?trendDays=7", WebJsonOptions);
        Assert.NotNull(overview);
        Assert.True(overview.TotalReceivables >= 999_000_000m);
        Assert.Contains(overview.TopDebtCustomers, x => x.PartnerId == inactiveCust.Id);

        // Kiểm tra lọc theo nhóm CHA (parentCat.Id) bao gồm sản phẩm nhóm CON trên cả XNT và 4 chiều Lợi nhuận
        string fromQs = Uri.EscapeDataString(txDate.AddMinutes(-10).ToString("O", CultureInfo.InvariantCulture));
        string toQs = Uri.EscapeDataString(now.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture));

        InventorySummaryReportResponse? xntParent = await adminClient.GetFromJsonAsync<InventorySummaryReportResponse>(
            $"/api/reports/inventory/summary?fromDate={fromQs}&toDate={toQs}&categoryId={parentCat.Id}", WebJsonOptions);
        InventorySummaryRowDto xntRow = Assert.Single(xntParent!.Items, r => r.ProductId == childProd.Id);
        Assert.Equal(7m, xntRow.ClosingQty);

        foreach (ProfitReportDimension dim in new[] { ProfitReportDimension.Time, ProfitReportDimension.Invoice, ProfitReportDimension.Product, ProfitReportDimension.Customer })
        {
            ProfitReportResponse? rpt = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
                $"/api/reports/profit?dimension={dim}&fromDate={fromQs}&toDate={toQs}&categoryId={parentCat.Id}", WebJsonOptions);
            Assert.NotNull(rpt);
            Assert.Equal(1, rpt.Summary.InvoiceCount);
            Assert.Equal(1, rpt.Summary.ReturnCount);
            Assert.Equal(540_000m, rpt.Summary.NetRevenue);
            Assert.Equal(300_000m, rpt.Summary.NetCogs);
            Assert.Equal(240_000m, rpt.Summary.GrossProfit);
            Assert.Equal(3m, rpt.Items.Sum(x => x.QuantitySold));
        }

        SalesInvoiceDetailDto? saleAfterReturn = await adminClient.GetFromJsonAsync<SalesInvoiceDetailDto>(
            $"/api/sales-invoices/{completedSale.Id}", WebJsonOptions);
        Assert.NotNull(saleAfterReturn);
        Assert.Equal(240_000m, saleAfterReturn.Profit);
        Assert.Equal(240_000m, Assert.Single(saleAfterReturn.Items).Profit);

        SalesInvoiceListResponse? saleListAfterReturn = await adminClient.GetFromJsonAsync<SalesInvoiceListResponse>(
            $"/api/sales-invoices?search={Uri.EscapeDataString(completedSale.Code)}", WebJsonOptions);
        SalesInvoiceSummaryDto saleListItem = Assert.Single(saleListAfterReturn!.Items, x => x.Id == completedSale.Id);
        Assert.Equal(240_000m, saleListItem.Profit);

        // Kiểm tra Profit Time khi có search -> OperatingExpenses ở cả từng dòng và Summary phải = 0 (khớp nhau)
        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Payment, VoucherCategory.OperatingExpense, null, 55_000m, PaymentMethod.Cash, txDate, $"OpEx {tag}"));
        ProfitReportResponse? timeWithSearch = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Time&fromDate={fromQs}&toDate={toQs}&search=KHONGCOTRUNG_{tag}", WebJsonOptions);
        Assert.Equal(0m, timeWithSearch!.Summary.OperatingExpenses);
        Assert.All(timeWithSearch.Items, r => Assert.Equal(0m, r.OperatingExpenses));
    }

    [Fact]
    public async Task SalesInvoiceProfit_ListDetailAndReadService_MatchProfitReportAfterPartialAndFullReturnsAndDiscounts()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset txDate = now.AddMinutes(-15);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        CategoryDto cat = await PostJsonAsync<CategoryDto>(adminClient, "/api/categories",
            new CreateCategoryRequest($"ProfitSync {tag}", null, null));
        ProductSummaryDto prodA = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products",
            new CreateProductRequest($"PSA-{tag}", null, $"SP A {tag}", cat.Id, unitId, 150_000m, 1m, null, null, 0m, 0m));
        ProductSummaryDto prodB = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products",
            new CreateProductRequest($"PSB-{tag}", null, $"SP B {tag}", cat.Id, unitId, 300_000m, 1m, null, null, 0m, 0m));

        PartnerDto sup = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners",
            new CreatePartnerRequest(null, $"NCC Sync {tag}", PartnerType.Supplier, $"0961{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners",
            new CreatePartnerRequest(null, $"KH Sync {tag}", PartnerType.Customer, $"0962{tag}", null, null, null, null, 0m, 0m));

        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(sup.Id, txDate.AddMinutes(-5), 0m, 0m, 0m, PaymentMethod.Cash, null,
                [
                    new SavePurchaseInvoiceItemRequest(prodA.Id, 10m, 100_000m, 0m),
                    new SavePurchaseInvoiceItemRequest(prodB.Id, 10m, 200_000m, 0m)
                ]));

        // Hóa đơn 2 dòng: SP A (4 * 150k = 600k, COGS = 400k), SP B (2 * 300k = 600k, COGS = 400k), CK HĐ 120k (10%) -> Total 1.080k, Profit ban đầu = 280k
        SalesInvoiceDetailDto invoice = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(cust.Id, txDate, null, null, null, 120_000m, 0m, PaymentMethod.Cash, null,
                [
                    new SaveSalesInvoiceItemRequest(prodA.Id, 4m, 150_000m, 0m),
                    new SaveSalesInvoiceItemRequest(prodB.Id, 2m, 300_000m, 0m)
                ]));
        Assert.Equal(280_000m, invoice.Profit);

        SalesInvoiceItemDetailDto invItemA = invoice.Items.Single(i => i.ProductId == prodA.Id);
        SalesInvoiceItemDetailDto invItemB = invoice.Items.Single(i => i.ProductId == prodB.Id);

        // Trả hàng lần 1: trả một phần SP A (2/4 cây, đơn giá net 135k = 270k, COGS 200k -> trả lại 70k lợi nhuận)
        await PostJsonAsync<SalesReturnDetailDto>(adminClient, "/api/sales-returns",
            new CreateSalesReturnRequest(cust.Id, invoice.Id, txDate.AddMinutes(1), 0m, PaymentMethod.Cash, null,
                [new CreateSalesReturnItemRequest(prodA.Id, invItemA.Id, 2m)]));

        // Trả hàng lần 2: trả toàn bộ SP B (2/2 cây, đơn giá net 270k = 540k, COGS 400k -> trả lại 140k lợi nhuận)
        await PostJsonAsync<SalesReturnDetailDto>(adminClient, "/api/sales-returns",
            new CreateSalesReturnRequest(cust.Id, invoice.Id, txDate.AddMinutes(2), 0m, PaymentMethod.Cash, null,
                [new CreateSalesReturnItemRequest(prodB.Id, invItemB.Id, 2m)]));

        // Còn lại trên HĐ: SP A (2 * 135k = 270k, COGS = 200k -> Profit = 70k), SP B = 0k -> Tổng Profit = 70k
        SalesInvoiceDetailDto? detail = await adminClient.GetFromJsonAsync<SalesInvoiceDetailDto>(
            $"/api/sales-invoices/{invoice.Id}", WebJsonOptions);
        Assert.NotNull(detail);
        Assert.Equal(70_000m, detail.Profit);
        Assert.Equal(70_000m, detail.Items.Single(i => i.ProductId == prodA.Id).Profit);
        Assert.Equal(0m, detail.Items.Single(i => i.ProductId == prodB.Id).Profit);

        SalesInvoiceListResponse? list = await adminClient.GetFromJsonAsync<SalesInvoiceListResponse>(
            $"/api/sales-invoices?search={Uri.EscapeDataString(invoice.Code)}", WebJsonOptions);
        Assert.Equal(70_000m, Assert.Single(list!.Items, x => x.Id == invoice.Id).Profit);

        string fromQs = Uri.EscapeDataString(txDate.AddMinutes(-10).ToString("O", CultureInfo.InvariantCulture));
        string toQs = Uri.EscapeDataString(now.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture));
        ProfitReportResponse? invRpt = await adminClient.GetFromJsonAsync<ProfitReportResponse>(
            $"/api/reports/profit?dimension=Invoice&fromDate={fromQs}&toDate={toQs}&categoryId={cat.Id}", WebJsonOptions);
        Assert.NotNull(invRpt);
        Assert.Equal(70_000m, invRpt.Summary.GrossProfit);
        Assert.Equal(70_000m, Assert.Single(invRpt.Items, x => x.Label == invoice.Code).GrossProfit);

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        AccountingDbContext scopedDb = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        SeedCurrentUserContext adminUserCtx = new();
        SalesInvoiceReadService adminReadService = new(scopedDb, adminUserCtx);
        SalesInvoiceReadDto adminReadDto = await adminReadService.GetByIdAsync(invoice.Id);
        Assert.Equal(70_000m, adminReadDto.Profit);
        Assert.Equal(70_000m, adminReadDto.Items.Single(i => i.ProductId == prodA.Id).Profit);
        Assert.Equal(0m, adminReadDto.Items.Single(i => i.ProductId == prodB.Id).Profit);

        SeedCurrentUserContext staffUserCtx = new();
        staffUserCtx.SetActor(Guid.NewGuid(), "staff", UserRole.SalesStaff, canViewCostAndProfit: false, "POS-01");
        SalesInvoiceReadService staffReadService = new(scopedDb, staffUserCtx);
        SalesInvoiceReadDto staffReadDto = await staffReadService.GetByIdAsync(invoice.Id);
        Assert.Null(staffReadDto.Profit);
        Assert.All(staffReadDto.Items, i =>
        {
            Assert.Null(i.Profit);
            Assert.Null(i.UnitCostSnapshot);
        });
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
        AuthResponse? body = await resp.Content.ReadFromJsonAsync<AuthResponse>(WebJsonOptions);
        return body ?? throw new InvalidOperationException("Login returned null body.");
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string uri, object payload)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(uri, payload, WebJsonOptions);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"POST {uri} failed ({resp.StatusCode}): {body}");
        }
        T? data = await resp.Content.ReadFromJsonAsync<T>(WebJsonOptions);
        return data ?? throw new InvalidOperationException($"POST {uri} returned null.");
    }
}
