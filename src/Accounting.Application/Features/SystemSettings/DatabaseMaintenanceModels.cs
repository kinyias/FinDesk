namespace Accounting.Application.Features.SystemSettings;

public sealed record DatabaseMaintenanceResult(
    int DeletedRefreshTokens,
    bool AnalyzedDatabase,
    DateTimeOffset ExecutedAt);

public interface IDatabaseMaintenanceService
{
    Task<DatabaseMaintenanceResult> RunMaintenanceAsync(CancellationToken cancellationToken = default);
}
