using System.Globalization;
using Accounting.Application.Abstractions;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Features.Users;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Infrastructure.Persistence;

public sealed class SeedCurrentUserContext : ICurrentUserService
{
    public Guid? UserId { get; private set; }
    public string Username { get; private set; } = "admin";
    public UserRole? Role { get; private set; } = UserRole.Admin;
    public bool CanViewCostAndProfit { get; private set; } = true;
    public string MachineName { get; private set; } = "MAY-CHU-SERVER";
    public string? ClientIp => "127.0.0.1";
    public bool IsAuthenticated { get; private set; } = true;

    public void SetActor(Guid? userId, string username, UserRole role, bool canViewCostAndProfit, string machineName)
    {
        UserId = userId;
        Username = username;
        Role = role;
        CanViewCostAndProfit = canViewCostAndProfit;
        MachineName = machineName;
        IsAuthenticated = true;
    }
}

public sealed record PaintDemoSeedSummary(
    bool Skipped,
    string Message,
    int UsersCount,
    int UnitsCount,
    int CategoriesCount,
    int ProductsCount,
    int PartnersCount,
    int PurchaseInvoicesCount,
    int SalesInvoicesCount,
    int PurchaseReturnsCount,
    int SalesReturnsCount,
    int CashVouchersCount);

public sealed class PaintDemoSeeder(
    AccountingDbContext dbContext,
    SeedCurrentUserContext currentUser,
    IDateTimeProvider dateTimeProvider,
    IUserService userService,
    ISystemSettingService settingService,
    IUnitService unitService,
    ICategoryService categoryService,
    IProductService productService,
    IPartnerService partnerService,
    IPurchaseInvoiceService purchaseInvoiceService,
    ISalesInvoiceService salesInvoiceService,
    IPurchaseReturnService purchaseReturnService,
    ISalesReturnService salesReturnService,
    ICashVoucherService cashVoucherService)
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<PaintDemoSeedSummary> SeedAsync(
        bool forceReset = false,
        CancellationToken cancellationToken = default)
    {
        User adminUser = await dbContext.Users
            .AsNoTracking()
            .FirstAsync(u => u.NormalizedUsername == "admin", cancellationToken);

        currentUser.SetActor(adminUser.Id, adminUser.Username, UserRole.Admin, true, "MAY-CHU-SERVER");

        if (forceReset)
        {
            await ResetBusinessDataAsync(cancellationToken);
        }
        else if (await dbContext.Products.AnyAsync(cancellationToken) ||
                 await dbContext.PurchaseInvoices.AnyAsync(cancellationToken) ||
                 await dbContext.SalesInvoices.AnyAsync(cancellationToken))
        {
            return new PaintDemoSeedSummary(
                Skipped: true,
                Message: "Cơ sở dữ liệu đã có dữ liệu nghiệp vụ. Bỏ qua seed mẫu (dùng --reset-paint-demo để làm mới).",
                UsersCount: await dbContext.Users.CountAsync(cancellationToken),
                UnitsCount: await dbContext.Units.CountAsync(cancellationToken),
                CategoriesCount: await dbContext.Categories.CountAsync(cancellationToken),
                ProductsCount: await dbContext.Products.CountAsync(cancellationToken),
                PartnersCount: await dbContext.Partners.CountAsync(cancellationToken),
                PurchaseInvoicesCount: await dbContext.PurchaseInvoices.CountAsync(cancellationToken),
                SalesInvoicesCount: await dbContext.SalesInvoices.CountAsync(cancellationToken),
                PurchaseReturnsCount: await dbContext.PurchaseReturns.CountAsync(cancellationToken),
                SalesReturnsCount: await dbContext.SalesReturns.CountAsync(cancellationToken),
                CashVouchersCount: await dbContext.CashVouchers.CountAsync(cancellationToken));
        }

        // 1. Đủ tài khoản đại diện cho tất cả các route / phân quyền: Admin, Accountant, SalesStaff
        (UserDto accountantUser, UserDto salesUser) = await SeedRouteUsersAsync(cancellationToken);

        // 2. Cập nhật thông tin doanh nghiệp bán sơn
        await SeedPaintCompanySettingsAsync(cancellationToken);

        // 3. Đơn vị tính (20 rows)
        Dictionary<string, UnitDto> units = await SeedUnitsAsync(cancellationToken);

        // 4. Nhóm hàng sơn & vật tư (20 rows)
        Dictionary<string, CategoryDto> categories = await SeedCategoriesAsync(cancellationToken);

        // 5. Sản phẩm sơn, bột trét, chống thấm & dụng cụ (36 rows)
        Dictionary<string, ProductSummaryDto> products = await SeedProductsAsync(categories, units, cancellationToken);

        // 6. Đối tác: 1 Khách lẻ mặc định + 7 NCC + 2 Vừa mua vừa bán + 15 Khách hàng (25 rows)
        Dictionary<string, PartnerDto> partners = await SeedPartnersAsync(cancellationToken);

        // Mốc thời gian tính theo giờ Việt Nam (+07:00), trải dài 35 ngày gần nhất đến hôm nay
        DateTimeOffset vnNow = dateTimeProvider.UtcNow.ToOffset(VietnamOffset);
        DateTimeOffset vnTodayStart = new(vnNow.Year, vnNow.Month, vnNow.Day, 0, 0, 0, VietnamOffset);

        DateTimeOffset AtDay(int daysOffset, int hour, int minute = 0)
        {
            DateTimeOffset target = vnTodayStart.AddDays(daysOffset).AddHours(hour).AddMinutes(minute);
            if (target >= vnNow.AddMinutes(-10))
            {
                // Đảm bảo chứng từ trong ngày hôm nay luôn nằm trước thời điểm hiện tại và giữ thứ tự tăng dần
                int minutesIntoDay = Math.Clamp((hour * 60) + minute, 0, 24 * 60);
                int offsetMinutes = Math.Max(1, (24 * 60 - minutesIntoDay) / 15 + 1);
                return vnNow.AddMinutes(-offsetMinutes);
            }
            return target;
        }

        // 7. Chạy chuỗi nghiệp vụ theo đúng trình tự thời gian (Chronological Order)
        //    để Giá vốn bình quân (MAC), Thẻ kho và Công nợ chính xác tuyệt đối.
        var completedPurchases = new List<PurchaseInvoiceDetailDto>();
        var completedSales = new List<SalesInvoiceDetailDto>();

        void UseAdmin() => currentUser.SetActor(adminUser.Id, adminUser.Username, UserRole.Admin, true, "MAY-CHU-SERVER");
        void UseAccountant() => currentUser.SetActor(accountantUser.Id, accountantUser.Username, UserRole.Accountant, true, "MAY-KETOAN-01");
        void UseSalesStaff() => currentUser.SetActor(salesUser.Id, salesUser.Username, UserRole.SalesStaff, false, "QUAY-POS-01");

        // --- GIAI ĐOẠN 1: NHẬP KHO ĐẦU KỲ (Ngày -34 đến -26) ---
        UseAccountant();
        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0001"].Id, AtDay(-34, 8, 30), 1_500_000m, 450_000m, 40_000_000m, PaymentMethod.BankTransfer,
                "Nhập lô sơn nội/ngoại thất Dulux tháng đầu kỳ",
                [
                    new("DLX-5IN1-5L".IdOf(products), 30m, 1_120_000m, 0m),
                    new("DLX-5IN1-1L".IdOf(products), 40m, 265_000m, 0m),
                    new("DLX-EAS-15L".IdOf(products), 20m, 1_780_000m, 0m),
                    new("DLX-WSH-5L".IdOf(products), 25m, 1_240_000m, 0m),
                    new("DLX-LOT-18L".IdOf(products), 22m, 1_560_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0002"].Id, AtDay(-33, 9, 15), 800_000m, 350_000m, 30_000_000m, PaymentMethod.BankTransfer,
                "Nhập sơn Jotun Majestic & Jotashield lô 1",
                [
                    new("JOT-MAJ-5L".IdOf(products), 24m, 1_190_000m, 0m),
                    new("JOT-MAJ-15L".IdOf(products), 15m, 2_820_000m, 0m),
                    new("JOT-JSH-5L".IdOf(products), 24m, 1_310_000m, 0m),
                    new("JOT-LOT-17L".IdOf(products), 20m, 1_640_000m, 0m),
                    new("JOT-BOT-40K".IdOf(products), 60m, 295_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0003"].Id, AtDay(-32, 10, 0), 500_000m, 200_000m, 25_000_000m, PaymentMethod.BankTransfer,
                "Nhập sơn Nippon nội thất, chống thấm & bột trét",
                [
                    new("NIP-ODL-5L".IdOf(products), 24m, 960_000m, 0m),
                    new("NIP-MAT-18L".IdOf(products), 25m, 1_180_000m, 0m),
                    new("NIP-WEA-5L".IdOf(products), 20m, 1_140_000m, 0m),
                    new("NIP-LOT-18L".IdOf(products), 18m, 1_390_000m, 0m),
                    new("NIP-SKM-40K".IdOf(products), 50m, 325_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0004"].Id, AtDay(-31, 14, 0), 0m, 250_000m, 20_000_000m, PaymentMethod.Cash,
                "Nhập chất chống thấm Kova CT-11A & sơn K-871",
                [
                    new("KOV-CT11A-20K".IdOf(products), 24m, 1_720_000m, 0m),
                    new("KOV-CT11A-4K".IdOf(products), 35m, 395_000m, 0m),
                    new("KOV-K871-20K".IdOf(products), 18m, 1_510_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0005"].Id, AtDay(-30, 8, 45), 0m, 120_000m, 12_000_000m, PaymentMethod.Cash,
                "Nhập sơn dầu Bạch Tuyết & sơn chống rỉ",
                [
                    new("BT-DAU-08L".IdOf(products), 60m, 98_000m, 0m),
                    new("BT-CRI-3L".IdOf(products), 30m, 275_000m, 0m),
                    new("JOT-EPX-5L".IdOf(products), 14m, 890_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0006"].Id, AtDay(-29, 11, 20), 200_000m, 0m, 5_000_000m, PaymentMethod.Cash,
                "Nhập rulo, chổi quét sơn, băng keo & giấy nhám",
                [
                    new("DC-ROL-9IN".IdOf(products), 80m, 34_000m, 0m),
                    new("DC-CHOI-4IN".IdOf(products), 90m, 24_000m, 0m),
                    new("DC-BKEO-24".IdOf(products), 160m, 12_500m, 0m),
                    new("DC-NHAM-180".IdOf(products), 200m, 5_500m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0007"].Id, AtDay(-28, 15, 10), 0m, 150_000m, 10_000_000m, PaymentMethod.BankTransfer,
                "Nhập dung môi pha sơn, xăng thơm & sơn PU gỗ",
                [
                    new("XYL-DM-5L".IdOf(products), 30m, 185_000m, 0m),
                    new("PU-G8-1L".IdOf(products), 45m, 115_000m, 0m),
                    new("KEO-AB-1K".IdOf(products), 30m, 92_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0001"].Id, AtDay(-27, 9, 0), 500_000m, 300_000m, 0m, PaymentMethod.BankTransfer,
                "Nhập bổ sung Dulux Inspire, EasyClean 5L, Aquatech & bột trét (công nợ)",
                [
                    new("DLX-EAS-5L".IdOf(products), 30m, 645_000m, 0m),
                    new("DLX-INS-18L".IdOf(products), 24m, 1_360_000m, 0m),
                    new("DLX-WSH-15L".IdOf(products), 14m, 3_320_000m, 0m),
                    new("DLX-WSH-1L".IdOf(products), 30m, 315_000m, 0m),
                    new("DLX-LNT-18L".IdOf(products), 18m, 1_890_000m, 0m),
                    new("DLX-CT-20K".IdOf(products), 20m, 1_960_000m, 0m),
                    new("DLX-BOT-40K".IdOf(products), 70m, 345_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0002"].Id, AtDay(-26, 10, 30), 400_000m, 200_000m, 0m, PaymentMethod.BankTransfer,
                "Nhập bổ sung Jotun Essence, Jotashield 15L & WaterGuard (công nợ)",
                [
                    new("JOT-ESS-17L".IdOf(products), 22m, 1_290_000m, 0m),
                    new("JOT-JSH-15L".IdOf(products), 14m, 3_480_000m, 0m),
                    new("JOT-CT-20K".IdOf(products), 18m, 1_840_000m, 0m),
                    new("NIP-WP-20K".IdOf(products), 16m, 1_690_000m, 0m)
                ]), cancellationToken)).Invoice);

        // --- GIAI ĐOẠN 2: BÁN HÀNG, NHẬP BỔ SUNG, TRẢ HÀNG & SỔ QUỸ (Ngày -25 đến -1) ---
        UseSalesStaff();
        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0001"].Id, AtDay(-25, 9, 10), "Anh Tuấn (Đội trưởng)", "0913445566",
                "Công trình KĐT Vinhomes Smart City, Tây Mỗ, Nam Từ Liêm", 500_000m, 15_000_000m, PaymentMethod.BankTransfer,
                "Giao đợt 1 bột trét + sơn lót",
                [
                    new("DLX-BOT-40K".IdOf(products), 25m, 410_000m, 0m),
                    new("DLX-LOT-18L".IdOf(products), 6m, 1_850_000m, 0m),
                    new("DC-ROL-9IN".IdOf(products), 12m, 52_000m, 0m),
                    new("DC-NHAM-180".IdOf(products), 40m, 10_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0002"].Id, AtDay(-24, 14, 20), "Chú Bảy", "0988223344",
                "Biệt thự LK-14 KĐT Văn Phú, Hà Đông", 0m, 20_000_000m, PaymentMethod.Cash,
                "Sơn ngoại thất Weathershield & chống thấm Kova",
                [
                    new("DLX-WSH-15L".IdOf(products), 4m, 3_890_000m, 0m),
                    new("DLX-LNT-18L".IdOf(products), 4m, 2_250_000m, 0m),
                    new("KOV-CT11A-20K".IdOf(products), 5m, 2_050_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Phiếu trả hàng bán #1 (từ đơn KH-0001: dư 2 bao bột trét)
        await CreateSalesReturnFullOrCreditAsync(completedSales[0], 0, 2m, AtDay(-23, 16, 0), refundCash: false, "Trả lại 2 bao bột trét nguyên bao chưa khui", cancellationToken);

        // Phiếu nhập #10 (NCC-0003) + Trả hàng nhập #1
        UseAccountant();
        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0003"].Id, AtDay(-22, 9, 0), 0m, 150_000m, 15_000_000m, PaymentMethod.BankTransfer,
                "Nhập bổ sung Nippon Odour-less & Matex",
                [
                    new("NIP-ODL-5L".IdOf(products), 16m, 975_000m, 0m),
                    new("NIP-MAT-18L".IdOf(products), 15m, 1_195_000m, 0m),
                    new("NIP-WEA-5L".IdOf(products), 12m, 1_160_000m, 0m)
                ]), cancellationToken)).Invoice);

        await CreatePurchaseReturnAsync(completedPurchases[9], 0, 2m, AtDay(-21, 15, 0), refundCash: false, "Trả 2 lon Nippon Odour-less bị móp nắp", cancellationToken);

        // Bán hàng tiếp theo (-21 đến -15)
        UseSalesStaff();
        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0000"].Id, AtDay(-21, 10, 15), "Anh Hùng (Khách lẻ)", "0904112233",
                "Tại cửa hàng", 0m, 4_289_000m, PaymentMethod.Cash,
                "Khách lẻ mua sơn lại phòng khách",
                [
                    new("DLX-5IN1-5L".IdOf(products), 2m, 1_380_000m, 0m),
                    new("DLX-5IN1-1L".IdOf(products), 3m, 340_000m, 0m),
                    new("DC-ROL-9IN".IdOf(products), 4m, 52_000m, 0m),
                    new("DC-CHOI-4IN".IdOf(products), 5m, 38_000m, 0m),
                    new("DC-BKEO-24".IdOf(products), 6m, 18_500m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0003"].Id, AtDay(-20, 8, 50), "Chị Lan Anh", "0977556677",
                "Kho Đại lý Phương Đông, Hoài Đức", 800_000m, 0m, PaymentMethod.BankTransfer,
                "Đại lý cấp 2 nhập hàng Jotun (ghi nợ 15 ngày)",
                [
                    new("JOT-MAJ-5L".IdOf(products), 8m, 1_420_000m, 0m),
                    new("JOT-JSH-5L".IdOf(products), 8m, 1_560_000m, 0m),
                    new("JOT-ESS-17L".IdOf(products), 6m, 1_550_000m, 0m),
                    new("JOT-LOT-17L".IdOf(products), 5m, 1_960_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Thu nợ KH-0001 + Trả nợ NCC-0001 + Chi phí vận hành
        UseAccountant();
        await CreateDebtSettlementAsync(VoucherType.Receipt, partners["KH-0001"].Id, 8_000_000m, PaymentMethod.BankTransfer, AtDay(-19, 10, 0), "Thu nợ đợt 1 công trình Smart City", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Payment, partners["NCC-0001"].Id, 30_000_000m, PaymentMethod.BankTransfer, AtDay(-19, 14, 0), "Thanh toán công nợ AkzoNobel Dulux", cancellationToken);
        await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.OperatingExpense, null, 12_000_000m, PaymentMethod.BankTransfer, AtDay(-18, 9, 0),
            "Thanh toán tiền thuê mặt bằng cửa hàng & kho sơn tháng trước"), cancellationToken);

        // Đơn bán #5 - #9
        UseSalesStaff();
        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0004"].Id, AtDay(-18, 11, 0), "Kỹ sư Nam", "0936889900",
                "Dự án Nhà xưởng KCN Quang Minh, Mê Linh", 400_000m, 0m, PaymentMethod.BankTransfer,
                "Sơn Epoxy nền xưởng & sơn chống rỉ kết cấu thép (ghi nợ dự án)",
                [
                    new("JOT-EPX-5L".IdOf(products), 6m, 1_080_000m, 0m),
                    new("BT-CRI-3L".IdOf(products), 12m, 345_000m, 0m),
                    new("BT-DAU-08L".IdOf(products), 20m, 125_000m, 0m),
                    new("XYL-DM-5L".IdOf(products), 10m, 235_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0005"].Id, AtDay(-17, 15, 30), "Anh Quang", "0915334455",
                "Số 45 Nguyễn Khang, Cầu Giấy", 0m, 8_000_000m, PaymentMethod.Cash,
                "Sơn sửa nhà phố 4 tầng",
                [
                    new("NIP-ODL-5L".IdOf(products), 5m, 1_180_000m, 0m),
                    new("NIP-MAT-18L".IdOf(products), 4m, 1_450_000m, 0m),
                    new("NIP-LOT-18L".IdOf(products), 3m, 1_690_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0006"].Id, AtDay(-16, 9, 45), "Anh Đạt", "0942778899",
                "Chung cư Imperia Garden, Thanh Xuân", 0m, 0m, PaymentMethod.BankTransfer,
                "Ghi nợ thi công hoàn thiện căn hộ",
                [
                    new("DLX-EAS-15L".IdOf(products), 5m, 2_150_000m, 0m),
                    new("DLX-EAS-5L".IdOf(products), 6m, 790_000m, 0m),
                    new("DLX-LOT-18L".IdOf(products), 3m, 1_850_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0007"].Id, AtDay(-15, 13, 20), "Chị Thảo", "0963114477",
                "Studio Nội Thất Mộc, Hai Bà Trưng", 200_000m, 5_000_000m, PaymentMethod.BankTransfer,
                "Sơn PU đồ gỗ nội thất & keo dán",
                [
                    new("PU-G8-1L".IdOf(products), 18m, 148_000m, 0m),
                    new("KEO-AB-1K".IdOf(products), 12m, 118_000m, 0m),
                    new("XYL-DM-5L".IdOf(products), 6m, 235_000m, 0m),
                    new("DC-NHAM-180".IdOf(products), 50m, 10_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Đơn bán hủy #1 (ngày -15)
        SalesInvoiceDetailDto cancelledSale1 = (await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0008"].Id, AtDay(-15, 16, 40), "Anh Phúc", "0981229900",
                "Long Biên, Hà Nội", 0m, 0m, PaymentMethod.Cash,
                "Khách đặt nhầm dòng sơn bóng thay vì sơn mờ",
                [
                    new("JOT-MAJ-5L".IdOf(products), 4m, 1_420_000m, 0m)
                ]), cancellationToken)).Invoice;
        await salesInvoiceService.CancelAsync(cancelledSale1.Id, new CancelSalesInvoiceRequest("Khách đổi sang dòng sơn mờ nội thất"), cancellationToken);

        // --- GIAI ĐOẠN 3: NHẬP HÀNG ĐỢT 2 & BÁN HÀNG GIỮA KỲ (Ngày -14 đến -6) ---
        UseAccountant();
        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0004"].Id, AtDay(-14, 9, 0), 300_000m, 180_000m, 0m, PaymentMethod.BankTransfer,
                "Nhập bổ sung chống thấm Kova CT-11A (công nợ)",
                [
                    new("KOV-CT11A-20K".IdOf(products), 15m, 1_750_000m, 0m),
                    new("KOV-CT11A-4K".IdOf(products), 25m, 402_000m, 0m),
                    new("KOV-K871-20K".IdOf(products), 12m, 1_530_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["DT-0001"].Id, AtDay(-13, 14, 0), 0m, 100_000m, 5_000_000m, PaymentMethod.Cash,
                "Nhập bột trét & vật tư phụ từ đối tác Hòa Phát",
                [
                    new("DLX-BOT-40K".IdOf(products), 30m, 348_000m, 0m),
                    new("JOT-BOT-40K".IdOf(products), 25m, 298_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0005"].Id, AtDay(-12, 10, 30), 0m, 80_000m, 6_000_000m, PaymentMethod.Cash,
                "Nhập thêm sơn dầu Bạch Tuyết & sơn Epoxy",
                [
                    new("BT-DAU-08L".IdOf(products), 40m, 101_000m, 0m),
                    new("JOT-EPX-5L".IdOf(products), 10m, 905_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Phiếu nhập hủy #1
        PurchaseInvoiceDetailDto cancelledPurchase1 = (await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0006"].Id, AtDay(-12, 15, 0), 0m, 0m, 0m, PaymentMethod.Cash,
                "Nhập nhầm kích thước chổi sơn",
                [
                    new("DC-CHOI-4IN".IdOf(products), 20m, 24_000m, 0m)
                ]), cancellationToken)).Invoice;
        await purchaseInvoiceService.CancelAsync(cancelledPurchase1.Id, new CancelPurchaseInvoiceRequest("NCC giao nhầm cỡ 2 inch thay vì 4 inch"), cancellationToken);

        // Bán hàng (-12 đến -6)
        UseSalesStaff();
        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["DT-0001"].Id, AtDay(-12, 16, 15), "Anh Hòa", "0919667788",
                "Kho XD Hòa Phát, Thanh Trì", 300_000m, 8_000_000m, PaymentMethod.BankTransfer,
                "Xuất sơn công trình đối trừ công nợ Hòa Phát",
                [
                    new("DLX-INS-18L".IdOf(products), 6m, 1_620_000m, 0m),
                    new("DLX-CT-20K".IdOf(products), 4m, 2_320_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["DT-0002"].Id, AtDay(-11, 9, 30), "Anh Cường", "0903884422",
                "Đại lý VLXD Hùng Cường, Đông Anh", 500_000m, 10_000_000m, PaymentMethod.BankTransfer,
                "Xuất hàng sỉ cho Đại lý Hùng Cường",
                [
                    new("KOV-CT11A-20K".IdOf(products), 6m, 2_050_000m, 0m),
                    new("KOV-CT11A-4K".IdOf(products), 10m, 485_000m, 0m),
                    new("NIP-WP-20K".IdOf(products), 4m, 1_990_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0009"].Id, AtDay(-10, 10, 0), "Anh Dũng", "0979221133",
                "KĐT Ecopark, Văn Giang", 0m, 0m, PaymentMethod.BankTransfer,
                "Sơn hoàn thiện biệt thự đảo (ghi nợ công trình)",
                [
                    new("JOT-JSH-15L".IdOf(products), 4m, 4_050_000m, 0m),
                    new("JOT-MAJ-15L".IdOf(products), 4m, 3_350_000m, 0m),
                    new("JOT-LOT-17L".IdOf(products), 4m, 1_960_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0010"].Id, AtDay(-9, 14, 10), "Anh Minh Khôi", "0912998877",
                "Số 18 Hoàng Quốc Việt, Bắc Từ Liêm", 0m, 0m, PaymentMethod.Cash,
                "Thầu sơn dân dụng — đơn tuần 2 (ghi nợ)",
                [
                    new("NIP-SKM-40K".IdOf(products), 15m, 395_000m, 0m),
                    new("NIP-WEA-5L".IdOf(products), 4m, 1_380_000m, 0m),
                    new("DC-BKEO-24".IdOf(products), 20m, 18_500m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0011"].Id, AtDay(-8, 8, 30), "Chị Hương", "0985443322",
                "Trường mầm non Ánh Dương, Gia Lâm", 200_000m, 15_000_000m, PaymentMethod.BankTransfer,
                "Sơn không mùi Odour-less cho trường học",
                [
                    new("NIP-ODL-5L".IdOf(products), 10m, 1_180_000m, 0m),
                    new("DLX-5IN1-5L".IdOf(products), 6m, 1_380_000m, 0m),
                    new("DC-ROL-9IN".IdOf(products), 10m, 52_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0012"].Id, AtDay(-7, 15, 45), "Anh Thắng", "0908554411",
                "Số 88 Láng Hạ, Đống Đa", 0m, 0m, PaymentMethod.Cash,
                "Bán ghi nợ nhà thầu cải tạo văn phòng",
                [
                    new("DLX-EAS-15L".IdOf(products), 4m, 2_150_000m, 0m),
                    new("DLX-WSH-5L".IdOf(products), 5m, 1_490_000m, 0m),
                    new("JOT-CT-20K".IdOf(products), 3m, 2_190_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0000"].Id, AtDay(-7, 17, 10), "Chị Mai (Khách lẻ)", "0917882211",
                "Tại cửa hàng", 0m, 2_476_000m, PaymentMethod.Cash,
                "Khách lẻ mua sơn chống thấm sân thượng",
                [
                    new("KOV-CT11A-4K".IdOf(products), 4m, 485_000m, 0m),
                    new("BT-DAU-08L".IdOf(products), 4m, 125_000m, 0m),
                    new("DC-CHOI-4IN".IdOf(products), 1m, 36_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Thu/Chi quỹ giữa kỳ (-11 đến -6)
        UseAccountant();
        await CreateDebtSettlementAsync(VoucherType.Receipt, partners["KH-0003"].Id, 15_000_000m, PaymentMethod.BankTransfer, AtDay(-10, 16, 0), "Thu công nợ Đại lý Phương Đông", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Receipt, partners["KH-0004"].Id, 5_000_000m, PaymentMethod.Cash, AtDay(-9, 11, 30), "Thu tiếp tiền sơn Epoxy KCN Quang Minh", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Payment, partners["NCC-0002"].Id, 25_000_000m, PaymentMethod.BankTransfer, AtDay(-8, 15, 0), "Thanh toán công nợ Jotun Việt Nam", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Payment, partners["NCC-0003"].Id, 20_000_000m, PaymentMethod.BankTransfer, AtDay(-7, 10, 0), "Thanh toán công nợ Nippon Paint", cancellationToken);
        await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.OperatingExpense, null, 2_450_000m, PaymentMethod.Cash, AtDay(-7, 16, 30),
            "Chi tiền điện, nước & internet cửa hàng"), cancellationToken);
        await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.OperatingExpense, null, 3_200_000m, PaymentMethod.Cash, AtDay(-6, 17, 0),
            "Chi xăng xe & cước giao hàng công trình tuần 2-3"), cancellationToken);
        await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Receipt, VoucherCategory.OtherIncome, null, 1_350_000m, PaymentMethod.Cash, AtDay(-6, 17, 30),
            "Thu bán vỏ thùng nhựa & pallet phế liệu"), cancellationToken);

        // --- GIAI ĐOẠN 4: NHẬP HÀNG ĐỢT 3 & BÁN HÀNG TUẦN CUỐI (Ngày -5 đến -1) ---
        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0001"].Id, AtDay(-5, 9, 15), 600_000m, 250_000m, 20_000_000m, PaymentMethod.BankTransfer,
                "Nhập bổ sung Dulux 5in1, EasyClean & Weathershield (giá mới)",
                [
                    new("DLX-5IN1-5L".IdOf(products), 20m, 1_145_000m, 0m),
                    new("DLX-EAS-15L".IdOf(products), 12m, 1_810_000m, 0m),
                    new("DLX-WSH-5L".IdOf(products), 15m, 1_265_000m, 0m),
                    new("DLX-BOT-40K".IdOf(products), 40m, 352_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0002"].Id, AtDay(-4, 10, 0), 300_000m, 150_000m, 0m, PaymentMethod.BankTransfer,
                "Nhập bổ sung Jotun Majestic, Jotashield & bột trét (công nợ)",
                [
                    new("JOT-MAJ-5L".IdOf(products), 18m, 1_210_000m, 0m),
                    new("JOT-JSH-5L".IdOf(products), 18m, 1_330_000m, 0m),
                    new("JOT-BOT-40K".IdOf(products), 40m, 300_000m, 0m),
                    new("JOT-CT-20K".IdOf(products), 12m, 1_860_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0003"].Id, AtDay(-3, 14, 0), 200_000m, 100_000m, 0m, PaymentMethod.BankTransfer,
                "Nhập bổ sung Nippon Skimcoat & WeatherGard (công nợ)",
                [
                    new("NIP-SKM-40K".IdOf(products), 35m, 330_000m, 0m),
                    new("NIP-WEA-5L".IdOf(products), 14m, 1_170_000m, 0m),
                    new("NIP-WP-20K".IdOf(products), 10m, 1_710_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0006"].Id, AtDay(-3, 16, 30), 0m, 0m, 4_500_000m, PaymentMethod.Cash,
                "Nhập thêm dụng cụ thi công & chổi lăn",
                [
                    new("DC-ROL-9IN".IdOf(products), 50m, 35_000m, 0m),
                    new("DC-CHOI-4IN".IdOf(products), 60m, 25_000m, 0m),
                    new("DC-BKEO-24".IdOf(products), 100m, 13_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0007"].Id, AtDay(-2, 9, 30), 0m, 80_000m, 5_000_000m, PaymentMethod.Cash,
                "Nhập dung môi & sơn PU bổ sung",
                [
                    new("XYL-DM-5L".IdOf(products), 20m, 190_000m, 0m),
                    new("PU-G8-1L".IdOf(products), 30m, 118_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["DT-0002"].Id, AtDay(-2, 15, 0), 0m, 0m, 0m, PaymentMethod.Cash,
                "Nhập bù vật tư từ Đại lý Hùng Cường (cấn trừ công nợ)",
                [
                    new("BT-CRI-3L".IdOf(products), 15m, 280_000m, 0m),
                    new("KEO-AB-1K".IdOf(products), 20m, 95_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Thêm 8 đơn bán hàng từ -5 đến -1
        UseSalesStaff();
        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0013"].Id, AtDay(-5, 10, 20), "Anh Sơn", "0902334466",
                "Biệt thự Gamuda Gardens, Hoàng Mai", 300_000m, 10_000_000m, PaymentMethod.BankTransfer,
                "Sơn nội ngoại thất cao cấp Dulux",
                [
                    new("DLX-5IN1-5L".IdOf(products), 6m, 1_380_000m, 0m),
                    new("DLX-WSH-5L".IdOf(products), 5m, 1_490_000m, 0m),
                    new("DLX-WSH-1L".IdOf(products), 4m, 375_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0014"].Id, AtDay(-4, 14, 0), "Chị Hạnh", "0974556688",
                "KĐT Times City, Hai Bà Trưng", 0m, 0m, PaymentMethod.BankTransfer,
                "Sửa chữa nâng cấp showroom nội thất (ghi nợ)",
                [
                    new("JOT-MAJ-5L".IdOf(products), 4m, 1_420_000m, 0m),
                    new("JOT-BOT-40K".IdOf(products), 10m, 360_000m, 0m),
                    new("DC-BKEO-24".IdOf(products), 15m, 18_500m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0015"].Id, AtDay(-3, 9, 15), "Anh Tùng", "0934990011",
                "Công trình KĐT Dương Nội, Hà Đông", 500_000m, 0m, PaymentMethod.BankTransfer,
                "Xuất lô sơn Jotun & Kova cho đội thi công (ghi nợ)",
                [
                    new("JOT-ESS-17L".IdOf(products), 6m, 1_550_000m, 0m),
                    new("KOV-K871-20K".IdOf(products), 4m, 1_820_000m, 0m),
                    new("KOV-CT11A-20K".IdOf(products), 3m, 2_050_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0001"].Id, AtDay(-3, 16, 0), "Anh Tuấn (Đội trưởng)", "0913445566",
                "Công trình KĐT Vinhomes Smart City, Tây Mỗ", 200_000m, 0m, PaymentMethod.BankTransfer,
                "Giao đợt 2 sơn màu hoàn thiện (ghi nợ)",
                [
                    new("DLX-5IN1-5L".IdOf(products), 8m, 1_380_000m, 0m),
                    new("DLX-EAS-5L".IdOf(products), 8m, 790_000m, 0m),
                    new("DLX-CT-20K".IdOf(products), 3m, 2_320_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0002"].Id, AtDay(-2, 10, 45), "Chú Bảy", "0988223344",
                "Biệt thự LK-14 KĐT Văn Phú, Hà Đông", 0m, 3_000_000m, PaymentMethod.Cash,
                "Sơn bổ sung hàng rào & cửa sắt",
                [
                    new("BT-DAU-08L".IdOf(products), 12m, 125_000m, 0m),
                    new("BT-CRI-3L".IdOf(products), 6m, 345_000m, 0m),
                    new("XYL-DM-5L".IdOf(products), 4m, 235_000m, 0m),
                    new("DC-CHOI-4IN".IdOf(products), 10m, 36_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0000"].Id, AtDay(-2, 16, 20), "Anh Phong (Khách lẻ)", "0909665544",
                "Tại cửa hàng", 0m, 3_680_000m, PaymentMethod.BankTransfer,
                "Khách lẻ mua sơn chống thấm tường ngoài",
                [
                    new("JOT-JSH-5L".IdOf(products), 2m, 1_560_000m, 0m),
                    new("DC-ROL-9IN".IdOf(products), 6m, 52_000m, 0m),
                    new("DC-BKEO-24".IdOf(products), 10m, 18_500m, 0m),
                    new("DC-CHOI-4IN".IdOf(products), 2m, 31_500m, 0m)
                ]), cancellationToken)).Invoice);

        // Đơn bán hủy #2
        SalesInvoiceDetailDto cancelledSale2 = (await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0005"].Id, AtDay(-2, 17, 5), "Anh Quang", "0915334455",
                "Số 45 Nguyễn Khang", 0m, 0m, PaymentMethod.Cash,
                "Tạm hoãn thi công do trời mưa",
                [
                    new("DLX-WSH-5L".IdOf(products), 3m, 1_490_000m, 0m)
                ]), cancellationToken)).Invoice;
        await salesInvoiceService.CancelAsync(cancelledSale2.Id, new CancelSalesInvoiceRequest("Trời mưa hoãn sơn ngoại thất"), cancellationToken);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0003"].Id, AtDay(-1, 9, 0), "Chị Lan Anh", "0977556677",
                "Kho Đại lý Phương Đông, Hoài Đức", 400_000m, 0m, PaymentMethod.BankTransfer,
                "Đại lý lấy thêm Nippon & Kova (ghi nợ)",
                [
                    new("NIP-MAT-18L".IdOf(products), 6m, 1_450_000m, 0m),
                    new("NIP-WP-20K".IdOf(products), 4m, 1_990_000m, 0m),
                    new("KOV-CT11A-4K".IdOf(products), 8m, 485_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0008"].Id, AtDay(-1, 14, 30), "Anh Phúc", "0981229900",
                "KĐT Việt Hưng, Long Biên", 0m, 4_000_000m, PaymentMethod.Cash,
                "Sơn lót & bột trét công trình nhà phố",
                [
                    new("DLX-BOT-40K".IdOf(products), 12m, 410_000m, 0m),
                    new("DLX-LOT-18L".IdOf(products), 2m, 1_850_000m, 0m),
                    new("DC-NHAM-180".IdOf(products), 30m, 10_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Tạo tồn kho thấp có chủ đích cho ~5 sản phẩm để hiện cảnh báo tồn thấp trên Tổng quan
        // Bằng 1 đơn xuất số lượng lớn các mã cần đưa về <= MinStock
        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0004"].Id, AtDay(-1, 16, 40), "Kỹ sư Nam", "0936889900",
                "Dự án Nhà xưởng KCN Quang Minh (Đợt 2)", 200_000m, 10_000_000m, PaymentMethod.BankTransfer,
                "Xuất lô lớn cho hạng mục hoàn thiện xưởng B",
                [
                    new("DLX-WSH-15L".IdOf(products), 8m, 3_890_000m, 0m),
                    new("JOT-EPX-5L".IdOf(products), 15m, 1_080_000m, 0m),
                    new("DLX-LNT-18L".IdOf(products), 11m, 2_250_000m, 0m)
                ]), cancellationToken)).Invoice);

        // --- GIAI ĐOẠN 5: GIAO DỊCH HÔM NAY (Ngày 0) để Dashboard / Báo cáo "Tháng này" có số liệu tức thì ---
        UseAccountant();
        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0001"].Id, AtDay(0, 8, 15), 250_000m, 150_000m, 10_000_000m, PaymentMethod.BankTransfer,
                "Nhập bổ sung đầu ngày Dulux EasyClean & Lót nội thất",
                [
                    new("DLX-EAS-5L".IdOf(products), 15m, 650_000m, 0m),
                    new("DLX-LOT-18L".IdOf(products), 8m, 1_575_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedPurchases.Add((await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0004"].Id, AtDay(0, 9, 0), 0m, 100_000m, 8_000_000m, PaymentMethod.Cash,
                "Nhập thêm Kova CT-11A giao công trình trong ngày",
                [
                    new("KOV-CT11A-20K".IdOf(products), 8m, 1_760_000m, 0m),
                    new("KOV-CT11A-4K".IdOf(products), 12m, 405_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Phiếu nhập hủy #2
        PurchaseInvoiceDetailDto cancelledPurchase2 = (await purchaseInvoiceService.CreateAndCompleteAsync(
            new SavePurchaseInvoiceRequest(
                partners["NCC-0005"].Id, AtDay(0, 9, 25), 0m, 0m, 0m, PaymentMethod.Cash,
                "Lập trùng phiếu nhập sơn Bạch Tuyết",
                [
                    new("BT-DAU-08L".IdOf(products), 10m, 101_000m, 0m)
                ]), cancellationToken)).Invoice;
        await purchaseInvoiceService.CancelAsync(cancelledPurchase2.Id, new CancelPurchaseInvoiceRequest("Nhập trùng số liệu với đơn trước"), cancellationToken);

        // 7 đơn bán hàng trong ngày hôm nay (08:30 - hiện tại)
        UseSalesStaff();
        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0006"].Id, AtDay(0, 8, 45), "Anh Đạt", "0942778899",
                "Chung cư Imperia Garden, Thanh Xuân", 0m, 5_000_000m, PaymentMethod.BankTransfer,
                "Giao sáng sớm cho thợ sơn dặm vá",
                [
                    new("DLX-5IN1-5L".IdOf(products), 3m, 1_380_000m, 0m),
                    new("DLX-5IN1-1L".IdOf(products), 4m, 340_000m, 0m),
                    new("DC-ROL-9IN".IdOf(products), 5m, 52_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0009"].Id, AtDay(0, 9, 20), "Anh Dũng", "0979221133",
                "KĐT Ecopark, Văn Giang", 200_000m, 6_000_000m, PaymentMethod.BankTransfer,
                "Xuất bổ sung sơn ngoại thất Jotashield",
                [
                    new("JOT-JSH-5L".IdOf(products), 4m, 1_560_000m, 0m),
                    new("JOT-LOT-17L".IdOf(products), 2m, 1_960_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0000"].Id, AtDay(0, 9, 50), "Cô Lan (Khách lẻ)", "0905123789",
                "Tại cửa hàng", 0m, 1_865_000m, PaymentMethod.Cash,
                "Khách lẻ mua sơn phòng ngủ + rulo",
                [
                    new("NIP-ODL-5L".IdOf(products), 1m, 1_180_000m, 0m),
                    new("DLX-5IN1-1L".IdOf(products), 1m, 340_000m, 0m),
                    new("DC-ROL-9IN".IdOf(products), 3m, 52_000m, 0m),
                    new("DC-CHOI-4IN".IdOf(products), 3m, 38_000m, 0m),
                    new("DC-BKEO-24".IdOf(products), 4m, 18_750m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0010"].Id, AtDay(0, 10, 15), "Anh Minh Khôi", "0912998877",
                "Số 18 Hoàng Quốc Việt, Bắc Từ Liêm", 100_000m, 4_000_000m, PaymentMethod.Cash,
                "Giao bột trét & sơn lót chống kiềm",
                [
                    new("JOT-BOT-40K".IdOf(products), 10m, 360_000m, 0m),
                    new("NIP-LOT-18L".IdOf(products), 2m, 1_690_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0011"].Id, AtDay(0, 10, 45), "Chị Hương", "0985443322",
                "Trường mầm non Ánh Dương, Gia Lâm", 0m, 4_500_000m, PaymentMethod.BankTransfer,
                "Bổ sung sơn chống thấm & sơn nước",
                [
                    new("KOV-CT11A-20K".IdOf(products), 2m, 2_050_000m, 0m),
                    new("DLX-EAS-5L".IdOf(products), 2m, 790_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0012"].Id, AtDay(0, 11, 15), "Anh Thắng", "0908554411",
                "Số 88 Láng Hạ, Đống Đa", 0m, 2_000_000m, PaymentMethod.Cash,
                "Sơn gỗ PU & dung môi pha sơn",
                [
                    new("PU-G8-1L".IdOf(products), 10m, 148_000m, 0m),
                    new("XYL-DM-5L".IdOf(products), 4m, 235_000m, 0m),
                    new("KEO-AB-1K".IdOf(products), 5m, 118_000m, 0m)
                ]), cancellationToken)).Invoice);

        completedSales.Add((await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0000"].Id, AtDay(0, 11, 45), "Chú Tư (Khách lẻ)", "0918765432",
                "Tại cửa hàng", 0m, 1_240_000m, PaymentMethod.Cash,
                "Khách lẻ mua sơn dầu sơn cổng sắt",
                [
                    new("BT-DAU-08L".IdOf(products), 4m, 125_000m, 0m),
                    new("BT-CRI-3L".IdOf(products), 2m, 345_000m, 0m),
                    new("DC-NHAM-180".IdOf(products), 5m, 10_000m, 0m)
                ]), cancellationToken)).Invoice);

        // Đơn bán hủy #3
        SalesInvoiceDetailDto cancelledSale3 = (await salesInvoiceService.CreateAndCompleteAsync(
            new SaveSalesInvoiceRequest(
                partners["KH-0013"].Id, AtDay(0, 11, 55), "Anh Sơn", "0902334466",
                "Gamuda Gardens", 0m, 0m, PaymentMethod.Cash,
                "Lập nhầm mã khách hàng",
                [
                    new("DLX-5IN1-5L".IdOf(products), 2m, 1_380_000m, 0m)
                ]), cancellationToken)).Invoice;
        await salesInvoiceService.CancelAsync(cancelledSale3.Id, new CancelSalesInvoiceRequest("Tạo nhầm khách hàng trên quầy POS"), cancellationToken);

        // --- GIAI ĐOẠN 6: BỔ SUNG ĐỦ ~20 PHIẾU TRẢ HÀNG NHẬP & ~20 PHIẾU TRẢ HÀNG BÁN + SỔ QUỸ ---
        // Lưu ý: Tạo tuần tự sau các đơn hoàn thành và trước thời điểm hiện tại để không phát sinh giá vốn lùi ngày phức tạp.
        UseAccountant();
        // Đã có 1 PurchaseReturn -> tạo thêm 19 PurchaseReturns (tổng = 20 rows)
        (int PurchaseIndex, int ItemIndex, decimal Qty, bool RefundCash, string Note)[] extraPurchaseReturns =
        [
            (0, 1, 2m, true, "Trả 2 lon Dulux 5in1 1L nắp bị rỉ"),
            (0, 4, 1m, false, "Trả 1 thùng sơn lót Dulux cận hạn"),
            (1, 0, 1m, false, "Trả 1 lon Jotun Majestic bị móp vỏ"),
            (1, 4, 3m, false, "Trả 3 bao bột trét Jotun bị ẩm góc bao"),
            (2, 1, 1m, false, "Trả 1 thùng Nippon Matex 18L sai mã base"),
            (2, 4, 2m, false, "Trả 2 bao bột trét Nippon rách bao"),
            (3, 1, 2m, true, "Trả 2 lon Kova CT-11A 4Kg bị móp"),
            (4, 0, 4m, false, "Trả 4 lon sơn dầu Bạch Tuyết sai màu"),
            (4, 1, 2m, false, "Trả 2 lon chống rỉ Bạch Tuyết thừa"),
            (5, 0, 5m, true, "Trả 5 rulo Việt Mỹ bị bung lông"),
            (5, 2, 10m, false, "Trả 10 cuộn băng keo giấy dính kém"),
            (6, 0, 2m, false, "Trả 2 can dung môi Xylene rò nắp"),
            (6, 1, 3m, false, "Trả 3 lon sơn PU gỗ thừa lô"),
            (7, 0, 2m, false, "Trả 2 lon EasyClean 5L đổi base pha màu"),
            (7, 6, 3m, false, "Trả 3 bao bột trét Dulux dư"),
            (8, 0, 1m, false, "Trả 1 thùng Jotun Essence 17L móp quai"),
            (10, 0, 1m, false, "Trả 1 thùng Kova CT-11A 20Kg lỗi tem"),
            (11, 0, 2m, false, "Trả 2 bao bột trét từ Hòa Phát"),
            (15, 1, 1m, false, "Trả 1 lon Dulux Weathershield 5L sai base")
        ];

        int prDayOffset = -4;
        foreach (var pr in extraPurchaseReturns)
        {
            PurchaseInvoiceDetailDto inv = completedPurchases[pr.PurchaseIndex];
            DateTimeOffset retDate = inv.InvoiceDate.ToOffset(VietnamOffset) >= vnTodayStart.AddDays(prDayOffset)
                ? AtDay(0, 12, 5)
                : AtDay(prDayOffset, 15, 30);
            if (retDate < inv.InvoiceDate)
            {
                retDate = inv.InvoiceDate.AddHours(1);
            }
            if (retDate >= vnNow)
            {
                retDate = vnNow.AddMinutes(-3);
            }

            await CreatePurchaseReturnAsync(inv, pr.ItemIndex, pr.Qty, retDate, pr.RefundCash, pr.Note, cancellationToken);
            prDayOffset = Math.Min(0, prDayOffset + 1);
        }

        // Đã có 1 SalesReturn -> tạo thêm 19 SalesReturns (tổng = 20 rows)
        UseSalesStaff();
        (int SalesIndex, int ItemIndex, decimal Qty, bool RefundCash, string Note)[] extraSalesReturns =
        [
            (1, 0, 1m, false, "Khách trả 1 thùng Weathershield 15L dư công trình"),
            (2, 1, 1m, true, "Khách lẻ trả 1 lon Dulux 5in1 1L dư"),
            (3, 0, 1m, false, "Đại lý Phương Đông đổi trả 1 lon Majestic 5L"),
            (4, 1, 2m, false, "Trả 2 lon chống rỉ Bạch Tuyết dư hạng mục thép"),
            (5, 0, 1m, false, "Khách trả 1 lon Nippon Odour-less 5L chưa mở nắp"),
            (6, 0, 1m, false, "Trả 1 thùng EasyClean 15L dư căn hộ"),
            (7, 0, 2m, false, "Studio Mộc trả 2 lon PU gỗ thừa"),
            (8, 0, 1m, false, "Hòa Phát trả 1 thùng Dulux Inspire dư"),
            (9, 1, 2m, false, "Hùng Cường trả 2 lon Kova CT-11A 4Kg"),
            (10, 0, 1m, false, "Khách trả 1 thùng Jotashield 15L sai tông màu"),
            (11, 0, 2m, false, "Anh Minh Khôi trả 2 bao Skimcoat dư"),
            (12, 0, 1m, false, "Trường Ánh Dương trả 1 lon Nippon Odour-less dư"),
            (13, 0, 1m, false, "Anh Thắng trả 1 thùng EasyClean 15L nguyên seal"),
            (14, 0, 1m, true, "Khách lẻ trả 1 lon Kova CT-11A 4Kg chưa dùng"),
            (15, 0, 1m, false, "Anh Sơn trả 1 lon Dulux 5in1 5L dư"),
            (16, 1, 2m, false, "Chị Hạnh trả 2 bao bột trét Jotun dư"),
            (17, 0, 1m, false, "Anh Tùng trả 1 thùng Jotun Essence 17L dư"),
            (18, 0, 1m, false, "Đội Anh Tuấn trả 1 lon Dulux 5in1 5L thừa"),
            (24, 0, 1m, false, "Anh Đạt trả 1 lon Dulux 5in1 5L sáng nay lấy dư")
        ];

        foreach (var sr in extraSalesReturns)
        {
            SalesInvoiceDetailDto inv = completedSales[sr.SalesIndex];
            DateTimeOffset retDate = inv.InvoiceDate.AddHours(2);
            if (retDate >= vnNow)
            {
                retDate = vnNow.AddMinutes(-2);
            }

            await CreateSalesReturnFullOrCreditAsync(inv, sr.ItemIndex, sr.Qty, retDate, sr.RefundCash, sr.Note, cancellationToken);
        }

        // --- GIAI ĐOẠN 7: THÊM PHIẾU THU/CHI SỔ QUỸ HÔM NAY & PHIẾU NHÁP ĐỂ TEST UI ---
        UseAccountant();
        await CreateDebtSettlementAsync(VoucherType.Receipt, partners["KH-0006"].Id, 4_000_000m, PaymentMethod.BankTransfer, AtDay(0, 10, 30), "Thu nợ anh Đạt - Imperia Garden", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Receipt, partners["KH-0012"].Id, 5_000_000m, PaymentMethod.BankTransfer, AtDay(0, 11, 0), "Thu công nợ nhà thầu anh Thắng", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Receipt, partners["KH-0015"].Id, 4_000_000m, PaymentMethod.Cash, AtDay(0, 11, 20), "Thu nợ đợt 1 công trình Dương Nội", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Payment, partners["NCC-0001"].Id, 15_000_000m, PaymentMethod.BankTransfer, AtDay(0, 11, 30), "Chuyển khoản trả nợ nhà phân phối Dulux", cancellationToken);
        await CreateDebtSettlementAsync(VoucherType.Payment, partners["NCC-0004"].Id, 10_000_000m, PaymentMethod.BankTransfer, AtDay(0, 11, 40), "Trả công nợ Tập đoàn Sơn Kova", cancellationToken);

        await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.OperatingExpense, null, 850_000m, PaymentMethod.Cash, AtDay(0, 11, 50),
            "Chi bảo dưỡng đầu phun máy pha màu tự động"), cancellationToken);
        await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.OperatingExpense, null, 1_200_000m, PaymentMethod.Cash, AtDay(0, 12, 0),
            "Chi phụ cấp giao hàng & bốc xếp kho sơn"), cancellationToken);

        // 2 phiếu chi hủy để minh họa trạng thái Đã hủy trên Sổ quỹ
        CashVoucherDto cancelledVoucher1 = await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Payment, VoucherCategory.OperatingExpense, null, 600_000m, PaymentMethod.Cash, AtDay(-1, 17, 15),
            "Chi mua văn phòng phẩm (lập nhầm số tiền)"), cancellationToken);
        await cashVoucherService.CancelAsync(cancelledVoucher1.Id, new CancelCashVoucherRequest("Nhập sai số tiền hóa đơn VPP"), cancellationToken);

        CashVoucherDto cancelledVoucher2 = await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType.Receipt, VoucherCategory.OtherIncome, null, 500_000m, PaymentMethod.Cash, AtDay(0, 9, 5),
            "Thu tiền cọc máy khuấy (nhập nhầm)"), cancellationToken);
        await cashVoucherService.CancelAsync(cancelledVoucher2.Id, new CancelCashVoucherRequest("Khách không thuê máy khuấy"), cancellationToken);

        // Thêm các phiếu Nháp (Draft) để hiển thị trên danh sách quản lý Nhập hàng / Bán hàng
        await purchaseInvoiceService.CreateDraftAsync(new SavePurchaseInvoiceRequest(
            partners["NCC-0002"].Id, AtDay(0, 12, 10), 0m, 0m, 0m, PaymentMethod.BankTransfer,
            "Phiếu nhập nháp — chờ kiểm đếm xe Jotun chiều nay",
            [
                new("JOT-MAJ-15L".IdOf(products), 6m, 2_840_000m, 0m),
                new("JOT-ESS-17L".IdOf(products), 8m, 1_300_000m, 0m)
            ]), cancellationToken);

        await purchaseInvoiceService.CreateDraftAsync(new SavePurchaseInvoiceRequest(
            partners["NCC-0003"].Id, AtDay(0, 12, 15), 0m, 0m, 0m, PaymentMethod.BankTransfer,
            "Phiếu nhập nháp — dự trù sơn lót Nippon đầu tuần",
            [
                new("NIP-LOT-18L".IdOf(products), 10m, 1_400_000m, 0m),
                new("NIP-SKM-40K".IdOf(products), 20m, 330_000m, 0m)
            ]), cancellationToken);

        UseSalesStaff();
        await salesInvoiceService.CreateDraftAsync(new SaveSalesInvoiceRequest(
            partners["KH-0001"].Id, AtDay(0, 12, 20), "Anh Tuấn", "0913445566",
            "KĐT Vinhomes Smart City", 0m, 0m, PaymentMethod.BankTransfer,
            "Đơn tạm — khách đang chốt mã màu pha",
            [
                new("DLX-5IN1-5L".IdOf(products), 4m, 1_380_000m, 0m),
                new("DLX-LOT-18L".IdOf(products), 2m, 1_850_000m, 0m)
            ]), cancellationToken);

        await salesInvoiceService.CreateDraftAsync(new SaveSalesInvoiceRequest(
            partners["KH-0003"].Id, AtDay(0, 12, 25), "Chị Lan Anh", "0977556677",
            "Đại lý Phương Đông, Hoài Đức", 0m, 0m, PaymentMethod.BankTransfer,
            "Đơn tạm — chờ xe tải bốc hàng buổi chiều",
            [
                new("JOT-JSH-5L".IdOf(products), 6m, 1_560_000m, 0m),
                new("KOV-CT11A-20K".IdOf(products), 4m, 2_050_000m, 0m)
            ]), cancellationToken);

        await salesInvoiceService.CreateDraftAsync(new SaveSalesInvoiceRequest(
            partners["KH-0014"].Id, AtDay(0, 12, 30), "Chị Hạnh", "0974556688",
            "Times City, Hai Bà Trưng", 0m, 0m, PaymentMethod.Cash,
            "Đơn tạm — chờ thợ qua lấy",
            [
                new("PU-G8-1L".IdOf(products), 6m, 148_000m, 0m),
                new("DC-ROL-9IN".IdOf(products), 8m, 52_000m, 0m)
            ]), cancellationToken);

        UseAdmin();

        return new PaintDemoSeedSummary(
            Skipped: false,
            Message: "Đã tạo dữ liệu mẫu cho công ty bán sơn thành công.",
            UsersCount: await dbContext.Users.CountAsync(cancellationToken),
            UnitsCount: await dbContext.Units.CountAsync(cancellationToken),
            CategoriesCount: await dbContext.Categories.CountAsync(cancellationToken),
            ProductsCount: await dbContext.Products.CountAsync(cancellationToken),
            PartnersCount: await dbContext.Partners.CountAsync(cancellationToken),
            PurchaseInvoicesCount: await dbContext.PurchaseInvoices.CountAsync(cancellationToken),
            SalesInvoicesCount: await dbContext.SalesInvoices.CountAsync(cancellationToken),
            PurchaseReturnsCount: await dbContext.PurchaseReturns.CountAsync(cancellationToken),
            SalesReturnsCount: await dbContext.SalesReturns.CountAsync(cancellationToken),
            CashVouchersCount: await dbContext.CashVouchers.CountAsync(cancellationToken));
    }

    private async Task ResetBusinessDataAsync(CancellationToken cancellationToken)
    {
        await dbContext.Database.ExecuteSqlRawAsync(
            """
            TRUNCATE TABLE
                "CashVoucherAllocations",
                "CashVouchers",
                "PurchaseReturnItems",
                "PurchaseReturns",
                "SalesReturnItems",
                "SalesReturns",
                "PurchaseInvoiceItems",
                "PurchaseInvoices",
                "SalesInvoiceItems",
                "SalesInvoices",
                "InventoryTransactions",
                "DebtTransactions",
                "Products",
                "Categories",
                "AuditLogs",
                "DocumentSequences",
                "PeriodSnapshots"
            RESTART IDENTITY CASCADE;
            """,
            cancellationToken);

        await dbContext.Partners
            .Where(p => p.Code != "KH-0000")
            .ExecuteDeleteAsync(cancellationToken);

        await dbContext.Partners
            .Where(p => p.Code == "KH-0000")
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.CurrentReceivable, 0m)
                .SetProperty(p => p.CurrentPayable, 0m),
                cancellationToken);
    }

    private async Task<(UserDto Accountant, UserDto SalesStaff)> SeedRouteUsersAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<RoleDto> roles = await userService.GetRolesAsync(cancellationToken);
        IReadOnlyList<UserDto> existingUsers = await userService.GetAllAsync(cancellationToken);

        RoleDto accountantRole = roles.First(r => r.RoleCode == nameof(UserRole.Accountant));
        RoleDto salesRole = roles.First(r => r.RoleCode == nameof(UserRole.SalesStaff));

        UserDto? accountant = existingUsers.FirstOrDefault(u => u.Username.Equals("ketoan", StringComparison.OrdinalIgnoreCase));
        if (accountant is null)
        {
            accountant = await userService.CreateAsync(new CreateUserRequest(
                Username: "ketoan",
                Password: "User@123",
                FullName: "Nguyễn Thị Thu Hà",
                Email: "ketoan@sonminhphat.vn",
                Phone: "0912334455",
                RoleId: accountantRole.Id,
                IsActive: true), cancellationToken);
        }

        UserDto? salesStaff = existingUsers.FirstOrDefault(u => u.Username.Equals("banhang", StringComparison.OrdinalIgnoreCase));
        if (salesStaff is null)
        {
            salesStaff = await userService.CreateAsync(new CreateUserRequest(
                Username: "banhang",
                Password: "User@123",
                FullName: "Trần Văn Minh",
                Email: "banhang@sonminhphat.vn",
                Phone: "0988776655",
                RoleId: salesRole.Id,
                IsActive: true), cancellationToken);
        }

        return (accountant, salesStaff);
    }

    private async Task SeedPaintCompanySettingsAsync(CancellationToken cancellationToken)
    {
        (string Key, string Value, string DataType, string Description)[] companySettings =
        [
            ("Company.Name", "Công ty TNHH Sơn & Vật Tư Xây Dựng Minh Phát", "string", "Tên doanh nghiệp hiển thị trên phiếu in & thanh tiêu đề"),
            ("Company.Address", "Số 248 Trường Chinh, Phường Khương Thượng, Quận Đống Đa, Hà Nội", "string", "Địa chỉ doanh nghiệp"),
            ("Company.Phone", "0912 345 678", "string", "Số điện thoại doanh nghiệp"),
            ("Company.BankBin", "970436", "string", "Mã BIN ngân hàng NAPAS"),
            ("Company.BankName", "Vietcombank", "string", "Tên ngân hàng nhận chuyển khoản VietQR"),
            ("Company.BankAccount", "0011004123456", "string", "Số tài khoản ngân hàng nhận tiền VietQR"),
            ("Company.BankAccountName", "CONG TY TNHH SON MINH PHAT", "string", "Tên chủ tài khoản ngân hàng VietQR"),
            ("Invoice.FooterNote", "Cảm ơn Quý khách đã tin tưởng lựa chọn Sơn Minh Phát! Hỗ trợ pha màu & giao hàng tận công trình.", "string", "Lời chúc / lưu ý in cuối Hóa đơn bán hàng"),
            ("Delivery.FooterNote", "Quý khách vui lòng kiểm tra đúng mã màu, quy cách thùng/lon và số lượng trước khi ký nhận.", "string", "Lưu ý in cuối Phiếu giao hàng")
        ];

        foreach (var item in companySettings)
        {
            await settingService.UpsertAsync(item.Key, new UpsertSystemSettingRequest(item.Value, item.DataType, item.Description), cancellationToken);
        }
    }

    private async Task<Dictionary<string, UnitDto>> SeedUnitsAsync(CancellationToken cancellationToken)
    {
        (string Name, string Description)[] desiredUnits =
        [
            ("Thùng", "Thùng sơn 15L / 17L / 18L / 20Kg"),
            ("Lon", "Lon sơn 0.8L / 1L / 3L / 4Kg / 5L"),
            ("Bao", "Bao bột trét tường 40Kg"),
            ("Can", "Can dung môi / xăng thơm 5L"),
            ("Bộ", "Bộ sơn Epoxy / keo 2 thành phần"),
            ("Cái", "Con lăn sơn, chổi quét sơn"),
            ("Cuộn", "Cuộn băng keo giấy, màng phủ"),
            ("Tờ", "Tờ giấy nhám chà tường"),
            ("Kg", "Đơn vị theo kilogam"),
            ("Lít", "Đơn vị theo lít"),
            ("Chai", "Chai keo, chất tẩy sơn"),
            ("Hộp", "Hộp phụ kiện, đinh vít"),
            ("Chiếc", "Chiếc dụng cụ thi công"),
            ("Mét", "Mét ống dẫn, dây thước"),
            ("Tuýp", "Tuýp keo trám khe, silicone"),
            ("Gói", "Gói bột màu, phụ gia"),
            ("Viên", "Viên đá cắt, đá mài"),
            ("Tấm", "Tấm bạt che phủ thi công"),
            ("Cặp", "Cặp găng tay bảo hộ"),
            ("Bình", "Bình sơn xịt ATM")
        ];

        IReadOnlyList<UnitDto> existing = await unitService.GetAllAsync(includeInactive: true, cancellationToken);
        Dictionary<string, UnitDto> byName = existing.ToDictionary(u => u.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var (name, desc) in desiredUnits)
        {
            if (!byName.ContainsKey(name))
            {
                UnitDto created = await unitService.CreateAsync(new CreateUnitRequest(name, desc), cancellationToken);
                byName[created.Name] = created;
            }
        }

        return byName;
    }

    private async Task<Dictionary<string, CategoryDto>> SeedCategoriesAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, CategoryDto> byName = (await categoryService.GetAllAsync(includeInactive: true, cancellationToken))
            .ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

        async Task<CategoryDto> EnsureCategory(string name, string? parentName, string description, int sortOrder)
        {
            if (byName.TryGetValue(name, out CategoryDto? existing))
            {
                return existing;
            }

            Guid? parentId = parentName is not null ? byName[parentName].Id : null;
            CategoryDto created = await categoryService.CreateAsync(
                new CreateCategoryRequest(name, parentId, description, sortOrder),
                cancellationToken);
            byName[created.Name] = created;
            return created;
        }

        // 6 nhóm cha
        await EnsureCategory("Sơn nội thất", null, "Các dòng sơn nước trang trí trong nhà", 1);
        await EnsureCategory("Sơn ngoại thất", null, "Các dòng sơn nước chống thời tiết ngoài trời", 2);
        await EnsureCategory("Sơn lót & Chống thấm", null, "Sơn lót chống kiềm và vật liệu chống thấm", 3);
        await EnsureCategory("Bột trét tường", null, "Bột bả làm phẳng bề mặt nội ngoại thất", 4);
        await EnsureCategory("Sơn dầu & Sơn công nghiệp", null, "Sơn Alkyd, chống rỉ, Epoxy, PU gỗ và dung môi", 5);
        await EnsureCategory("Dụng cụ & Vật tư thi công", null, "Rulo lăn sơn, chổi quét, băng keo, giấy nhám", 6);

        // 14 nhóm con (tổng = 20 categories)
        await EnsureCategory("Sơn nội thất siêu bóng & lau chùi", "Sơn nội thất", "Dulux 5in1, EasyClean, Jotun Majestic, Nippon Odour-less", 11);
        await EnsureCategory("Sơn nội thất kinh tế & mịn", "Sơn nội thất", "Dulux Inspire, Jotun Essence, Nippon Matex, Kova K-871", 12);
        await EnsureCategory("Sơn trần nội thất", "Sơn nội thất", "Sơn trắng trần chuyên dụng chống chói", 13);

        await EnsureCategory("Sơn ngoại thất siêu bóng", "Sơn ngoại thất", "Dulux Weathershield Powerflexx, Jotun Jotashield", 21);
        await EnsureCategory("Sơn ngoại thất chống bám bụi", "Sơn ngoại thất", "Nippon WeatherGard và các dòng bền màu", 22);

        await EnsureCategory("Sơn lót chống kiềm nội thất", "Sơn lót & Chống thấm", "Tăng độ bám dính và kháng kiềm trong nhà", 31);
        await EnsureCategory("Sơn lót chống kiềm ngoại thất", "Sơn lót & Chống thấm", "Kháng kiềm cao cấp ngoài trời", 32);
        await EnsureCategory("Chất chống thấm tường & sàn", "Sơn lót & Chống thấm", "Kova CT-11A, Dulux Aquatech, Jotun WaterGuard, Nippon WP", 33);

        await EnsureCategory("Bột trét tường nội thất", "Bột trét tường", "Bột bả trong nhà mịn dễ xả nhám", 41);
        await EnsureCategory("Bột trét tường ngoại thất", "Bột trét tường", "Bột bả ngoài trời chịu ẩm cao", 42);

        await EnsureCategory("Sơn dầu & Sơn chống rỉ", "Sơn dầu & Sơn công nghiệp", "Sơn sắt thép Bạch Tuyết Alkyd", 51);
        await EnsureCategory("Sơn Epoxy & Sơn gỗ PU", "Sơn dầu & Sơn công nghiệp", "Sơn nền xưởng 2 thành phần và sơn PU đồ gỗ", 52);
        await EnsureCategory("Dung môi & Keo công nghiệp", "Sơn dầu & Sơn công nghiệp", "Xylene, xăng thơm và keo AB", 53);

        await EnsureCategory("Rulo, Chổi quét & Vật tư che chắn", "Dụng cụ & Vật tư thi công", "Con lăn, cọ quét, băng keo giấy, giấy nhám", 61);

        return byName;
    }

    private async Task<Dictionary<string, ProductSummaryDto>> SeedProductsAsync(
        Dictionary<string, CategoryDto> categories,
        Dictionary<string, UnitDto> units,
        CancellationToken cancellationToken)
    {
        (string Sku, string Barcode, string Name, string Category, string Unit, decimal SalePrice, decimal MinStock, string Spec, string Notes)[] defs =
        [
            // Dulux (12)
            ("DLX-5IN1-5L", "8935011200011", "Sơn nội thất Dulux Ambiance 5in1 Diamond Glow - Lon 5L", "Sơn nội thất siêu bóng & lau chùi", "Lon", 1_380_000m, 8m, "Lon 5L · Siêu bóng · Pha màu", "Dòng nội thất cao cấp bán chạy nhất"),
            ("DLX-5IN1-1L", "8935011200028", "Sơn nội thất Dulux Ambiance 5in1 Diamond Glow - Lon 1L", "Sơn nội thất siêu bóng & lau chùi", "Lon", 340_000m, 10m, "Lon 1L · Siêu bóng", "Dùng dặm vá hoặc sơn điểm nhấn"),
            ("DLX-EAS-15L", "8935011200035", "Sơn nội thất Dulux EasyClean Lau Chùi Hiệu Quả - Thùng 15L", "Sơn nội thất siêu bóng & lau chùi", "Thùng", 2_150_000m, 6m, "Thùng 15L · Bề mặt mờ", "Công nghệ chống bám bẩn"),
            ("DLX-EAS-5L", "8935011200042", "Sơn nội thất Dulux EasyClean Lau Chùi Hiệu Quả - Lon 5L", "Sơn nội thất siêu bóng & lau chùi", "Lon", 790_000m, 8m, "Lon 5L · Bề mặt mờ", "Phù hợp căn hộ & nhà phố"),
            ("DLX-INS-18L", "8935011200059", "Sơn nội thất Dulux Inspire Sắc Màu Bền Đẹp - Thùng 18L", "Sơn nội thất kinh tế & mịn", "Thùng", 1_620_000m, 6m, "Thùng 18L · Bề mặt mịn", "Phân khúc kinh tế cho dự án"),
            ("DLX-WSH-5L", "8935011200066", "Sơn ngoại thất Dulux Weathershield Powerflexx - Lon 5L", "Sơn ngoại thất siêu bóng", "Lon", 1_490_000m, 8m, "Lon 5L · Co giãn chống nứt", "Chống thấm & chống rêu mốc"),
            ("DLX-WSH-15L", "8935011200073", "Sơn ngoại thất Dulux Weathershield Bề Mặt Bóng - Thùng 15L", "Sơn ngoại thất siêu bóng", "Thùng", 3_890_000m, 4m, "Thùng 15L · Bóng", "Thùng lớn công trình biệt thự"),
            ("DLX-WSH-1L", "8935011200080", "Sơn ngoại thất Dulux Weathershield Bề Mặt Bóng - Lon 1L", "Sơn ngoại thất siêu bóng", "Lon", 375_000m, 8m, "Lon 1L · Bóng", "Sơn chi tiết phào chỉ ngoài trời"),
            ("DLX-LOT-18L", "8935011200097", "Sơn lót chống kiềm nội thất Dulux A934 - Thùng 18L", "Sơn lót chống kiềm nội thất", "Thùng", 1_850_000m, 6m, "Thùng 18L · Trắng", "Bắt buộc 1 lớp trước sơn phủ"),
            ("DLX-LNT-18L", "8935011200103", "Sơn lót chống kiềm ngoại thất Dulux Weathershield A936 - Thùng 18L", "Sơn lót chống kiềm ngoại thất", "Thùng", 2_250_000m, 5m, "Thùng 18L · Kháng kiềm", "Lót ngoài trời chống ố vàng"),
            ("DLX-CT-20K", "8935011200110", "Chất chống thấm Dulux Aquatech Flex Waterproofing - Thùng 20Kg", "Chất chống thấm tường & sàn", "Thùng", 2_320_000m, 5m, "Thùng 20Kg · Xám/Ghi", "Không cần pha xi măng"),
            ("DLX-BOT-40K", "8935011200127", "Bột trét tường nội ngoại thất Dulux B347 - Bao 40Kg", "Bột trét tường ngoại thất", "Bao", 410_000m, 20m, "Bao 40Kg · Độ dẻo cao", "Định mức ~1.2 m2/kg/2 lớp"),

            // Jotun (8)
            ("JOT-MAJ-5L", "7029350001011", "Sơn nội thất Jotun Majestic Đẹp Hoàn Hảo Bóng - Lon 5L", "Sơn nội thất siêu bóng & lau chùi", "Lon", 1_420_000m, 8m, "Lon 5L · Bóng sang trọng", "Chuẩn màu Na Uy, nhẹ mùi"),
            ("JOT-MAJ-15L", "7029350001028", "Sơn nội thất Jotun Majestic Đẹp Hoàn Hảo Mờ - Thùng 15L", "Sơn nội thất siêu bóng & lau chùi", "Thùng", 3_350_000m, 4m, "Thùng 15L · Mờ mịn", "Thích hợp biệt thự & căn hộ lớn"),
            ("JOT-ESS-17L", "7029350001035", "Sơn nội thất Jotun Essence Dễ Lau Chùi - Thùng 17L", "Sơn nội thất kinh tế & mịn", "Thùng", 1_550_000m, 6m, "Thùng 17L · Dễ lau chùi", "Giá hợp lý cho nhà thầu"),
            ("JOT-JSH-5L", "7029350001042", "Sơn ngoại thất Jotun Jotashield Bền Màu Tối Ưu - Lon 5L", "Sơn ngoại thất siêu bóng", "Lon", 1_560_000m, 8m, "Lon 5L · Kháng tia UV", "Bảo vệ ngoại thất 12 năm"),
            ("JOT-JSH-15L", "7029350001059", "Sơn ngoại thất Jotun Jotashield Chống Phai Màu - Thùng 15L", "Sơn ngoại thất siêu bóng", "Thùng", 4_050_000m, 4m, "Thùng 15L · Chống phai màu", "Giảm nhiệt bề mặt tường"),
            ("JOT-LOT-17L", "7029350001066", "Sơn lót chống kiềm Jotun Ultra Primer - Thùng 17L", "Sơn lót chống kiềm ngoại thất", "Thùng", 1_960_000m, 5m, "Thùng 17L · Nội & Ngoại thất", "Chống loang màu hiệu quả"),
            ("JOT-CT-20K", "7029350001073", "Sơn chống thấm Jotun WaterGuard - Thùng 20Kg", "Chất chống thấm tường & sàn", "Thùng", 2_190_000m, 5m, "Thùng 20Kg · Đàn hồi", "Chống thấm tường đứng không pha xi măng"),
            ("JOT-BOT-40K", "7029350001080", "Bột trét tường nội thất Jotun Interior Putty - Bao 40Kg", "Bột trét tường nội thất", "Bao", 360_000m, 15m, "Bao 40Kg · Trắng mịn", "Dễ thi công, ít bụi khi xả nhám"),

            // Nippon (6)
            ("NIP-ODL-5L", "8886416002011", "Sơn nội thất Nippon Odour-less Chùi Rửa Vượt Trội - Lon 5L", "Sơn nội thất siêu bóng & lau chùi", "Lon", 1_180_000m, 6m, "Lon 5L · Không mùi", "An toàn cho trẻ em & trường học"),
            ("NIP-MAT-18L", "8886416002028", "Sơn nội thất Nippon Matex Sắc Màu Dịu Mát - Thùng 18L", "Sơn nội thất kinh tế & mịn", "Thùng", 1_450_000m, 6m, "Thùng 18L · Phẳng mịn", "Độ che phủ cao, ít hao sơn"),
            ("NIP-WEA-5L", "8886416002035", "Sơn ngoại thất Nippon WeatherGard Siêu Bóng - Lon 5L", "Sơn ngoại thất chống bám bụi", "Lon", 1_380_000m, 6m, "Lon 5L · Chống bám bụi", "Phản xạ nhiệt tốt"),
            ("NIP-LOT-18L", "8886416002042", "Sơn lót Nippon Matex Sealer - Thùng 18L", "Sơn lót chống kiềm nội thất", "Thùng", 1_690_000m, 5m, "Thùng 18L · Chống kiềm", "Dùng cho tường mới tô vữa"),
            ("NIP-WP-20K", "8886416002059", "Sơn chống thấm Nippon WP 100 - Thùng 20Kg", "Chất chống thấm tường & sàn", "Thùng", 1_990_000m, 5m, "Thùng 20Kg · Pha xi măng", "Chống thấm sân thượng, nhà vệ sinh"),
            ("NIP-SKM-40K", "8886416002066", "Bột trét tường ngoại thất Nippon Skimcoat WeatherGard - Bao 40Kg", "Bột trét tường ngoại thất", "Bao", 395_000m, 15m, "Bao 40Kg · Chống nứt chân chim", "Bám dính chắc trên bề mặt bê tông"),

            // Kova (3)
            ("KOV-CT11A-20K", "8935032003011", "Chất chống thấm Kova CT-11A Plus Sàn/Tường - Thùng 20Kg", "Chất chống thấm tường & sàn", "Thùng", 2_050_000m, 6m, "Thùng 20Kg · Trộn xi măng 1:1", "Thương hiệu chống thấm hàng đầu VN"),
            ("KOV-CT11A-4K", "8935032003028", "Chất chống thấm Kova CT-11A Plus - Lon 4Kg", "Chất chống thấm tường & sàn", "Lon", 485_000m, 8m, "Lon 4Kg · Tiện dụng", "Dùng sửa chữa chống thấm cục bộ"),
            ("KOV-K871-20K", "8935032003035", "Sơn nội thất Kova K-871 Bóng - Thùng 20Kg", "Sơn nội thất kinh tế & mịn", "Thùng", 1_820_000m, 5m, "Thùng 20Kg · Hệ nước", "Bền màu, chịu ẩm tốt"),

            // Sơn dầu, Epoxy, PU & Dung môi (6)
            ("BT-DAU-08L", "8935045004011", "Sơn dầu Bạch Tuyết Alkyd Đỏ/Xanh/Trắng - Lon 0.8L", "Sơn dầu & Sơn công nghiệp", "Lon", 125_000m, 15m, "Lon 0.8L · Nhanh khô", "Sơn cửa sắt, lan can, gỗ"),
            ("BT-CRI-3L", "8935045004028", "Sơn chống rỉ Bạch Tuyết Xám/Đỏ Nâu - Lon 3L", "Sơn dầu & Sơn công nghiệp", "Lon", 345_000m, 10m, "Lon 3L · Chống ăn mòn", "Lót bảo vệ kết cấu thép"),
            ("JOT-EPX-5L", "7029350004035", "Sơn lót Epoxy Jotun Penguard Primer (2 thành phần) - Bộ 5L", "Sơn Epoxy & Sơn gỗ PU", "Bộ", 1_080_000m, 6m, "Bộ 5L (A+B) · Công nghiệp", "Sơn sàn nhà xưởng & sắt mạ kẽm"),
            ("PU-G8-1L", "8935061004042", "Sơn PU phủ bóng gỗ G8 (A+B+Xăng) - Lon 1L", "Sơn Epoxy & Sơn gỗ PU", "Lon", 148_000m, 15m, "Lon 1L · Chống trầy xước", "Dành cho xưởng mộc nội thất"),
            ("XYL-DM-5L", "8935077004059", "Dung môi pha sơn Xylene / Xăng thơm - Can 5L", "Dung môi & Keo công nghiệp", "Can", 235_000m, 10m, "Can 5L · Tinh khiết", "Pha loãng sơn dầu, Epoxy, PU"),
            ("KEO-AB-1K", "8935077004066", "Keo dán đa năng AB 2 thành phần - Bộ 1Kg", "Dung môi & Keo công nghiệp", "Bộ", 118_000m, 10m, "Bộ 1Kg · Độ kết dính cao", "Dán đá, gỗ, kim loại"),

            // Dụng cụ thi công (4) -> tổng 36 sản phẩm
            ("DC-ROL-9IN", "8936088005011", "Con lăn sơn (Rulo) Việt Mỹ 9 inch lông mịn - Cái", "Rulo, Chổi quét & Vật tư che chắn", "Cái", 52_000m, 20m, "23cm · Lông mịn không rụng", "Phù hợp sơn nước nội ngoại thất"),
            ("DC-CHOI-4IN", "8936088005028", "Chổi quét sơn Thanh Bình 4 inch cán gỗ - Cái", "Rulo, Chổi quét & Vật tư che chắn", "Cái", 38_000m, 25m, "Bản 10cm · Lông heo tự nhiên", "Cắt góc trần tường sắc nét"),
            ("DC-BKEO-24", "8936088005035", "Băng keo giấy che sơn 24mm x 20m - Cuộn", "Rulo, Chổi quét & Vật tư che chắn", "Cuộn", 18_500m, 40m, "24mm x 20m · Không để keo", "Dán viền chỉ màu & cửa kính"),
            ("DC-NHAM-180", "8936088005042", "Giấy nhám chà tường P180 chống thấm nước - Tờ", "Rulo, Chổi quét & Vật tư che chắn", "Tờ", 10_000m, 50m, "Độ mịn P180 · 23x28cm", "Xả nhám bột trét & sơn PU")
        ];

        // Tạo 36 sản phẩm (cắt 36 phần tử đầu nếu cần, thực tế danh sách trên có 39 -> giữ 36 sản phẩm tiêu biểu nhất)
        Dictionary<string, ProductSummaryDto> result = new(StringComparer.OrdinalIgnoreCase);

        foreach (var d in defs.Take(36))
        {
            ProductSummaryDto created = await productService.CreateAsync(new CreateProductRequest(
                Sku: d.Sku,
                Barcode: d.Barcode,
                Name: d.Name,
                CategoryId: categories[d.Category].Id,
                UnitId: units[d.Unit].Id,
                DefaultSalePrice: d.SalePrice,
                MinStock: d.MinStock,
                Specification: d.Spec,
                Notes: d.Notes,
                OpeningStock: 0m,
                OpeningCost: 0m), cancellationToken);

            result[d.Sku] = created;
        }

        // Bổ sung 3 sản phẩm cuối (tổng 39 sản phẩm, nằm trong khoảng 20-50 rows)
        foreach (var d in defs.Skip(36))
        {
            ProductSummaryDto created = await productService.CreateAsync(new CreateProductRequest(
                Sku: d.Sku,
                Barcode: d.Barcode,
                Name: d.Name,
                CategoryId: categories[d.Category].Id,
                UnitId: units[d.Unit].Id,
                DefaultSalePrice: d.SalePrice,
                MinStock: d.MinStock,
                Specification: d.Spec,
                Notes: d.Notes,
                OpeningStock: 0m,
                OpeningCost: 0m), cancellationToken);

            result[d.Sku] = created;
        }

        return result;
    }

    private async Task<Dictionary<string, PartnerDto>> SeedPartnersAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<PartnerDto> existing = await partnerService.GetListAsync(new PartnerFilterRequest(), cancellationToken);
        Dictionary<string, PartnerDto> byCode = existing.ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);

        (string Code, string Name, PartnerType Type, string Phone, string Address, string? TaxCode, string? Email, string Notes)[] defs =
        [
            // 7 Nhà cung cấp
            ("NCC-0001", "Nhà phân phối AkzoNobel Dulux Miền Bắc", PartnerType.Supplier, "02438551100", "KCN Thăng Long, Đông Anh, Hà Nội", "0101234567", "sales.north@akzonobel-dist.vn", "NCC chính hãng sơn Dulux & Maxilite"),
            ("NCC-0002", "Công ty TNHH Sơn Jotun Việt Nam - CN Hà Nội", PartnerType.Supplier, "02437662288", "Số 180 Lê Trọng Tấn, Thanh Xuân, Hà Nội", "3700456789", "hanoi@jotun-vn.com", "NCC sơn Jotun Majestic, Jotashield, Epoxy"),
            ("NCC-0003", "Công ty CP Nippon Paint Việt Nam", PartnerType.Supplier, "02435589911", "KCN Quang Minh, Mê Linh, Hà Nội", "0102348899", "order@nipponpaint.vn", "NCC sơn Nippon & bột trét Skimcoat"),
            ("NCC-0004", "Tập đoàn Sơn Kova - Đại lý Cấp 1 Hà Nội", PartnerType.Supplier, "02437883344", "Lô A4 KCN Từ Liêm, Nam Từ Liêm, Hà Nội", "0103456112", "kova.hn@kovapaint.vn", "NCC chống thấm CT-11A và sơn nước Kova"),
            ("NCC-0005", "Công ty CP Sơn Bạch Tuyết", PartnerType.Supplier, "02838721122", "Lô A12 KCN Hiệp Phước, Nhà Bè (Kho HN)", "0301447788", "kinhdoanh@bachtuyetpaint.vn", "NCC sơn dầu Alkyd & chống rỉ"),
            ("NCC-0006", "Tổng kho Vật tư & Dụng cụ Thi công Thanh Bình", PartnerType.Supplier, "0903221144", "Phố Thuốc Bắc, Hoàn Kiếm, Hà Nội", "0104556677", "tongkho@thanhbinhtools.vn", "Rulo, chổi sơn, băng keo, giấy nhám"),
            ("NCC-0007", "Công ty Hóa chất & Dung môi Công nghiệp Á Châu", PartnerType.Supplier, "02436447799", "KCN Ngọc Hồi, Thanh Trì, Hà Nội", "0105667788", "sales@achauchem.vn", "Dung môi Xylene, sơn PU gỗ, keo AB"),

            // 2 Đối tác vừa mua vừa bán (Both)
            ("DT-0001", "Công ty TNHH Xây dựng & Sơn bả Hòa Phát", PartnerType.Both, "0919667788", "Km10 Giải Phóng, Thanh Trì, Hà Nội", "0106778899", "hoaphat.xd@gmail.com", "Vừa cung cấp bột trét vừa lấy sơn công trình"),
            ("DT-0002", "Đại lý VLXD Hùng Cường", PartnerType.Both, "0903884422", "Thị trấn Đông Anh, Hà Nội", "0107889900", "hungcuong.vlxd@gmail.com", "Đại lý trao đổi hàng hóa 2 chiều"),

            // 15 Khách hàng (cộng KH-0000 = 16 Khách hàng, tổng 25 Partners)
            ("KH-0001", "Công ty TNHH Thi công Nội thất Anh Tuấn", PartnerType.Customer, "0913445566", "KĐT Vinhomes Smart City, Nam Từ Liêm, Hà Nội", "0108112233", "anhtuan.decor@gmail.com", "Nhà thầu sơn nước dự án chung cư"),
            ("KH-0002", "Ông Nguyễn Văn Bảy (Thầu sơn biệt thự)", PartnerType.Customer, "0988223344", "LK-14 KĐT Văn Phú, Hà Đông, Hà Nội", null, null, "Khách hàng thân thiết chuyên sơn biệt thự"),
            ("KH-0003", "Cửa hàng Sơn & VLXD Phương Đông", PartnerType.Customer, "0977556677", "Trạm Trôi, Hoài Đức, Hà Nội", "0108223344", "phuongdong.paint@gmail.com", "Đại lý cấp 2 lấy hàng định kỳ hàng tuần"),
            ("KH-0004", "Công ty CP Cơ điện & Xây lắp Quang Minh", PartnerType.Customer, "0936889900", "KCN Quang Minh, Mê Linh, Hà Nội", "0108334455", "muahang@quangminhmep.vn", "Chuyên mua sơn Epoxy & chống rỉ nhà xưởng"),
            ("KH-0005", "Anh Trần Văn Quang (Đội sơn dân dụng)", PartnerType.Customer, "0915334455", "45 Nguyễn Khang, Cầu Giấy, Hà Nội", null, null, "Nhóm thợ sơn sửa nhà dân"),
            ("KH-0006", "Công ty Kiến trúc & Xây dựng Thành Đạt", PartnerType.Customer, "0942778899", "142 Nguyễn Tuân, Thanh Xuân, Hà Nội", "0108445566", "thanhdat.arch@gmail.com", "Công nợ 15 ngày"),
            ("KH-0007", "Xưởng Nội thất Gỗ Mộc An", PartnerType.Customer, "0963114477", "Ngõ 283 Trần Khát Chân, Hai Bà Trưng, Hà Nội", "0108556677", "mocan.studio@gmail.com", "Lấy sơn PU gỗ, dung môi & giấy nhám"),
            ("KH-0008", "Anh Hoàng Hữu Phúc (Thầu sơn Long Biên)", PartnerType.Customer, "0981229900", "KĐT Việt Hưng, Long Biên, Hà Nội", null, null, "Thi công nhà phố khu vực Long Biên"),
            ("KH-0009", "Công ty CP Đầu tư Xây dựng Ecovilla", PartnerType.Customer, "0979221133", "KĐT Ecopark, Văn Giang, Hưng Yên", "0900112233", "ecovilla.pm@gmail.com", "Chuyên dòng Jotun Jotashield & Majestic"),
            ("KH-0010", "Anh Lê Minh Khôi (Thợ sơn Cầu Giấy)", PartnerType.Customer, "0912998877", "18 Hoàng Quốc Việt, Bắc Từ Liêm, Hà Nội", null, null, "Lấy hàng công trình nhỏ lẻ"),
            ("KH-0011", "Hệ thống Giáo dục Ánh Dương", PartnerType.Customer, "0985443322", "Trâu Quỳ, Gia Lâm, Hà Nội", "0108667788", "ketoan@anhduongedu.vn", "Ưu tiên sơn không mùi Nippon Odour-less"),
            ("KH-0012", "Công ty TNHH Cải tạo Văn phòng Thăng Long", PartnerType.Customer, "0908554411", "88 Láng Hạ, Đống Đa, Hà Nội", "0108778899", "thanglong.office@gmail.com", "Sơn văn phòng & sửa chữa trọn gói"),
            ("KH-0013", "Anh Phạm Văn Sơn (Biệt thự Gamuda)", PartnerType.Customer, "0902334466", "Gamuda Gardens, Hoàng Mai, Hà Nội", null, null, "Chủ nhà tự mua vật tư hoàn thiện"),
            ("KH-0014", "Showroom Nội thất Hạnh Phúc", PartnerType.Customer, "0974556688", "KĐT Times City, Hai Bà Trưng, Hà Nội", "0108889900", "hanhphuc.showroom@gmail.com", "Sơn trang trí & bột trét"),
            ("KH-0015", "Công ty Xây dựng Đô thị An Khang", PartnerType.Customer, "0934990011", "KĐT Dương Nội, Hà Đông, Hà Nội", "0108990011", "ankhang.urban@gmail.com", "Nhà thầu tổng hợp")
        ];

        foreach (var d in defs)
        {
            if (!byCode.ContainsKey(d.Code))
            {
                PartnerDto created = await partnerService.CreateAsync(new CreatePartnerRequest(
                    Code: d.Code,
                    Name: d.Name,
                    PartnerType: d.Type,
                    Phone: d.Phone,
                    Address: d.Address,
                    TaxCode: d.TaxCode,
                    Email: d.Email,
                    Notes: d.Notes,
                    OpeningReceivable: 0m,
                    OpeningPayable: 0m), cancellationToken);
                byCode[created.Code] = created;
            }
        }

        return byCode;
    }

    private async Task CreatePurchaseReturnAsync(
        PurchaseInvoiceDetailDto sourceInvoice,
        int itemIndex,
        decimal qty,
        DateTimeOffset returnDate,
        bool refundCash,
        string notes,
        CancellationToken cancellationToken)
    {
        ReturnablePurchaseInfoDto info = await purchaseReturnService.GetReturnableFromPurchaseAsync(sourceInvoice.Id, cancellationToken);
        if (itemIndex >= info.Items.Count)
        {
            return;
        }

        ReturnablePurchaseItemDto line = info.Items[itemIndex];
        decimal actualQty = Math.Min(qty, Math.Min(line.RemainingQuantity, line.CurrentStock));
        if (actualQty <= 0m)
        {
            return;
        }

        decimal unitCost = line.NetUnitCost ?? 0m;
        decimal totalAmount = AccountingMath.RoundMoney(actualQty * unitCost);
        decimal refundAmount = refundCash ? totalAmount : 0m;

        await purchaseReturnService.CreateAsync(new CreatePurchaseReturnRequest(
            SupplierId: sourceInvoice.SupplierId,
            PurchaseInvoiceId: sourceInvoice.Id,
            ReturnDate: returnDate,
            RefundedAmount: refundAmount,
            PaymentMethod: refundCash ? PaymentMethod.Cash : PaymentMethod.BankTransfer,
            Notes: notes,
            Items: [new CreatePurchaseReturnItemRequest(line.ProductId, line.PurchaseInvoiceItemId, actualQty, unitCost, notes)]),
            cancellationToken);
    }

    private async Task CreateSalesReturnFullOrCreditAsync(
        SalesInvoiceDetailDto sourceInvoice,
        int itemIndex,
        decimal qty,
        DateTimeOffset returnDate,
        bool refundCash,
        string notes,
        CancellationToken cancellationToken)
    {
        ReturnableSalesInfoDto info = await salesReturnService.GetReturnableFromSalesAsync(sourceInvoice.Id, cancellationToken);
        if (itemIndex >= info.Items.Count)
        {
            return;
        }

        ReturnableSalesItemDto line = info.Items[itemIndex];
        decimal actualQty = Math.Min(qty, line.RemainingQuantity);
        if (actualQty <= 0m)
        {
            return;
        }

        decimal totalReturnAmount = AccountingMath.RoundMoney(actualQty * line.NetReturnUnitPrice);
        decimal refundAmount = refundCash ? totalReturnAmount : 0m;

        await salesReturnService.CreateAsync(new CreateSalesReturnRequest(
            CustomerId: sourceInvoice.CustomerId,
            SalesInvoiceId: sourceInvoice.Id,
            ReturnDate: returnDate,
            RefundedAmount: refundAmount,
            PaymentMethod: PaymentMethod.Cash,
            Notes: notes,
            Items: [new CreateSalesReturnItemRequest(line.ProductId, line.SalesInvoiceItemId, actualQty, notes)]),
            cancellationToken);
    }

    private async Task CreateDebtSettlementAsync(
        VoucherType voucherType,
        Guid partnerId,
        decimal desiredAmount,
        PaymentMethod paymentMethod,
        DateTimeOffset voucherDate,
        string description,
        CancellationToken cancellationToken)
    {
        DebtType debtType = voucherType == VoucherType.Receipt ? DebtType.Receivable : DebtType.Payable;
        PartnerOpenDebtResponse openDebt = await cashVoucherService.GetOpenInvoicesAsync(partnerId, debtType, cancellationToken);
        decimal openSum = openDebt.OpenInvoices.Sum(i => i.RemainingAmount);
        decimal maxSettle = Math.Min(openDebt.CurrentPartnerDebt, openSum);
        decimal actualAmount = AccountingMath.RoundMoney(Math.Min(desiredAmount, maxSettle));

        if (actualAmount <= 0m)
        {
            return;
        }

        VoucherCategory category = voucherType == VoucherType.Receipt
            ? VoucherCategory.CustomerDebtCollection
            : VoucherCategory.SupplierDebtPayment;

        await cashVoucherService.CreateAsync(new CreateCashVoucherRequest(
            VoucherType: voucherType,
            Category: category,
            PartnerId: partnerId,
            Amount: actualAmount,
            PaymentMethod: paymentMethod,
            VoucherDate: voucherDate,
            Description: description,
            AutoAllocateFifo: true), cancellationToken);
    }
}

file static class PaintSeedExtensions
{
    public static Guid IdOf(this string sku, IReadOnlyDictionary<string, ProductSummaryDto> map) => map[sku].Id;
}
