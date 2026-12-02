using Accounting.Application.Abstractions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Entities.System;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Infrastructure.Persistence.Queries;

public sealed class AuditLogService(IAccountingDbContext dbContext) : IAuditLogService
{
    private static readonly IReadOnlyList<string> KnownEntities =
    [
        "AuditLogArchive",
        "CashVoucher",
        "Category",
        "DatabaseBackup",
        "Partner",
        "PeriodLock",
        "Product",
        "PurchaseInvoice",
        "PurchaseReturn",
        "SalesInvoice",
        "SalesReturn",
        "SystemSetting",
        "Unit",
        "User"
    ];

    public async Task<AuditLogListResponse> GetLogsAsync(
        AuditLogFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 100);

        IQueryable<AuditLog> query = dbContext.AuditLogs.AsNoTracking();

        if (filter.FromDate.HasValue)
        {
            DateTimeOffset fromUtc = filter.FromDate.Value.ToUniversalTime();
            query = query.Where(x => x.Timestamp >= fromUtc);
        }

        if (filter.ToDate.HasValue)
        {
            DateTimeOffset toUtc = filter.ToDate.Value.ToUniversalTime();
            query = query.Where(x => x.Timestamp <= toUtc);
        }

        if (!string.IsNullOrWhiteSpace(filter.UserName))
        {
            string u = filter.UserName.Trim();
            query = query.Where(x => x.UserName == u);
        }

        if (!string.IsNullOrWhiteSpace(filter.MachineName))
        {
            string m = filter.MachineName.Trim();
            query = query.Where(x => x.MachineName == m);
        }

        if (!string.IsNullOrWhiteSpace(filter.EntityName))
        {
            string e = filter.EntityName.Trim();
            query = query.Where(x => x.EntityName == e);
        }

        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            string a = filter.Action.Trim();
            query = query.Where(x => x.Action == a);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string pattern = $"%{filter.Search.Trim()}%";
            query = query.Where(x =>
                EF.Functions.ILike(x.UserName, pattern) ||
                EF.Functions.ILike(x.MachineName, pattern) ||
                EF.Functions.ILike(x.EntityName, pattern) ||
                EF.Functions.ILike(x.EntityId, pattern) ||
                (x.AfterJson != null && EF.Functions.ILike(x.AfterJson, pattern)) ||
                (x.BeforeJson != null && EF.Functions.ILike(x.BeforeJson, pattern)));
        }

        int totalCount = await query.CountAsync(cancellationToken);

        List<AuditLog> rows = await query
            .OrderByDescending(x => x.Timestamp)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        List<string> availableUsers = await dbContext.Users
            .AsNoTracking()
            .OrderBy(x => x.Username)
            .Select(x => x.Username)
            .Take(200)
            .ToListAsync(cancellationToken);

        DateTimeOffset machineCutoff = DateTimeOffset.UtcNow.AddDays(-90);
        List<string> availableMachines = await dbContext.AuditLogs
            .AsNoTracking()
            .Where(x => x.Timestamp >= machineCutoff)
            .Select(x => x.MachineName)
            .Distinct()
            .OrderBy(x => x)
            .Take(100)
            .ToListAsync(cancellationToken);

        IReadOnlyList<string> availableEntities = KnownEntities;

        List<AuditLogDto> items = rows.Select(x => new AuditLogDto(
            x.Id,
            x.UserId,
            x.UserName,
            x.Timestamp,
            x.MachineName,
            x.EntityName,
            MapEntityLabel(x.EntityName),
            x.EntityId,
            x.Action,
            MapActionLabel(x.Action),
            x.BeforeJson,
            x.AfterJson)).ToList();

        return new AuditLogListResponse(
            totalCount,
            page,
            pageSize,
            availableUsers,
            availableMachines,
            availableEntities,
            items);
    }

    internal static string MapEntityLabel(string entityName) => entityName switch
    {
        "PurchaseInvoice" => "Phiếu nhập hàng",
        "SalesInvoice" => "Hóa đơn bán hàng",
        "PurchaseReturn" => "Phiếu trả hàng nhập",
        "SalesReturn" => "Khách trả hàng",
        "CashVoucher" => "Phiếu thu / chi Sổ quỹ",
        "PeriodLock" => "Khóa sổ kế toán",
        "Product" => "Hàng hóa / Giá bán",
        "Partner" => "Khách hàng / NCC",
        "Category" => "Nhóm hàng",
        "Unit" => "Đơn vị tính",
        "SystemSetting" => "Tham số hệ thống",
        "User" => "Tài khoản người dùng",
        "DatabaseBackup" => "Sao lưu / Phục hồi DB",
        "AuditLogArchive" => "Lưu trữ nhật ký hệ thống",
        _ => entityName
    };

    internal static string MapActionLabel(string action) => action switch
    {
        "Create" => "Tạo mới",
        "Update" => "Cập nhật",
        "Complete" => "Hoàn tất",
        "Cancel" => "Hủy chứng từ",
        "Delete" => "Xóa",
        "Deactivate" => "Ngừng hoạt động",
        "Lock" => "Khóa sổ",
        "Unlock" => "Mở khóa sổ",
        "ManualBackup" => "Sao lưu thủ công",
        "AutoBackup" => "Sao lưu tự động",
        "Restore" => "Khôi phục dữ liệu",
        "Archive" => "Nén lưu trữ",
        _ => action
    };
}
