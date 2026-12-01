using Accounting.Application.Features.SystemSettings;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Middleware;

public sealed class MaintenanceModeCoordinator : IMaintenanceModeCoordinator
{
    private readonly Lock _sync = new();
    private bool _active;
    private string? _message;

    public bool IsMaintenanceActive
    {
        get
        {
            lock (_sync)
            {
                return _active;
            }
        }
    }

    public string? MaintenanceMessage
    {
        get
        {
            lock (_sync)
            {
                return _message;
            }
        }
    }

    public IDisposable EnterMaintenance(string message)
    {
        lock (_sync)
        {
            _active = true;
            _message = message;
        }

        return new MaintenanceLease(this);
    }

    private void ExitMaintenance()
    {
        lock (_sync)
        {
            _active = false;
            _message = null;
        }
    }

    private sealed class MaintenanceLease(MaintenanceModeCoordinator owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.ExitMaintenance();
            }
        }
    }
}

public sealed class MaintenanceModeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IMaintenanceModeCoordinator coordinator)
    {
        if (coordinator.IsMaintenanceActive)
        {
            PathString path = context.Request.Path;
            bool allowedDuringRestore =
                path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWithSegments("/api/backups/status", StringComparison.OrdinalIgnoreCase);

            if (!allowedDuringRestore)
            {
                ProblemDetails problem = new()
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = "Hệ thống đang bảo trì khôi phục dữ liệu",
                    Detail = coordinator.MaintenanceMessage ?? "Hệ thống đang khôi phục cơ sở dữ liệu. Vui lòng thử lại sau ít phút.",
                    Instance = context.Request.Path,
                    Extensions = { ["errorCode"] = "SYSTEM_MAINTENANCE_RESTORE" }
                };

                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(problem, context.RequestAborted);
                return;
            }
        }

        await next(context);
    }
}
