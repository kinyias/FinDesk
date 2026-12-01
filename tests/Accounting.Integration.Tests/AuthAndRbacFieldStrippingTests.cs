using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Users;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class AuthAndRbacFieldStrippingTests(FinDeskWebApplicationFactory factory)
{
    [Fact]
    public async Task LoginRefreshAndRbac_WorksEndToEnd_AndStripsCostFieldsForSalesStaff()
    {
        using HttpClient client = factory.CreateClient();

        // 1. Đăng nhập với tài khoản admin mặc định
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        Assert.False(string.IsNullOrWhiteSpace(adminAuth.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(adminAuth.RefreshToken));
        Assert.Equal("Admin", adminAuth.User.Role);
        Assert.True(adminAuth.User.CanViewCostAndProfit);

        // 2. Refresh token rotation & phát hiện reuse token cũ
        HttpResponseMessage refreshResp = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(adminAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        AuthResponse? rotatedAuth = await refreshResp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(rotatedAuth);
        Assert.NotEqual(adminAuth.RefreshToken, rotatedAuth.RefreshToken);

        HttpResponseMessage reuseResp = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(adminAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, reuseResp.StatusCode);

        // Đăng nhập lại để lấy token mới sau khi reuse protection thu hồi token cũ
        adminAuth = await LoginAsync(client, "admin", "Admin@123");

        // 3. Lấy danh sách Roles và tạo tài khoản Accountant + SalesStaff
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        List<RoleDto>? roles = await client.GetFromJsonAsync<List<RoleDto>>("/api/roles");
        Assert.NotNull(roles);
        Guid accountantRoleId = roles.First(r => r.Name == "Accountant").Id;
        Guid salesRoleId = roles.First(r => r.Name == "SalesStaff").Id;

        string suffix = Guid.NewGuid().ToString("N")[..6];
        string accountantUser = $"ketoan_{suffix}";
        string salesUser = $"banhang_{suffix}";

        HttpResponseMessage createAccResp = await client.PostAsJsonAsync("/api/users", new CreateUserRequest(
            accountantUser,
            "KeToan@123",
            "Kế Toán Trưởng",
            null,
            null,
            accountantRoleId,
            true));
        Assert.Equal(HttpStatusCode.Created, createAccResp.StatusCode);

        HttpResponseMessage createSalesResp = await client.PostAsJsonAsync("/api/users", new CreateUserRequest(
            salesUser,
            "BanHang@123",
            "Nhân Viên Bán Hàng",
            null,
            null,
            salesRoleId,
            true));
        Assert.Equal(HttpStatusCode.Created, createSalesResp.StatusCode);

        // 4. Chuẩn bị dữ liệu Sản phẩm & Hóa đơn bán hàng có giá vốn trong PostgreSQL test DB
        (Guid productId, Guid invoiceId) = await SeedProductAndInvoiceAsync();

        // 5. Đăng nhập với Accountant & SalesStaff
        AuthResponse accountantAuth = await LoginAsync(client, accountantUser, "KeToan@123");
        AuthResponse salesAuth = await LoginAsync(client, salesUser, "BanHang@123");

        // SalesStaff bị chặn vào endpoint quản trị User & cập nhật SystemSetting
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);
        HttpResponseMessage forbiddenUsers = await client.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenUsers.StatusCode);

        HttpResponseMessage forbiddenSetting = await client.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new { value = "true", dataType = "bool", description = "test" });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenSetting.StatusCode);

        // 6. Kiểm chứng DTO Field-Stripping cho SalesStaff trên /api/products & /api/sales-invoices/{id}
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accountantAuth.AccessToken);
        string accountantProductJson = await client.GetStringAsync($"/api/products/{productId}");
        string accountantInvoiceJson = await client.GetStringAsync($"/api/sales-invoices/{invoiceId}");

        Assert.Contains("\"currentAvgCost\":125000.5", accountantProductJson, StringComparison.Ordinal);
        Assert.Contains("\"unitCostSnapshot\":125000.5", accountantInvoiceJson, StringComparison.Ordinal);
        Assert.Contains("\"profit\":", accountantInvoiceJson, StringComparison.Ordinal);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);
        string salesProductsListJson = await client.GetStringAsync("/api/products");
        string salesProductJson = await client.GetStringAsync($"/api/products/{productId}");
        string salesInvoiceJson = await client.GetStringAsync($"/api/sales-invoices/{invoiceId}");

        Assert.DoesNotContain("currentAvgCost", salesProductsListJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("currentAvgCost", salesProductJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unitCostSnapshot", salesInvoiceJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("profit", salesInvoiceJson, StringComparison.OrdinalIgnoreCase);

        // Xác nhận các trường bán hàng hợp pháp của SalesStaff vẫn đầy đủ
        using JsonDocument doc = JsonDocument.Parse(salesInvoiceJson);
        Assert.Equal(360_000m, doc.RootElement.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(180_000m, doc.RootElement.GetProperty("items")[0].GetProperty("unitPrice").GetDecimal());
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(username, password));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        AuthResponse? body = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(body);
        return body;
    }

    private async Task<(Guid ProductId, Guid InvoiceId)> SeedProductAndInvoiceAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AccountingDbContext dbContext = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        Unit unit = await dbContext.Units.FirstAsync();
        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        Product product = new()
        {
            Sku = $"SP-{tag}",
            Barcode = $"893{tag}",
            Name = $"Sản phẩm Test {tag}",
            NormalizedName = $"san pham test {tag.ToLowerInvariant()}",
            UnitId = unit.Id,
            DefaultSalePrice = 180_000m,
            CurrentAvgCost = 125_000.5000m,
            CurrentStock = 20m,
            MinStock = 5m,
            IsActive = true
        };

        Partner customer = new()
        {
            Code = $"KH-{tag}",
            Name = $"Khách hàng {tag}",
            NormalizedName = $"khach hang {tag.ToLowerInvariant()}",
            PartnerType = PartnerType.Customer,
            IsActive = true
        };

        SalesInvoice invoice = new()
        {
            Code = $"HD-{tag}",
            CustomerId = customer.Id,
            InvoiceDate = DateTimeOffset.UtcNow,
            SubTotal = 360_000m,
            Discount = 0m,
            TotalAmount = 360_000m,
            PaidAmount = 360_000m,
            Status = InvoiceStatus.Completed,
            Items =
            [
                new SalesInvoiceItem
                {
                    ProductId = product.Id,
                    Quantity = 2m,
                    UnitPrice = 180_000m,
                    DiscountAmount = 0m,
                    UnitCostSnapshot = 125_000.5000m,
                    TotalLineAmount = 360_000m
                }
            ]
        };

        dbContext.Products.Add(product);
        dbContext.Partners.Add(customer);
        dbContext.SalesInvoices.Add(invoice);
        await dbContext.SaveChangesAsync();

        return (product.Id, invoice.Id);
    }
}
