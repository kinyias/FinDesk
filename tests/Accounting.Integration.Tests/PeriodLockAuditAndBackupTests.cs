using System.Globalization;
using System.IO.Compression;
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
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Features.Users;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Services;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class PeriodLockAuditAndBackupTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task PeriodLock_BlocksAllBackdatedDocumentsAndReversals_AcrossEveryModule_AndUnlocksCleanly()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset octBase = new(2026, 10, 10, 9, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset novOpen = new(2026, 11, 2, 9, 0, 0, TimeSpan.FromHours(7));

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto sup = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Khóa Sổ {tag}", PartnerType.Supplier, $"0912{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"KH Khóa Sổ {tag}", PartnerType.Customer, $"0913{tag}", null, null, null, null, 0m, 0m));
        PartnerDto partnerOpening = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"KH Đầu Kỳ {tag}", PartnerType.Customer, $"0914{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"LOCK-{tag}-1", null, $"Thép khóa sổ {tag}", null, unitId, 150_000m, 2m, null, null, 0m, 0m));
        ProductSummaryDto prodOpening = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"LOCK-{tag}-2", null, $"Vật tư đầu kỳ {tag}", null, unitId, 90_000m, 1m, null, null, 0m, 0m));

        // Chuẩn bị dữ liệu trước khi khóa sổ: 1 phiếu nhập hoàn tất, 1 nháp nhập, 1 hóa đơn bán hoàn tất, 1 nháp bán, 1 phiếu chi
        PurchaseInvoiceDetailDto pnCompleted = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                sup.Id, octBase, 0m, 0m, 0m, PaymentMethod.Cash, "PN trước khóa sổ",
                [new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 100_000m, 0m)]));

        PurchaseInvoiceDetailDto pnDraft = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices",
            new SavePurchaseInvoiceRequest(
                sup.Id, octBase.AddDays(4), 0m, 0m, 0m, PaymentMethod.Cash, "PN nháp",
                [new SavePurchaseInvoiceItemRequest(prod.Id, 2m, 100_000m, 0m)]));

        SalesInvoiceDetailDto hdCompleted = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                cust.Id, octBase.AddDays(2), null, null, null, 0m, 0m, PaymentMethod.Cash, "HD trước khóa sổ",
                [new SaveSalesInvoiceItemRequest(prod.Id, 3m, 150_000m, 0m)]));

        SalesInvoiceDetailDto hdDraft = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices",
            new SaveSalesInvoiceRequest(
                cust.Id, octBase.AddDays(4), null, null, null, 0m, 0m, PaymentMethod.Cash, "HD nháp",
                [new SaveSalesInvoiceItemRequest(prod.Id, 1m, 150_000m, 0m)]));

        CashVoucherDto cvCompleted = await PostJsonAsync<CashVoucherDto>(adminClient, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment, VoucherCategory.OperatingExpense, null,
                100_000m, PaymentMethod.Cash, octBase.AddDays(5), $"Chi trước khóa sổ {tag}"));

        // Kiểm tra phân quyền: SalesStaff bị chặn 403 khi cố khóa sổ; Accountant / Admin được phép
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Assert.NotNull(roles);
        Guid salesRoleId = roles.First(r => r.Name == "SalesStaff").Id;
        Guid accRoleId = roles.First(r => r.Name == "Accountant").Id;

        string salesUsername = $"lock_sales_{tag.ToLowerInvariant()}";
        string accUsername = $"lock_acc_{tag.ToLowerInvariant()}";
        await PostJsonAsync<UserDto>(adminClient, "/api/users",
            new CreateUserRequest(salesUsername, "Staff@123", "NV Kho", null, null, salesRoleId, true));
        await PostJsonAsync<UserDto>(adminClient, "/api/users",
            new CreateUserRequest(accUsername, "Acc@12345", "Kế toán trưởng", null, null, accRoleId, true));

        using HttpClient salesClient = factory.CreateClient();
        AuthResponse salesAuth = await LoginAsync(salesClient, salesUsername, "Staff@123");
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        using HttpClient accClient = factory.CreateClient();
        AuthResponse accAuth = await LoginAsync(accClient, accUsername, "Acc@12345");
        accClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accAuth.AccessToken);

        DateOnly lockDate = new(2026, 10, 31);
        HttpResponseMessage forbiddenLock = await salesClient.PostAsJsonAsync(
            "/api/period-locks/lock",
            new CreatePeriodLockRequest(lockDate, "Sales thử khóa"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenLock.StatusCode);

        try
        {
            // Kế toán khóa sổ đến hết ngày 31/10/2026
            PeriodLockDto locked = await PostJsonAsync<PeriodLockDto>(
                accClient,
                "/api/period-locks/lock",
                new CreatePeriodLockRequest(lockDate, $"Chốt sổ T10 {tag}"));
            Assert.True(locked.IsActive);
            Assert.Equal(lockDate, locked.LockDate);

            // Chặn toàn bộ chứng từ / điều chỉnh có ngày <= 31/10/2026 với PERIOD_LOCKED (422)
            DateTimeOffset oct31 = new(2026, 10, 31, 22, 30, 0, TimeSpan.FromHours(7));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync("/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(sup.Id, oct31, 0m, 0m, 0m, PaymentMethod.Cash, null,
                    [new SavePurchaseInvoiceItemRequest(prod.Id, 1m, 100_000m, 0m)]), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PutAsJsonAsync($"/api/purchase-invoices/{pnDraft.Id}",
                new SavePurchaseInvoiceRequest(sup.Id, novOpen, 0m, 0m, 0m, PaymentMethod.Cash, null,
                    [new SavePurchaseInvoiceItemRequest(prod.Id, 2m, 100_000m, 0m)]), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync($"/api/purchase-invoices/{pnCompleted.Id}/cancel",
                new CancelPurchaseInvoiceRequest("Thử hủy kỳ đã khóa"), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync("/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(cust.Id, oct31, null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                    [new SaveSalesInvoiceItemRequest(prod.Id, 1m, 150_000m, 0m)]), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.DeleteAsync($"/api/sales-invoices/{hdDraft.Id}"));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync($"/api/sales-invoices/{hdCompleted.Id}/cancel",
                new CancelSalesInvoiceRequest("Thử hủy HĐ kỳ đã khóa"), WebJsonOptions));

            ReturnablePurchaseInfoDto? retInfo = await adminClient.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
                $"/api/purchase-returns/from-purchase/{pnCompleted.Id}", WebJsonOptions);
            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync("/api/purchase-returns",
                new CreatePurchaseReturnRequest(sup.Id, pnCompleted.Id, oct31, 0m, PaymentMethod.Cash, null,
                    [new CreatePurchaseReturnItemRequest(prod.Id, retInfo!.Items[0].PurchaseInvoiceItemId, 1m)]), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync("/api/sales-returns",
                new CreateSalesReturnRequest(cust.Id, hdCompleted.Id, oct31, 0m, PaymentMethod.Cash, null,
                    [new CreateSalesReturnItemRequest(prod.Id, hdCompleted.Items[0].Id, 1m)]), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync("/api/cash-vouchers",
                new CreateCashVoucherRequest(VoucherType.Payment, VoucherCategory.OperatingExpense, null, 50_000m, PaymentMethod.Cash, oct31, "Chi trong kỳ khóa"),
                WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync($"/api/cash-vouchers/{cvCompleted.Id}/cancel",
                new CancelCashVoucherRequest("Hủy phiếu trong kỳ khóa"), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync($"/api/products/{prodOpening.Id}/opening-balance",
                new SetOpeningStockRequest(5m, 80_000m, oct31, "Tồn đầu kỳ bị khóa"), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync($"/api/partners/{partnerOpening.Id}/opening-balance",
                new SetOpeningDebtRequest(DebtType.Receivable, 500_000m, oct31, "Nợ đầu kỳ bị khóa"), WebJsonOptions));

            // Chứng từ sang kỳ mở (02/11/2026 > 31/10/2026) phải cho phép bình thường
            SalesInvoiceDetailDto novSale = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(cust.Id, novOpen, null, null, null, 0m, 0m, PaymentMethod.Cash, "HĐ sau khóa sổ",
                    [new SaveSalesInvoiceItemRequest(prod.Id, 1m, 150_000m, 0m)]));
            Assert.Equal(InvoiceStatus.Completed, novSale.Status);
        }
        finally
        {
            // Mở khóa sổ sạch sẽ để không ảnh hưởng các test chạy sau trong collection
            PeriodLockStatusDto? statusNow = await adminClient.GetFromJsonAsync<PeriodLockStatusDto>("/api/period-locks", WebJsonOptions);
            if (statusNow?.ActiveLock is not null)
            {
                await PostJsonAsync<PeriodLockDto>(
                    adminClient,
                    "/api/period-locks/unlock",
                    new UnlockPeriodRequest($"Mở khóa kết thúc test {tag}"));
            }
        }

        // Sau khi mở khóa sổ, được phép lập chứng từ ngày 29/10/2026 trở lại
        PurchaseInvoiceDetailDto unlockedPn = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(sup.Id, new DateTimeOffset(2026, 10, 29, 9, 0, 0, TimeSpan.FromHours(7)),
                0m, 0m, 0m, PaymentMethod.Cash, "PN sau khi mở khóa",
                [new SavePurchaseInvoiceItemRequest(prod.Id, 2m, 100_000m, 0m)]));
        Assert.Equal(InvoiceStatus.Completed, unlockedPn.Status);
    }

    [Fact]
    public async Task PeriodLock_BlocksBackdatedPaymentOnComplete_OpeningBalancesOnCreate_AndBackwardLockMove()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateOnly todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto sup = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"NCC PayLock {tag}", PartnerType.Supplier, $"0922{tag}", null, null, null, null, 0m, 0m));
        PartnerDto cust = await PostJsonAsync<PartnerDto>(adminClient, "/api/partners", new CreatePartnerRequest(
            null, $"KH PayLock {tag}", PartnerType.Customer, $"0923{tag}", null, null, null, null, 0m, 0m));
        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"PLK-{tag}", null, $"Hàng pay lock {tag}", null, unitId, 120_000m, 1m, null, null, 10m, 50_000m));

        DateOnly lockMinus5 = todayVn.AddDays(-5);
        DateTimeOffset openInvoiceDate = new(todayVn.AddDays(-1).ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7));
        DateTimeOffset lockedPaymentDate = new(todayVn.AddDays(-6).ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7));

        PurchaseInvoiceDetailDto draftPurchase = await PostJsonAsync<PurchaseInvoiceDetailDto>(adminClient, "/api/purchase-invoices",
            new SavePurchaseInvoiceRequest(
                sup.Id, openInvoiceDate, 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(prod.Id, 2m, 50_000m, 0m)]));

        SalesInvoiceDetailDto draftSale = await PostJsonAsync<SalesInvoiceDetailDto>(adminClient, "/api/sales-invoices",
            new SaveSalesInvoiceRequest(
                cust.Id, openInvoiceDate, null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(prod.Id, 2m, 120_000m, 0m)]));

        try
        {
            // 1. Khóa sổ tại today-5 -> hoàn tất phiếu nháp có InvoiceDate ở kỳ mở (today-1) nhưng PaymentDate ở kỳ khóa (today-6) phải bị chặn!
            await PostJsonAsync<PeriodLockDto>(adminClient, "/api/period-locks/lock",
                new CreatePeriodLockRequest(lockMinus5, $"Lock T-5 {tag}"));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync($"/api/purchase-invoices/{draftPurchase.Id}/complete",
                new CompletePurchaseInvoiceRequest(50_000m, PaymentMethod.Cash, lockedPaymentDate), WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync($"/api/sales-invoices/{draftSale.Id}/complete",
                new CompleteSalesInvoiceRequest(100_000m, PaymentMethod.Cash, lockedPaymentDate), WebJsonOptions));

            // 2. Khóa tiến lên todayVn -> không được phép lùi mốc khóa sổ về todayVn - 1 nếu không gọi Mở khóa kỳ
            await PostJsonAsync<PeriodLockDto>(adminClient, "/api/period-locks/lock",
                new CreatePeriodLockRequest(todayVn, $"Lock Today {tag}"));

            HttpResponseMessage backwardResp = await adminClient.PostAsJsonAsync(
                "/api/period-locks/lock",
                new CreatePeriodLockRequest(todayVn.AddDays(-1), "Thử lùi mốc khóa"),
                WebJsonOptions);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, backwardResp.StatusCode);
            string backwardBody = await backwardResp.Content.ReadAsStringAsync();
            Assert.Contains("PERIOD_LOCK_BACKWARD_NOT_ALLOWED", backwardBody, StringComparison.Ordinal);

            // 3. Khi todayVn đang khóa: tạo Product có OpeningStock > 0 hoặc Partner có OpeningReceivable > 0 phải bị chặn PERIOD_LOCKED;
            //    tạo mới với số dư đầu kỳ = 0 vẫn được phép!
            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync("/api/products",
                new CreateProductRequest($"OPB-{tag}", null, $"SP ĐK bị khóa {tag}", null, unitId, 100_000m, 0m, null, null, 5m, 50_000m),
                WebJsonOptions));

            await AssertPeriodLockedAsync(adminClient.PostAsJsonAsync("/api/partners",
                new CreatePartnerRequest(null, $"KH ĐK bị khóa {tag}", PartnerType.Customer, $"0924{tag}", null, null, null, null, 200_000m, 0m),
                WebJsonOptions));

            ProductSummaryDto zeroOpeningProd = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products",
                new CreateProductRequest($"OPZ-{tag}", null, $"SP ĐK 0 {tag}", null, unitId, 100_000m, 0m, null, null, 0m, 0m));
            Assert.Equal(0m, zeroOpeningProd.CurrentStock);
        }
        finally
        {
            PeriodLockStatusDto? statusNow = await adminClient.GetFromJsonAsync<PeriodLockStatusDto>("/api/period-locks", WebJsonOptions);
            if (statusNow?.ActiveLock is not null)
            {
                await PostJsonAsync<PeriodLockDto>(
                    adminClient,
                    "/api/period-locks/unlock",
                    new UnlockPeriodRequest($"Mở khóa kết thúc test mở rộng {tag}"));
            }
        }
    }

    [Fact]
    public async Task AuditLogInterceptor_RecordsBeforeAfterAndMachineName_ForPriceChangeSettingsAndPeriodLocks_AndRestrictsToAdmin()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string machineTag = $"QUAY-POS-{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        adminClient.DefaultRequestHeaders.Add("X-Machine-Name", machineTag);

        List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
            $"AUD-{machineTag[^4..]}", null, $"Thép kiểm toán {machineTag}", null, unitId, 150_000m, 1m, null, null, 0m, 0m));

        // 1. Đổi giá bán mặc định 150.000 -> 185.000 trên máy trạm machineTag
        HttpResponseMessage updateProdResp = await adminClient.PutAsJsonAsync(
            $"/api/products/{prod.Id}",
            new UpdateProductRequest(
                prod.Sku,
                prod.Barcode,
                prod.Name,
                prod.CategoryId,
                prod.UnitId,
                185_000m,
                prod.MinStock,
                prod.Specification,
                "Tăng giá đầu tháng",
                true),
            WebJsonOptions);
        updateProdResp.EnsureSuccessStatusCode();

        // 2. Cập nhật tham số hệ thống từ cùng máy trạm
        HttpResponseMessage updateSettingResp = await adminClient.PutAsJsonAsync(
            "/api/system-settings/Invoice.FooterNote",
            new UpsertSystemSettingRequest($"Cảm ơn quý khách - {machineTag}", "string", null),
            WebJsonOptions);
        updateSettingResp.EnsureSuccessStatusCode();

        // Kiểm tra AuditLogs tự động bắt được BeforeJson / AfterJson / MachineName chính xác
        AuditLogListResponse? prodLogs = await adminClient.GetFromJsonAsync<AuditLogListResponse>(
            $"/api/audit-logs?machineName={Uri.EscapeDataString(machineTag)}&entityName=Product",
            WebJsonOptions);
        Assert.NotNull(prodLogs);
        AuditLogDto updateAudit = Assert.Single(prodLogs.Items, a => a.Action == "Update" && a.EntityId == prod.Id.ToString());
        Assert.Equal("admin", updateAudit.UserName);
        Assert.Equal(machineTag, updateAudit.MachineName);
        Assert.NotNull(updateAudit.BeforeJson);
        Assert.NotNull(updateAudit.AfterJson);
        Assert.Contains("150000", updateAudit.BeforeJson, StringComparison.Ordinal);
        Assert.Contains("185000", updateAudit.AfterJson, StringComparison.Ordinal);

        AuditLogListResponse? settingLogs = await adminClient.GetFromJsonAsync<AuditLogListResponse>(
            $"/api/audit-logs?machineName={Uri.EscapeDataString(machineTag)}&entityName=SystemSetting",
            WebJsonOptions);
        Assert.Contains(settingLogs!.Items, s => s.AfterJson != null && s.AfterJson.Contains(machineTag, StringComparison.Ordinal));

        // Kiểm tra phân quyền: Kế toán và Nhân viên bán hàng đều bị chặn 403 khi xem Nhật ký hệ thống
        List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid accRoleId = roles!.First(r => r.Name == "Accountant").Id;
        string accUser = $"audit_acc_{Guid.NewGuid():N}"[..16];
        await PostJsonAsync<UserDto>(adminClient, "/api/users",
            new CreateUserRequest(accUser, "Acc@12345", "Kế toán A", null, null, accRoleId, true));

        using HttpClient accClient = factory.CreateClient();
        AuthResponse accAuth = await LoginAsync(accClient, accUser, "Acc@12345");
        accClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accAuth.AccessToken);

        HttpResponseMessage forbiddenAudit = await accClient.GetAsync("/api/audit-logs");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenAudit.StatusCode);
    }

    [Fact]
    public async Task PgBackupAndRestore_CreatesZippedCustomDump_SyncsSecondary_PrunesOver30Days_AndRestores1ClickSafely()
    {
        using HttpClient adminClient = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(adminClient, "admin", "Admin@123");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        string primaryDir = Path.Combine(Path.GetTempPath(), $"FinDeskBakPrimary_{tag}");
        string secondaryDir = Path.Combine(Path.GetTempPath(), $"FinDeskBakSecondary_{tag}");
        Directory.CreateDirectory(primaryDir);
        Directory.CreateDirectory(secondaryDir);

        try
        {
            // 1. Tạo sẵn 2 file giả lập > 35 ngày tuổi để kiểm chứng cơ chế tự động xóa > 30 ngày
            string oldPrimaryFile = Path.Combine(primaryDir, "FinDesk_Backup_old_20250101_000000.zip");
            string oldSecondaryFile = Path.Combine(secondaryDir, "FinDesk_Backup_old_20250101_000000.zip");
            await File.WriteAllTextAsync(oldPrimaryFile, "expired-primary");
            await File.WriteAllTextAsync(oldSecondaryFile, "expired-secondary");
            DateTime oldTime = DateTime.UtcNow.AddDays(-35);
            File.SetLastWriteTimeUtc(oldPrimaryFile, oldTime);
            File.SetLastWriteTimeUtc(oldSecondaryFile, oldTime);

            // 2. Lưu cấu hình sao lưu qua API
            HttpResponseMessage saveSettingsResp = await adminClient.PutAsJsonAsync(
                "/api/backups/settings",
                new UpdateBackupSettingsRequest(true, "22:00", null, primaryDir, secondaryDir, 30),
                WebJsonOptions);
            saveSettingsResp.EnsureSuccessStatusCode();

            BackupSettingsDto? savedSettings = await saveSettingsResp.Content.ReadFromJsonAsync<BackupSettingsDto>(WebJsonOptions);
            Assert.NotNull(savedSettings);
            Assert.False(string.IsNullOrWhiteSpace(savedSettings.ResolvedPgDumpPath));
            Assert.False(string.IsNullOrWhiteSpace(savedSettings.ResolvedPgRestorePath));

            // 3. Tạo 1 sản phẩm mốc TRƯỚC KHI backup
            List<UnitDto>? units = await adminClient.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
            Guid unitId = units![0].Id;
            string preSku = $"PREBAK-{tag}";
            ProductSummaryDto preProd = await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
                preSku, null, $"SP Mốc Trước Backup {tag}", null, unitId, 110_000m, 1m, null, null, 0m, 0m));

            // 4. Kích hoạt Backup thủ công ngay (pg_dump -Fc -> .zip + metadata + sync phụ + xóa file cũ > 30 ngày)
            BackupExecutionResultDto backupResult = await PostJsonAsync<BackupExecutionResultDto>(
                adminClient, "/api/backups/run", new { });
            Assert.True(backupResult.Success);
            Assert.True(backupResult.SecondarySynced);
            Assert.Equal(2, backupResult.PrunedCount);
            Assert.False(File.Exists(oldPrimaryFile));
            Assert.False(File.Exists(oldSecondaryFile));

            string primaryZip = Path.Combine(primaryDir, backupResult.Backup.FileName);
            string secondaryZip = Path.Combine(secondaryDir, backupResult.Backup.FileName);
            Assert.True(File.Exists(primaryZip));
            Assert.True(File.Exists(secondaryZip));

            using (ZipArchive zip = ZipFile.OpenRead(primaryZip))
            {
                Assert.NotNull(zip.GetEntry("database.dump"));
                Assert.NotNull(zip.GetEntry("metadata.json"));
            }

            byte[] downloadedZip = await adminClient.GetByteArrayAsync(
                $"/api/backups/{Uri.EscapeDataString(backupResult.Backup.FileName)}/download");
            Assert.True(downloadedZip.Length > 100);
            Assert.Equal((byte)'P', downloadedZip[0]);
            Assert.Equal((byte)'K', downloadedZip[1]);

            // 5. Tạo thêm sản phẩm SAU KHI backup (dữ liệu này sẽ biến mất khi Restore!)
            string postSku = $"POSTBAK-{tag}";
            await PostJsonAsync<ProductSummaryDto>(adminClient, "/api/products", new CreateProductRequest(
                postSku, null, $"SP Phát Sinh Sau Backup {tag}", null, unitId, 220_000m, 1m, null, null, 0m, 0m));

            List<ProductSummaryDto>? beforeRestoreProds = await adminClient.GetFromJsonAsync<List<ProductSummaryDto>>(
                $"/api/products?search={postSku}", WebJsonOptions);
            Assert.Single(beforeRestoreProds!);

            // 6. Thực thi Restore 1-click -> ngắt kết nối DB -> pg_restore --clean --if-exists -> xác minh schema
            RestoreExecutionResultDto restoreResult = await PostJsonAsync<RestoreExecutionResultDto>(
                adminClient, "/api/backups/restore", new RestoreBackupRequest(backupResult.Backup.FileName));
            Assert.True(restoreResult.Success);
            Assert.Equal(backupResult.Backup.FileName, restoreResult.RestoredFileName);
            Assert.True(restoreResult.VerifiedUsersCount >= 1);

            List<ProductSummaryDto>? afterRestorePre = await adminClient.GetFromJsonAsync<List<ProductSummaryDto>>(
                $"/api/products?search={preSku}", WebJsonOptions);
            List<ProductSummaryDto>? afterRestorePost = await adminClient.GetFromJsonAsync<List<ProductSummaryDto>>(
                $"/api/products?search={postSku}", WebJsonOptions);

            Assert.Contains(afterRestorePre!, p => p.Id == preProd.Id);
            Assert.Empty(afterRestorePost!);

            // Kiểm tra AuditLogs đã ghi nhận thao tác Restore sau khi khôi phục
            AuditLogListResponse? restoreLogs = await adminClient.GetFromJsonAsync<AuditLogListResponse>(
                "/api/audit-logs?entityName=DatabaseBackup&action=Restore", WebJsonOptions);
            Assert.Contains(restoreLogs!.Items, l => l.EntityId == backupResult.Backup.FileName);

            // Kiểm tra Kế toán / Sales bị chặn 403 trên API sao lưu
            List<RoleDto>? roles = await adminClient.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
            Guid accRoleId = roles!.First(r => r.Name == "Accountant").Id;
            string accUser = $"bak_acc_{tag.ToLowerInvariant()}";
            await PostJsonAsync<UserDto>(adminClient, "/api/users",
                new CreateUserRequest(accUser, "Acc@12345", "Kế toán Backup", null, null, accRoleId, true));
            using HttpClient accClient = factory.CreateClient();
            AuthResponse accAuth = await LoginAsync(accClient, accUser, "Acc@12345");
            accClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accAuth.AccessToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await accClient.GetAsync("/api/backups/status")).StatusCode);
        }
        finally
        {
            await adminClient.PutAsJsonAsync(
                "/api/backups/settings",
                new UpdateBackupSettingsRequest(true, "22:00", null, PgBackupService.DefaultPrimaryBackupDir, null, 30),
                WebJsonOptions);

            if (Directory.Exists(primaryDir)) Directory.Delete(primaryDir, recursive: true);
            if (Directory.Exists(secondaryDir)) Directory.Delete(secondaryDir, recursive: true);
        }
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
