using Accounting.Application.Abstractions;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Infrastructure.Persistence;

public sealed class DbSeeder(
    AccountingDbContext dbContext,
    IPasswordHasher passwordHasher,
    IDateTimeProvider dateTimeProvider)
{
    public async Task SeedAsync(string defaultAdminPassword = "Admin@123", CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = dateTimeProvider.UtcNow;

        await SeedRolesAsync(now, cancellationToken);
        await SeedDefaultAdminAsync(defaultAdminPassword, now, cancellationToken);
        await SeedDefaultUnitsAsync(now, cancellationToken);
        await SeedDefaultWalkInCustomerAsync(now, cancellationToken);
        await SeedDefaultSettingsAsync(now, cancellationToken);
    }

    private async Task SeedRolesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        List<Role> existingRoles = await dbContext.Roles.ToListAsync(cancellationToken);

        (string Name, UserRole Code, string Description, bool CanViewCost)[] defaults =
        [
            (RoleNames.Admin, UserRole.Admin, "Quản trị viên hệ thống — toàn quyền cấu hình, người dùng và báo cáo", true),
            (RoleNames.Accountant, UserRole.Accountant, "Kế toán — xem giá vốn, lợi nhuận, báo cáo tài chính và khóa sổ", true),
            (RoleNames.SalesStaff, UserRole.SalesStaff, "Nhân viên bán hàng / kho — lập đơn và xem tồn, không xem giá vốn & lợi nhuận", false)
        ];

        bool changed = false;
        foreach (var item in defaults)
        {
            if (existingRoles.All(r => r.RoleCode != item.Code))
            {
                dbContext.Roles.Add(new Role
                {
                    Name = item.Name,
                    RoleCode = item.Code,
                    Description = item.Description,
                    CanViewCostAndProfit = item.CanViewCost,
                    CreatedAt = now,
                    CreatedBy = "seed"
                });
                changed = true;
            }
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task SeedDefaultAdminAsync(string defaultAdminPassword, DateTimeOffset now, CancellationToken cancellationToken)
    {
        bool adminExists = await dbContext.Users
            .AnyAsync(u => u.NormalizedUsername == "admin", cancellationToken);

        if (adminExists)
        {
            return;
        }

        Role adminRole = await dbContext.Roles
            .FirstAsync(r => r.RoleCode == UserRole.Admin, cancellationToken);

        dbContext.Users.Add(new User
        {
            Username = "admin",
            NormalizedUsername = "admin",
            PasswordHash = passwordHasher.HashPassword(defaultAdminPassword),
            FullName = "Quản trị viên Hệ thống",
            RoleId = adminRole.Id,
            IsActive = true,
            CreatedAt = now,
            CreatedBy = "seed"
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedDefaultUnitsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        HashSet<string> existingUnits = (await dbContext.Units
            .Select(u => u.NormalizedName)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string[] defaultUnitNames = ["Cái", "Chiếc", "Hộp", "Thùng", "Kg", "Mét", "Lít", "Chai", "Bộ"];
        bool changed = false;

        foreach (string name in defaultUnitNames)
        {
            string normalized = VietnameseTextNormalizer.Normalize(name);
            if (!existingUnits.Contains(normalized))
            {
                dbContext.Units.Add(new Unit
                {
                    Name = name,
                    NormalizedName = normalized,
                    IsActive = true,
                    CreatedAt = now,
                    CreatedBy = "seed"
                });
                changed = true;
            }
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task SeedDefaultWalkInCustomerAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        bool exists = await dbContext.Partners
            .AnyAsync(p => p.Code == "KH-0000", cancellationToken);

        if (exists)
        {
            return;
        }

        dbContext.Partners.Add(new Partner
        {
            Code = "KH-0000",
            Name = "Khách lẻ",
            NormalizedName = VietnameseTextNormalizer.Normalize("Khách lẻ"),
            PartnerType = PartnerType.Customer,
            Notes = "Khách hàng bán lẻ mặc định tại quầy POS",
            IsActive = true,
            CreatedAt = now,
            CreatedBy = "seed"
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedDefaultSettingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        HashSet<string> existingKeys = (await dbContext.SystemSettings
            .Select(s => s.Key)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        (string Key, string Value, string DataType, string Description)[] defaults =
        [
            ("AllowNegativeStock", "false", "bool", "Cho phép xuất âm kho (false = chặn xuất âm kho mặc định)"),
            ("Company.Name", "Công ty TNHH FinDesk", "string", "Tên doanh nghiệp hiển thị trên phiếu in & thanh tiêu đề"),
            ("Company.Address", "", "string", "Địa chỉ doanh nghiệp"),
            ("Company.Phone", "", "string", "Số điện thoại doanh nghiệp"),
            ("Company.BankBin", "", "string", "Mã BIN ngân hàng NAPAS (VD: 970436 Vietcombank, 970415 VietinBank, 970422 MBBank)"),
            ("Company.BankName", "", "string", "Tên ngân hàng nhận chuyển khoản VietQR"),
            ("Company.BankAccount", "", "string", "Số tài khoản ngân hàng nhận tiền VietQR"),
            ("Company.BankAccountName", "", "string", "Tên chủ tài khoản ngân hàng VietQR"),
            ("Invoice.DefaultPaperSize", "A4", "string", "Khổ giấy in mặc định (A4 / A5 / K80)"),
            ("Invoice.FooterNote", "Cảm ơn Quý khách đã tin tưởng và ủng hộ!", "string", "Lời chúc / lưu ý in cuối Hóa đơn bán hàng"),
            ("Delivery.FooterNote", "Vui lòng kiểm tra đủ số lượng và quy cách trước khi ký nhận.", "string", "Lưu ý in cuối Phiếu giao hàng"),
            ("Backup.AutoEnabled", "true", "bool", "Bật tự động sao lưu PostgreSQL hằng ngày"),
            ("Backup.ScheduleTime", "22:00", "string", "Khung giờ chạy sao lưu tự động hằng ngày (HH:mm)"),
            ("Backup.PgBinPath", "", "string", "Đường dẫn pg_dump.exe hoặc thư mục bin PostgreSQL (để trống = tự dò)"),
            ("Backup.PrimaryDir", PgBackupService.DefaultPrimaryBackupDir, "string", "Thư mục lưu bản sao lưu chính (.zip)"),
            ("Backup.SecondaryDir", "", "string", "Thư mục đồng bộ phụ (ổ đĩa thứ 2 / NAS / Google Drive / OneDrive)"),
            ("Backup.RetentionDays", "30", "int", "Số ngày lưu giữ bản sao lưu luân phiên (mặc định 30 ngày)"),
            ("AuditArchive.AutoEnabled", "false", "bool", "Tự động nén lưu trữ AuditLogs cũ định kỳ"),
            ("AuditArchive.RetentionDays", "730", "int", "Số ngày giữ AuditLogs trong DB trước khi lưu trữ (tối thiểu 90 ngày)"),
            ("AuditArchive.ArchiveDir", AuditLogArchiveService.DefaultArchiveDir, "string", "Thư mục lưu file nén lưu trữ AuditLogs (.zip)")
        ];

        bool changed = false;
        foreach (var item in defaults)
        {
            if (!existingKeys.Contains(item.Key))
            {
                dbContext.SystemSettings.Add(new SystemSetting
                {
                    Key = item.Key,
                    Value = item.Value,
                    DataType = item.DataType,
                    Description = item.Description,
                    UpdatedAt = now,
                    UpdatedBy = "seed"
                });
                changed = true;
            }
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
