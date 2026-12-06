using System.Globalization;
using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Entities.System;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.SystemSettings;

public sealed record PeriodLockDto(
    Guid Id,
    DateOnly LockDate,
    string? Notes,
    bool IsActive,
    Guid LockedByUserId,
    string LockedByUserName,
    DateTimeOffset LockedAt,
    Guid? UnlockedByUserId,
    DateTimeOffset? UnlockedAt,
    string? UnlockReason);

public sealed record PeriodLockStatusDto(
    DateOnly? CurrentLockDate,
    PeriodLockDto? ActiveLock,
    IReadOnlyList<PeriodLockDto> History,
    PeriodSnapshotInfoDto? LatestSnapshot = null);

public sealed record CreatePeriodLockRequest(
    DateOnly LockDate,
    string? Notes = null);

public sealed record UnlockPeriodRequest(
    string Reason);

public sealed class CreatePeriodLockRequestValidator : AbstractValidator<CreatePeriodLockRequest>
{
    public CreatePeriodLockRequestValidator()
    {
        RuleFor(x => x.LockDate)
            .NotEqual(default(DateOnly))
            .WithMessage("Vui lòng chọn ngày khóa sổ hợp lệ.");
        RuleFor(x => x.Notes)
            .MaximumLength(500)
            .WithMessage("Ghi chú khóa sổ tối đa 500 ký tự.");
    }
}

public sealed class UnlockPeriodRequestValidator : AbstractValidator<UnlockPeriodRequest>
{
    public UnlockPeriodRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Vui lòng nhập lý do mở khóa sổ kế toán.")
            .MaximumLength(500).WithMessage("Lý do mở khóa tối đa 500 ký tự.");
    }
}

public interface IPeriodLockService
{
    Task<PeriodLockStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<PeriodLockDto> LockPeriodAsync(
        CreatePeriodLockRequest request,
        CancellationToken cancellationToken = default);

    Task<PeriodLockDto> UnlockCurrentAsync(
        UnlockPeriodRequest request,
        CancellationToken cancellationToken = default);

    Task EnsureTransactionDateOpenAsync(
        DateTimeOffset transactionDate,
        string operationLabel = "thực hiện nghiệp vụ",
        CancellationToken cancellationToken = default);
}

