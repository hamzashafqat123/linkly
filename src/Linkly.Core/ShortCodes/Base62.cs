namespace Linkly.Core.ShortCodes;

/// <summary>Base62 encoding of unsigned 64-bit integers using [0-9A-Za-z].</summary>
public static class Base62
{
    public const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>ulong.MaxValue needs 11 base62 digits.</summary>
    public const int MaxLength = 11;

    public static string Encode(ulong value)
    {
        if (value == 0)
        {
            return "0";
        }

        Span<char> buffer = stackalloc char[MaxLength];
        var position = buffer.Length;
        while (value > 0)
        {
            buffer[--position] = Alphabet[(int)(value % 62)];
            value /= 62;
        }

        return new string(buffer[position..]);
    }

    /// <exception cref="FormatException">The input is empty or contains a non-base62 character.</exception>
    /// <exception cref="OverflowException">The input does not fit in 64 bits.</exception>
    public static ulong Decode(string encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        if (encoded.Length == 0)
        {
            throw new FormatException("Value is empty.");
        }

        ulong result = 0;
        foreach (var c in encoded)
        {
            var digit = DigitOf(c);
            if (digit < 0)
            {
                throw new FormatException($"'{c}' is not a base62 character.");
            }

            result = checked((result * 62) + (ulong)digit);
        }

        return result;
    }

    public static bool IsBase62(string value) => value.Length > 0 && value.All(c => DigitOf(c) >= 0);

    /// <summary>62^exponent, for exponent 0..10 (62^11 overflows ulong).</summary>
    public static ulong Pow(int exponent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(exponent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(exponent, MaxLength - 1);
        ulong result = 1;
        for (var i = 0; i < exponent; i++)
        {
            result *= 62;
        }

        return result;
    }

    private static int DigitOf(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'Z' => c - 'A' + 10,
        >= 'a' and <= 'z' => c - 'a' + 36,
        _ => -1,
    };
}
