using System.Globalization;

namespace WealthLedger.UI.Presentation;

/// <summary>
/// Reads typed decimal text into the scaled integer the ledger stores. It is
/// the only place a form turns decimal text into a number.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="decimal"/> parsing rounds beyond about 28 significant digits, so
/// a precision check on the parsed value can approve a number the user never
/// typed. Here the digits are checked and scaled as text, and no intermediate
/// value exists that could round.
/// </para>
/// <para>
/// A comma or a point separates the fraction. Grouping, both separators
/// together, exponents and inner spaces are refused. Trailing fractional zeros
/// carry no value and are ignored, whatever their number.
/// </para>
/// </remarks>
internal static class ExactDecimalInput
{
    /// <summary>Quantities, unit prices and rates are stored as raw E8.</summary>
    internal const int RawE8FractionDigits = 8;

    /// <summary>Per-mille fineness with three digits is whole ppm.</summary>
    internal const int PerMilleFractionDigits = 3;

    /// <summary>
    /// Parses <paramref name="value"/> into an integer scaled by
    /// <paramref name="fractionDigits"/> decimal digits.
    /// </summary>
    /// <param name="allowSign">
    /// Accepts one leading <c>+</c> or <c>-</c>. The caller still applies its
    /// own rule for negative values and zero.
    /// </param>
    /// <returns>
    /// <see langword="false"/> for malformed text, for a nonzero digit beyond
    /// <paramref name="fractionDigits"/>, for a value outside the signed 64-bit
    /// range, and for a scale the ledger does not support.
    /// </returns>
    internal static bool TryParseScaled(
        string? value,
        int fractionDigits,
        bool allowSign,
        out long scaled)
    {
        scaled = 0;

        if (!FixedPointText.IsSupportedScale(fractionDigits))
        {
            return false;
        }

        // .NET number parsing ignores trailing NUL characters. Doing the same
        // keeps a retry of an already accepted form on the same fingerprint.
        var digits = value.AsSpan().Trim().TrimEnd('\0');
        var isNegative = false;

        if (digits is ['+' or '-', ..])
        {
            if (!allowSign)
            {
                return false;
            }

            isNegative = digits[0] == '-';
            digits = digits[1..];
        }

        var separator = digits.IndexOfAny('.', ',');
        var integer = separator < 0 ? digits : digits[..separator];
        var fraction = separator < 0 ? [] : digits[(separator + 1)..];

        // Anything but a digit is refused here, a second separator included.
        if ((integer.IsEmpty && fraction.IsEmpty)
            || integer.ContainsAnyExceptInRange('0', '9')
            || fraction.ContainsAnyExceptInRange('0', '9'))
        {
            return false;
        }

        fraction = fraction.TrimEnd('0');

        if (fraction.Length > fractionDigits)
        {
            return false;
        }

        // The sign is parsed with the digits because the magnitude of
        // long.MinValue does not fit in a long.
        var text = string.Concat(
            isNegative ? "-0" : "0",
            integer,
            fraction,
            new string('0', fractionDigits - fraction.Length));

        return long.TryParse(
            text,
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out scaled);
    }

    /// <summary>
    /// Parses a signed quantity, unit price or rate into raw E8.
    /// </summary>
    internal static bool TryParseRawE8(string? value, out long rawE8)
        => TryParseScaled(
            value,
            RawE8FractionDigits,
            allowSign: true,
            out rawE8);
}
