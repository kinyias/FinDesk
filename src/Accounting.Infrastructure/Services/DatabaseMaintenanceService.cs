using Accounting.Application.Abstractions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Accounting.Infrastructure.Services;

public sealed class DatabaseMaintenanceService(
    AccountingDbContext dbContext,
    IDateTimeProvider dateTimeProvider,
    IAuditLogArchiveService auditLogArchiveService,
    ILogger<DatabaseMaintenanceService> logger) : IDatabaseMaintenanceService
{
    public async Task<DatabaseMaintenanceResult> RunMaintenanceAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = dateTimeProvider.UtcNow;
        DateTimeOffset tokenCutoff = now.AddDays(-30);

        int deletedTokens = await dbContext.RefreshTokens
            .Where(x => (x.RevokedAt != null && x.RevokedAt < tokenCutoff) || x.ExpiresAt < tokenCutoff)
            .ExecuteDeleteAsync(cancellationToken);

        int archivedAuditLogs = 0;
        try
        {
            AuditArchiveExecutionResultDto archiveResult = await auditLogArchiveService.RunArchiveAsync(
                isScheduled: true,
                cancellationToken: cancellationToken);
            archivedAuditLogs = archiveResult.ArchivedCount;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Không thể chạy nén lưu trữ AuditLogs tự động trong phiên bảo trì định kỳ.");
        }

        bool analyzed = false;
        try
        {
            await dbContext.Database.ExecuteSqlRawAsync("ANALYZE;", cancellationToken);
            analyzed = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Không thể chạy ANALYZE định kỳ trên PostgreSQL.");
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Bảo trì CSDL định kỳ hoàn tất: DeletedRefreshTokens={DeletedTokens}, ArchivedAuditLogs={ArchivedAuditLogs}, Analyzed={Analyzed}",
                deletedTokens,
                archivedAuditLogs,
                analyzed);
        }

        return new DatabaseMaintenanceResult(deletedTokens, analyzed, now, archivedAuditLogs);
    }
}
