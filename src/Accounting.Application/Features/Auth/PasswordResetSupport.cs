using System.Security.Cryptography;
using System.Text;
using Accounting.Application.Abstractions;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Auth;

internal static class PasswordResetSupport
{
    public const int ResetCodeLifetimeMinutes = 15;
    public const int MaxFailedAttempts = 5;

    // Bảng ký tự dễ đọc (loại bỏ O, 0, I, 1 để tránh nhầm lẫn khi đọc qua điện thoại/LAN)
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string GenerateFormattedCode()
    {
        Span<char> chars = stackalloc char[8];
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        }

        return $"{chars[..4].ToString()}-{chars[4..].ToString()}";
    }

    public static string NormalizeCode(string rawCode)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            return string.Empty;
        }

        StringBuilder sb = new(rawCode.Length);
        foreach (char ch in rawCode)
        {
            if (char.IsWhiteSpace(ch) || ch == '-')
            {
                continue;
            }

            sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.ToString();
    }

    public static bool VerifyCodeHash(string normalizedCode, string? storedHash, IJwtTokenService jwtTokenService)
    {
        if (string.IsNullOrEmpty(normalizedCode) || string.IsNullOrEmpty(storedHash))
        {
            return false;
        }

        string candidateHash = jwtTokenService.HashToken(normalizedCode);
        byte[] candidateBytes = Encoding.UTF8.GetBytes(candidateHash);
        byte[] storedBytes = Encoding.UTF8.GetBytes(storedHash);
        return candidateBytes.Length == storedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(candidateBytes, storedBytes);
    }

    public static async Task RevokeActiveRefreshTokensAsync(
        IAccountingDbContext dbContext,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        List<RefreshToken> activeTokens = await dbContext.RefreshTokens
            .Where(rt => rt.UserId == userId && rt.RevokedAt == null && rt.ExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (RefreshToken token in activeTokens)
        {
            token.RevokedAt = now;
        }
    }

    public static async Task RevokeOpenResetRequestsAsync(
        IAccountingDbContext dbContext,
        Guid userId,
        Guid? exceptRequestId,
        CancellationToken cancellationToken)
    {
        List<PasswordResetRequest> openRequests = await dbContext.PasswordResetRequests
            .Where(r => r.UserId == userId &&
                        (r.Status == PasswordResetStatus.Pending || r.Status == PasswordResetStatus.CodeIssued) &&
                        (!exceptRequestId.HasValue || r.Id != exceptRequestId.Value))
            .ToListAsync(cancellationToken);

        foreach (PasswordResetRequest open in openRequests)
        {
            open.Status = PasswordResetStatus.Revoked;
        }
    }
}
