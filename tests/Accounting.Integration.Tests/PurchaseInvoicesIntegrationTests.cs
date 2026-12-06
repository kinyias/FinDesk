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
using Accounting.Application.Features.Users;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class PurchaseInvoicesIntegrationTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task PurchaseDraftUpdateComplete_AllocatesCostsUpdatesMacLedgerPayableAndBroadcastsSignalR()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        // 1. Tạo Supplier, Unit và 2 Products (SP1 bắt đầu từ tồn 0, SP2 bắt đầu từ tồn 10 giá vốn 200.000)
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Assert.NotNull(units);
        Guid unitId = units[0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null,
            $"NCC Hòa Phát {tag}",
            PartnerType.Supplier,
            $"0918{tag}",
            "KCN Sóng Thần",
            null,
            null,
            null,
            0m,
            0m));

        ProductSummaryDto sp1 = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"PUR-{tag}-01",
            null,
            $"Thép ống đen {tag}",
            null,
            unitId,
            150_000m,
            5m,
            null,
            null,
            0m,
            0m));

        ProductSummaryDto sp2 = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"PUR-{tag}-02",
            null,
            $"Thép tấm {tag}",
            null,
            unitId,
            280_000m,
            5m,
            null,
            null,
            10m,
            200_000m));

        // Mở listener SignalR để kiểm tra push StockUpdated
        TaskCompletionSource<List<PurchaseStockUpdateDto>> stockPushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        HubConnection hubConn = new HubConnectionBuilder()
            .WithUrl(new Uri(client.BaseAddress!, $"/hubs/lan-sync?machineName=KHO-TEST-{tag}"), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(adminAuth.AccessToken);
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        hubConn.On<List<PurchaseStockUpdateDto>>("StockUpdated", updates =>
        {
            if (updates.Any(u => u.ProductId == sp1.Id))
            {
                stockPushed.TrySetResult(updates);
            }
        });
        await hubConn.StartAsync();

        try
        {
            // 2. Tạo Phiếu Tạm (Draft) với SP1, sau đó UpdateDraft thêm SP2 + Chiết khấu phiếu + Chi phí vận chuyển
            PurchaseInvoiceDetailDto draft = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices",
                new SavePurchaseInvoiceRequest(
                    supplier.Id,
                    DateTimeOffset.UtcNow,
                    0m,
                    0m,
                    0m,
                    PaymentMethod.Cash,
                    "Nháp ban đầu",
                    [new SavePurchaseInvoiceItemRequest(sp1.Id, 10m, 100_000m, 0m)]));
            Assert.Equal(InvoiceStatus.Draft, draft.Status);
            Assert.StartsWith("PN-", draft.Code, StringComparison.Ordinal);

            // Lúc còn Draft: tồn kho và công nợ NCC chưa được cộng
            ProductSummaryDto? sp1WhileDraft = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{sp1.Id}", WebJsonOptions);
            Assert.Equal(0m, sp1WhileDraft!.CurrentStock);

            // Sửa Draft:
            // Dòng 1 (SP1): 10 cái * 100.000 = 1.000.000
            // Dòng 2 (SP2): 20 cái * 240.000 - CK 800.000 = 4.000.000
            // SubTotal = 5.000.000; InvoiceDiscount = 250.000; ExtraCost = 100.000 => TotalAmount = 4.850.000
            // Tỷ trọng SP1 = 20% -> CK 50.000, CP 20.000 -> NetCost = 970.000 / 10 = 97.000
            // Tỷ trọng SP2 = 80% -> CK 200.000, CP 80.000 -> NetCost = 3.880.000 / 20 = 194.000
            // MAC SP2 mới = (10 * 200.000 + 20 * 194.000) / 30 = 5.880.000 / 30 = 196.000
            HttpResponseMessage updateResp = await client.PutAsJsonAsync($"/api/purchase-invoices/{draft.Id}",
                new SavePurchaseInvoiceRequest(
                    supplier.Id,
                    DateTimeOffset.UtcNow,
                    250_000m,
                    100_000m,
                    1_500_000m,
                    PaymentMethod.BankTransfer,
                    "Nhập đợt 1 đã cập nhật",
                    [
                        new SavePurchaseInvoiceItemRequest(sp1.Id, 10m, 100_000m, 0m),
                        new SavePurchaseInvoiceItemRequest(sp2.Id, 20m, 240_000m, 800_000m)
                    ]),
                WebJsonOptions);
            updateResp.EnsureSuccessStatusCode();
            PurchaseInvoiceDetailDto? updatedDraft = await updateResp.Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(WebJsonOptions);
            Assert.NotNull(updatedDraft);
            Assert.Equal(5_000_000m, updatedDraft.SubTotal);
            Assert.Equal(4_850_000m, updatedDraft.TotalAmount);
            Assert.Equal(97_000m, updatedDraft.Items.First(i => i.ProductId == sp1.Id).NetUnitCost);
            Assert.Equal(194_000m, updatedDraft.Items.First(i => i.ProductId == sp2.Id).NetUnitCost);

            // 3. Chốt phiếu nhập (Complete) và thanh toán trước 1.500.000 CK
            HttpResponseMessage completeResp = await client.PostAsJsonAsync(
                $"/api/purchase-invoices/{draft.Id}/complete",
                new CompletePurchaseInvoiceRequest(1_500_000m, PaymentMethod.BankTransfer, null, "Đợt 1 chuyển khoản"),
                WebJsonOptions);
            completeResp.EnsureSuccessStatusCode();

            PurchaseInvoiceDetailDto? completed = await completeResp.Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(WebJsonOptions);
            Assert.NotNull(completed);
            Assert.Equal(InvoiceStatus.Completed, completed.Status);
            Assert.Single(completed.PaymentVouchers);
            Assert.StartsWith("PC-", completed.PaymentVouchers[0].Code, StringComparison.Ordinal);
            Assert.Equal(1_500_000m, completed.PaymentVouchers[0].Amount);

            // Verify SignalR StockUpdated được đẩy ngay lập tức
            List<PurchaseStockUpdateDto> receivedSignalR = await stockPushed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Contains(receivedSignalR, u => u.ProductId == sp1.Id && u.CurrentStock == 10m);
            Assert.Contains(receivedSignalR, u => u.ProductId == sp2.Id && u.CurrentStock == 30m);

            // Verify Tồn kho & MAC trên Products
            ProductSummaryDto? sp1After = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{sp1.Id}", WebJsonOptions);
            ProductSummaryDto? sp2After = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{sp2.Id}", WebJsonOptions);
            Assert.Equal(10m, sp1After!.CurrentStock);
            Assert.Equal(97_000m, sp1After.CurrentAvgCost);
            Assert.Equal(30m, sp2After!.CurrentStock);
            Assert.Equal(196_000m, sp2After.CurrentAvgCost);

            // Verify Công nợ NCC = 4.850.000 - 1.500.000 = 3.350.000
            PartnerDto? supplierAfter = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{supplier.Id}", WebJsonOptions);
            Assert.Equal(3_350_000m, supplierAfter!.CurrentPayable!.Value);

            // Verify Sổ kho & Sổ công nợ trong PostgreSQL khớp chuẩn
            using IServiceScope scope = factory.Services.CreateScope();
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            var invTxSp2 = await db.InventoryTransactions
                .AsNoTracking()
                .Where(t => t.ProductId == sp2.Id && t.RefId == completed.Id)
                .FirstOrDefaultAsync();
            Assert.NotNull(invTxSp2);
            Assert.Equal(InventoryRefType.Purchase, invTxSp2.RefType);
            Assert.Equal(20m, invTxSp2.QtyChange);
            Assert.Equal(194_000m, invTxSp2.UnitCost);
            Assert.Equal(3_880_000m, invTxSp2.TotalCostChange);
            Assert.Equal(30m, invTxSp2.BalanceQtyAfter);
            Assert.Equal(196_000m, invTxSp2.AvgCostAfter);

            // 4. Verify RBAC SalesStaff bị chặn tạo phiếu và bị strip toàn bộ giá nhập khi đọc chi tiết
            List<RoleDto>? roles = await client.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
            Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;
            string salesUsername = $"pur_sales_{tag}";
            await PostJsonAsync<UserDto>(client, "/api/users", new CreateUserRequest(
                salesUsername, "Sales@123", "NV Kho BanHang", null, null, salesRoleId, true));
            AuthResponse salesAuth = await LoginAsync(client, salesUsername, "Sales@123");

            using HttpClient salesClient = factory.CreateClient();
            salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

            HttpResponseMessage salesCreateResp = await salesClient.PostAsJsonAsync("/api/purchase-invoices",
                new SavePurchaseInvoiceRequest(
                    supplier.Id, DateTimeOffset.UtcNow, 0m, 0m, 0m, PaymentMethod.Cash, null,
                    [new SavePurchaseInvoiceItemRequest(sp1.Id, 1m, 100m, 0m)]),
                WebJsonOptions);
            Assert.Equal(HttpStatusCode.Forbidden, salesCreateResp.StatusCode);

            string salesReadJson = await salesClient.GetStringAsync($"/api/purchase-invoices/{completed.Id}");
            Assert.DoesNotContain("unitPrice", salesReadJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("netUnitCost", salesReadJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("allocatedCost", salesReadJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("totalAmount", salesReadJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("paidAmount", salesReadJson, StringComparison.OrdinalIgnoreCase);

            // SalesStaff bị chặn xóa phiếu nhập đã chốt (403); Admin xóa được khi chưa khóa sổ
            Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.DeleteAsync($"/api/purchase-invoices/{completed.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/purchase-invoices/{completed.Id}")).StatusCode);
        }
        finally
        {
            await hubConn.DisposeAsync();
        }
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
