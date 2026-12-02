using FluentValidation;

namespace Accounting.Application.Features.SystemSettings;

public sealed record AuditArchiveSettingsDto(
    bool AutoEnabled,
    int RetentionDays,
    string ArchiveDir);

public sealed record UpdateAuditArchiveSettingsRequest(
    bool AutoEnabled,
    int RetentionDays,
    string ArchiveDir);

public sealed record RunAuditArchiveRequest(
    int? OverrideRetentionDays = null);

public sealed record AuditArchiveFileDto(
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    int RecordCount,
    DateTimeOffset? MinTimestamp,
    DateTimeOffset? MaxTimestamp,
    string Sha256,
    bool HasSecondaryCopy);

public sealed record AuditLogArchiveStatusResponse(
    AuditArchiveSettingsDto Settings,
    long TotalAuditRows,
    long EligibleRowsToArchive,
    DateTimeOffset? OldestLogTimestamp,
    long AuditTableSizeBytes,
    long DatabaseSizeBytes,
    long? DiskFreeBytes,
    IReadOnlyList<AuditArchiveFileDto> Archives);

public sealed record AuditArchiveExecutionResultDto(
    bool Archived,
    int ArchivedCount,
    string? FileName,
    long SizeBytes,
    string? Sha256,
    DateTimeOffset CutoffUtc,
    bool CopiedToSecondary,
    string Message);

public sealed record AuditArchivePreviewResponse(
    string FileName,
    int TotalMatchedInPreview,
    bool Truncated,
    IReadOnlyList<AuditLogDto> Items);

public sealed class UpdateAuditArchiveSettingsRequestValidator : AbstractValidator<UpdateAuditArchiveSettingsRequest>
{
    public UpdateAuditArchiveSettingsRequestValidator()
    {
        RuleFor(x => x.RetentionDays)
            .InclusiveBetween(90, 3650)
            .WithMessage("Số ngày lưu giữ nhật ký phải từ 90 đến 3.650 ngày.");

        RuleFor(x => x.ArchiveDir)
            .NotEmpty().WithMessage("Đường dẫn thư mục lưu trữ nhật ký không được để trống.")
            .MaximumLength(500);
    }
}

public sealed class RunAuditArchiveRequestValidator : AbstractValidator<RunAuditArchiveRequest>
{
    public RunAuditArchiveRequestValidator()
    {
        When(x => x.OverrideRetentionDays.HasValue, () =>
        {
            RuleFor(x => x.OverrideRetentionDays!.Value)
                .InclusiveBetween(90, 3650)
                .WithMessage("Số ngày giữ lại phải từ 90 đến 3.650 ngày.");
        });
    }
}

public interface IAuditLogArchiveService
{
    Task<AuditLogArchiveStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<AuditArchiveSettingsDto> UpdateSettingsAsync(
        UpdateAuditArchiveSettingsRequest request,
        CancellationToken cancellationToken = default);

    Task<AuditArchiveExecutionResultDto> RunArchiveAsync(
        bool isScheduled = false,
        int? overrideRetentionDays = null,
        CancellationToken cancellationToken = default);

    Task<(string FullPath, string FileName)> GetArchiveFileForDownloadAsync(
        string fileName,
        CancellationToken cancellationToken = default);

    Task<AuditArchivePreviewResponse> PreviewArchiveAsync(
        string fileName,
        string? search = null,
        int limit = 200,
        CancellationToken cancellationToken = default);
}
