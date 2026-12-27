using System.Text.Json;
using System.Text.Json.Serialization;

namespace WealthLedger.Api.Contracts;

/// <summary>
/// Names one series: an asset for FUND_NAV and EQUITY_CLOSE, a foreign
/// currency for FX_RATE, and neither for PHYSICAL_GOLD_BID_ASK.
/// </summary>
public sealed record MarketSeriesContract(
    string KindCode,
    Guid? AssetId = null,
    string? ForeignCurrencyCode = null);

/// <summary>
/// One quote in raw E8 units of its currency. A gold quote has a bid and an
/// ask; every other quote has a price.
/// </summary>
/// <remarks>
/// An FX price is the household base currency amount for one unit of the
/// foreign currency.
/// </remarks>
public sealed record MarketQuoteContract(
    string UnitCode,
    string CurrencyCode,
    long? PriceRawE8 = null,
    long? BidRawE8 = null,
    long? AskRawE8 = null)
{
    // Quotes stay out of logs and diagnostics.
    public override string ToString() => nameof(MarketQuoteContract);
}

/// <summary>
/// Operator-attributed provenance. The instant is optional and must state its
/// UTC offset.
/// </summary>
public sealed record MarketQuoteSourceRequest(
    string Code,
    string Label,
    string? Reference = null,
    [property: JsonConverter(typeof(ExplicitOffsetInstantConverter))]
    DateTimeOffset? ObservedAt = null)
{
    public override string ToString() => nameof(MarketQuoteSourceRequest);
}

public sealed record RecordMarketObservationRequest(
    MarketSeriesContract Series,
    DateOnly EffectiveDate,
    MarketQuoteContract Quote,
    MarketQuoteSourceRequest Source)
{
    public override string ToString() => nameof(RecordMarketObservationRequest);
}

/// <summary>
/// Follows the revision named by the route. A REPLACEMENT carries a quote and
/// a source; a WITHDRAWAL carries neither.
/// </summary>
public sealed record ReviseMarketObservationRequest(
    string RevisionKindCode,
    string Reason,
    MarketQuoteContract? Quote = null,
    MarketQuoteSourceRequest? Source = null)
{
    public override string ToString() => nameof(ReviseMarketObservationRequest);
}

/// <summary>
/// The revision that the command created. A retry returns its original one,
/// also after later revisions.
/// </summary>
public sealed record MarketObservationCommandResponse(
    Guid ObservationId,
    string ObservationLocation);

public sealed record MarketQuoteSourceResponse(
    string Code,
    string Label,
    string? Reference,
    DateTimeOffset? ObservedAtUtc)
{
    public override string ToString() => nameof(MarketQuoteSourceResponse);
}

/// <summary>
/// One immutable revision and its neighbors in the date's revision chain. A
/// withdrawal has no quote, source or capture method.
/// </summary>
public sealed record MarketObservationResponse(
    Guid ObservationId,
    Guid HouseholdId,
    MarketSeriesContract Series,
    DateOnly EffectiveDate,
    string RevisionKindCode,
    bool IsCurrent,
    Guid? PredecessorId,
    Guid? SuccessorId,
    string? Reason,
    MarketQuoteContract? Quote,
    MarketQuoteSourceResponse? Source,
    string? CaptureMethodCode,
    DateTimeOffset RecordedAtUtc)
{
    public override string ToString() => nameof(MarketObservationResponse);
}

/// <summary>
/// Refuses an instant without an offset, which would otherwise be read in the
/// host's own time zone.
/// </summary>
internal sealed class ExplicitOffsetInstantConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String
           && HasOffset(reader.GetString()!)
           && reader.TryGetDateTimeOffset(out var instant)
            ? instant
            : throw new JsonException();

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options)
        => writer.WriteStringValue(value);

    private static bool HasOffset(string text)
        => text.EndsWith('Z')
           || (text.Length > 6 && text[^6] is '+' or '-' && text[^3] == ':');
}
