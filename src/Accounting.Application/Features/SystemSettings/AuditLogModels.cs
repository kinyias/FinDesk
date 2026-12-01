namespace Accounting.Application.Features.SystemSettings;

public sealed record AuditLogFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    string? UserName = null,
    string? MachineName = null,
    string? EntityName = null,
    string? Action = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 50);

public sealed record AuditLogDto(
    Guid Id,
    Guid? UserId,
    string UserName,
    DateTimeOffset Timestamp,
    string MachineName,
    string EntityName,
    string EntityLabel,
    string EntityId,
    string Action,
    string ActionLabel,
    string? BeforeJson,
    string? AfterJson);

public sealed record AuditLogListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<string> AvailableUsers,
    IReadOnlyList<string> AvailableMachines,
    IReadOnlyList<string> AvailableEntities,
    IReadOnlyList<AuditLogDto> Items);

public interface IAuditLogService
{
    Task<AuditLogListResponse> GetLogsAsync(
        AuditLogFilterRequest filter,
        CancellationToken cancellationToken = default);
}
