using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Features.Users;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class SalesConcurrencyAndReturnsTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task ConcurrentLanCheckout_TwoStationsBuyingLastUnit_OnlyOneSucceedsAndNoNegativeStockOrDeadlock()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        // Đảm bảo AllowNegativeStock = false
        await adminClient.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null),
            WebJsonOptions);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;

        string salesUsername = $"pos_staff_{tag.ToLowerInvariant()}";
        HttpResponseMessage createStaffResp = await adminClient.PostAsJsonAsync(
            "/api/users",
            new CreateUserRequest(salesUsername, "Staff@123", $"Thu Ngân {tag}", null, null, salesRoleId, true),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.Created, createStaffResp.StatusCode);

        using HttpClient staffClient = factory.CreateClient();
        AuthResponse staffAuth = await LoginAsync(staffClient, salesUsername, "Staff@123");
        staffClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffAuth.AccessToken);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto customer = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách Race {tag}", PartnerType.Customer, $"0955{tag}", null, null, null, null, 0m, 0m));

        // Sản phẩm chỉ còn đúng 1 đơn vị tồn kho
        ProductSummaryDto rareProduct = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"RACE-{tag}", null, $"Máy hàn đồng thời {tag}", null, unitId, 2_500_000m, 1m, null, null, 1m, 1_800_000m));

        DateTimeOffset now = DateTimeOffset.UtcNow;
        SaveSalesInvoiceRequest request1 = new(
            customer.Id,
            now,
            "Khách A",
            null,
            null,
            0m,
            2_500_000m,
            PaymentMethod.Cash,
            "Máy trạm 1",
            [new SaveSalesInvoiceItemRequest(rareProduct.Id, 1m, 2_500_000m, 0m)]);

        SaveSalesInvoiceRequest request2 = new(
            customer.Id,
            now,
            "Khách B",
            null,
            null,
            0m,
            2_500_000m,
            PaymentMethod.BankTransfer,
            "Máy trạm 2",
            [new SaveSalesInvoiceItemRequest(rareProduct.Id, 1m, 2_500_000m, 0m)]);

        // Đồng bộ hóa điểm xuất phát để cả 2 request đập vào SELECT ... FOR UPDATE cùng lúc
        TaskCompletionSource startGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<(HttpStatusCode Status, string Body)> FireCheckoutAsync(HttpClient client, SaveSalesInvoiceRequest req)
        {
            await startGate.Task;
            HttpResponseMessage response = await client.PostAsJsonAsync("/api/sales-invoices/complete", req, WebJsonOptions);
            string body = await response.Content.ReadAsStringAsync();
            return (response.StatusCode, body);
        }

        Task<(HttpStatusCode Status, string Body)> t1 = FireCheckoutAsync(adminClient, request1);
        Task<(HttpStatusCode Status, string Body)> t2 = FireCheckoutAsync(staffClient, request2);
        startGate.SetResult();

        (HttpStatusCode Status, string Body)[] results = await Task.WhenAll(t1, t2);

        // Đúng 1 máy trạm thành công (201), 1 máy bị chặn rõ ràng (422) — tuyệt đối không deadlock hay âm kho
        Assert.Single(results, r => r.Status == HttpStatusCode.Created);
        Assert.Single(results, r => r.Status == HttpStatusCode.UnprocessableEntity);

        var failed = results.Single(r => r.Status == HttpStatusCode.UnprocessableEntity);
        Assert.Contains(rareProduct.Name, failed.Body, StringComparison.Ordinal);

        ProductSummaryDto? finalProd = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{rareProduct.Id}", WebJsonOptions);
        Assert.NotNull(finalProd);
        Assert.Equal(0m, finalProd.CurrentStock);

        using IServiceScope scope = factory.Services.CreateScope();
        AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        int completedCount = await db.SalesInvoiceItems
            .Include(i => i.SalesInvoice)
            .CountAsync(i => i.ProductId == rareProduct.Id && i.SalesInvoice != null && i.SalesInvoice.Status == InvoiceStatus.Completed);
        Assert.Equal(1, completedCount);
    }

    [Fact]
    public async Task SalesLifecycle_RbacFieldStripping_SignalR_BackdatedReplay_CancelAndSalesReturn_AllConsistent()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        await adminClient.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null),
            WebJsonOptions);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset tBase = new(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(7));

        // 1. Xác minh seed Khách lẻ (KH-0000) và tạo tài khoản SalesStaff để test Field-Stripping
        List<PartnerDto>? customers = await adminClient.GetFromJsonAsync<List<PartnerDto>>("/api/partners?partnerType=Customer", WebJsonOptions);
        Assert.NotNull(customers);
        Assert.Contains(customers, c => c.Code == "KH-0000" && c.Name == "Khách lẻ");

        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;

        string salesUser = $"sales_rbac_{tag.ToLowerInvariant()}";
        HttpResponseMessage staffResp = await adminClient.PostAsJsonAsync(
            "/api/users",
            new CreateUserRequest(salesUser, "Sales@123", $"Bán Hàng {tag}", null, null, salesRoleId, true),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.Created, staffResp.StatusCode);

        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUser, "Sales@123");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Thép {tag}", PartnerType.Supplier, $"0966{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Công ty Thành Đạt {tag}", PartnerType.Customer, $"0977{tag}", "Quận 7", null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"SALE-{tag}", null, $"Ống thép mạ kẽm {tag}", null, unitId, 160_000m, 2m, null, null, 0m, 0m));

        // Đăng ký SignalR lắng nghe OnStockChanged & OnSalesInvoiceCreated
        TaskCompletionSource<List<ProductStockDto>> stockBroadcast = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<SalesInvoiceCreatedEventDto> saleCreatedBroadcast = new(TaskCreationOptions.RunContinuationsAsynchronously);

        HubConnection hubConn = new HubConnectionBuilder()
            .WithUrl(new Uri(adminClient.BaseAddress!, $"/hubs/lan-sync?machineName=POS-{tag}"), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(salesAuth.AccessToken);
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        hubConn.On<List<ProductStockDto>>("OnStockChanged", updates =>
        {
            if (updates.Any(u => u.ProductId == product.Id && u.CurrentStock == 14m))
            {
                stockBroadcast.TrySetResult(updates);
            }
        });

        hubConn.On<SalesInvoiceCreatedEventDto>("OnSalesInvoiceCreated", evt =>
        {
            if (evt.CustomerName == customer.Name)
            {
                saleCreatedBroadcast.TrySetResult(evt);
            }
        });

        await hubConn.StartAsync();

        try
        {
            // 2. Nhập lô 1 (01/06): 10 @ 100.000 & Nhập lô 2 (03/06): 10 @ 130.000 -> Tồn = 20, MAC = 115.000
            await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(
                    supplier.Id, tBase, 0m, 0m, 0m, PaymentMethod.Cash, "PN 1",
                    [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)]));

            await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(
                    supplier.Id, tBase.AddDays(2), 0m, 0m, 0m, PaymentMethod.Cash, "PN 2",
                    [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 130_000m, 0m)]));

            // 3. Bán hàng ngày 04/06 (HD-1): 6 cái @ 160.000, CK 60.000 -> Tổng 900.000, trả trước 400.000 CK -> Nợ mới = 500.000
            // Giá vốn snapshot = 115.000, Tổng GV = 690.000, Lãi = 210.000
            SalesInvoiceDetailDto hd1 = await PostJsonAsync<SalesInvoiceDetailDto>(salesClient, "/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(
                    customer.Id,
                    tBase.AddDays(3),
                    "Anh Tuấn",
                    "0909123456",
                    "123 Nguyễn Văn Linh",
                    60_000m,
                    400_000m,
                    PaymentMethod.BankTransfer,
                    "Giao trong ngày",
                    [new SaveSalesInvoiceItemRequest(product.Id, 6m, 160_000m, 0m)]));

            Assert.StartsWith("HD-", hd1.Code, StringComparison.Ordinal);
            Assert.Equal(InvoiceStatus.Completed, hd1.Status);
            Assert.Equal(900_000m, hd1.TotalAmount);
            Assert.Equal(400_000m, hd1.PaidAmount);
            Assert.Equal(0m, hd1.OldDebt);
            Assert.Equal(500_000m, hd1.NewDebt);
            Assert.Single(hd1.PaymentVouchers);
            Assert.StartsWith("PT-", hd1.PaymentVouchers[0].Code, StringComparison.Ordinal);

            // RBAC Field-Stripping ngay trên payload SalesStaff nhận về:
            Assert.Null(hd1.Profit);
            Assert.All(hd1.Items, item => Assert.Null(item.UnitCostSnapshot));

            string staffRawJson = await salesClient.GetStringAsync($"/api/sales-invoices/{hd1.Id}");
            Assert.DoesNotContain("unitCostSnapshot", staffRawJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("profit", staffRawJson, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("oldDebt", staffRawJson, StringComparison.Ordinal);
            Assert.Contains("newDebt", staffRawJson, StringComparison.Ordinal);

            // Admin xem lại HD-1 phải thấy đầy đủ UnitCostSnapshot = 115.000 & Profit = 210.000
            SalesInvoiceDetailDto? adminHd1 = await adminClient.GetFromJsonAsync<SalesInvoiceDetailDto>(
                $"/api/sales-invoices/{hd1.Id}", WebJsonOptions);
            Assert.NotNull(adminHd1);
            Assert.Equal(115_000m, adminHd1.Items[0].UnitCostSnapshot);
            Assert.Equal(210_000m, adminHd1.Profit);

            // Chờ SignalR đẩy OnStockChanged & OnSalesInvoiceCreated
            await Task.WhenAll(
                stockBroadcast.Task.WaitAsync(TimeSpan.FromSeconds(10)),
                saleCreatedBroadcast.Task.WaitAsync(TimeSpan.FromSeconds(10)));

            // 4. Bán lùi ngày (02/06 — sau PN-1 @ 100.000, trước PN-2 @ 130.000): bán 5 cái @ 155.000 (trả đủ TM)
            // RecalculateCostEngine phải gán HD-2 snapshot = 100.000, tính lại PN-2 MAC = (5*100k + 10*130k)/15 = 120.000,
            // và cập nhật lại HD-1 UnitCostSnapshot từ 115.000 -> 120.000!
            SalesInvoiceDetailDto hd2Backdated = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(
                    customer.Id,
                    tBase.AddDays(1),
                    null,
                    null,
                    null,
                    0m,
                    775_000m,
                    PaymentMethod.Cash,
                    "Bán lùi ngày kiểm thử Replay",
                    [new SaveSalesInvoiceItemRequest(product.Id, 5m, 155_000m, 0m)]));

            Assert.Equal(100_000m, hd2Backdated.Items[0].UnitCostSnapshot);

            SalesInvoiceDetailDto? hd1AfterReplay = await adminClient.GetFromJsonAsync<SalesInvoiceDetailDto>(
                $"/api/sales-invoices/{hd1.Id}", WebJsonOptions);
            Assert.Equal(120_000m, hd1AfterReplay!.Items[0].UnitCostSnapshot);
            Assert.Equal(180_000m, hd1AfterReplay.Profit); // 900.000 - (6 * 120.000)

            // Tồn lúc này: 10 (PN1) - 5 (HD2) + 10 (PN2) - 6 (HD1) = 9 cái, MAC = 120.000
            ProductSummaryDto? prodMid = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
            Assert.Equal(9m, prodMid!.CurrentStock);
            Assert.Equal(120_000m, prodMid.CurrentAvgCost);

            // 5. Khách trả hàng bán (THB-...) từ HD-1: trả 2 cái (NetReturnUnitPrice = 900.000 / 6 = 150.000 -> 300.000),
            // chi hoàn tiền mặt 100.000 -> sinh PC-..., còn lại 200.000 giảm công nợ phải thu (từ 500.000 -> 300.000)
            ReturnableSalesInfoDto? returnable = await salesClient.GetFromJsonAsync<ReturnableSalesInfoDto>(
                $"/api/sales-returns/from-sales/{hd1.Id}", WebJsonOptions);
            Assert.NotNull(returnable);
            Assert.Equal(6m, returnable.Items[0].RemainingQuantity);
            Assert.Equal(150_000m, returnable.Items[0].NetReturnUnitPrice);

            SalesReturnDetailDto salesReturn = await PostJsonAsync<SalesReturnDetailDto>(salesClient, "/api/sales-returns",
                new CreateSalesReturnRequest(
                    customer.Id,
                    hd1.Id,
                    tBase.AddDays(4),
                    100_000m,
                    PaymentMethod.Cash,
                    "Khách trả 2 cây thừa",
                    [new CreateSalesReturnItemRequest(product.Id, hd1.Items[0].Id, 2m, "Hàng nguyên tem")]));

            Assert.StartsWith("THB-", salesReturn.Code, StringComparison.Ordinal);
            Assert.Equal(300_000m, salesReturn.TotalAmount);
            Assert.Equal(100_000m, salesReturn.RefundedAmount);
            Assert.Single(salesReturn.RefundVouchers);
            Assert.StartsWith("PC-", salesReturn.RefundVouchers[0].Code, StringComparison.Ordinal);

            // RBAC trên GET /api/sales-returns/{id}: SalesStaff không được thấy unitCostSnapshot
            string staffReturnJson = await salesClient.GetStringAsync($"/api/sales-returns/{salesReturn.Id}");
            Assert.DoesNotContain("unitCostSnapshot", staffReturnJson, StringComparison.OrdinalIgnoreCase);

            SalesReturnDetailDto? adminReturn = await adminClient.GetFromJsonAsync<SalesReturnDetailDto>(
                $"/api/sales-returns/{salesReturn.Id}", WebJsonOptions);
            Assert.Equal(120_000m, adminReturn!.Items[0].UnitCostSnapshot);

            PartnerDto? customerAfterReturn = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
            Assert.Equal(300_000m, customerAfterReturn!.CurrentReceivable);

            SalesInvoiceDetailDto? hd1AfterReturn = await adminClient.GetFromJsonAsync<SalesInvoiceDetailDto>(
                $"/api/sales-invoices/{hd1.Id}", WebJsonOptions);
            Assert.NotNull(hd1AfterReturn);
            Assert.Equal(200_000m, hd1AfterReturn.ReturnCreditAmount);
            Assert.Equal(300_000m, hd1AfterReturn.NewDebt);
            Assert.Equal(120_000m, hd1AfterReturn.Profit);
            Assert.Equal(120_000m, hd1AfterReturn.Items[0].Profit);

            SalesInvoiceListResponse? hd1ListAfterReturn = await adminClient.GetFromJsonAsync<SalesInvoiceListResponse>(
                $"/api/sales-invoices?search={Uri.EscapeDataString(hd1.Code)}", WebJsonOptions);
            SalesInvoiceSummaryDto hd1SummaryAfterReturn = Assert.Single(hd1ListAfterReturn!.Items, x => x.Id == hd1.Id);
            Assert.Equal(120_000m, hd1SummaryAfterReturn.Profit);
            Assert.Equal(200_000m, hd1SummaryAfterReturn.ReturnCreditAmount);

            string staffInvoiceDetailJson = await salesClient.GetStringAsync($"/api/sales-invoices/{hd1.Id}");
            Assert.DoesNotContain("unitCostSnapshot", staffInvoiceDetailJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"profit\"", staffInvoiceDetailJson, StringComparison.OrdinalIgnoreCase);

            ProductSummaryDto? prodAfterReturn = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
            Assert.Equal(11m, prodAfterReturn!.CurrentStock); // 9 + 2 = 11

            // 6. Hủy hóa đơn HD-2 (lúc trước bán 5 cái trả đủ TM 775.000): hoàn kho +5 (= 16), hủy phiếu thu PT gắn trực tiếp, công nợ vẫn là 300.000
            SalesInvoiceDetailDto cancelledHd2 = await PostJsonAsync<SalesInvoiceDetailDto>(
                adminClient,
                $"/api/sales-invoices/{hd2Backdated.Id}/cancel",
                new CancelSalesInvoiceRequest("Khách hủy đơn lấy nhầm quy cách"));

            Assert.Equal(InvoiceStatus.Cancelled, cancelledHd2.Status);
            Assert.All(cancelledHd2.PaymentVouchers, v => Assert.Equal(InvoiceStatus.Cancelled, v.Status));

            ProductSummaryDto? prodAfterCancel = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
            Assert.Equal(16m, prodAfterCancel!.CurrentStock); // 11 + 5 = 16

            PartnerDto? customerFinal = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
            Assert.Equal(300_000m, customerFinal!.CurrentReceivable);

            // Kiểm tra hủy lại lần 2 bị chặn
            HttpResponseMessage duplicateCancel = await adminClient.PostAsJsonAsync(
                $"/api/sales-invoices/{hd2Backdated.Id}/cancel",
                new CancelSalesInvoiceRequest("Hủy lại"),
                WebJsonOptions);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicateCancel.StatusCode);

            // 7. Tạo phiếu tạm (Draft) và kiểm tra GET chi tiết trả kèm CurrentStock hiện tại của từng mặt hàng
            SalesInvoiceDetailDto draftInvoice = await PostJsonAsync<SalesInvoiceDetailDto>(
                salesClient,
                "/api/sales-invoices",
                new SaveSalesInvoiceRequest(
                    customer.Id,
                    tBase.AddDays(5),
                    null,
                    null,
                    null,
                    0m,
                    0m,
                    PaymentMethod.Cash,
                    "Phiếu tạm kiểm tồn",
                    [new SaveSalesInvoiceItemRequest(product.Id, 2m, 160_000m, 0m)]));
            Assert.Equal(InvoiceStatus.Draft, draftInvoice.Status);
            Assert.Equal(16m, draftInvoice.Items[0].CurrentStock);
        }
        finally
        {
            await hubConn.DisposeAsync();
        }
    }

    [Fact]
    public async Task UpdateCustomerInfo_CompletedInvoice_ReassignsDebtVouchersAndValidatesRules()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto customerA = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách A {tag}", PartnerType.Customer, $"0911{tag}", "Địa chỉ A", null, null, null, 0m, 0m));
        PartnerDto customerB = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"Khách B {tag}", PartnerType.Customer, $"0922{tag}", "Địa chỉ B", null, null, null, 100_000m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"CUST-{tag}", null, $"Sơn thử nghiệm {tag}", null, unitId, 500_000m, 10m, null, null, 10m, 300_000m));

        DateTimeOffset now = DateTimeOffset.UtcNow;
        SalesInvoiceDetailDto invoice = await PostJsonAsync<SalesInvoiceDetailDto>(
            adminClient,
            "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customerA.Id,
                now,
                "Người nhận cũ",
                "0911000111",
                "123 Đường cũ",
                0m,
                200_000m,
                PaymentMethod.Cash,
                "Đơn kiểm tra đổi khách",
                [new SaveSalesInvoiceItemRequest(product.Id, 1m, 500_000m, 0m)]));

        Assert.Equal(300_000m, invoice.NewDebt);

        // 1. Chỉ sửa địa chỉ giao hàng -> không cần lý do, công nợ giữ nguyên ở Khách A
        HttpResponseMessage addrResp = await adminClient.PatchAsJsonAsync(
            $"/api/sales-invoices/{invoice.Id}/customer-info",
            new UpdateSalesInvoiceCustomerInfoRequest(
                customerA.Id,
                "Người nhận mới",
                "0988777666",
                "456 Đường mới",
                null),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.OK, addrResp.StatusCode);
        SalesInvoiceDetailDto afterAddr = (await addrResp.Content.ReadFromJsonAsync<SalesInvoiceDetailDto>(WebJsonOptions))!;
        Assert.Equal(customerA.Id, afterAddr.CustomerId);
        Assert.Equal("456 Đường mới", afterAddr.DeliveryAddress);

        // 2. Đổi khách hàng mà không có lý do -> bị chặn 422
        HttpResponseMessage noReasonResp = await adminClient.PatchAsJsonAsync(
            $"/api/sales-invoices/{invoice.Id}/customer-info",
            new UpdateSalesInvoiceCustomerInfoRequest(
                customerB.Id,
                "Người nhận B",
                "0922000222",
                "789 Đường B",
                null),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReasonResp.StatusCode);

        // 3. Đổi khách hàng kèm lý do -> chuyển công nợ (+500k - 200k = +300k) và phiếu thu trực tiếp sang Khách B
        HttpResponseMessage changeResp = await adminClient.PatchAsJsonAsync(
            $"/api/sales-invoices/{invoice.Id}/customer-info",
            new UpdateSalesInvoiceCustomerInfoRequest(
                customerB.Id,
                "Người nhận B",
                "0922000222",
                "789 Đường B",
                "Thu ngân bấm nhầm khách trên POS"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.OK, changeResp.StatusCode);
        SalesInvoiceDetailDto afterChange = (await changeResp.Content.ReadFromJsonAsync<SalesInvoiceDetailDto>(WebJsonOptions))!;
        Assert.Equal(customerB.Id, afterChange.CustomerId);
        Assert.Equal("789 Đường B", afterChange.DeliveryAddress);
        Assert.Equal(100_000m, afterChange.OldDebt);
        Assert.Equal(400_000m, afterChange.NewDebt);

        PartnerDto? customerAAfter = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customerA.Id}", WebJsonOptions);
        PartnerDto? customerBAfter = await adminClient.GetFromJsonAsync<PartnerDto>($"/api/partners/{customerB.Id}", WebJsonOptions);
        Assert.Equal(0m, customerAAfter!.CurrentReceivable);
        Assert.Equal(400_000m, customerBAfter!.CurrentReceivable);

        // Tồn kho không đổi (10 - 1 = 9)
        ProductSummaryDto? prodAfter = await adminClient.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(9m, prodAfter!.CurrentStock);

        // Phiếu thu trực tiếp & ghi chú thẻ kho đã đồng bộ sang Khách B
        using IServiceScope scope = factory.Services.CreateScope();
        AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        var vouchers = await db.CashVouchers.AsNoTracking().Where(v => v.ReferenceInvoiceId == invoice.Id).ToListAsync();
        Assert.All(vouchers, v => Assert.Equal(customerB.Id, v.PartnerId));

        var invTxs = await db.InventoryTransactions.AsNoTracking()
            .Where(t => t.RefId == invoice.Id && t.RefType == InventoryRefType.Sale)
            .ToListAsync();
        Assert.All(invTxs, t => Assert.Contains(customerB.Name, t.Notes));
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>(WebJsonOptions))!;
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string url, object body)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(url, body, WebJsonOptions);
        string text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"POST {url} failed ({resp.StatusCode}): {text}");
        return JsonSerializer.Deserialize<T>(text, WebJsonOptions)!;
    }
}
