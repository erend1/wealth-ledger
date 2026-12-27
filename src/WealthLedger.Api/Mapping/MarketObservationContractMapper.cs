using WealthLedger.Api.Contracts;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Api.Mapping;

internal static class MarketObservationContractMapper
{
    internal static readonly IReadOnlyDictionary<string, MarketSeriesKind> SeriesKindCodes =
        Enum.GetValues<MarketSeriesKind>()
            .ToDictionary(ToCode, StringComparer.Ordinal);

    internal static readonly IReadOnlyDictionary<string, MarketQuoteUnit> QuoteUnitCodes =
        Enum.GetValues<MarketQuoteUnit>()
            .ToDictionary(ToCode, StringComparer.Ordinal);

    internal static string ObservationLocation(Guid householdId, Guid observationId)
        => $"/api/households/{householdId}/market-observations/{observationId}";

    /// <summary>
    /// Returns null when the request names an unsupported code.
    /// </summary>
    internal static RecordMarketObservationCommand? ToCommand(
        this RecordMarketObservationRequest request,
        Guid householdId)
        => SeriesKindCodes.TryGetValue(request.Series.KindCode, out var kind)
           && request.Quote.ToInput() is { } quote
            ? new RecordMarketObservationCommand(
                householdId,
                new MarketSeriesInput(
                    kind,
                    request.Series.AssetId,
                    request.Series.ForeignCurrencyCode),
                request.EffectiveDate,
                quote,
                request.Source.ToInput())
            : null;

    internal static MarketQuoteInput? ToInput(this MarketQuoteContract quote)
        => QuoteUnitCodes.TryGetValue(quote.UnitCode, out var unit)
            ? new MarketQuoteInput(
                unit,
                quote.CurrencyCode,
                quote.PriceRawE8,
                quote.BidRawE8,
                quote.AskRawE8)
            : null;

    internal static MarketQuoteSourceInput ToInput(this MarketQuoteSourceRequest source)
        => new(source.Code, source.Label, source.Reference, source.ObservedAt);

    internal static MarketObservationResponse ToResponse(
        this MarketObservationRevision revision)
    {
        var observation = revision.Observation;

        return new MarketObservationResponse(
            observation.Id,
            observation.HouseholdId,
            observation.Series.ToContract(),
            observation.EffectiveDate,
            ToCode(observation.RevisionKind),
            revision.IsCurrent,
            observation.PredecessorId,
            revision.SuccessorId,
            observation.Reason,
            observation.Quote?.ToContract(),
            observation.Source?.ToResponse(),
            observation.CaptureMethod is { } method ? ToCode(method) : null,
            observation.RecordedAtUtc);
    }

    internal static MarketSeriesContract ToContract(this MarketSeries series)
        => new(
            ToCode(series.Kind),
            series.AssetId,
            series.ForeignCurrency?.Value);

    internal static MarketQuoteContract ToContract(this MarketQuote quote)
        => new(
            ToCode(quote.Unit),
            quote.Currency.Value,
            quote.Price?.RawE8,
            quote.Bid?.RawE8,
            quote.Ask?.RawE8);

    internal static MarketQuoteSourceResponse ToResponse(this MarketQuoteSource source)
        => new(
            source.Code,
            source.Label,
            source.Reference,
            source.ObservedAtUtc);

    internal static string ToCode(MarketRevisionKind value)
        => value switch
        {
            MarketRevisionKind.Initial => "INITIAL",
            MarketRevisionKind.Replacement => "REPLACEMENT",
            MarketRevisionKind.Withdrawal => "WITHDRAWAL",
            _ => throw Unsupported(value)
        };

    private static string ToCode(MarketSeriesKind value)
        => value switch
        {
            MarketSeriesKind.FundNav => "FUND_NAV",
            MarketSeriesKind.EquityClose => "EQUITY_CLOSE",
            MarketSeriesKind.FxRate => "FX_RATE",
            MarketSeriesKind.PhysicalGoldBidAsk => "PHYSICAL_GOLD_BID_ASK",
            _ => throw Unsupported(value)
        };

    private static string ToCode(MarketQuoteUnit value)
        => value switch
        {
            MarketQuoteUnit.FundUnit => "FUND_UNIT",
            MarketQuoteUnit.Share => "SHARE",
            MarketQuoteUnit.ForeignCurrencyUnit => "FOREIGN_CURRENCY_UNIT",
            MarketQuoteUnit.FineGram => "FINE_GRAM",
            _ => throw Unsupported(value)
        };

    private static string ToCode(MarketCaptureMethod value)
        => value switch
        {
            MarketCaptureMethod.Manual => "MANUAL",
            _ => throw Unsupported(value)
        };

    private static ArgumentOutOfRangeException Unsupported<T>(T value)
        => new(
            nameof(value),
            value,
            "The value has no stable API code.");
}
