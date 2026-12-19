using System.Security.Cryptography;

namespace Linkly.Core.ShortCodes;

public interface IShortCodeGenerator
{
    string Generate();
}

/// <summary>Source of random 64-bit values. Abstracted so tests can force collisions.</summary>
public interface IRandomSource
{
    ulong NextUInt64();
}

public sealed class CryptoRandomSource : IRandomSource
{
    public ulong NextUInt64()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return BitConverter.ToUInt64(bytes);
    }
}

/// <summary>
/// Generates fixed-length base62 codes from a random 64-bit value.
/// The value is reduced modulo 62^length; with length 7 that is ~3.5 trillion codes and the
/// modulo bias is below one part in five million, which is irrelevant for short links.
/// Uniqueness is not assumed: the caller retries on a collision.
/// </summary>
public sealed class ShortCodeGenerator : IShortCodeGenerator
{
    public const int MinLength = 4;
    public const int MaxLength = 10;

    private readonly IRandomSource _random;
    private readonly int _length;
    private readonly ulong _space;

    public ShortCodeGenerator(IRandomSource random, LinkOptions options)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(options);
        if (options.CodeLength is < MinLength or > MaxLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), $"CodeLength must be between {MinLength} and {MaxLength}.");
        }

        _random = random;
        _length = options.CodeLength;
        _space = Base62.Pow(_length);
    }

    public string Generate()
    {
        var value = _random.NextUInt64() % _space;
        return Base62.Encode(value).PadLeft(_length, Base62.Alphabet[0]);
    }
}
