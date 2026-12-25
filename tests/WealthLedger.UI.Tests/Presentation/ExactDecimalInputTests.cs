using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Tests.Presentation;

public sealed class ExactDecimalInputTests
{
    [Theory]
    // No minor digits.
    [InlineData("1500", 0, 1_500L)]
    [InlineData("1500.000", 0, 1_500L)]
    [InlineData("1500,", 0, 1_500L)]
    [InlineData(".0", 0, 0L)]
    [InlineData("1500.5", 0, null)]
    [InlineData("9223372036854775807", 0, long.MaxValue)]
    [InlineData("9223372036854775808", 0, null)]
    [InlineData("-9223372036854775808", 0, long.MinValue)]
    [InlineData("-9223372036854775809", 0, null)]
    // Two minor digits.
    [InlineData("0.01", 2, 1L)]
    [InlineData("1500,50", 2, 150_050L)]
    [InlineData("1500.5000", 2, 150_050L)]
    [InlineData("1500,501", 2, null)]
    [InlineData("0.009", 2, null)]
    [InlineData("92233720368547758.07", 2, long.MaxValue)]
    [InlineData("92233720368547758.08", 2, null)]
    // Per-mille fineness into ppm.
    [InlineData("916,123", 3, 916_123L)]
    [InlineData("999.9000", 3, 999_900L)]
    [InlineData("0.001", 3, 1L)]
    [InlineData("916.1234", 3, null)]
    // Eight digits: E8 values and eight-digit currencies.
    [InlineData("0.00000001", 8, 1L)]
    [InlineData("1,23456789", 8, 123_456_789L)]
    [InlineData("1.0000000000", 8, 100_000_000L)]
    [InlineData("0.000000001", 8, null)]
    [InlineData("1.234567891", 8, null)]
    [InlineData("92233720368.54775807", 8, long.MaxValue)]
    [InlineData("92233720368.54775808", 8, null)]
    [InlineData("-92233720368.54775808", 8, long.MinValue)]
    [InlineData("-92233720368.54775809", 8, null)]
    // Signs and bare separators.
    [InlineData("+1.5", 2, 150L)]
    [InlineData("-1.5", 2, -150L)]
    [InlineData("-0.00", 2, 0L)]
    [InlineData("-.5", 2, -50L)]
    [InlineData("5.", 2, 500L)]
    [InlineData(" 5\t", 2, 500L)]
    [InlineData("5\0", 2, 500L)]
    public void TryParseScaled_IsExactOrRefuses(
        string value,
        int fractionDigits,
        long? expected)
        => AssertParses(value, fractionDigits, expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\0")]
    [InlineData(".")]
    [InlineData(",")]
    [InlineData("-")]
    [InlineData("-.")]
    [InlineData("+-1")]
    [InlineData("1-")]
    [InlineData("(1)")]
    [InlineData("1.234,5")]
    [InlineData("1,234.5")]
    [InlineData("1.234.567")]
    [InlineData("1,234,567")]
    [InlineData("1 000")]
    [InlineData("- 1")]
    [InlineData("1e3")]
    [InlineData("1E-3")]
    [InlineData("0x10")]
    [InlineData("1₺")]
    [InlineData("\u22121")]
    [InlineData("\uFF11")]
    [InlineData("\u0661")]
    [InlineData("NaN")]
    public void TryParseScaled_RefusesMalformedText(string? value)
        => AssertParses(value, 2, null);

    /// <summary>
    /// 28 to 40 significant digits is the range where decimal parsing starts
    /// to round, so each length is refused for one far nonzero digit and
    /// accepted when the same digits are zeros.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    public void TryParseScaled_NeverRoundsLongInput(int fractionDigits)
    {
        long one = 1;

        for (var digit = 0; digit < fractionDigits; digit++)
        {
            one *= 10;
        }

        for (var length = 28; length <= 40; length++)
        {
            var zeros = new string('0', length - 2);

            AssertParses("0." + new string('9', length), fractionDigits, null);
            AssertParses("1." + zeros + "1", fractionDigits, null);
            AssertParses("0." + zeros + "1", fractionDigits, null);
            AssertParses("1." + zeros + "0", fractionDigits, one);
            AssertParses(zeros + "1", fractionDigits, one);
            AssertParses(new string('9', length), fractionDigits, null);
            AssertParses("1" + zeros + "0", fractionDigits, null);
        }
    }

    [Theory]
    [InlineData("1", 100L)]
    [InlineData("0", 0L)]
    [InlineData("+1", null)]
    [InlineData("-1", null)]
    [InlineData("-0", null)]
    public void TryParseScaled_CanRefuseSigns(string value, long? expected)
    {
        var parsed = ExactDecimalInput.TryParseScaled(
            value,
            fractionDigits: 2,
            allowSign: false,
            out var scaled);

        Assert.Equal(expected is not null, parsed);
        Assert.Equal(expected ?? 0, scaled);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(9)]
    public void TryParseScaled_RefusesAnUnsupportedScale(int fractionDigits)
        => AssertParses("1", fractionDigits, null);

    [Theory]
    [InlineData("34,12345678", 3_412_345_678L)]
    [InlineData("-1.5", -150_000_000L)]
    [InlineData("34.123456789", null)]
    public void TryParseRawE8_UsesEightDigits(string value, long? expected)
    {
        var parsed = ExactDecimalInput.TryParseRawE8(value, out var rawE8);

        Assert.Equal(expected is not null, parsed);
        Assert.Equal(expected ?? 0, rawE8);
    }

    private static void AssertParses(
        string? value,
        int fractionDigits,
        long? expected)
    {
        var parsed = ExactDecimalInput.TryParseScaled(
            value,
            fractionDigits,
            allowSign: true,
            out var scaled);

        Assert.True(
            parsed == (expected is not null) && scaled == (expected ?? 0),
            $"'{value}' at scale {fractionDigits}: expected "
            + $"{expected?.ToString() ?? "refusal"}, got "
            + $"{(parsed ? scaled.ToString() : "refusal")}.");
    }
}
