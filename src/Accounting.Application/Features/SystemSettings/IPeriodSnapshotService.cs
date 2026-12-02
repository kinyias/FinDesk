namespace Accounting.Application.Features.SystemSettings;

public sealed record PeriodSnapshotInfoDto(
    DateOnly LockDate,
    DateTimeOffset CutoffUtc,
    DateTimeOffset GeneratedAt,
    string GeneratedBy,
    int InventoryRowCount,
    int DebtRowCount,
    int CashRowCount);

public interface IPeriodSnapshotService
{
    Task<PeriodSnapshotInfoDto> BuildOrRefreshForLockAsync(
        DateOnly lockDate,
        Guid? periodLockId,
        string generatedBy,
        CancellationToken cancellationToken = default);

    Task InvalidateAllAsync(CancellationToken cancellationToken = default);

    Task<PeriodSnapshotInfoDto?> GetLatestActiveSnapshotAsync(CancellationToken cancellationToken = default);
}
