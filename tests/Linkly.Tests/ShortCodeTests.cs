using Linkly.Core;
using Linkly.Core.ShortCodes;

namespace Linkly.Tests;

public class Base62Tests
{
    [Theory]
    [InlineData(0UL, "0")]
    [InlineData(9UL, "9")]
    [InlineData(10UL, "A")]
    [InlineData(61UL, "z")]
    [InlineData(62UL, "10")]
    [InlineData(3843UL, "zz")]
    [InlineData(ulong.MaxValue, "LygHa16AHYF")]
    public void Encode_produces_expected_digits(ulong value, string expected) =>
        Base62.Encode(value).Should().Be(expected);

    [Theory]
    [InlineData(1UL)]
    [InlineData(123_456_789UL)]
    [InlineData(ulong.MaxValue)]
    [InlineData(ulong.MaxValue / 3)]
    public void Decode_reverses_encode(ulong value) =>
        Base62.Decode(Base62.Encode(value)).Should().Be(value);

    [Theory]
    [InlineData("")]
    [InlineData("ab-c")]
    [InlineData("hé")]
    public void Decode_rejects_non_base62_input(string input) =>
        FluentActions.Invoking(() => Base62.Decode(input)).Should().Throw<FormatException>();

    [Fact]
    public void Decode_rejects_values_larger_than_64_bits() =>
        FluentActions.Invoking(() => Base62.Decode("zzzzzzzzzzzz")).Should().Throw<OverflowException>();

    [Fact]
    public void Pow_matches_repeated_multiplication()
    {
        Base62.Pow(0).Should().Be(1);
        Base62.Pow(7).Should().Be(3_521_614_606_208UL);
        FluentActions.Invoking(() => Base62.Pow(11)).Should().Throw<ArgumentOutOfRangeException>();
    }
}

public class ShortCodeGeneratorTests
{
    private sealed class FixedRandom(params ulong[] values) : IRandomSource
    {
        private int _index;
        public ulong NextUInt64() => values[_index++ % values.Length];
    }

    [Fact]
    public void Codes_have_fixed_length_and_only_base62_characters()
    {
        var generator = new ShortCodeGenerator(new CryptoRandomSource(), new LinkOptions { CodeLength = 7 });

        for (var i = 0; i < 1_000; i++)
        {
            var code = generator.Generate();
            code.Should().HaveLength(7);
            Base62.IsBase62(code).Should().BeTrue();
        }
    }

    [Fact]
    public void Small_values_are_left_padded()
    {
        var generator = new ShortCodeGenerator(new FixedRandom(1), new LinkOptions { CodeLength = 6 });
        generator.Generate().Should().Be("000001");
    }

    [Fact]
    public void Random_value_is_reduced_modulo_the_code_space()
    {
        var space = Base62.Pow(5);
        var generator = new ShortCodeGenerator(new FixedRandom(space + 61), new LinkOptions { CodeLength = 5 });
        generator.Generate().Should().Be("0000z");
    }

    [Fact]
    public void Generated_codes_are_effectively_unique()
    {
        var generator = new ShortCodeGenerator(new CryptoRandomSource(), new LinkOptions { CodeLength = 8 });
        var codes = Enumerable.Range(0, 20_000).Select(_ => generator.Generate()).ToList();
        codes.Distinct().Should().HaveCount(codes.Count);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(11)]
    public void Rejects_unsupported_lengths(int length) =>
        FluentActions.Invoking(() => new ShortCodeGenerator(new CryptoRandomSource(), new LinkOptions { CodeLength = length }))
            .Should().Throw<ArgumentOutOfRangeException>();
}
