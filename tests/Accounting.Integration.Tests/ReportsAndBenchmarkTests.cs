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
public sealed class ReportsAndBenchmarkTests(
    FinDeskWebApplicationFactory factory,
    ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task DebtAndInventoryReports_ReconcilePeriodTotalsStockCardOpeningClosingRbacAndExcel()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset anchor = DateTimeOffset.UtcNow;
        DateTimeOffset t0 = anchor.AddDays(-20);
        DateTimeOffset fromDate = anchor.AddDays(-10);
        DateTimeOffset toDate = anchor.AddMinutes(5);
        DateTimeOffset tFuture = anchor.AddDays(5);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Assert.NotNull(units);
        Guid unitId = units[0].Id;

        CategoryDto category = await PostJsonAsync<CategoryDto>(adminClient, "/api/categories",
            new CreateCategoryRequest($"Thép Báo Cáo {tag}", null, null));

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Báo Cáo {tag}", PartnerType.Supplier, $"0911{tag}", "Biên Hòa", null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"KH Báo Cáo {tag}", PartnerType.Customer, $"0922{tag}", "Quận 1", null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"RPT-{tag}-01",
            $"893{tag}01",
            $"Thép ống báo cáo {tag}",
            category.Id,
            unitId,
            160_000m,
            2m,
            "Phi 42",
            null,
            0m,
            0m));

        // 1. Pre-period (t0 = 01/08):
        // PN-1: Nhập 10 @ 100.000 = 1.000.000, trả 300.000 TM -> Mở kỳ Tồn = 10 (1.000.000), Nợ NCC đầu kỳ = 700.000
        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, t0, 0m, 0m, 300_000m, PaymentMethod.Cash, "PN trước kỳ",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)]));

        // HD-1: Bán 4 @ 150.000 = 600.000, thu 200.000 TM -> Mở kỳ Tồn = 6 (600.000, MAC 100.000), Nợ KH đầu kỳ = 400.000
        await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, t0.AddHours(2), null, null, null, 0m, 200_000m, PaymentMethod.Cash, "HD trước kỳ",
                [new SaveSalesInvoiceItemRequest(product.Id, 4m, 150_000m, 0m)]));

        // 2. In-period [10/08 .. 20/08]:
        // 11/08: PN-2 nhập 10 @ 120.000 = 1.200.000 (nợ 100%) -> Tồn 16, MAC = (600k + 1.200k) / 16 = 112.500
        PurchaseInvoiceDetailDto pn2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, fromDate.AddDays(1).AddHours(9), 0m, 0m, 0m, PaymentMethod.Cash, "PN trong kỳ",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 120_000m, 0m)]));

        // 12/08: PN-CANCEL nhập 5 @ 200.000 rồi hủy ngay -> XNT & Thẻ kho phải loại bỏ hoàn toàn giao dịch IsVoided
        PurchaseInvoiceDetailDto pnCancel = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, fromDate.AddDays(2).AddHours(9), 0m, 0m, 0m, PaymentMethod.Cash, "PN sẽ hủy",
                [new SavePurchaseInvoiceItemRequest(product.Id, 5m, 200_000m, 0m)]));
        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, $"/api/purchase-invoices/{pnCancel.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Hủy nhập sai"));

        // 13/08: HD-2 bán 6 @ 160.000 = 960.000, thu 160.000 CK (GV 6 * 112.500 = 675.000) -> Tồn 10 (1.125.000)
        SalesInvoiceDetailDto hd2 = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, fromDate.AddDays(3).AddHours(10), null, null, null, 0m, 160_000m, PaymentMethod.BankTransfer, "HD trong kỳ",
                [new SaveSalesInvoiceItemRequest(product.Id, 6m, 160_000m, 0m, "Mã màu 597")]));

        // 15/08: THB-1 khách trả 2 cái từ HD-2 (@ 160k = 320k, hoàn tiền mặt 120k -> giảm công nợ ròng 200k) -> Tồn 12 (+225k = 1.350.000)
        await PostJsonAsync<SalesReturnDetailDto>(adminClient, "/api/sales-returns",
            new CreateSalesReturnRequest(
                customer.Id,
                hd2.Id,
                fromDate.AddDays(5).AddHours(11),
                120_000m,
                PaymentMethod.Cash,
                "Khách trả 2 cây",
                [new CreateSalesReturnItemRequest(product.Id, hd2.Items[0].Id, 2m, "Trả thừa")]));

        // 16/08: PT-DEBT thu nợ KH 500.000 -> Nợ KH cuối kỳ = 400k + 960k - 160k - 200k - 500k = 500.000
        await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt,
                VoucherCategory.CustomerDebtCollection,
                customer.Id,
                500_000m,
                PaymentMethod.Cash,
                fromDate.AddDays(6).AddHours(14),
                $"Thu nợ {tag}",
                AutoAllocateFifo: true));

        // 17/08: THN-1 trả 4 cái từ PN-2 (@ 120k = 480k, NCC hoàn 80k -> giảm nợ NCC ròng 400k) -> Tồn 8 (1.350k - 480k = 870.000)
        ReturnablePurchaseInfoDto? returnablePn2 = await adminClient.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
            $"/api/purchase-returns/from-purchase/{pn2.Id}", WebJsonOptions);
        await PostJsonAsync<PurchaseReturnDetailDto>(adminClient, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                supplier.Id,
                pn2.Id,
                fromDate.AddDays(7).AddHours(15),
                80_000m,
                PaymentMethod.Cash,
                "Trả lại NCC 4 cây",
                [new CreatePurchaseReturnItemRequest(product.Id, returnablePn2!.Items[0].PurchaseInvoiceItemId, 4m)]));

        // 3. Post-period (25/08 > toDate): HD-FUTURE không được ảnh hưởng kỳ [10/08 .. 20/08]
        await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, tFuture, null, null, null, 0m, 0m, PaymentMethod.Cash, "HD sau kỳ",
                [new SaveSalesInvoiceItemRequest(product.Id, 3m, 160_000m, 0m)]));

        string fromQs = Uri.EscapeDataString(fromDate.ToString("O", CultureInfo.InvariantCulture));
        string toQs = Uri.EscapeDataString(toDate.ToString("O", CultureInfo.InvariantCulture));

        // === KIỂM THỬ BÁO CÁO CÔNG NỢ PHẢI THU ===
        DebtSummaryReportResponse? recSummary = await adminClient.GetFromJsonAsync<DebtSummaryReportResponse>(
            $"/api/reports/debt/summary?debtType=Receivable&fromDate={fromQs}&toDate={toQs}&onlyWithBalance=true&search={Uri.EscapeDataString(customer.Code)}",
            WebJsonOptions);
        Assert.NotNull(recSummary);
        Assert.True(recSummary.IsReconciled);
        DebtSummaryRowDto recRow = Assert.Single(recSummary.Items, r => r.PartnerId == customer.Id);
        Assert.Equal(400_000m, recRow.OpeningDebt);
        Assert.Equal(500_000m, recRow.ClosingDebt);
        Assert.Equal(recRow.ClosingDebt, recRow.OpeningDebt + recRow.PeriodIncrease - recRow.PeriodDecrease);

        PartnerDebtLedgerResponse? recLedger = await adminClient.GetFromJsonAsync<PartnerDebtLedgerResponse>(
            $"/api/reports/debt/ledger/{customer.Id}?debtType=Receivable&fromDate={fromQs}&toDate={toQs}",
            WebJsonOptions);
        Assert.NotNull(recLedger);
        Assert.True(recLedger.IsReconciled);
        Assert.Equal(recRow.OpeningDebt, recLedger.OpeningDebt);
        Assert.Equal(recRow.PeriodIncrease, recLedger.PeriodIncrease);
        Assert.Equal(recRow.PeriodDecrease, recLedger.PeriodDecrease);
        Assert.Equal(recRow.ClosingDebt, recLedger.ClosingDebt);
        Assert.NotEmpty(recLedger.Entries);
        Assert.Equal(recRow.ClosingDebt, recLedger.Entries[^1].RunningBalance);
        Assert.DoesNotContain(recLedger.Entries, e => e.Notes == "HD sau kỳ");

        // Kiểm tra chi tiết hàng hóa trong hóa đơn bán & phiếu trả hàng bán
        DebtLedgerEntryDto hd2LedgerEntry = Assert.Single(recLedger.Entries, e => e.RefType == DebtRefType.SalesInvoice && e.RefId == hd2.Id);
        Assert.NotNull(hd2LedgerEntry.Items);
        DebtLedgerInvoiceItemDto hd2LedgerItem = Assert.Single(hd2LedgerEntry.Items);
        Assert.Equal(product.Name, hd2LedgerItem.ProductName);
        Assert.Equal("Phi 42", hd2LedgerItem.Specification);
        Assert.Equal("Mã màu 597", hd2LedgerItem.Notes);
        Assert.Equal(6m, hd2LedgerItem.Quantity);
        Assert.Equal(160_000m, hd2LedgerItem.UnitPrice);
        Assert.Equal(960_000m, hd2LedgerItem.TotalLineAmount);

        DebtLedgerEntryDto salesReturnEntry = Assert.Single(recLedger.Entries, e => e.RefType == DebtRefType.SalesReturn);
        Assert.NotNull(salesReturnEntry.Items);
        DebtLedgerInvoiceItemDto salesReturnItem = Assert.Single(salesReturnEntry.Items);
        Assert.Equal(2m, salesReturnItem.Quantity);
        Assert.Equal(320_000m, salesReturnItem.TotalLineAmount);

        // === KIỂM THỬ BÁO CÁO CÔNG NỢ PHẢI TRẢ ===
        DebtSummaryReportResponse? paySummary = await adminClient.GetFromJsonAsync<DebtSummaryReportResponse>(
            $"/api/reports/debt/summary?debtType=Payable&fromDate={fromQs}&toDate={toQs}&onlyWithBalance=true&search={Uri.EscapeDataString(supplier.Code)}",
            WebJsonOptions);
        Assert.NotNull(paySummary);
        Assert.True(paySummary.IsReconciled);
        DebtSummaryRowDto payRow = Assert.Single(paySummary.Items, r => r.PartnerId == supplier.Id);
        Assert.Equal(700_000m, payRow.OpeningDebt);
        Assert.Equal(1_500_000m, payRow.ClosingDebt);
        Assert.Equal(payRow.ClosingDebt, payRow.OpeningDebt + payRow.PeriodIncrease - payRow.PeriodDecrease);

        PartnerDebtLedgerResponse? payLedger = await adminClient.GetFromJsonAsync<PartnerDebtLedgerResponse>(
            $"/api/reports/debt/ledger/{supplier.Id}?debtType=Payable&fromDate={fromQs}&toDate={toQs}",
            WebJsonOptions);
        Assert.NotNull(payLedger);
        Assert.True(payLedger.IsReconciled);
        Assert.Equal(payRow.OpeningDebt, payLedger.OpeningDebt);
        Assert.Equal(payRow.PeriodIncrease, payLedger.PeriodIncrease);
        Assert.Equal(payRow.PeriodDecrease, payLedger.PeriodDecrease);
        Assert.Equal(payRow.ClosingDebt, payLedger.ClosingDebt);
        Assert.Equal(payRow.ClosingDebt, payLedger.Entries[^1].RunningBalance);

        // Kiểm tra chi tiết hàng hóa trong phiếu nhập & phiếu trả hàng nhập
        DebtLedgerEntryDto pn2LedgerEntry = Assert.Single(payLedger.Entries, e => e.RefType == DebtRefType.PurchaseInvoice && e.RefId == pn2.Id);
        Assert.NotNull(pn2LedgerEntry.Items);
        DebtLedgerInvoiceItemDto pn2LedgerItem = Assert.Single(pn2LedgerEntry.Items);
        Assert.Equal(product.Name, pn2LedgerItem.ProductName);
        Assert.Equal(10m, pn2LedgerItem.Quantity);
        Assert.Equal(120_000m, pn2LedgerItem.UnitPrice);
        Assert.Equal(1_200_000m, pn2LedgerItem.TotalLineAmount);

        DebtLedgerEntryDto purchaseReturnEntry = Assert.Single(payLedger.Entries, e => e.RefType == DebtRefType.PurchaseReturn);
        Assert.NotNull(purchaseReturnEntry.Items);
        Assert.Equal(4m, Assert.Single(purchaseReturnEntry.Items).Quantity);

        // Kiểm tra Export Excel Tổng hợp công nợ & Bảng đối chiếu công nợ khách hàng
        byte[] debtSummaryXlsx = await adminClient.GetByteArrayAsync(
            $"/api/reports/debt/export?debtType=Receivable&fromDate={fromQs}&toDate={toQs}&search={Uri.EscapeDataString(customer.Code)}");
        using (XLWorkbook wb = new(new MemoryStream(debtSummaryXlsx)))
        {
            IXLWorksheet ws = wb.Worksheet("TongHopCongNo");
            Assert.Equal("BÁO CÁO TỔNG HỢP CÔNG NỢ PHẢI THU KHÁCH HÀNG", ws.Cell(1, 1).GetString());
            Assert.Equal(customer.Code, ws.Cell(5, 2).GetString());
            Assert.Equal(500_000m, ws.Cell(5, 9).GetValue<decimal>());
        }

        byte[] recStatementXlsx = await adminClient.GetByteArrayAsync(
            $"/api/reports/debt/ledger/{customer.Id}/export?debtType=Receivable&fromDate={fromQs}&toDate={toQs}");
        using (XLWorkbook wb = new(new MemoryStream(recStatementXlsx)))
        {
            IXLWorksheet ws = wb.Worksheet("DoiChieuCongNo");
            Assert.Equal("BẢNG ĐỐI CHIẾU CÔNG NỢ PHẢI THU KHÁCH HÀNG", ws.Cell(1, 1).GetString());
            Assert.Equal("STT", ws.Cell(6, 1).GetString());
            Assert.Equal("Mã hàng", ws.Cell(6, 4).GetString());
            Assert.Equal("Quy cách", ws.Cell(6, 6).GetString());
            Assert.Equal("Chủng loại", ws.Cell(6, 7).GetString());
            Assert.Equal("Ghi chú", ws.Cell(6, 13).GetString());
            Assert.Equal("Nợ đầu kỳ", ws.Cell(7, 5).GetString());
            Assert.Contains(ws.CellsUsed(), c => c.GetString().Contains(product.Name, StringComparison.Ordinal));
            Assert.Contains(ws.CellsUsed(), c => c.GetString().Contains(product.Sku, StringComparison.Ordinal));
            Assert.Contains(ws.CellsUsed(), c => c.GetString().Contains("Phi 42", StringComparison.Ordinal));
            Assert.Contains(ws.CellsUsed(), c => c.GetString().Contains("Mã màu 597", StringComparison.Ordinal));
            bool hasSignature = ws.CellsUsed().Any(c => c.GetString().Contains("ĐẠI DIỆN ĐƠN VỊ", StringComparison.Ordinal));
            Assert.True(hasSignature);
        }

        // === KIỂM THỬ BÁO CÁO XUẤT - NHẬP - TỒN & THẺ KHO (ADMIN) ===
        InventorySummaryReportResponse? xntAdmin = await adminClient.GetFromJsonAsync<InventorySummaryReportResponse>(
            $"/api/reports/inventory/summary?fromDate={fromQs}&toDate={toQs}&categoryId={category.Id}&productId={product.Id}",
            WebJsonOptions);
        Assert.NotNull(xntAdmin);
        Assert.True(xntAdmin.IsReconciled);
        InventorySummaryRowDto xntRow = Assert.Single(xntAdmin.Items);
        Assert.Equal(6m, xntRow.OpeningQty);
        Assert.Equal(600_000m, xntRow.OpeningValue);
        Assert.Equal(17m, xntRow.InQty);
        Assert.Equal(2_425_000m, xntRow.InValue);
        Assert.Equal(15m, xntRow.OutQty);
        Assert.Equal(2_155_000m, xntRow.OutValue);
        Assert.Equal(8m, xntRow.ClosingQty);
        Assert.Equal(870_000m, xntRow.ClosingValue);

        ProductStockCardResponse? stockCardAdmin = await adminClient.GetFromJsonAsync<ProductStockCardResponse>(
            $"/api/reports/inventory/stock-card/{product.Id}?fromDate={fromQs}&toDate={toQs}",
            WebJsonOptions);
        Assert.NotNull(stockCardAdmin);
        Assert.True(stockCardAdmin.IsReconciled);
        Assert.Equal(xntRow.OpeningQty, stockCardAdmin.OpeningQty);
        Assert.Equal(xntRow.OpeningValue, stockCardAdmin.OpeningValue);
        Assert.Equal(xntRow.InQty, stockCardAdmin.InQty);
        Assert.Equal(xntRow.InValue, stockCardAdmin.InValue);
        Assert.Equal(xntRow.OutQty, stockCardAdmin.OutQty);
        Assert.Equal(xntRow.OutValue, stockCardAdmin.OutValue);
        Assert.Equal(xntRow.ClosingQty, stockCardAdmin.ClosingQty);
        Assert.Equal(xntRow.ClosingValue, stockCardAdmin.ClosingValue);
        Assert.Equal(8m, stockCardAdmin.Entries[^1].BalanceQtyAfter);
        Assert.Contains(stockCardAdmin.Entries, e => e.RefCode == $"HUY-{pnCancel.Code}" && e.RefType == InventoryRefType.CancelPurchase);

        // Kiểm tra Export Excel XNT (Admin: có 2 tầng Số lượng & Giá trị) & Thẻ kho
        byte[] xntAdminXlsx = await adminClient.GetByteArrayAsync(
            $"/api/reports/inventory/export?fromDate={fromQs}&toDate={toQs}&productId={product.Id}");
        using (XLWorkbook wb = new(new MemoryStream(xntAdminXlsx)))
        {
            IXLWorksheet ws = wb.Worksheet("XuatNhapTon");
            Assert.Equal("Tồn đầu kỳ", ws.Cell(4, 6).GetString());
            Assert.Equal("Số lượng", ws.Cell(5, 6).GetString());
            Assert.Equal("Giá trị (VND)", ws.Cell(5, 7).GetString());
            Assert.Equal("Giá vốn MAC hiện tại", ws.Cell(4, 14).GetString());
            Assert.Equal(8m, ws.Cell(6, 12).GetValue<decimal>());
            Assert.Equal(870_000m, ws.Cell(6, 13).GetValue<decimal>());
        }

        byte[] cardAdminXlsx = await adminClient.GetByteArrayAsync(
            $"/api/reports/inventory/stock-card/{product.Id}/export?fromDate={fromQs}&toDate={toQs}");
        using (XLWorkbook wb = new(new MemoryStream(cardAdminXlsx)))
        {
            IXLWorksheet ws = wb.Worksheet("TheKho");
            List<string> headers = Enumerable.Range(1, 10).Select(c => ws.Cell(4, c).GetString()).ToList();
            Assert.Contains("Đơn giá vốn", headers);
            Assert.Contains("Biến động giá trị", headers);
            Assert.Contains("Giá vốn MAC sau GD", headers);
        }

        // === KIỂM THỬ RBAC FIELD-STRIPPING VỚI SALESSTAFF ===
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;
        string salesUser = $"rpt_sales_{tag.ToLowerInvariant()}";
        HttpResponseMessage createSalesResp = await adminClient.PostAsJsonAsync("/api/users",
            new CreateUserRequest(salesUser, "Staff@123", "NV Bán Hàng", null, null, salesRoleId, true),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.Created, createSalesResp.StatusCode);

        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUser, "Staff@123");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        string salesXntJson = await salesClient.GetStringAsync(
            $"/api/reports/inventory/summary?fromDate={fromQs}&toDate={toQs}&productId={product.Id}");
        Assert.DoesNotContain("openingValue", salesXntJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("inValue", salesXntJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("outValue", salesXntJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("closingValue", salesXntJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("currentAvgCost", salesXntJson, StringComparison.OrdinalIgnoreCase);

        string salesCardJson = await salesClient.GetStringAsync(
            $"/api/reports/inventory/stock-card/{product.Id}?fromDate={fromQs}&toDate={toQs}");
        Assert.DoesNotContain("openingValue", salesCardJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("closingValue", salesCardJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unitCost", salesCardJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("totalCostChange", salesCardJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("avgCostAfter", salesCardJson, StringComparison.OrdinalIgnoreCase);

        byte[] salesXntXlsx = await salesClient.GetByteArrayAsync(
            $"/api/reports/inventory/export?fromDate={fromQs}&toDate={toQs}&productId={product.Id}");
        using (XLWorkbook wb = new(new MemoryStream(salesXntXlsx)))
        {
            IXLWorksheet ws = wb.Worksheet("XuatNhapTon");
            List<string> usedTexts = ws.CellsUsed().Select(c => c.GetString()).ToList();
            Assert.Contains("Tồn đầu kỳ (SL)", usedTexts);
            Assert.DoesNotContain("Giá trị (VND)", usedTexts);
            Assert.DoesNotContain("Giá vốn MAC hiện tại", usedTexts);
        }

        byte[] salesCardXlsx = await salesClient.GetByteArrayAsync(
            $"/api/reports/inventory/stock-card/{product.Id}/export?fromDate={fromQs}&toDate={toQs}");
        using (XLWorkbook wb = new(new MemoryStream(salesCardXlsx)))
        {
            IXLWorksheet ws = wb.Worksheet("TheKho");
            List<string> usedTexts = ws.CellsUsed().Select(c => c.GetString()).ToList();
            Assert.DoesNotContain("Đơn giá vốn", usedTexts);
            Assert.DoesNotContain("Biến động giá trị", usedTexts);
            Assert.DoesNotContain("Giá vốn MAC sau GD", usedTexts);
        }
    }

    [Fact]
    public async Task SetOpeningStock_CostOnlyAndBackdatedUpdates_PreserveXntSummaryStockCardAndMacReplay()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset dOpen1 = new(2026, 8, 1, 9, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset dOpen2 = new(2026, 8, 2, 9, 0, 0, TimeSpan.FromHours(7));

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto sup = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC ĐK Cost {tag}", PartnerType.Supplier, $"0961{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"OPN-{tag}", null, $"Hàng tồn đầu kỳ {tag}", null, unitId, 200_000m, 1m, null, null, 0m, 0m));

        // 1. Nhập tồn đầu kỳ lần 1: 10 @ 100.000
        await PostJsonAsync<ProductSummaryDto>(adminClient, $"/api/products/{prod.Id}/opening-balance",
            new SetOpeningStockRequest(10m, 100_000m, dOpen1, "Lần 1"));

        // 2. Điều chỉnh lại chỉ đơn giá đầu kỳ (cost-only change): giữ nguyên SL = 10, giá = 120.000
        ProductSummaryDto updatedOpening = await PostJsonAsync<ProductSummaryDto>(adminClient, $"/api/products/{prod.Id}/opening-balance",
            new SetOpeningStockRequest(10m, 120_000m, dOpen2, "Cập nhật giá đầu kỳ"));

        Assert.Equal(10m, updatedOpening.CurrentStock);
        Assert.Equal(120_000m, updatedOpening.CurrentAvgCost);

        // Kiểm tra XNT & Thẻ kho cho thấy tồn cuối đúng 10 @ 120.000 = 1.200.000 và chỉ còn 1 dòng Adjustment hợp lệ
        string fromQs = Uri.EscapeDataString(dOpen1.AddHours(-1).ToString("O"));
        string toQs = Uri.EscapeDataString(dOpen2.AddDays(5).ToString("O"));
        InventorySummaryReportResponse? xnt = await adminClient.GetFromJsonAsync<InventorySummaryReportResponse>(
            $"/api/reports/inventory/summary?fromDate={fromQs}&toDate={toQs}&productId={prod.Id}", WebJsonOptions);
        Assert.NotNull(xnt);
        Assert.True(xnt.IsReconciled);
        InventorySummaryRowDto row = Assert.Single(xnt.Items);
        Assert.Equal(10m, row.InQty);
        Assert.Equal(1_200_000m, row.InValue);
        Assert.Equal(10m, row.ClosingQty);
        Assert.Equal(1_200_000m, row.ClosingValue);

        ProductStockCardResponse? card = await adminClient.GetFromJsonAsync<ProductStockCardResponse>(
            $"/api/reports/inventory/stock-card/{prod.Id}?fromDate={fromQs}&toDate={toQs}", WebJsonOptions);
        Assert.NotNull(card);
        Assert.True(card.IsReconciled);
        Assert.Single(card.Entries);
        Assert.Equal(1_200_000m, card.ClosingValue);

        // 3. Nhập thêm lô mới sau ngày đầu kỳ (+10 @ 80.000 -> 20 @ 100.000) để kiểm chứng MAC replay khớp 100%
        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup.Id, dOpen2.AddDays(1), 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 80_000m, 0m)]));

        ProductSummaryDto? afterPurchase = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prod.Id}", WebJsonOptions);
        Assert.Equal(20m, afterPurchase!.CurrentStock);
        Assert.Equal(100_000m, afterPurchase.CurrentAvgCost);
    }

    [Fact]
    public async Task ReportsPerformance_100kLedgerRows_ExecutesUnder2Seconds_WithIndexScan()
    {
        string benchTag = $"BENCH_{Guid.NewGuid():N}"[..16];
        List<Guid> productIds = [];
        List<Guid> partnerIds = [];
        Guid categoryId = Guid.Empty;

        DateTimeOffset yearStart = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset yearEnd = new(2025, 12, 31, 23, 59, 59, TimeSpan.Zero);

        try
        {
            // 1. Khởi tạo 50 sản phẩm và 50 đối tác cho tập dữ liệu 1 năm giả lập
            using (IServiceScope seedScope = factory.Services.CreateScope())
            {
                AccountingDbContext db = seedScope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                Guid unitId = await db.Units.Select(u => u.Id).FirstAsync();

                Category benchCat = new()
                {
                    Name = $"Benchmark Category {benchTag}",
                    NormalizedName = VietnameseTextNormalizer.Normalize($"Benchmark Category {benchTag}"),
                    CreatedBy = benchTag
                };
                await db.Categories.AddAsync(benchCat);
                categoryId = benchCat.Id;

                List<Product> products = new(50);
                for (int i = 0; i < 50; i++)
                {
                    Product prod = new()
                    {
                        Sku = $"{benchTag}-SP-{i:D3}",
                        Barcode = null,
                        Name = $"Vật tư Benchmark {i:D3} {benchTag}",
                        NormalizedName = VietnameseTextNormalizer.Normalize($"Vật tư Benchmark {i:D3} {benchTag}"),
                        CategoryId = categoryId,
                        UnitId = unitId,
                        DefaultSalePrice = 150_000m,
                        CurrentAvgCost = 100_000m,
                        CurrentStock = 100m,
                        MinStock = 5m,
                        CreatedBy = benchTag
                    };
                    products.Add(prod);
                    productIds.Add(prod.Id);
                }

                List<Partner> partners = new(50);
                for (int i = 0; i < 50; i++)
                {
                    Partner partner = new()
                    {
                        Code = $"{benchTag}-DT-{i:D3}",
                        Name = $"Đối tác Benchmark {i:D3} {benchTag}",
                        NormalizedName = VietnameseTextNormalizer.Normalize($"Đối tác Benchmark {i:D3} {benchTag}"),
                        PartnerType = PartnerType.Both,
                        Phone = $"0900{i:D6}",
                        CreatedBy = benchTag
                    };
                    partners.Add(partner);
                    partnerIds.Add(partner.Id);
                }

                await db.Products.AddRangeAsync(products);
                await db.Partners.AddRangeAsync(partners);
                await db.SaveChangesAsync();
            }

            // 2. Bulk COPY 100.000 dòng InventoryTransactions & 100.000 dòng DebtTransactions trải đều 365 ngày
            await using (NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString))
            {
                await conn.OpenAsync();

                await using (NpgsqlBinaryImporter invImporter = await conn.BeginBinaryImportAsync(
                    """COPY "InventoryTransactions" ("Id", "ProductId", "TransactionDate", "RefType", "RefId", "RefCode", "QtyChange", "UnitCost", "TotalCostChange", "BalanceQtyAfter", "AvgCostAfter", "Notes", "IsVoided", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < 100_000; i++)
                    {
                        Guid prodId = productIds[i % productIds.Count];
                        DateTimeOffset txDate = yearStart.AddMinutes(i * 5.2);
                        bool isPurchase = i % 3 == 0;
                        decimal qtyChange = isPurchase ? 10m : -4m;
                        decimal unitCost = 100_000m;
                        decimal totalCostChange = qtyChange * unitCost;

                        await invImporter.StartRowAsync();
                        await invImporter.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await invImporter.WriteAsync(prodId, NpgsqlDbType.Uuid);
                        await invImporter.WriteAsync(txDate, NpgsqlDbType.TimestampTz);
                        await invImporter.WriteAsync(isPurchase ? "Purchase" : "Sale", NpgsqlDbType.Varchar);
                        await invImporter.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await invImporter.WriteAsync(
                            string.Create(CultureInfo.InvariantCulture, $"{(isPurchase ? "PN" : "HD")}-BM-{i:D6}"),
                            NpgsqlDbType.Varchar);
                        await invImporter.WriteAsync(qtyChange, NpgsqlDbType.Numeric);
                        await invImporter.WriteAsync(unitCost, NpgsqlDbType.Numeric);
                        await invImporter.WriteAsync(totalCostChange, NpgsqlDbType.Numeric);
                        await invImporter.WriteAsync(100m, NpgsqlDbType.Numeric);
                        await invImporter.WriteAsync(unitCost, NpgsqlDbType.Numeric);
                        await invImporter.WriteNullAsync();
                        await invImporter.WriteAsync(false, NpgsqlDbType.Boolean);
                        await invImporter.WriteAsync(txDate, NpgsqlDbType.TimestampTz);
                        await invImporter.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }

                    await invImporter.CompleteAsync();
                }

                await using (NpgsqlBinaryImporter debtImporter = await conn.BeginBinaryImportAsync(
                    """COPY "DebtTransactions" ("Id", "PartnerId", "DebtType", "TransactionDate", "RefType", "RefId", "RefCode", "AmountChange", "BalanceAfter", "Notes", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)"""))
                {
                    for (int i = 0; i < 100_000; i++)
                    {
                        Guid partnerId = partnerIds[i % partnerIds.Count];
                        DateTimeOffset txDate = yearStart.AddMinutes(i * 5.2);
                        bool isReceivable = i % 2 == 0;
                        bool isIncrease = i % 4 < 2;
                        decimal amountChange = isIncrease ? 250_000m : -100_000m;

                        await debtImporter.StartRowAsync();
                        await debtImporter.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await debtImporter.WriteAsync(partnerId, NpgsqlDbType.Uuid);
                        await debtImporter.WriteAsync(isReceivable ? "Receivable" : "Payable", NpgsqlDbType.Varchar);
                        await debtImporter.WriteAsync(txDate, NpgsqlDbType.TimestampTz);
                        await debtImporter.WriteAsync(
                            isIncrease ? (isReceivable ? "SalesInvoice" : "PurchaseInvoice") : "CashVoucher",
                            NpgsqlDbType.Varchar);
                        await debtImporter.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid);
                        await debtImporter.WriteAsync(
                            string.Create(CultureInfo.InvariantCulture, $"CN-BM-{i:D6}"),
                            NpgsqlDbType.Varchar);
                        await debtImporter.WriteAsync(amountChange, NpgsqlDbType.Numeric);
                        await debtImporter.WriteAsync(500_000m, NpgsqlDbType.Numeric);
                        await debtImporter.WriteNullAsync();
                        await debtImporter.WriteAsync(txDate, NpgsqlDbType.TimestampTz);
                        await debtImporter.WriteAsync(benchTag, NpgsqlDbType.Varchar);
                    }

                    await debtImporter.CompleteAsync();
                }

                // Cập nhật thống kê PostgreSQL để Planner sử dụng composite indexes chính xác
                await using (NpgsqlCommand analyzeCmd = new(
                    """ANALYZE "InventoryTransactions"; ANALYZE "DebtTransactions"; ANALYZE "Products"; ANALYZE "Partners";""",
                    conn))
                {
                    await analyzeCmd.ExecuteNonQueryAsync();
                }

                // 3. Kiểm tra EXPLAIN ANALYZE sử dụng Index Scan trên các composite indexes
                List<string> debtLedgerPlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
                    SELECT d."Id", d."TransactionDate", d."RefType", d."RefId", d."RefCode", d."AmountChange",
                           SUM(d."AmountChange") OVER (ORDER BY d."TransactionDate", d."CreatedAt", d."Id" ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)
                    FROM "DebtTransactions" d
                    WHERE d."PartnerId" = @PartnerId
                      AND d."DebtType" = 'Receivable'
                      AND d."TransactionDate" >= @FromUtc
                      AND d."TransactionDate" <= @ToUtc
                    ORDER BY d."TransactionDate", d."CreatedAt", d."Id";
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("PartnerId", partnerIds[0]);
                        cmd.Parameters.AddWithValue("FromUtc", yearStart.AddMonths(1));
                        cmd.Parameters.AddWithValue("ToUtc", yearEnd);
                    });

                List<string> stockCardPlan = await RunExplainAnalyzeAsync(
                    conn,
                    """
                    EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
                    SELECT t."Id", t."TransactionDate", t."RefType", t."RefId", t."RefCode", t."QtyChange",
                           SUM(t."QtyChange") OVER (ORDER BY t."TransactionDate", t."CreatedAt", t."Id" ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)
                    FROM "InventoryTransactions" t
                    WHERE t."ProductId" = @ProductId
                      AND t."IsVoided" = false
                      AND t."TransactionDate" >= @FromUtc
                      AND t."TransactionDate" <= @ToUtc
                    ORDER BY t."TransactionDate", t."CreatedAt", t."Id";
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("ProductId", productIds[0]);
                        cmd.Parameters.AddWithValue("FromUtc", yearStart.AddMonths(1));
                        cmd.Parameters.AddWithValue("ToUtc", yearEnd);
                    });

                output.WriteLine("=== EXPLAIN ANALYZE Debt Ledger (100k rows) ===");
                output.WriteLine(string.Join(Environment.NewLine, debtLedgerPlan));
                output.WriteLine("=== EXPLAIN ANALYZE Stock Card (100k rows) ===");
                output.WriteLine(string.Join(Environment.NewLine, stockCardPlan));

                Assert.Contains(debtLedgerPlan, line => line.Contains("Index", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(stockCardPlan, line => line.Contains("Index", StringComparison.OrdinalIgnoreCase));
            }

            // 4. Đo tốc độ thực tế qua HTTP API (full stack: Auth + Controller + Dapper SQL + JSON)
            using HttpClient client = factory.CreateClient();
            AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

            DateTimeOffset reportFrom = yearStart.AddMonths(11);
            string fromQs = Uri.EscapeDataString(reportFrom.ToString("O", CultureInfo.InvariantCulture));
            string toQs = Uri.EscapeDataString(yearEnd.ToString("O", CultureInfo.InvariantCulture));

            // Warm-up connection pool & JIT
            _ = await client.GetFromJsonAsync<DebtSummaryReportResponse>(
                $"/api/reports/debt/summary?debtType=Receivable&fromDate={fromQs}&toDate={toQs}&search={benchTag}",
                WebJsonOptions);

            Stopwatch debtSummarySw = Stopwatch.StartNew();
            DebtSummaryReportResponse? debtSummary = await client.GetFromJsonAsync<DebtSummaryReportResponse>(
                $"/api/reports/debt/summary?debtType=Receivable&fromDate={fromQs}&toDate={toQs}&search={benchTag}",
                WebJsonOptions);
            debtSummarySw.Stop();

            Stopwatch debtLedgerSw = Stopwatch.StartNew();
            PartnerDebtLedgerResponse? debtLedger = await client.GetFromJsonAsync<PartnerDebtLedgerResponse>(
                $"/api/reports/debt/ledger/{partnerIds[0]}?debtType=Receivable&fromDate={fromQs}&toDate={toQs}",
                WebJsonOptions);
            debtLedgerSw.Stop();

            Stopwatch invSummarySw = Stopwatch.StartNew();
            InventorySummaryReportResponse? invSummary = await client.GetFromJsonAsync<InventorySummaryReportResponse>(
                $"/api/reports/inventory/summary?fromDate={fromQs}&toDate={toQs}&categoryId={categoryId}",
                WebJsonOptions);
            invSummarySw.Stop();

            Stopwatch stockCardSw = Stopwatch.StartNew();
            ProductStockCardResponse? stockCard = await client.GetFromJsonAsync<ProductStockCardResponse>(
                $"/api/reports/inventory/stock-card/{productIds[0]}?fromDate={fromQs}&toDate={toQs}",
                WebJsonOptions);
            stockCardSw.Stop();

            output.WriteLine($"Benchmark 100k rows -> DebtSummary: {debtSummarySw.ElapsedMilliseconds}ms, DebtLedger: {debtLedgerSw.ElapsedMilliseconds}ms, InvSummary: {invSummarySw.ElapsedMilliseconds}ms, StockCard: {stockCardSw.ElapsedMilliseconds}ms");

            Assert.NotNull(debtSummary);
            Assert.True(debtSummary.IsReconciled);
            Assert.Equal(50, debtSummary.Items.Count);
            Assert.NotNull(debtLedger);
            Assert.True(debtLedger.IsReconciled);
            Assert.NotEmpty(debtLedger.Entries);
            Assert.NotNull(invSummary);
            Assert.True(invSummary.IsReconciled);
            Assert.Equal(50, invSummary.Items.Count);
            Assert.NotNull(stockCard);
            Assert.True(stockCard.IsReconciled);
            Assert.NotEmpty(stockCard.Entries);

            Assert.True(debtSummarySw.ElapsedMilliseconds < 2000, $"DebtSummary took {debtSummarySw.ElapsedMilliseconds}ms (>= 2000ms).");
            Assert.True(debtLedgerSw.ElapsedMilliseconds < 2000, $"DebtLedger took {debtLedgerSw.ElapsedMilliseconds}ms (>= 2000ms).");
            Assert.True(invSummarySw.ElapsedMilliseconds < 2000, $"InvSummary took {invSummarySw.ElapsedMilliseconds}ms (>= 2000ms).");
            Assert.True(stockCardSw.ElapsedMilliseconds < 2000, $"StockCard took {stockCardSw.ElapsedMilliseconds}ms (>= 2000ms).");
        }
        finally
        {
            await using NpgsqlConnection cleanupConn = new(FinDeskWebApplicationFactory.TestConnectionString);
            await cleanupConn.OpenAsync();
            await using NpgsqlCommand cleanupCmd = new(
                """
                DELETE FROM "InventoryTransactions" WHERE "CreatedBy" = @Tag;
                DELETE FROM "DebtTransactions" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Products" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Partners" WHERE "CreatedBy" = @Tag;
                DELETE FROM "Categories" WHERE "CreatedBy" = @Tag;
                """,
                cleanupConn);
            cleanupCmd.Parameters.AddWithValue("Tag", benchTag);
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
