using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Sales;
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

    [Fact]
    public async Task SalesStaff_IsBlockedFromPayablesCashbookExpensesSalesCancelAndSupplierMutations_AndPayableFieldsStripped()
    {
        JsonSerializerOptions webJson = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", webJson);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;

        string salesUser = $"rbac_sales_{tag.ToLowerInvariant()}";
        HttpResponseMessage createUserResp = await adminClient.PostAsJsonAsync("/api/users",
            new CreateUserRequest(salesUser, "Staff@123", "NV Bán Hàng RBAC", null, null, salesRoleId, true),
            webJson);
        Assert.Equal(HttpStatusCode.Created, createUserResp.StatusCode);

        // Seed 1 NCC có nợ trả, 1 KH có hóa đơn bán, 1 phiếu chi vận hành + 1 phiếu thu nợ KH
        using IServiceScope seedScope = factory.Services.CreateScope();
        AccountingDbContext db = seedScope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        Unit unit = await db.Units.FirstAsync();
        Product prod = new()
        {
            Sku = $"RB-{tag}",
            Name = $"Hàng RBAC {tag}",
            NormalizedName = $"hang rbac {tag.ToLowerInvariant()}",
            UnitId = unit.Id,
            DefaultSalePrice = 200_000m,
            CurrentAvgCost = 100_000m,
            CurrentStock = 20m,
            MinStock = 1m,
            IsActive = true
        };
        Partner supplier = new()
        {
            Code = $"NCC-RB-{tag}",
            Name = $"NCC RBAC {tag}",
            NormalizedName = $"ncc rbac {tag.ToLowerInvariant()}",
            PartnerType = PartnerType.Supplier,
            CurrentPayable = 500_000m,
            IsActive = true
        };
        Partner customer = new()
        {
            Code = $"KH-RB-{tag}",
            Name = $"KH RBAC {tag}",
            NormalizedName = $"kh rbac {tag.ToLowerInvariant()}",
            PartnerType = PartnerType.Customer,
            CurrentReceivable = 300_000m,
            IsActive = true
        };
        SalesInvoice saleInv = new()
        {
            Code = $"HD-RB-{tag}",
            CustomerId = customer.Id,
            InvoiceDate = DateTimeOffset.UtcNow,
            SubTotal = 300_000m,
            TotalAmount = 300_000m,
            PaidAmount = 0m,
            Status = InvoiceStatus.Completed,
            CreatedBy = "admin",
            Items =
            [
                new SalesInvoiceItem
                {
                    ProductId = prod.Id,
                    Quantity = 2m,
                    UnitPrice = 150_000m,
                    UnitCostSnapshot = 100_000m,
                    TotalLineAmount = 300_000m
                }
            ]
        };
        CashVoucher opExpenseVoucher = new()
        {
            Code = $"PC-RB-{tag}",
            VoucherType = VoucherType.Payment,
            Category = VoucherCategory.OperatingExpense,
            Amount = 77_000m,
            PaymentMethod = PaymentMethod.Cash,
            VoucherDate = DateTimeOffset.UtcNow,
            Description = $"Chi vận hành mật {tag}",
            Status = InvoiceStatus.Completed,
            CreatedBy = "admin"
        };
        CashVoucher custReceiptVoucher = new()
        {
            Code = $"PT-RB-{tag}",
            VoucherType = VoucherType.Receipt,
            Category = VoucherCategory.CustomerDebtCollection,
            PartnerId = customer.Id,
            Amount = 50_000m,
            PaymentMethod = PaymentMethod.Cash,
            VoucherDate = DateTimeOffset.UtcNow,
            Description = $"Thu nợ KH {tag}",
            Status = InvoiceStatus.Completed,
            CreatedBy = "admin"
        };
        db.Products.Add(prod);
        db.Partners.AddRange(supplier, customer);
        db.SalesInvoices.Add(saleInv);
        db.CashVouchers.AddRange(opExpenseVoucher, custReceiptVoucher);
        await db.SaveChangesAsync();

        // Login bằng SalesStaff
        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUser, "Staff@123");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        // 1. Chặn báo cáo công nợ Phải trả NCC & mở hóa đơn Phải trả NCC
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.GetAsync("/api/reports/debt/summary?debtType=Payable")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.GetAsync($"/api/reports/debt/ledger/{supplier.Id}?debtType=Payable")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.GetAsync("/api/reports/debt/export?debtType=Payable")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.GetAsync($"/api/reports/debt/ledger/{supplier.Id}/export?debtType=Payable")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.GetAsync($"/api/cash-vouchers/open-invoices/{supplier.Id}?debtType=Payable")).StatusCode);

        // 2. Chặn tạo phiếu chi vận hành / trả nợ NCC / chi khác / thu nhập khác & xem chi tiết phiếu chi mật
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Payment, VoucherCategory.OperatingExpense, null, 10_000m, PaymentMethod.Cash, DateTimeOffset.UtcNow, "hack"), webJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Payment, VoucherCategory.SupplierDebtPayment, supplier.Id, 10_000m, PaymentMethod.Cash, DateTimeOffset.UtcNow, "hack"), webJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(VoucherType.Receipt, VoucherCategory.OtherIncome, null, 10_000m, PaymentMethod.Cash, DateTimeOffset.UtcNow, "hack"), webJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.GetAsync($"/api/cash-vouchers/{opExpenseVoucher.Id}")).StatusCode);

        // Danh sách Sổ quỹ của SalesStaff không chứa OperatingExpense nhưng vẫn chứa CustomerDebtCollection
        CashVoucherListResponse? cashList = await salesClient.GetFromJsonAsync<CashVoucherListResponse>(
            $"/api/cash-vouchers?search={Uri.EscapeDataString(tag)}", webJson);
        Assert.NotNull(cashList);
        Assert.DoesNotContain(cashList.Items, v => v.Id == opExpenseVoucher.Id);
        Assert.Contains(cashList.Items, v => v.Id == custReceiptVoucher.Id);
        Assert.Equal(0m, cashList.TotalPayment);
        Assert.Equal(50_000m, cashList.TotalReceipt);

        // 3. Chặn SalesStaff hủy hóa đơn bán hàng
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PostAsJsonAsync(
            $"/api/sales-invoices/{saleInv.Id}/cancel",
            new CancelSalesInvoiceRequest("NV bán thử hủy đơn"), webJson)).StatusCode);

        // 4. Chặn tạo NCC, tạo KH có nợ đầu kỳ, sửa NCC, hoặc ngừng hoạt động KH
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PostAsJsonAsync("/api/partners",
            new CreatePartnerRequest(null, $"NCC Hack {tag}", PartnerType.Supplier), webJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PostAsJsonAsync("/api/partners",
            new CreatePartnerRequest(null, $"KH Hack Nợ {tag}", PartnerType.Customer, null, null, null, null, null, 100_000m, 0m), webJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PutAsJsonAsync($"/api/partners/{supplier.Id}",
            new UpdatePartnerRequest(supplier.Code, supplier.Name, PartnerType.Supplier, null, null, null, null, null, true), webJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesClient.PutAsJsonAsync($"/api/partners/{customer.Id}",
            new UpdatePartnerRequest(customer.Code, customer.Name, PartnerType.Customer, null, null, null, null, null, false), webJson)).StatusCode);

        // SalesStaff vẫn tạo & sửa Khách hàng thường (Opening = 0, IsActive = true) thành công
        HttpResponseMessage createCustOk = await salesClient.PostAsJsonAsync("/api/partners",
            new CreatePartnerRequest(null, $"KH Hợp Lệ {tag}", PartnerType.Customer, $"0999{tag}"), webJson);
        Assert.Equal(HttpStatusCode.Created, createCustOk.StatusCode);

        // 5. Stripping trường currentPayable & totalPayables khỏi API JSON của SalesStaff
        string partnersJson = await salesClient.GetStringAsync($"/api/partners?search={Uri.EscapeDataString(tag)}");
        string partnerDetailJson = await salesClient.GetStringAsync($"/api/partners/{supplier.Id}");
        string overviewJson = await salesClient.GetStringAsync("/api/reports/overview?trendDays=7");

        Assert.DoesNotContain("currentPayable", partnersJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("currentPayable", partnerDetailJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("totalPayables", overviewJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UserLifecycle_ProtectsLastActiveAdmin_BlocksSelfDemote_AndRevokesTokensOnDeactivateOrRoleChange()
    {
        JsonSerializerOptions webJson = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToLowerInvariant();
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", webJson);
        Assert.NotNull(roles);
        Guid adminRoleId = roles.First(r => r.Name == "Admin").Id;
        Guid accountantRoleId = roles.First(r => r.Name == "Accountant").Id;
        Guid salesRoleId = roles.First(r => r.Name == "SalesStaff").Id;

        // 1. Khi chỉ có 1 Admin duy nhất hoạt động -> chặn khóa hoặc hạ quyền Admin cuối cùng (CANNOT_REMOVE_LAST_ADMIN)
        HttpResponseMessage lastAdminDemote = await adminClient.PutAsJsonAsync($"/api/users/{adminAuth.User.Id}",
            new UpdateUserRequest(adminAuth.User.FullName, adminAuth.User.Email, adminAuth.User.Phone, accountantRoleId, true),
            webJson);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lastAdminDemote.StatusCode);
        Assert.Contains("CANNOT_REMOVE_LAST_ADMIN", await lastAdminDemote.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // 2. Tạo Admin thứ 2 -> Admin thứ 2 tự hạ quyền chính mình phải bị chặn (CANNOT_DEMOTE_SELF), rồi khóa Admin thứ 2 lại để giữ nguyên DB sạch
        string secondAdminUser = $"adm2_{tag}";
        UserDto secondAdmin = await (await adminClient.PostAsJsonAsync("/api/users",
            new CreateUserRequest(secondAdminUser, "Admin2@123", "Admin Phụ", null, null, adminRoleId, true),
            webJson)).Content.ReadFromJsonAsync<UserDto>(webJson)
            ?? throw new InvalidOperationException("Failed to create second admin.");

        using (HttpClient secondAdminClient = factory.CreateClient())
        {
            AuthResponse secondAuth = await LoginAsync(secondAdminClient, secondAdminUser, "Admin2@123");
            secondAdminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondAuth.AccessToken);

            HttpResponseMessage selfDemoteResp = await secondAdminClient.PutAsJsonAsync($"/api/users/{secondAdmin.Id}",
                new UpdateUserRequest(secondAdmin.FullName, null, null, accountantRoleId, true),
                webJson);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, selfDemoteResp.StatusCode);
            Assert.Contains("CANNOT_DEMOTE_SELF", await selfDemoteResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        HttpResponseMessage disableSecondResp = await adminClient.PutAsJsonAsync($"/api/users/{secondAdmin.Id}",
            new UpdateUserRequest(secondAdmin.FullName, null, null, adminRoleId, false),
            webJson);
        disableSecondResp.EnsureSuccessStatusCode();

        // 3. Đổi role user đang hoạt động -> thu hồi ngay RefreshToken cũ
        string staffUser = $"life_staff_{tag}";
        UserDto createdStaff = await (await adminClient.PostAsJsonAsync("/api/users",
            new CreateUserRequest(staffUser, "Staff@123", "NV Đời Sống Token", null, null, salesRoleId, true),
            webJson)).Content.ReadFromJsonAsync<UserDto>(webJson)
            ?? throw new InvalidOperationException("Failed to create staff user.");

        using HttpClient staffClient = factory.CreateClient();
        AuthResponse staffAuth1 = await LoginAsync(staffClient, staffUser, "Staff@123");

        HttpResponseMessage changeRoleResp = await adminClient.PutAsJsonAsync($"/api/users/{createdStaff.Id}",
            new UpdateUserRequest(createdStaff.FullName, null, null, accountantRoleId, true),
            webJson);
        changeRoleResp.EnsureSuccessStatusCode();

        HttpResponseMessage refreshAfterRoleChange = await staffClient.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(staffAuth1.RefreshToken),
            webJson);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterRoleChange.StatusCode);

        // 4. Đăng nhập lại rồi khóa tài khoản -> thu hồi RefreshToken VÀ GET /api/auth/me trả 401
        AuthResponse staffAuth2 = await LoginAsync(staffClient, staffUser, "Staff@123");
        staffClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffAuth2.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await staffClient.GetAsync("/api/auth/me")).StatusCode);

        HttpResponseMessage deactivateResp = await adminClient.PutAsJsonAsync($"/api/users/{createdStaff.Id}",
            new UpdateUserRequest(createdStaff.FullName, null, null, accountantRoleId, false),
            webJson);
        deactivateResp.EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await staffClient.GetAsync("/api/auth/me")).StatusCode);
        HttpResponseMessage refreshAfterDeactivate = await staffClient.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(staffAuth2.RefreshToken),
            webJson);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterDeactivate.StatusCode);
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
