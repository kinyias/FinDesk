using Accounting.Domain.Common;
using Accounting.Domain.Enums;

namespace Accounting.Domain.Entities.System;

public sealed class Role : AuditableEntity
{
    public string Name { get; set; } = string.Empty;
    public UserRole RoleCode { get; set; }
    public string? Description { get; set; }
    public bool CanViewCostAndProfit { get; set; }

    public ICollection<User> Users { get; set; } = [];
}

public sealed class User : AuditableEntity, IConcurrencyToken
{
    public string Username { get; set; } = string.Empty;
    public string NormalizedUsername { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public uint RowVersion { get; set; }

    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
    public ICollection<PasswordResetRequest> PasswordResetRequests { get; set; } = [];
}

public sealed class PasswordResetRequest : BaseEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public PasswordResetStatus Status { get; set; } = PasswordResetStatus.Pending;
    public string? RequestNote { get; set; }
    public string? RequestedByIp { get; set; }
    public string? RequestedByMachine { get; set; }
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? TokenHash { get; set; }
    public Guid? IssuedByUserId { get; set; }
    public string? IssuedByUserName { get; set; }
    public DateTimeOffset? IssuedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? CompletedByIp { get; set; }
    public string? RejectionReason { get; set; }
}

public sealed class RefreshToken : BaseEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? CreatedByIp { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }

    public bool IsActive(DateTimeOffset utcNow) =>
        RevokedAt is null && ExpiresAt > utcNow;
}

public sealed class SystemSetting : BaseEntity
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string DataType { get; set; } = "string";
    public string? Description { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string UpdatedBy { get; set; } = "system";
}

public sealed class AuditLog : BaseEntity
{
    public Guid? UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string MachineName { get; set; } = string.Empty;
    public string EntityName { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
}

public sealed class PeriodLock : BaseEntity
{
    public DateOnly LockDate { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid LockedByUserId { get; set; }
    public string LockedByUserName { get; set; } = string.Empty;
    public DateTimeOffset LockedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UnlockedByUserId { get; set; }
    public DateTimeOffset? UnlockedAt { get; set; }
    public string? UnlockReason { get; set; }
}

public sealed class DocumentSequence
{
    public string PrefixKey { get; set; } = string.Empty;
    public int LastNumber { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
