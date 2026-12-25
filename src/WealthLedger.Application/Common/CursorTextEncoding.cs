using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace WealthLedger.Application.Common;

/// <summary>
/// The text layer every cursor codec shares: unpadded Base64Url over strict
/// UTF-8. Payloads, versions, limits and error codes belong to each codec, so
/// a failure is reported and never thrown as a family error.
/// </summary>
internal static class CursorTextEncoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    internal static string Encode(byte[] utf8Payload)
        => Convert.ToBase64String(utf8Payload)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    internal static bool TryDecode(
        string cursor,
        int maximumEncodedLength,
        int maximumDecodedLength,
        [NotNullWhen(true)] out string? payload)
    {
        payload = null;

        if (cursor.Length == 0
            || cursor.Length > maximumEncodedLength
            || cursor.Length % 4 == 1
            || !cursor.All(IsBase64UrlCharacter))
        {
            return false;
        }

        var base64 = cursor
            .Replace('-', '+')
            .Replace('_', '/')
            .PadRight((cursor.Length + 3) / 4 * 4, '=');

        try
        {
            var bytes = Convert.FromBase64String(base64);

            if (bytes.Length > maximumDecodedLength)
            {
                return false;
            }

            payload = StrictUtf8.GetString(bytes);
            return true;
        }
        catch (Exception exception)
            when (exception is FormatException or DecoderFallbackException)
        {
            return false;
        }
    }

    private static bool IsBase64UrlCharacter(char value)
        => value is >= 'A' and <= 'Z'
            or >= 'a' and <= 'z'
            or >= '0' and <= '9'
            or '-'
            or '_';
}
