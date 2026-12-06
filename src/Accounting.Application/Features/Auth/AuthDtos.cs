namespace Accounting.Application.Features.Auth;

public sealed record LoginRequest(string Username, string Password);

public sealed record RefreshTokenRequest(string RefreshToken);

public sealed record LogoutRequest(string RefreshToken);

public sealed record CurrentUserDto(
    Guid Id,
    string Username,
    string FullName,
    string? Email,
    string? Phone,
    string Role,
    bool CanViewCostAndProfit,
    bool IsActive,
    DateTimeOffset? LastLoginAt,
    bool MustChangePassword = false);

public sealed record AuthResponse(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAt,
    CurrentUserDto User);

public sealed record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword);

public sealed record ForgotPasswordRequest(
    string Username,
    string? Note = null);

public sealed record ForgotPasswordResponse(
    string Message);

public sealed record ResetPasswordWithCodeRequest(
    string Username,
    string ResetCode,
    string NewPassword);
