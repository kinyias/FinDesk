namespace Accounting.Application.Features.SystemSettings;

public sealed record SystemSettingDto(
    Guid Id,
    string Key,
    string Value,
    string DataType,
    string? Description,
    DateTimeOffset UpdatedAt,
    string UpdatedBy);

public sealed record UpsertSystemSettingRequest(
    string Value,
    string? DataType,
    string? Description);
