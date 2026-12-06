using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Entities.System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Accounting.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Tự động ghi AuditLogs (UserId, MachineName, BeforeJson, AfterJson) cho mọi thao tác nhạy cảm
/// chưa tự ghi AuditLog tường minh trong cùng SaveChangesAsync.
/// </summary>
public sealed class AuditSaveChangesInterceptor(
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider) : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AuditedEntityNames =
    [
        nameof(PurchaseInvoice),
        nameof(SalesInvoice),
        nameof(PurchaseReturn),
        nameof(SalesReturn),
        nameof(StocktakeVoucher),
        nameof(CashVoucher),
        nameof(PeriodLock),
        nameof(SystemSetting),
        nameof(Product),
        nameof(Partner),
        nameof(Category),
        nameof(Unit),
        nameof(User)
    ];

    private static readonly HashSet<string> ExcludedPropertyNames =
    [
        "PasswordHash",
        "TokenHash",
        "ReplacedByTokenHash",
        "RowVersion",
        "NormalizedName",
        "NormalizedUsername",
        "LastLoginAt",
        "CreatedAt",
        "CreatedBy",
        "UpdatedAt",
        "UpdatedBy"
    ];

    private static readonly HashSet<string> DerivedLedgerProperties =
    [
        nameof(Product.CurrentStock),
        nameof(Product.CurrentAvgCost),
        nameof(Partner.CurrentReceivable),
        nameof(Partner.CurrentPayable)
    ];

    private static readonly HashSet<string> DocumentAuditEntityNames =
    [
        nameof(PurchaseInvoice),
        nameof(SalesInvoice),
        nameof(PurchaseReturn),
        nameof(SalesReturn),
        nameof(StocktakeVoucher),
        nameof(CashVoucher),
        nameof(PeriodLock)
    ];

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        if (eventData.Context is not null)
        {
            AppendAutoAuditLogs(eventData.Context);
        }

        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null)
        {
            AppendAutoAuditLogs(eventData.Context);
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void AppendAutoAuditLogs(DbContext db)
    {
        if (!currentUserService.IsAuthenticated)
        {
            return;
        }

        List<AuditLog> explicitAddedLogs = db.ChangeTracker
            .Entries<AuditLog>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity)
            .ToList();

        HashSet<(string EntityName, string EntityId)> explicitKeys = explicitAddedLogs
            .Select(a => (a.EntityName, a.EntityId))
            .ToHashSet();

        bool hasDocumentAuditInBatch = explicitAddedLogs
            .Any(a => DocumentAuditEntityNames.Contains(a.EntityName));

        DateTimeOffset now = dateTimeProvider.UtcNow;
        Guid? userId = currentUserService.UserId;
        string userName = currentUserService.Username;
        string machineName = currentUserService.MachineName;

        List<AuditLog> autoLogs = [];

        foreach (EntityEntry entry in db.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            string entityName = entry.Metadata.ClrType.Name;
            if (!AuditedEntityNames.Contains(entityName))
            {
                continue;
            }

            string entityId = entry.Properties
                .FirstOrDefault(p => p.Metadata.Name == "Id")
                ?.CurrentValue?.ToString() ?? string.Empty;

            if (explicitKeys.Contains((entityName, entityId)))
            {
                continue;
            }

            (string action, string? beforeJson, string? afterJson) = BuildAuditPayload(
                entry,
                entityName,
                hasDocumentAuditInBatch);

            if (string.IsNullOrEmpty(action))
            {
                continue;
            }

            autoLogs.Add(new AuditLog
            {
                UserId = userId,
                UserName = userName,
                Timestamp = now,
                MachineName = machineName,
                EntityName = entityName,
                EntityId = entityId,
                Action = action,
                BeforeJson = beforeJson,
                AfterJson = afterJson
            });
        }

        if (autoLogs.Count > 0)
        {
            db.Set<AuditLog>().AddRange(autoLogs);
        }
    }

    private static (string Action, string? BeforeJson, string? AfterJson) BuildAuditPayload(
        EntityEntry entry,
        string entityName,
        bool hasDocumentAuditInBatch)
    {
        if (entry.State == EntityState.Added)
        {
            Dictionary<string, object?> after = [];
            foreach (PropertyEntry prop in entry.Properties)
            {
                if (prop.Metadata.IsPrimaryKey() || ExcludedPropertyNames.Contains(prop.Metadata.Name))
                {
                    continue;
                }

                if (prop.CurrentValue is not null)
                {
                    after[prop.Metadata.Name] = FormatAuditValue(prop.CurrentValue);
                }
            }

            return ("Create", null, JsonSerializer.Serialize(after, AuditJsonOptions));
        }

        if (entry.State == EntityState.Deleted)
        {
            Dictionary<string, object?> before = [];
            foreach (PropertyEntry prop in entry.Properties)
            {
                if (prop.Metadata.IsPrimaryKey() || ExcludedPropertyNames.Contains(prop.Metadata.Name))
                {
                    continue;
                }

                if (prop.OriginalValue is not null)
                {
                    before[prop.Metadata.Name] = FormatAuditValue(prop.OriginalValue);
                }
            }

            return ("Delete", JsonSerializer.Serialize(before, AuditJsonOptions), null);
        }

        // EntityState.Modified
        List<PropertyEntry> changedProps = entry.Properties
            .Where(p => p.IsModified &&
                        !p.Metadata.IsPrimaryKey() &&
                        !ExcludedPropertyNames.Contains(p.Metadata.Name) &&
                        !Equals(p.OriginalValue, p.CurrentValue))
            .ToList();

        if (changedProps.Count == 0)
        {
            return (string.Empty, null, null);
        }

        // Tránh log nhiễu cập nhật tồn kho / công nợ phái sinh khi hóa đơn / phiếu chi trong cùng giao dịch đã có AuditLog
        if (hasDocumentAuditInBatch &&
            (entityName == nameof(Product) || entityName == nameof(Partner)) &&
            changedProps.All(p => DerivedLedgerProperties.Contains(p.Metadata.Name)))
        {
            return (string.Empty, null, null);
        }

        Dictionary<string, object?> beforeDiff = [];
        Dictionary<string, object?> afterDiff = [];

        // Đính kèm khóa nhận diện (Code/Sku/Key/Name/Username) giúp người xem nhật ký nhận ra ngay đối tượng nào thay đổi
        AppendContextIdentifier(entry, beforeDiff, afterDiff);

        foreach (PropertyEntry prop in changedProps)
        {
            beforeDiff[prop.Metadata.Name] = FormatAuditValue(prop.OriginalValue);
            afterDiff[prop.Metadata.Name] = FormatAuditValue(prop.CurrentValue);
        }

        string action = ResolveUpdateAction(changedProps);
        return (
            action,
            JsonSerializer.Serialize(beforeDiff, AuditJsonOptions),
            JsonSerializer.Serialize(afterDiff, AuditJsonOptions));
    }

    private static string ResolveUpdateAction(List<PropertyEntry> changedProps)
    {
        PropertyEntry? statusProp = changedProps.FirstOrDefault(p => p.Metadata.Name == "Status");
        if (statusProp is not null &&
            string.Equals(statusProp.CurrentValue?.ToString(), "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return "Cancel";
        }

        PropertyEntry? activeProp = changedProps.FirstOrDefault(p => p.Metadata.Name == "IsActive");
        if (activeProp is not null && activeProp.CurrentValue is bool activeVal && !activeVal)
        {
            return "Deactivate";
        }

        return "Update";
    }

    private static void AppendContextIdentifier(
        EntityEntry entry,
        Dictionary<string, object?> before,
        Dictionary<string, object?> after)
    {
        string[] identifierNames = ["Code", "Sku", "Key", "Username", "Name"];
        foreach (string propName in identifierNames)
        {
            PropertyEntry? prop = entry.Properties.FirstOrDefault(p => p.Metadata.Name == propName);
            if (prop?.CurrentValue is not null)
            {
                before[propName] = prop.OriginalValue ?? prop.CurrentValue;
                after[propName] = prop.CurrentValue;
                break;
            }
        }
    }

    private static object? FormatAuditValue(object? val) => val switch
    {
        null => null,
        Enum enumVal => enumVal.ToString(),
        DateOnly dateVal => dateVal.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        _ => val
    };
}
