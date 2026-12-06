using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Inventory;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Reports;
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.Users;
using Accounting.Domain.Enums;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class StocktakeIntegrationTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task AdjustProductStockAfterInvoices_UpdatesStockPreservesMacAndSupportsStocktakeLifecycle()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset baseDate = DateTimeOffset.UtcNow.AddDays(-3);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Kiểm kê {tag}", PartnerType.Supplier, $"0931{tag}", null, null, null, null, 0m, 0m));
        PartnerDto customer = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"KH Kiểm kê {tag}", PartnerType.Customer, $"0932{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto sp1 = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"KK1-{tag}", null, $"Sơn kiểm kê 1 {tag}", null, unitId, 200_000m, 0m, null, null, 0m, 0m));
        ProductSummaryDto sp2 = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"KK2-{tag}", null, $"Sơn kiểm kê 2 {tag}", null, unitId, 300_000m, 0m, null, null, 0m, 0m));

        await PostJsonAsync<ProductSummaryDto>(adminClient, $"/api/products/{sp2.Id}/opening-balance",
            new SetOpeningStockRequest(5m, 100_000m, baseDate, "Tồn đầu SP2"));

        // 1. Phát sinh nhập & bán trên SP1: nhập 10 @ 100k, bán 4 -> tồn = 6, MAC = 100k
        await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, baseDate, 0m, 0m, 0m, PaymentMethod.Cash, "PN test KK",
                [new SavePurchaseInvoiceItemRequest(sp1.Id, 10m, 100_000m, 0m)]));

        await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, baseDate.AddHours(2), null, null, null, 0m, 0m, PaymentMethod.Cash, "HD test KK",
                [new SaveSalesInvoiceItemRequest(sp1.Id, 4m, 200_000m, 0m)]));

        // Xác nhận nhập lại tồn đầu kỳ bị chặn
        HttpResponseMessage openingResp = await adminClient.PostAsJsonAsync(
            $"/api/products/{sp1.Id}/opening-balance",
            new SetOpeningStockRequest(20m, 90_000m, null, "Thử nhập lại"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, openingResp.StatusCode);
        string openingErr = await openingResp.Content.ReadAsStringAsync();
        Assert.Contains("OPENING_STOCK_ALREADY_TRANSACTED", openingErr);

        // 2. Điều chỉnh nhanh trực tiếp trên SP1: nếu khớp tồn (6 == 6) -> báo lỗi không có chênh lệch
        HttpResponseMessage noVarianceResp = await adminClient.PostAsJsonAsync(
            $"/api/products/{sp1.Id}/adjust-stock",
            new AdjustProductStockRequest(6m, null, baseDate.AddHours(4), "Khớp tồn"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noVarianceResp.StatusCode);

        // 3. Điều chỉnh giảm nhanh SP1 từ 6 xuống 4 (kiểm kê thiếu 2) -> giữ nguyên MAC = 100k
        AdjustProductStockResult quickDec = await PostJsonAsync<AdjustProductStockResult>(
            adminClient,
            $"/api/products/{sp1.Id}/adjust-stock",
            new AdjustProductStockRequest(4m, null, baseDate.AddHours(4), "Hao hụt kiểm kê"));

        Assert.Equal(4m, quickDec.Product.CurrentStock);
        Assert.Equal(100_000m, quickDec.Product.CurrentAvgCost);
        Assert.StartsWith("KK-", quickDec.StocktakeVoucher.Code);
        Assert.Equal(InvoiceStatus.Completed, quickDec.StocktakeVoucher.Status);
        Assert.Equal(2m, quickDec.StocktakeVoucher.TotalDecreaseQty);
        Assert.Equal(-200_000m, quickDec.StocktakeVoucher.NetVarianceValue);

        // 4. Lập phiếu kiểm kê nhiều sản phẩm (Draft -> Update -> Complete -> Cancel)
        // SP1 hiện tồn 4 @ 100k -> kiểm kê lên 8 với đơn giá 120k => MAC mới = (4*100k + 4*120k)/8 = 110k
        // SP2 hiện tồn 5 @ 100k -> kiểm kê khớp 5 => không phát sinh dòng InventoryTransaction
        StocktakeDetailDto draft = await PostJsonAsync<StocktakeDetailDto>(
            adminClient,
            "/api/stocktakes",
            new SaveStocktakeRequest(
                baseDate.AddHours(6),
                "Kiểm kê cuối ngày",
                [
                    new SaveStocktakeItemRequest(sp1.Id, 6m, 120_000m, "Tạm"),
                    new SaveStocktakeItemRequest(sp2.Id, 5m, null, "Khớp sổ")
                ]));
        Assert.Equal(InvoiceStatus.Draft, draft.Status);

        HttpResponseMessage putResp = await adminClient.PutAsJsonAsync(
            $"/api/stocktakes/{draft.Id}",
            new SaveStocktakeRequest(
                baseDate.AddHours(6),
                "Kiểm kê cuối ngày (cập nhật)",
                [
                    new SaveStocktakeItemRequest(sp1.Id, 8m, 120_000m, "Dư kiểm kê"),
                    new SaveStocktakeItemRequest(sp2.Id, 5m, null, "Khớp sổ")
                ]),
            WebJsonOptions);
        putResp.EnsureSuccessStatusCode();

        StocktakeDetailDto completed = await PostJsonAsync<StocktakeDetailDto>(
            adminClient,
            $"/api/stocktakes/{draft.Id}/complete",
            new { });
        Assert.Equal(InvoiceStatus.Completed, completed.Status);
        Assert.Equal(4m, completed.TotalIncreaseQty);
        Assert.Equal(480_000m, completed.NetVarianceValue);

        ProductSummaryDto? sp1AfterComplete = await adminClient.GetFromJsonAsync<ProductSummaryDto>(
            $"/api/products/{sp1.Id}", WebJsonOptions);
        Assert.NotNull(sp1AfterComplete);
        Assert.Equal(8m, sp1AfterComplete.CurrentStock);
        Assert.Equal(110_000m, sp1AfterComplete.CurrentAvgCost);

        // Kiểm tra Thẻ kho hiển thị cả 2 phiếu kiểm kê với nhãn "Kiểm kê / Điều chỉnh kho"
        ProductStockCardResponse? card = await adminClient.GetFromJsonAsync<ProductStockCardResponse>(
            $"/api/reports/inventory/stock-card/{sp1.Id}?fromDate={Uri.EscapeDataString(baseDate.AddDays(-1).ToString("O"))}&toDate={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("O"))}",
            WebJsonOptions);
        Assert.NotNull(card);
        Assert.Equal(2, card.Entries.Count(e => e.RefType == InventoryRefType.Stocktake));
        Assert.All(
            card.Entries.Where(e => e.RefType == InventoryRefType.Stocktake),
            e => Assert.Equal("Kiểm kê / Điều chỉnh kho", e.RefTypeLabel));

        // 5. Hủy phiếu kiểm kê nhiều sản phẩm -> hoàn tác SP1 về tồn 4, MAC 100k
        StocktakeDetailDto cancelled = await PostJsonAsync<StocktakeDetailDto>(
            adminClient,
            $"/api/stocktakes/{completed.Id}/cancel",
            new CancelStocktakeRequest("Nhập nhầm số đếm"));
        Assert.Equal(InvoiceStatus.Cancelled, cancelled.Status);

        ProductSummaryDto? sp1AfterCancel = await adminClient.GetFromJsonAsync<ProductSummaryDto>(
            $"/api/products/{sp1.Id}", WebJsonOptions);
        Assert.NotNull(sp1AfterCancel);
        Assert.Equal(4m, sp1AfterCancel.CurrentStock);
        Assert.Equal(100_000m, sp1AfterCancel.CurrentAvgCost);

        // Xóa phiếu kiểm kê đã hủy
        HttpResponseMessage deleteCancelledResp = await adminClient.DeleteAsync($"/api/stocktakes/{cancelled.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteCancelledResp.StatusCode);

        // 6. RBAC: SalesStaff không được phép điều chỉnh tồn kho hoặc tạo phiếu kiểm kê, và bị ẩn giá vốn khi xem danh sách
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Assert.NotNull(roles);
        Guid salesRoleId = roles.First(r => r.Name == "SalesStaff").Id;
        string salesUsername = $"banhang_kk_{tag.ToLowerInvariant()}";
        await PostJsonAsync<UserDto>(adminClient, "/api/users", new CreateUserRequest(
            salesUsername, "Sale@12345", "NV Bán Hàng KK", null, null, salesRoleId, true));

        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUsername, "Sale@12345");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        HttpResponseMessage forbiddenAdjust = await salesClient.PostAsJsonAsync(
            $"/api/products/{sp1.Id}/adjust-stock",
            new AdjustProductStockRequest(5m, null, null, "Bị chặn"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenAdjust.StatusCode);

        HttpResponseMessage salesGetResp = await salesClient.GetAsync($"/api/stocktakes/{quickDec.StocktakeVoucher.Id}");
        salesGetResp.EnsureSuccessStatusCode();
        string salesJson = await salesGetResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("unitCost", salesJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("varianceValue", salesJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("netVarianceValue", salesJson, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), WebJsonOptions);
        resp.EnsureSuccessStatusCode();
        AuthResponse? auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(WebJsonOptions);
        Assert.NotNull(auth);
        return auth;
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string url, object body)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(url, body, WebJsonOptions);
        if (!resp.IsSuccessStatusCode)
        {
            string err = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"POST {url} failed ({resp.StatusCode}): {err}");
        }

        T? data = await resp.Content.ReadFromJsonAsync<T>(WebJsonOptions);
        Assert.NotNull(data);
        return data;
    }
}
