using Accounting.Domain.Enums;

namespace Accounting.Application.Abstractions;

public interface ICurrentUserService
{
    Guid? UserId { get; }
    string Username { get; }
    UserRole? Role { get; }
    bool CanViewCostAndProfit { get; }
    string MachineName { get; }
    string? ClientIp { get; }
    bool IsAuthenticated { get; }
}

public interface IPasswordHasher
{
    string HashPassword(string password);
    bool VerifyPassword(string password, string storedHash);
}

public interface IJwtTokenService
{
    string GenerateAccessToken(Guid userId, string username, string fullName, string roleName, bool canViewCostAndProfit, out DateTimeOffset expiresAt);
    string GenerateRefreshToken();
    string HashToken(string rawToken);
}

public interface IDateTimeProvider
{
    DateTimeOffset UtcNow { get; }
}
