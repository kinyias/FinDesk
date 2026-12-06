using System.Security.Cryptography;
using System.Text;
using Accounting.Application.Abstractions;
using Accounting.Application.Features.Auth;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class PasswordResetSupportTests
{
    private sealed class FakeTokenHasher : IJwtTokenService
    {
        public string GenerateAccessToken(
            Guid userId,
            string username,
            string fullName,
            string roleName,
            bool canViewCostAndProfit,
            out DateTimeOffset expiresAt) =>
            throw new NotSupportedException();

        public string GenerateRefreshToken() => throw new NotSupportedException();

        public string HashToken(string rawToken)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
            return Convert.ToHexStringLower(hash);
        }
    }

    [Fact]
    public void GenerateFormattedCode_ProducesUnambiguousEightCharCodeWithHyphen()
    {
        string code = PasswordResetSupport.GenerateFormattedCode();

        Assert.Equal(9, code.Length);
        Assert.Equal('-', code[4]);

        string normalized = PasswordResetSupport.NormalizeCode(code);
        Assert.Equal(8, normalized.Length);
        Assert.DoesNotContain('O', normalized);
        Assert.DoesNotContain('0', normalized);
        Assert.DoesNotContain('I', normalized);
        Assert.DoesNotContain('1', normalized);
    }

    [Fact]
    public void NormalizeCodeAndVerifyCodeHash_HandleSpacesHyphensAndCaseInsensitivity()
    {
        FakeTokenHasher hasher = new();
        string formatted = PasswordResetSupport.GenerateFormattedCode();
        string canonical = PasswordResetSupport.NormalizeCode(formatted);
        string storedHash = hasher.HashToken(canonical);

        string userInput = $"  {formatted.ToLowerInvariant().Replace("-", " - ", StringComparison.Ordinal)}  ";
        string normalizedInput = PasswordResetSupport.NormalizeCode(userInput);

        Assert.True(PasswordResetSupport.VerifyCodeHash(normalizedInput, storedHash, hasher));
        Assert.False(PasswordResetSupport.VerifyCodeHash("WRONGCODE", storedHash, hasher));
        Assert.False(PasswordResetSupport.VerifyCodeHash(normalizedInput, null, hasher));
    }
}
