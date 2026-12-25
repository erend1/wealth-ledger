using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using WealthLedger.Application.Common;
using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Application.MarketReference;

/// <summary>
/// Opaque, versioned history cursor bound to one household and one series.
/// </summary>
internal static class MarketObservationCursorCodec
{
    private const int CursorVersion = 1;
    private const string Resource = "MARKET_OBSERVATION_HISTORY";
    private const int MaximumEncodedLength = 512;
    private const int MaximumDecodedLength = 384;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static string Encode(
        Guid householdId,
        MarketSeries series,
        MarketObservationCursorKey key)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(key);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(
            new CursorPayload(
                CursorVersion,
                Resource,
                householdId.ToString("D"),
                MarketSeriesCodes.ToFilterText(series),
                key.EffectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                key.RecordedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                key.ObservationId.ToString("D")),
            SerializerOptions);

        if (bytes.Length > MaximumDecodedLength)
        {
            throw new InvalidOperationException(
                "The market observation cursor payload exceeded its fixed bound.");
        }

        return CursorTextEncoding.Encode(bytes);
    }

    internal static MarketObservationCursorKey? Decode(
        string? cursor,
        Guid expectedHouseholdId,
        MarketSeries expectedSeries)
    {
        if (cursor is null)
        {
            return null;
        }

        var payload = ReadPayload(cursor);

        if (payload.Version != CursorVersion
            || !string.Equals(payload.Resource, Resource, StringComparison.Ordinal)
            || !string.Equals(
                payload.HouseholdId,
                expectedHouseholdId.ToString("D"),
                StringComparison.Ordinal)
            || !string.Equals(
                payload.Series,
                MarketSeriesCodes.ToFilterText(expectedSeries),
                StringComparison.Ordinal))
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.CursorScopeMismatch,
                "The market observation cursor does not belong to this household and series.");
        }

        if (!DateOnly.TryParseExact(
                payload.EffectiveDate,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var effectiveDate)
            || !DateTimeOffset.TryParseExact(
                payload.RecordedAtUtc,
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var recordedAtUtc)
            || recordedAtUtc.Offset != TimeSpan.Zero
            || !Guid.TryParseExact(
                payload.ObservationId,
                "D",
                out var observationId)
            || observationId == Guid.Empty)
        {
            throw InvalidCursor();
        }

        return new MarketObservationCursorKey(
            effectiveDate,
            recordedAtUtc,
            observationId);
    }

    private static CursorPayload ReadPayload(string cursor)
    {
        if (!CursorTextEncoding.TryDecode(
                cursor,
                MaximumEncodedLength,
                MaximumDecodedLength,
                out var json))
        {
            throw InvalidCursor();
        }

        try
        {
            return JsonSerializer.Deserialize<CursorPayload>(
                       json,
                       SerializerOptions)
                   ?? throw InvalidCursor();
        }
        catch (JsonException)
        {
            throw InvalidCursor();
        }
    }

    private static MarketObservationException InvalidCursor()
        => MarketObservationException.Invalid(
            MarketObservationErrorCodes.CursorInvalid,
            "The market observation cursor is malformed or unsupported.");

    private sealed record CursorPayload(
        [property: JsonPropertyName("v")] int Version,
        [property: JsonPropertyName("r")] string Resource,
        [property: JsonPropertyName("h")] string HouseholdId,
        [property: JsonPropertyName("s")] string Series,
        [property: JsonPropertyName("d")] string EffectiveDate,
        [property: JsonPropertyName("c")] string RecordedAtUtc,
        [property: JsonPropertyName("i")] string ObservationId);
}
