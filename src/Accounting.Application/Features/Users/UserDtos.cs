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
    DateTimeOffset CreatedAt);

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

public sealed record ResetPasswordRequest(string NewPassword);
