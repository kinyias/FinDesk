namespace Accounting.Application.Features.Users;

public sealed record RoleDto(
    Guid Id,
    string Name,
    string RoleCode,
    string? Description,
    bool CanViewCostAndProfit);

public sealed record UserDto(
    Guid Id,
    string Username,
    string FullName,
    string? Email,
    string? Phone,
    Guid RoleId,
    string RoleName,
    bool CanViewCostAndProfit,
    bool IsActive,
    DateTimeOffset? LastLoginAt,
    DateTimeOffset CreatedAt,
    bool MustChangePassword = false);

public sealed record CreateUserRequest(
    string Username,
    string Password,
    string FullName,
    string? Email,
    string? Phone,
    Guid RoleId,
    bool IsActive = true);

public sealed record UpdateUserRequest(
    string FullName,
    string? Email,
    string? Phone,
    Guid RoleId,
    bool IsActive);

public sealed record ResetPasswordRequest(
    string NewPassword,
    bool RequireChangeOnNextLogin = false);

public sealed record IssueResetCodeResponse(
    Guid RequestId,
    Guid UserId,
    string Username,
    string FullName,
    string ResetCode,
    DateTimeOffset ExpiresAt);

public sealed record PasswordResetRequestDto(
    Guid Id,
    Guid UserId,
    string Username,
    string FullName,
    string RoleName,
    string Status,
    string? RequestNote,
    string? RequestedByIp,
    string? RequestedByMachine,
    DateTimeOffset RequestedAt,
    string? IssuedByUserName,
    DateTimeOffset? IssuedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? CompletedAt,
    string? RejectionReason);

public sealed record RejectPasswordResetRequest(string? Reason = null);
