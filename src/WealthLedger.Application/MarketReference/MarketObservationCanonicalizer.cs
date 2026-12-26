using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.MarketReference;

internal abstract record NormalizedMarketObservationCommand(
    Guid HouseholdId,
    string OperationCode)
{
    public sealed override string ToString()
        => nameof(NormalizedMarketObservationCommand);
}

internal sealed record NormalizedMarketObservationRecording(
    Guid HouseholdId,
    MarketSeries Series,
    DateOnly EffectiveDate,
    MarketQuote Quote,
    MarketQuoteSource Source)
    : NormalizedMarketObservationCommand(
        HouseholdId,
        MarketObservationOperationCodes.Record);

/// <summary>
/// A replacement when it has a quote and source, a withdrawal when it has
/// neither.
/// </summary>
internal sealed record NormalizedMarketObservationRevision(
    Guid HouseholdId,
    Guid ExpectedCurrentRevisionId,
    MarketQuote? Quote,
    MarketQuoteSource? Source,
    string Reason)
    : NormalizedMarketObservationCommand(
        HouseholdId,
        MarketObservationOperationCodes.Revise);

/// <summary>
/// Validates and normalizes market observation input before any lookup or
/// write.
/// </summary>
internal static class MarketObservationCanonicalizer
{
    internal static NormalizedMarketObservationRecording Normalize(
        RecordMarketObservationCommand command)
        => new(
            command.HouseholdId,
            NormalizeSeries(command.Series),
            command.EffectiveDate,
            NormalizeQuote(command.Quote),
            NormalizeSource(command.Source));

    internal static NormalizedMarketObservationRevision Normalize(
        ReplaceMarketObservationCommand command)
        => new(
            command.HouseholdId,
            command.ExpectedCurrentRevisionId,
            NormalizeQuote(command.Quote),
            NormalizeSource(command.Source),
            NormalizeReason(command.Reason));

    internal static NormalizedMarketObservationRevision Normalize(
        WithdrawMarketObservationCommand command)
        => new(
            command.HouseholdId,
            command.ExpectedCurrentRevisionId,
            Quote: null,
            Source: null,
            NormalizeReason(command.Reason));

    internal static MarketSeries NormalizeSeries(MarketSeriesInput? series)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(series);

            return MarketSeries.Create(
                series.Kind,
                series.AssetId,
                series.ForeignCurrencyCode is null
                    ? null
                    : new CurrencyCode(series.ForeignCurrencyCode));
        }
        catch (ArgumentException exception)
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.SeriesInvalid,
                "A series names a fund or equity asset, a foreign currency, or household physical gold.",
                exception);
        }
    }

    private static MarketQuote NormalizeQuote(MarketQuoteInput? quote)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(quote);

            return MarketQuote.Create(
                quote.Unit,
                new CurrencyCode(quote.CurrencyCode),
                quote.PriceRawE8,
                quote.BidRawE8,
                quote.AskRawE8);
        }
        catch (ArgumentException exception)
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.QuoteInvalid,
                "A quote is one positive price, or for physical gold a positive bid that does not exceed its ask.",
                exception);
        }
    }

    private static MarketQuoteSource NormalizeSource(MarketQuoteSourceInput? source)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(source);

            return MarketQuoteSource.Create(
                source.Code,
                source.Label,
                source.Reference,
                source.ObservedAt);
        }
        catch (ArgumentException exception)
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.SourceInvalid,
                "A source needs an uppercase code of up to 64 characters and a label of up to 120, and its reference is limited to 128.",
                exception);
        }
    }

    private static string NormalizeReason(string? reason)
    {
        if (!MarketObservationText.TryNormalize(
                reason,
                MarketObservationText.MaximumReasonLength,
                out var normalized)
            || normalized is null)
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.ReasonInvalid,
                "A revision reason is required, single-line, and limited to 256 characters.");
        }

        return normalized;
    }
}

/// <summary>
/// The fixed M011 Gate 2 conventions that tie a series to household masters.
/// </summary>
internal static class MarketSeriesConvention
{
    /// <summary>
    /// Returns the only currency that the series accepts, or refuses a series
    /// that the household masters do not support. Inactive assets stay valid
    /// because historical holdings still need dated prices.
    /// </summary>
    internal static CurrencyCode ResolveQuoteCurrency(
        MarketSeries series,
        MarketSeriesReferences references)
    {
        if (references.HouseholdBaseCurrency is not { } baseCurrency)
        {
            throw MarketObservationException.Missing(
                MarketObservationErrorCodes.HouseholdNotFound,
                "The market observation household does not exist.");
        }

        switch (series.Kind)
        {
            case MarketSeriesKind.FundNav:
                return ResolveAssetCurrency(
                    series,
                    references.Asset,
                    AssetType.Fund,
                    AssetUnit.FundUnit);

            case MarketSeriesKind.EquityClose:
                return ResolveAssetCurrency(
                    series,
                    references.Asset,
                    AssetType.Equity,
                    AssetUnit.Share);

            case MarketSeriesKind.FxRate:
                if (series.ForeignCurrency == baseCurrency)
                {
                    throw MarketObservationException.Invalid(
                        MarketObservationErrorCodes.SeriesUnsupported,
                        "The household base currency has no exchange rate series.");
                }

                return references.ForeignCurrencyExists
                    ? baseCurrency
                    : throw SeriesNotFound();

            case MarketSeriesKind.PhysicalGoldBidAsk:
                return baseCurrency;

            default:
                throw new InvalidOperationException(
                    "The market series kind has no quote convention.");
        }
    }

    internal static void EnsureQuoteMatches(
        MarketSeries series,
        MarketSeriesReferences references,
        MarketQuote quote)
    {
        var currency = ResolveQuoteCurrency(series, references);

        if (quote.Unit != series.QuoteUnit || quote.Currency != currency)
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.QuoteInvalid,
                "The quote unit, currency or direction does not match the series convention.");
        }
    }

    private static CurrencyCode ResolveAssetCurrency(
        MarketSeries series,
        MarketAssetReference? asset,
        AssetType expectedType,
        AssetUnit expectedUnit)
    {
        if (asset is null || asset.AssetId != series.AssetId)
        {
            throw SeriesNotFound();
        }

        return asset.Type == expectedType
               && asset.BaseUnit == expectedUnit
               && asset.BaseCurrency is { } currency
            ? currency
            : throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.SeriesUnsupported,
                "The asset type, unit or base currency does not support this series.");
    }

    private static MarketObservationException SeriesNotFound()
        => MarketObservationException.Missing(
            MarketObservationErrorCodes.SeriesNotFound,
            "The market series asset or currency does not exist.");
}
