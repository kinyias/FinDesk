using Accounting.Application.Features.SystemSettings;

namespace Accounting.Api.Services;

public sealed class DatabaseMaintenanceBackgroundService(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    ILogger<DatabaseMaintenanceBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly TimeOnly ScheduledVnTime = new(2, 30);
    private DateOnly? _lastExecutedVnDate;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }

        using PeriodicTimer timer = new(TimeSpan.FromMinutes(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                DateTimeOffset nowVn = DateTimeOffset.UtcNow.ToOffset(VietnamOffset);
                DateOnly todayVn = DateOnly.FromDateTime(nowVn.DateTime);
                TimeOnly currentVnTime = TimeOnly.FromDateTime(nowVn.DateTime);

                if (_lastExecutedVnDate == todayVn || currentVnTime < ScheduledVnTime)
                {
                    continue;
                }

                using IServiceScope scope = scopeFactory.CreateScope();
                IDatabaseMaintenanceService maintenanceService =
                    scope.ServiceProvider.GetRequiredService<IDatabaseMaintenanceService>();

                await maintenanceService.RunMaintenanceAsync(stoppingToken);
                _lastExecutedVnDate = todayVn;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Lỗi chạy bảo trì CSDL tự động định kỳ.");
            }
        }
    }
}
