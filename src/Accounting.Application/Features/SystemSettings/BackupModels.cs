using System.Text.RegularExpressions;
using FluentValidation;

namespace Accounting.Application.Features.SystemSettings;

public sealed record BackupSettingsDto(
    bool AutoEnabled,
    string ScheduleTime,
    string PgBinPath,
    string PrimaryDir,
    string SecondaryDir,
    int RetentionDays,
    string ResolvedPgDumpPath,
    string ResolvedPgRestorePath);

public sealed record UpdateBackupSettingsRequest(
    bool AutoEnabled,
    string ScheduleTime,
    string? PgBinPath,
    string PrimaryDir,
    string? SecondaryDir,
    int RetentionDays);

public sealed record BackupFileDto(
    string FileName,
    string FullPath,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    string TriggerType,
    string? MigrationId,
    string? DatabaseName,
    bool SyncedToSecondary);

public sealed record BackupStatusResponse(
    BackupSettingsDto Settings,
    bool IsRestoreInProgress,
    string? MaintenanceMessage,
    DateTimeOffset? LastBackupAt,
    IReadOnlyList<BackupFileDto> Backups);

public sealed record BackupExecutionResultDto(
    bool Success,
    BackupFileDto Backup,
    bool SecondarySynced,
    int PrunedCount,
    string Message);

public sealed record RestoreBackupRequest(string FileName);

public sealed record RestoreExecutionResultDto(
    bool Success,
    string RestoredFileName,
    DateTimeOffset RestoredAt,
    string? MigrationId,
    int VerifiedUsersCount,
    string Message);

public sealed record BackupScheduleCheckDto(
    bool AutoEnabled,
    string ScheduleTime,
    string PrimaryDir,
    bool IsRestoreInProgress);

public sealed partial class UpdateBackupSettingsRequestValidator : AbstractValidator<UpdateBackupSettingsRequest>
{
    [GeneratedRegex(@"^([01]\d|2[0-3]):[0-5]\d$")]
    private static partial Regex ScheduleTimeRegex();

    public UpdateBackupSettingsRequestValidator()
    {
        RuleFor(x => x.ScheduleTime)
            .NotEmpty().WithMessage("Vui lòng nhập khung giờ sao lưu (VD: 22:00).")
            .Matches(ScheduleTimeRegex()).WithMessage("Khung giờ sao lưu phải đúng định dạng HH:mm (00:00 — 23:59).");

        RuleFor(x => x.PrimaryDir)
            .NotEmpty().WithMessage("Vui lòng chọn hoặc nhập thư mục lưu sao lưu chính.")
            .MaximumLength(1000);

        RuleFor(x => x.SecondaryDir)
            .MaximumLength(1000);

        RuleFor(x => x.PgBinPath)
            .MaximumLength(1000);

        RuleFor(x => x.RetentionDays)
            .InclusiveBetween(1, 365).WithMessage("Số ngày lưu trữ bản sao lưu phải từ 1 đến 365 ngày.");
    }
}

public interface IMaintenanceModeCoordinator
{
    bool IsMaintenanceActive { get; }
    string? MaintenanceMessage { get; }
    IDisposable EnterMaintenance(string message);
}

public interface IPgBackupService
{
    Task<BackupStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<BackupSettingsDto> UpdateSettingsAsync(
        UpdateBackupSettingsRequest request,
        CancellationToken cancellationToken = default);

    Task<BackupExecutionResultDto> CreateBackupAsync(
        bool isScheduled = false,
        CancellationToken cancellationToken = default);

    Task<RestoreExecutionResultDto> RestoreFromBackupAsync(
        string fileName,
        CancellationToken cancellationToken = default);

    Task<(string FullPath, string FileName)> GetBackupFileForDownloadAsync(
        string fileName,
        CancellationToken cancellationToken = default);

    Task<BackupScheduleCheckDto> GetScheduleCheckAsync(
        CancellationToken cancellationToken = default);

    Task<bool> HasScheduledBackupForVnDateAsync(
        DateOnly vnDate,
        CancellationToken cancellationToken = default);
}
