using System.Security.Cryptography;
using System.Text;
using Linkly.Core.ShortCodes;

namespace Linkly.Core.ApiKeys;

/// <summary>
/// API keys are 128+ bits of randomness, so a single SHA-256 is the right tool: it lets us look the
/// key up by hash, and a slow password hash would add latency without adding security.
/// </summary>
public static class ApiKeyHasher
{
    public const string KeyPrefix = "lk_";

    public static string Hash(string apiKey)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(apiKey));
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    /// <summary>Creates a new random key such as "lk_4Xb...". Shown once, never stored.</summary>
    public static string Generate()
    {
        var random = new CryptoRandomSource();
        var builder = new StringBuilder(KeyPrefix);
        for (var i = 0; i < 3; i++)
        {
            builder.Append(Base62.Encode(random.NextUInt64()).PadLeft(Base62.MaxLength, '0'));
        }

        return builder.ToString();
    }

    public static string DisplayPrefix(string apiKey) => apiKey.Length <= 8 ? apiKey : apiKey[..8];
}
