using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Entities.System;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Auth;

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
    Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);
    Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default);
    Task<CurrentUserDto> GetCurrentUserAsync(CancellationToken cancellationToken = default);
}

public sealed class AuthService(
    IAccountingDbContext dbContext,
    IPasswordHasher passwordHasher,
    IJwtTokenService jwtTokenService,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<LoginRequest> loginValidator,
    IValidator<RefreshTokenRequest> refreshValidator) : IAuthService
{
    private const int RefreshTokenLifetimeDays = 7;

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        await loginValidator.ValidateAndThrowAsync(request, cancellationToken);

        string normalizedUsername = request.Username.Trim().ToLowerInvariant();
        User? user = await dbContext.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.NormalizedUsername == normalizedUsername, cancellationToken);

        if (user is null || !passwordHasher.VerifyPassword(request.Password, user.PasswordHash))
        {
            throw new UnauthorizedException("Tên đăng nhập hoặc mật khẩu không chính xác.", "INVALID_CREDENTIALS");
        }

        if (!user.IsActive)
        {
            throw new ForbiddenException("Tài khoản đã bị khóa. Vui lòng liên hệ quản trị viên.", "ACCOUNT_DISABLED");
        }

        if (user.Role is null)
        {
            throw new BusinessRuleException("Tài khoản chưa được gán vai trò hợp lệ.");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        user.LastLoginAt = now;

        string rawRefreshToken = jwtTokenService.GenerateRefreshToken();
        string refreshTokenHash = jwtTokenService.HashToken(rawRefreshToken);

        RefreshToken refreshEntity = new()
        {
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAt = now.AddDays(RefreshTokenLifetimeDays),
            CreatedAt = now,
            CreatedByIp = currentUserService.ClientIp
        };

        dbContext.RefreshTokens.Add(refreshEntity);
        await dbContext.SaveChangesAsync(cancellationToken);

        string accessToken = jwtTokenService.GenerateAccessToken(
            user.Id,
            user.Username,
            user.FullName,
            user.Role.Name,
            user.Role.CanViewCostAndProfit,
            out DateTimeOffset expiresAt);

        return new AuthResponse(
            accessToken,
            rawRefreshToken,
            expiresAt,
            MapUser(user));
    }

    public async Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        await refreshValidator.ValidateAndThrowAsync(request, cancellationToken);

        string tokenHash = jwtTokenService.HashToken(request.RefreshToken);
        DateTimeOffset now = dateTimeProvider.UtcNow;

        RefreshToken? existingToken = await dbContext.RefreshTokens
            .Include(rt => rt.User)
            .ThenInclude(u => u!.Role)
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, cancellationToken);

        if (existingToken is null || existingToken.User is null || existingToken.User.Role is null)
        {
            throw new UnauthorizedException("Refresh token không hợp lệ.", "INVALID_REFRESH_TOKEN");
        }

        if (existingToken.RevokedAt is not null)
        {
            // Phát hiện dùng lại refresh token đã bị thu hồi -> thu hồi toàn bộ token đang hoạt động của user
            List<RefreshToken> activeTokens = await dbContext.RefreshTokens
                .Where(rt => rt.UserId == existingToken.UserId && rt.RevokedAt == null && rt.ExpiresAt > now)
                .ToListAsync(cancellationToken);

            foreach (RefreshToken activeToken in activeTokens)
            {
                activeToken.RevokedAt = now;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            throw new UnauthorizedException("Phiên đăng nhập đã bị thu hồi. Vui lòng đăng nhập lại.", "REFRESH_TOKEN_REUSED");
        }

        if (existingToken.ExpiresAt <= now)
        {
            throw new UnauthorizedException("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.", "REFRESH_TOKEN_EXPIRED");
        }

        if (!existingToken.User.IsActive)
        {
            throw new ForbiddenException("Tài khoản đã bị khóa.", "ACCOUNT_DISABLED");
        }

        string newRawRefreshToken = jwtTokenService.GenerateRefreshToken();
        string newRefreshTokenHash = jwtTokenService.HashToken(newRawRefreshToken);

        existingToken.RevokedAt = now;
        existingToken.ReplacedByTokenHash = newRefreshTokenHash;

        RefreshToken replacement = new()
        {
            UserId = existingToken.UserId,
            TokenHash = newRefreshTokenHash,
            ExpiresAt = now.AddDays(RefreshTokenLifetimeDays),
            CreatedAt = now,
            CreatedByIp = currentUserService.ClientIp
        };

        dbContext.RefreshTokens.Add(replacement);
        await dbContext.SaveChangesAsync(cancellationToken);

        User user = existingToken.User;
        string accessToken = jwtTokenService.GenerateAccessToken(
            user.Id,
            user.Username,
            user.FullName,
            user.Role!.Name,
            user.Role.CanViewCostAndProfit,
            out DateTimeOffset expiresAt);

        return new AuthResponse(
            accessToken,
            newRawRefreshToken,
            expiresAt,
            MapUser(user));
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return;
        }

        string tokenHash = jwtTokenService.HashToken(request.RefreshToken);
        RefreshToken? existingToken = await dbContext.RefreshTokens
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash && rt.RevokedAt == null, cancellationToken);

        if (existingToken is not null)
        {
            existingToken.RevokedAt = dateTimeProvider.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<CurrentUserDto> GetCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUserService.IsAuthenticated || currentUserService.UserId is null)
        {
            throw new UnauthorizedException();
        }

        User? user = await dbContext.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == currentUserService.UserId.Value, cancellationToken);

        if (user is null || user.Role is null)
        {
            throw new UnauthorizedException("Không tìm thấy thông tin người dùng hiện tại.");
        }

        if (!user.IsActive)
        {
            throw new UnauthorizedException("Tài khoản đã bị khóa hoặc ngừng hoạt động.");
        }

        return MapUser(user);
    }

    private static CurrentUserDto MapUser(User user) =>
        new(
            user.Id,
            user.Username,
            user.FullName,
            user.Email,
            user.Phone,
            user.Role!.Name,
            user.Role.CanViewCostAndProfit,
            user.IsActive,
            user.LastLoginAt);
}
