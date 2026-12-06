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
using Accounting.Domain.Enums;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class DocumentHardDeleteTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task DeleteCompletedAndCancelledDocuments_ReversesLedgers_RecalculatesMacAndDebt_AndAudits()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset baseDate = DateTimeOffset.UtcNow.AddDays(-5);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Xóa Chứng Từ {tag}", PartnerType.Supplier, $"0921{tag}", null, null, null, null, 0m, 0m));
        PartnerDto customer = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"KH Xóa Chứng Từ {tag}", PartnerType.Customer, $"0922{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"DEL-{tag}", null, $"Vật tư xóa {tag}", null, unitId, 200_000m, 0m, null, null, 0m, 0m));

        // 1. Nhập hàng #1: SL 10, giá 100k (MAC = 100k, trả ngay 400k -> tạo PC gắn trực tiếp, NCC còn nợ 600k)
        PurchaseInvoiceDetailDto pn1 = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, baseDate, 0m, 0m, 400_000m, PaymentMethod.Cash, "PN 1",
                [new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 100_000m, 0m)]));
        Assert.Single(pn1.PaymentVouchers);
        Guid pn1PaymentVoucherId = pn1.PaymentVouchers[0].Id;

        // 2. Bán hàng #1: SL 4 (xuất theo MAC = 100k, trả ngay 300k -> tạo PT gắn trực tiếp, KH nợ 500k)
        SalesInvoiceDetailDto hd1 = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, baseDate.AddHours(2), null, null, null, 0m, 300_000m, PaymentMethod.Cash, "HD 1",
                [new SaveSalesInvoiceItemRequest(prod.Id, 4m, 200_000m, 0m)]));
        Assert.Single(hd1.PaymentVouchers);
        Guid hd1ReceiptVoucherId = hd1.PaymentVouchers[0].Id;

        // 3. Nhập hàng #2: SL 6, giá 200k (lúc này tồn trước nhập #2 là 6 @ 100k -> MAC mới = (6*100k + 6*200k)/12 = 150k; tổng tồn = 12)
        PurchaseInvoiceDetailDto pn2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, baseDate.AddHours(4), 0m, 0m, 0m, PaymentMethod.Cash, "PN 2",
                [new SavePurchaseInvoiceItemRequest(prod.Id, 6m, 200_000m, 0m)]));

        // 4. Bán hàng #2: SL 2 (giá vốn MAC lúc này = 150k, ghi nợ KH 400k -> tổng nợ KH = 500k + 400k = 900k)
        SalesInvoiceDetailDto hd2 = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, baseDate.AddHours(6), null, null, null, 0m, 0m, PaymentMethod.Cash, "HD 2",
                [new SaveSalesInvoiceItemRequest(prod.Id, 2m, 200_000m, 0m)]));
        Assert.Equal(150_000m, hd2.Items[0].UnitCostSnapshot);

        // 5. Lập Phiếu thu Sổ quỹ phân bổ vào HD 2 (250k) & Phiếu trả hàng bán từ HD 2 (trả 1 cái, hoàn 100k)
        CashVoucherDto allocReceipt = await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt, VoucherCategory.CustomerDebtCollection, customer.Id,
                250_000m, PaymentMethod.Cash, baseDate.AddHours(7), $"Thu nợ HD2 {tag}",
                AutoAllocateFifo: false,
                InvoiceAllocations: [new CashVoucherInvoiceAllocationInput(hd2.Id, 250_000m)]));

        SalesReturnDetailDto sr = await PostJsonAsync<SalesReturnDetailDto>(adminClient, "/api/sales-returns",
            new CreateSalesReturnRequest(
                customer.Id, hd2.Id, baseDate.AddHours(8), 100_000m, PaymentMethod.Cash, "Khách trả 1",
                [new CreateSalesReturnItemRequest(prod.Id, null, 1m, null)]));
        Assert.Single(sr.RefundVouchers);
        Guid srRefundVoucherId = sr.RefundVouchers[0].Id;

        // 6. Lập Phiếu trả hàng nhập từ PN 2 (trả 1 cái giá 200k, NCC hoàn 50k)
        PurchaseReturnDetailDto pr = await PostJsonAsync<PurchaseReturnDetailDto>(adminClient, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                supplier.Id, pn2.Id, baseDate.AddHours(9), 50_000m, PaymentMethod.BankTransfer, "Trả NCC 1",
                [new CreatePurchaseReturnItemRequest(prod.Id, null, 1m, null, null)]));
        Assert.Single(pr.RefundVouchers);
        Guid prRefundVoucherId = pr.RefundVouchers[0].Id;

        // Ràng buộc phụ thuộc: Không cho xóa HD 2 khi còn SalesReturn & CashVoucherAllocation; không cho xóa PN 2 khi còn PurchaseReturn
        HttpResponseMessage blockedHd2ByReturn = await adminClient.DeleteAsync($"/api/sales-invoices/{hd2.Id}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedHd2ByReturn.StatusCode);

        HttpResponseMessage blockedPn2ByReturn = await adminClient.DeleteAsync($"/api/purchase-invoices/{pn2.Id}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedPn2ByReturn.StatusCode);

        // Không cho xóa PN 1 vì sau đó còn HD 1 xuất kho -> xóa PN 1 sẽ khiến tồn kho âm tại HD 1
        HttpResponseMessage blockedPn1NegStock = await adminClient.DeleteAsync($"/api/purchase-invoices/{pn1.Id}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedPn1NegStock.StatusCode);
        Assert.Contains("INSUFFICIENT_STOCK_ON_REPLAY", await blockedPn1NegStock.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Xóa Phiếu trả hàng bán (tự xóa luôn PC hoàn tiền srRefundVoucherId, trừ lại tồn +1->0, khôi phục công nợ KH)
        HttpResponseMessage delSrResp = await adminClient.DeleteAsync($"/api/sales-returns/{sr.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delSrResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/sales-returns/{sr.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/cash-vouchers/{srRefundVoucherId}")).StatusCode);

        // Vẫn chặn xóa HD 2 do còn phiếu thu phân bổ allocReceipt
        HttpResponseMessage blockedHd2ByAlloc = await adminClient.DeleteAsync($"/api/sales-invoices/{hd2.Id}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedHd2ByAlloc.StatusCode);
        Assert.Contains("SALES_HAS_ALLOCATED_VOUCHERS", await blockedHd2ByAlloc.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Xóa phiếu thu allocReceipt -> PaidAmount của HD 2 về 0, công nợ KH tăng lại 250k (= 900k)
        HttpResponseMessage delAllocResp = await adminClient.DeleteAsync($"/api/cash-vouchers/{allocReceipt.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delAllocResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/cash-vouchers/{allocReceipt.Id}")).StatusCode);
        SalesInvoiceDetailDto? hd2AfterDelAlloc = await adminClient.GetFromJsonAsync<SalesInvoiceDetailDto>($"/api/sales-invoices/{hd2.Id}", WebJsonOptions);
        Assert.Equal(0m, hd2AfterDelAlloc!.PaidAmount);
        PartnerDto? custAfterDelAlloc = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(900_000m, custAfterDelAlloc!.CurrentReceivable);

        // Xóa Phiếu trả hàng nhập pr -> tự xóa PT hoàn tiền prRefundVoucherId, cộng lại tồn +1, khôi phục công nợ NCC về 1.800k
        HttpResponseMessage delPrResp = await adminClient.DeleteAsync($"/api/purchase-returns/{pr.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delPrResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/purchase-returns/{pr.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/cash-vouchers/{prRefundVoucherId}")).StatusCode);
        PartnerDto? supAfterDelPr = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{supplier.Id}", WebJsonOptions);
        Assert.Equal(1_800_000m, supAfterDelPr!.CurrentPayable); // PN1 nợ 600k + PN2 nợ 1.200k = 1.800k

        // Bây giờ xóa HD 1 (Completed) -> tự xóa PT gắn trực tiếp hd1ReceiptVoucherId, tồn trước PN2 trở lại 10 @ 100k!
        // => MAC sau PN2 (nhập 6 @ 200k) phải tính lại từ 150k thành (10*100k + 6*200k) / 16 = 137.500 đ!
        // => Giá vốn xuất của HD 2 tự động cập nhật thành 137.500 đ!
        HttpResponseMessage delHd1Resp = await adminClient.DeleteAsync($"/api/sales-invoices/{hd1.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delHd1Resp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/sales-invoices/{hd1.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/cash-vouchers/{hd1ReceiptVoucherId}")).StatusCode);

        ProductSummaryDto? prodAfterDelHd1 = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prod.Id}", WebJsonOptions);
        Assert.Equal(14m, prodAfterDelHd1!.CurrentStock); // 10 + 6 - 2 = 14
        Assert.Equal(137_500m, prodAfterDelHd1.CurrentAvgCost);

        SalesInvoiceDetailDto? hd2Recalculated = await adminClient.GetFromJsonAsync<SalesInvoiceDetailDto>($"/api/sales-invoices/{hd2.Id}", WebJsonOptions);
        Assert.Equal(137_500m, hd2Recalculated!.Items[0].UnitCostSnapshot);

        PartnerDto? custAfterDelHd1 = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(400_000m, custAfterDelHd1!.CurrentReceivable); // Chỉ còn HD2 = 400k

        PartnerDebtLedgerResponse? custLedger = await adminClient.GetFromJsonAsync<PartnerDebtLedgerResponse>(
            $"/api/reports/debt/ledger/{customer.Id}?debtType=Receivable&fromDate={Uri.EscapeDataString(baseDate.AddDays(-1).ToString("O"))}&toDate={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("O"))}",
            WebJsonOptions);
        Assert.NotNull(custLedger);
        Assert.True(custLedger.IsReconciled);
        Assert.Single(custLedger.Entries);
        Assert.Equal(400_000m, custLedger.ClosingDebt);

        // Hủy HD 2 rồi Xóa cứng chứng từ Đã hủy -> công nợ KH về 0, tồn về 16
        await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, $"/api/sales-invoices/{hd2.Id}/cancel",
            new CancelSalesInvoiceRequest($"Hủy trước khi xóa {tag}"));
        HttpResponseMessage delCancelledHd2 = await adminClient.DeleteAsync($"/api/sales-invoices/{hd2.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delCancelledHd2.StatusCode);

        // Xóa PN 1 (hiện không còn hóa đơn bán nào phụ thuộc -> xóa thành công, tồn về 6 @ 200k, tự xóa PC gắn trực tiếp pn1PaymentVoucherId)
        HttpResponseMessage delPn1 = await adminClient.DeleteAsync($"/api/purchase-invoices/{pn1.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delPn1.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/cash-vouchers/{pn1PaymentVoucherId}")).StatusCode);

        ProductSummaryDto? prodAfterDelPn1 = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prod.Id}", WebJsonOptions);
        Assert.Equal(6m, prodAfterDelPn1!.CurrentStock);
        Assert.Equal(200_000m, prodAfterDelPn1.CurrentAvgCost);

        // Xóa PN 2 -> tồn về 0, công nợ NCC về 0, thẻ kho trống sạch
        HttpResponseMessage delPn2 = await adminClient.DeleteAsync($"/api/purchase-invoices/{pn2.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delPn2.StatusCode);

        ProductSummaryDto? prodFinal = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prod.Id}", WebJsonOptions);
        Assert.Equal(0m, prodFinal!.CurrentStock);
        Assert.Equal(0m, prodFinal.CurrentAvgCost);

        PartnerDto? supFinal = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{supplier.Id}", WebJsonOptions);
        Assert.Equal(0m, supFinal!.CurrentPayable);

        PartnerDto? custFinal = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(0m, custFinal!.CurrentReceivable);

        ProductStockCardResponse? stockCard = await adminClient.GetFromJsonAsync<ProductStockCardResponse>(
            $"/api/reports/inventory/stock-card/{prod.Id}?fromDate={Uri.EscapeDataString(baseDate.AddDays(-1).ToString("O"))}&toDate={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("O"))}",
            WebJsonOptions);
        Assert.NotNull(stockCard);
        Assert.Empty(stockCard.Entries);

        // Kiểm tra phiếu chi độc lập trên Sổ quỹ: tạo rồi hủy rồi xóa sạch
        CashVoucherDto opExpense = await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment, VoucherCategory.OperatingExpense, null,
                150_000m, PaymentMethod.Cash, baseDate.AddHours(10), $"Chi điện nước {tag}"));
        await PostJsonAsync<CashVoucherDto>(adminClient, $"/api/cash-vouchers/{opExpense.Id}/cancel",
            new CancelCashVoucherRequest("Nhập nhầm"));
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/cash-vouchers/{opExpense.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/cash-vouchers/{opExpense.Id}")).StatusCode);

        // Kiểm tra AuditLogs đã ghi nhận Action = "Delete"
        AuditLogListResponse? auditLogs = await adminClient.GetFromJsonAsync<AuditLogListResponse>(
            $"/api/audit-logs?action=Delete&entityId={hd1.Id}", WebJsonOptions);
        Assert.Contains(auditLogs!.Items, l => l.EntityId == hd1.Id.ToString() && l.Action == "Delete");
    }

    [Fact]
    public async Task DeleteDocuments_EnforcesPeriodLockAndRbac()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset octDate = new(2026, 10, 15, 10, 0, 0, TimeSpan.FromHours(7));
        DateOnly lockDate = new(2026, 10, 31);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;

        string salesUser = $"del_sales_{tag.ToLowerInvariant()}";
        await PostJsonAsync<UserDto>(adminClient, "/api/users",
            new CreateUserRequest(salesUser, "Staff@123", "NV Bán Xóa", null, null, salesRoleId, true));
        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUser, "Staff@123");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        PartnerDto sup = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC LockDel {tag}", PartnerType.Supplier, $"0923{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"KH LockDel {tag}", PartnerType.Customer, $"0924{tag}", null, null, null, null, 0m, 0m));
        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"LDEL-{tag}", null, $"SP LockDel {tag}", null, unitId, 120_000m, 0m, null, null, 0m, 0m));

        PurchaseInvoiceDetailDto pn = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(sup.Id, octDate, 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 80_000m, 0m)]));
        SalesInvoiceDetailDto hd = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(cust.Id, octDate.AddHours(1), null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(prod.Id, 3m, 120_000m, 0m)]));
        SalesInvoiceDetailDto hdOpenDraft = await PostJsonAsync<SalesInvoiceDetailDto>(salesClient, "/api/sales-invoices",
            new SaveSalesInvoiceRequest(cust.Id, new DateTimeOffset(2026, 11, 5, 10, 0, 0, TimeSpan.FromHours(7)), null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(prod.Id, 1m, 120_000m, 0m)]));
        CashVoucherDto receipt = await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Receipt, VoucherCategory.OtherIncome, null, 50_000m, PaymentMethod.Cash, octDate.AddHours(2), $"Thu LockDel {tag}"));
        CashVoucherDto payment = await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Payment, VoucherCategory.OperatingExpense, null, 30_000m, PaymentMethod.Cash, octDate.AddHours(2), $"Chi LockDel {tag}"));
        SalesReturnDetailDto sr = await PostJsonAsync<SalesReturnDetailDto>(adminClient, "/api/sales-returns",
            new CreateSalesReturnRequest(cust.Id, hd.Id, octDate.AddHours(3), 0m, PaymentMethod.Cash, null,
                [new CreateSalesReturnItemRequest(prod.Id, null, 1m, null)]));
        PurchaseReturnDetailDto pr = await PostJsonAsync<PurchaseReturnDetailDto>(adminClient, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(sup.Id, pn.Id, octDate.AddHours(4), 0m, PaymentMethod.Cash, null,
                [new CreatePurchaseReturnItemRequest(prod.Id, null, 1m, null, null)]));

        // RBAC: SalesStaff xóa được Draft nhưng bị 403 trên các chứng từ Completed
        Assert.Equal(HttpStatusCode.NoContent, (await salesClient.DeleteAsync($"/api/sales-invoices/{hdOpenDraft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.DeleteAsync($"/api/sales-invoices/{hd.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.DeleteAsync($"/api/purchase-invoices/{pn.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.DeleteAsync($"/api/cash-vouchers/{receipt.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.DeleteAsync($"/api/sales-returns/{sr.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.DeleteAsync($"/api/purchase-returns/{pr.Id}")).StatusCode);

        // Khóa sổ đến 31/10/2026 -> Admin cũng bị chặn PERIOD_LOCKED (422) khi xóa bất kỳ loại nào trong kỳ đã khóa
        await PostJsonAsync<PeriodLockDto>(adminClient, "/api/period-locks/lock", new CreatePeriodLockRequest(lockDate, $"Lock {tag}"));
        try
        {
            await AssertPeriodLockedAsync(adminClient.DeleteAsync($"/api/sales-invoices/{hd.Id}"));
            await AssertPeriodLockedAsync(adminClient.DeleteAsync($"/api/purchase-invoices/{pn.Id}"));
            await AssertPeriodLockedAsync(adminClient.DeleteAsync($"/api/cash-vouchers/{receipt.Id}"));
            await AssertPeriodLockedAsync(adminClient.DeleteAsync($"/api/cash-vouchers/{payment.Id}"));
            await AssertPeriodLockedAsync(adminClient.DeleteAsync($"/api/sales-returns/{sr.Id}"));
            await AssertPeriodLockedAsync(adminClient.DeleteAsync($"/api/purchase-returns/{pr.Id}"));
        }
        finally
        {
            await PostJsonAsync<PeriodLockDto>(adminClient, "/api/period-locks/unlock", new UnlockPeriodRequest($"Unlock {tag}"));
        }

        // Sau khi mở khóa sổ -> xóa sạch toàn bộ đúng thứ tự (trả hàng trước -> hóa đơn/phiếu sau)
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/sales-returns/{sr.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/purchase-returns/{pr.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/cash-vouchers/{receipt.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/cash-vouchers/{payment.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/sales-invoices/{hd.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/purchase-invoices/{pn.Id}")).StatusCode);
    }

    private static async Task AssertPeriodLockedAsync(Task<HttpResponseMessage> responseTask)
    {
        HttpResponseMessage resp = await responseTask;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        string body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("PERIOD_LOCKED", body, StringComparison.Ordinal);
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