public sealed class PeriodLockService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IPeriodSnapshotService periodSnapshotService,
    IValidator<CreatePeriodLockRequest> lockValidator,
    IValidator<UnlockPeriodRequest> unlockValidator) : IPeriodLockService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PeriodLockStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        List<PeriodLockDto> history = await dbContext.PeriodLocks
            .AsNoTracking()
            .OrderByDescending(p => p.IsActive)
            .ThenByDescending(p => p.LockedAt)
            .Take(100)
            .Select(p => new PeriodLockDto(
                p.Id,
                p.LockDate,
                p.Notes,
                p.IsActive,
                p.LockedByUserId,
                p.LockedByUserName,
                p.LockedAt,
                p.UnlockedByUserId,
                p.UnlockedAt,
                p.UnlockReason))
            .ToListAsync(cancellationToken);

        PeriodLockDto? active = history.FirstOrDefault(p => p.IsActive);
        PeriodSnapshotInfoDto? latestSnapshot = await periodSnapshotService.GetLatestActiveSnapshotAsync(cancellationToken);
        return new PeriodLockStatusDto(active?.LockDate, active, history, latestSnapshot);
    }

    public async Task<PeriodLockDto> LockPeriodAsync(
        CreatePeriodLockRequest request,
        CancellationToken cancellationToken = default)
    {
        await lockValidator.ValidateAndThrowAsync(request, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        DateOnly todayVn = DateOnly.FromDateTime(now.ToOffset(VietnamOffset).DateTime);
        if (request.LockDate > todayVn)
        {
            throw new BusinessRuleException(
                $"Không thể khóa sổ cho ngày ở tương lai (sau ngày {todayVn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}).",
                "PERIOD_LOCK_FUTURE_DATE");
        }

        Guid actorId = currentUserService.UserId ?? Guid.Empty;
        string actorName = currentUserService.Username;

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            await dbContext.AcquireTransactionLockAsync("PERIOD_LOCK_WRITE", cancellationToken);

            List<PeriodLock> activeLocks = await dbContext.PeriodLocks
                .Where(p => p.IsActive)
                .ToListAsync(cancellationToken);

            DateOnly? prevLockDate = activeLocks.Count > 0 ? activeLocks.Max(p => p.LockDate) : null;
            if (prevLockDate.HasValue && prevLockDate.Value == request.LockDate)
            {
                throw new BusinessRuleException(
                    $"Kỳ kế toán hiện tại đã được khóa sổ đến hết ngày {request.LockDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}.",
                    "PERIOD_LOCK_UNCHANGED");
            }

            if (prevLockDate.HasValue && request.LockDate < prevLockDate.Value)
            {
                throw new BusinessRuleException(
                    $"Không thể lùi ngày khóa sổ về trước mốc khóa hiện tại ({prevLockDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}). Vui lòng sử dụng chức năng Mở khóa kỳ kèm lý do.",
                    "PERIOD_LOCK_BACKWARD_NOT_ALLOWED");
            }

            foreach (PeriodLock prev in activeLocks)
            {
                prev.IsActive = false;
                prev.UnlockedByUserId = actorId;
                prev.UnlockedAt = now;
                prev.UnlockReason = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Chuyển mốc khóa sổ sang ngày {request.LockDate:dd/MM/yyyy}");
            }

            PeriodLock newLock = new()
            {
                LockDate = request.LockDate,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                IsActive = true,
                LockedByUserId = actorId,
                LockedByUserName = actorName,
                LockedAt = now
            };
            dbContext.PeriodLocks.Add(newLock);

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actorName,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(PeriodLock),
                EntityId = newLock.Id.ToString(),
                Action = "Lock",
                BeforeJson = prevLockDate.HasValue
                    ? JsonSerializer.Serialize(new { LockDate = prevLockDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), IsActive = true }, AuditJsonOptions)
                    : null,
                AfterJson = JsonSerializer.Serialize(new
                {
                    LockDate = newLock.LockDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    newLock.Notes,
                    IsActive = true
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await periodSnapshotService.BuildOrRefreshForLockAsync(
                newLock.LockDate,
                newLock.Id,
                actorName,
                cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return new PeriodLockDto(
                newLock.Id,
                newLock.LockDate,
                newLock.Notes,
                newLock.IsActive,
                newLock.LockedByUserId,
                newLock.LockedByUserName,
                newLock.LockedAt,
                newLock.UnlockedByUserId,
                newLock.UnlockedAt,
                newLock.UnlockReason);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<PeriodLockDto> UnlockCurrentAsync(
        UnlockPeriodRequest request,
        CancellationToken cancellationToken = default)
    {
        await unlockValidator.ValidateAndThrowAsync(request, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        Guid actorId = currentUserService.UserId ?? Guid.Empty;
        string actorName = currentUserService.Username;
        string reason = request.Reason.Trim();

        await using IAsyncDisposable tx = await dbContext.BeginTransactionAsync(cancellationToken);
        try
        {
            await dbContext.AcquireTransactionLockAsync("PERIOD_LOCK_WRITE", cancellationToken);

            List<PeriodLock> activeLocks = await dbContext.PeriodLocks
                .Where(p => p.IsActive)
                .OrderByDescending(p => p.LockedAt)
                .ToListAsync(cancellationToken);

            if (activeLocks.Count == 0)
            {
                throw new BusinessRuleException(
                    "Hiện chưa có kỳ khóa sổ nào đang hiệu lực.",
                    "PERIOD_NOT_LOCKED");
            }

            PeriodLock latest = activeLocks[0];
            foreach (PeriodLock item in activeLocks)
            {
                item.IsActive = false;
                item.UnlockedByUserId = actorId;
                item.UnlockedAt = now;
                item.UnlockReason = reason;
            }

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actorName,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = nameof(PeriodLock),
                EntityId = latest.Id.ToString(),
                Action = "Unlock",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    LockDate = latest.LockDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    IsActive = true
                }, AuditJsonOptions),
                AfterJson = JsonSerializer.Serialize(new
                {
                    LockDate = latest.LockDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    IsActive = false,
                    UnlockReason = reason
                }, AuditJsonOptions)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await periodSnapshotService.InvalidateAllAsync(cancellationToken);
            await dbContext.CommitTransactionAsync(cancellationToken);

            return new PeriodLockDto(
                latest.Id,
                latest.LockDate,
                latest.Notes,
                latest.IsActive,
                latest.LockedByUserId,
                latest.LockedByUserName,
                latest.LockedAt,
                latest.UnlockedByUserId,
                latest.UnlockedAt,
                latest.UnlockReason);
        }
        catch
        {
            await dbContext.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task EnsureTransactionDateOpenAsync(
        DateTimeOffset transactionDate,
        string operationLabel = "thực hiện nghiệp vụ",
        CancellationToken cancellationToken = default)
    {
        DateOnly docDateOnly = DateOnly.FromDateTime(transactionDate.ToOffset(VietnamOffset).DateTime);
        DateOnly? activeLockDate = await dbContext.PeriodLocks
            .AsNoTracking()
            .Where(p => p.IsActive)
            .Select(p => (DateOnly?)p.LockDate)
            .MaxAsync(cancellationToken);

        if (activeLockDate.HasValue && docDateOnly <= activeLockDate.Value)
        {
            throw new BusinessRuleException(
                $"Kỳ kế toán đã khóa sổ đến hết ngày {activeLockDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}. Không thể {operationLabel} cho ngày chứng từ {docDateOnly.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}.",
                "PERIOD_LOCKED");
        }
    }
}
