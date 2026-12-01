using System.Globalization;
using Accounting.Application.Features.SystemSettings;

namespace Accounting.Api.Services;

public sealed class PgBackupBackgroundService(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    ILogger<PgBackupBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private DateOnly? _lastAutoBackupVnDate;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }

        using PeriodicTimer timer = new(TimeSpan.FromSeconds(45));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CheckAndRunScheduledBackupAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Lỗi kiểm tra sao lưu PostgreSQL tự động định kỳ.");
            }
        }
    }

    private async Task CheckAndRunScheduledBackupAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        IPgBackupService backupService = scope.ServiceProvider.GetRequiredService<IPgBackupService>();

        BackupStatusResponse status = await backupService.GetStatusAsync(cancellationToken);
        if (!status.Settings.AutoEnabled || status.IsRestoreInProgress)
        {
            return;
        }

        if (!TimeOnly.TryParseExact(
                status.Settings.ScheduleTime,
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out TimeOnly scheduledTime))
        {
            return;
        }

        DateTimeOffset nowVn = DateTimeOffset.UtcNow.ToOffset(VietnamOffset);
        DateOnly todayVn = DateOnly.FromDateTime(nowVn.DateTime);
        TimeOnly currentVnTime = TimeOnly.FromDateTime(nowVn.DateTime);

        if (_lastAutoBackupVnDate == todayVn || currentVnTime < scheduledTime)
        {
            return;
        }

        // Nếu hôm nay đã có bản Scheduled trên đĩa (VD sau khi restart service), bỏ qua chạy trùng
        if (status.Backups.Any(b =>
                string.Equals(b.TriggerType, "Scheduled", StringComparison.OrdinalIgnoreCase) &&
                DateOnly.FromDateTime(b.CreatedAt.ToOffset(VietnamOffset).DateTime) == todayVn))
        {
            _lastAutoBackupVnDate = todayVn;
            return;
        }

        BackupExecutionResultDto result = await backupService.CreateBackupAsync(isScheduled: true, cancellationToken);
        _lastAutoBackupVnDate = todayVn;
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Sao lưu tự động thành công: {Message}", result.Message);
        }
    }
}
