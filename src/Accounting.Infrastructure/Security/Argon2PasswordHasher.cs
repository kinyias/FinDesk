using System.Security.Cryptography;
using System.Text;
using Accounting.Application.Abstractions;
using Konscious.Security.Cryptography;

namespace Accounting.Infrastructure.Security;

public sealed class Argon2PasswordHasher : IPasswordHasher
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int MemorySizeKb = 19456;
    private const int Iterations = 2;
    private const int Parallelism = 1;

    public string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = ComputeHash(password, salt, MemorySizeKb, Iterations, Parallelism);

        return $"$argon2id$v=19$m={MemorySizeKb},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool VerifyPassword(string password, string storedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        string[] parts = storedHash.Split('$', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || !string.Equals(parts[0], "argon2id", StringComparison.Ordinal))
        {
            return false;
        }

        if (!TryParseParameters(parts[2], out int memorySize, out int iterations, out int parallelism))
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(parts[3]);
            byte[] expectedHash = Convert.FromBase64String(parts[4]);
            byte[] actualHash = ComputeHash(password, salt, memorySize, iterations, parallelism, expectedHash.Length);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] ComputeHash(
        string password,
        byte[] salt,
        int memorySizeKb,
        int iterations,
        int parallelism,
        int hashSize = HashSize)
    {
        using Argon2id argon2 = new(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memorySizeKb,
            Iterations = iterations,
            DegreeOfParallelism = parallelism
        };

        return argon2.GetBytes(hashSize);
    }

    private static bool TryParseParameters(string paramSection, out int memorySize, out int iterations, out int parallelism)
    {
        memorySize = 0;
        iterations = 0;
        parallelism = 0;

        string[] pairs = paramSection.Split(',');
        foreach (string pair in pairs)
        {
            string[] kv = pair.Split('=');
            if (kv.Length != 2 || !int.TryParse(kv[1], out int parsed))
            {
                return false;
            }

            switch (kv[0])
            {
                case "m":
                    memorySize = parsed;
                    break;
                case "t":
                    iterations = parsed;
                    break;
                case "p":
                    parallelism = parsed;
                    break;
                default:
                    return false;
            }
        }

        return memorySize > 0 && iterations > 0 && parallelism > 0;
    }
}
