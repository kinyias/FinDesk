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

        BackupScheduleCheckDto check = await backupService.GetScheduleCheckAsync(cancellationToken);
        if (!check.AutoEnabled || check.IsRestoreInProgress)
        {
            return;
        }

        if (!TimeOnly.TryParseExact(
                check.ScheduleTime,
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

        // Chỉ kiểm tra các file của ngày hôm nay khi đã đến giờ sao lưu (tránh đọc toàn bộ zip mỗi 45 giây)
        if (await backupService.HasScheduledBackupForVnDateAsync(todayVn, cancellationToken))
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
