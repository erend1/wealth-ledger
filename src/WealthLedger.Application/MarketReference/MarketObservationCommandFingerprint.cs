using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Application.MarketReference;

/// <summary>
/// Versioned retry identity of a normalized market observation command.
/// </summary>
internal static class MarketObservationCommandFingerprint
{
    internal const string CurrentAlgorithmCode = "SHA256";
    internal const int CurrentVersion = 1;

    // Version 1 hashes this literal, never CurrentVersion.
    private const int Version1 = 1;

    internal static CommandFingerprint ComputeCurrent(
        NormalizedMarketObservationCommand command)
        => Compute(command, CurrentAlgorithmCode, CurrentVersion);

    internal static CommandFingerprint Compute(
        NormalizedMarketObservationCommand command,
        string algorithmCode,
        int version)
    {
        ArgumentNullException.ThrowIfNull(command);

        return (algorithmCode, version) switch
        {
            (CurrentAlgorithmCode, 1) => ComputeV1(command),

            _ => throw new NotSupportedException(
                $"Market observation fingerprint '{algorithmCode}' version '{version}' is not supported.")
        };
    }

    private static CommandFingerprint ComputeV1(
        NormalizedMarketObservationCommand command)
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", Version1);
            writer.WriteString("operation", command.OperationCode);
            writer.WriteString("householdId", command.HouseholdId.ToString("D"));

            switch (command)
            {
                case NormalizedMarketObservationRecording recording:
                    writer.WriteString(
                        "seriesKind",
                        MarketSeriesCodes.ToCode(recording.Series.Kind));
                    writer.WriteString("assetId", recording.Series.AssetId?.ToString("D"));
                    writer.WriteString(
                        "foreignCurrency",
                        recording.Series.ForeignCurrency?.Value);
                    writer.WriteString(
                        "effectiveDate",
                        recording.EffectiveDate.ToString(
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture));
                    WriteQuote(writer, recording.Quote);
                    WriteSource(writer, recording.Source);
                    break;

                case NormalizedMarketObservationRevision revision:
                    writer.WriteString(
                        "expectedCurrentRevisionId",
                        revision.ExpectedCurrentRevisionId.ToString("D"));
                    writer.WriteString(
                        "action",
                        revision.Quote is null ? "WITHDRAW" : "REPLACE");
                    WriteQuote(writer, revision.Quote);
                    WriteSource(writer, revision.Source);
                    writer.WriteString("reason", revision.Reason);
                    break;

                default:
                    throw new InvalidOperationException(
                        "The market observation command has no fingerprint shape.");
            }

            writer.WriteEndObject();
        }

        return new CommandFingerprint(
            CurrentAlgorithmCode,
            Version1,
            Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan))
                .ToLowerInvariant());
    }

    private static void WriteQuote(Utf8JsonWriter writer, MarketQuote? quote)
    {
        if (quote is null)
        {
            writer.WriteNull("quote");
            return;
        }

        writer.WriteStartObject("quote");
        writer.WriteString("unit", ToUnitCode(quote.Unit));
        writer.WriteString("currency", quote.Currency.Value);
        WriteNullableNumber(writer, "priceE8", quote.Price?.RawE8);
        WriteNullableNumber(writer, "bidE8", quote.Bid?.RawE8);
        WriteNullableNumber(writer, "askE8", quote.Ask?.RawE8);
        writer.WriteString("captureMethod", "MANUAL");
        writer.WriteEndObject();
    }

    private static void WriteSource(Utf8JsonWriter writer, MarketQuoteSource? source)
    {
        if (source is null)
        {
            writer.WriteNull("source");
            return;
        }

        writer.WriteStartObject("source");
        writer.WriteString("code", source.Code);
        writer.WriteString("label", source.Label);
        writer.WriteString("reference", source.Reference);
        writer.WriteString(
            "observedAtUtc",
            source.ObservedAtUtc?.UtcDateTime.ToString(
                "O",
                CultureInfo.InvariantCulture));
        writer.WriteEndObject();
    }

    private static void WriteNullableNumber(
        Utf8JsonWriter writer,
        string propertyName,
        long? value)
    {
        if (value is long number)
        {
            writer.WriteNumber(propertyName, number);
        }
        else
        {
            writer.WriteNull(propertyName);
        }
    }

    private static string ToUnitCode(MarketQuoteUnit unit)
        => unit switch
        {
            MarketQuoteUnit.FundUnit => "FUND_UNIT",
            MarketQuoteUnit.Share => "SHARE",
            MarketQuoteUnit.ForeignCurrencyUnit => "FOREIGN_CURRENCY_UNIT",
            MarketQuoteUnit.FineGram => "FINE_GRAM",
            _ => throw new ArgumentOutOfRangeException(
                nameof(unit),
                unit,
                "Unsupported market quote unit.")
        };
}

/// <summary>
/// Stable series codes for fingerprints and cursors.
/// </summary>
internal static class MarketSeriesCodes
{
    internal static string ToCode(MarketSeriesKind kind)
        => kind switch
        {
            MarketSeriesKind.FundNav => "FUND_NAV",
            MarketSeriesKind.EquityClose => "EQUITY_CLOSE",
            MarketSeriesKind.FxRate => "FX_RATE",
            MarketSeriesKind.PhysicalGoldBidAsk => "PHYSICAL_GOLD_BID_ASK",
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Unsupported market series kind.")
        };

    internal static string ToFilterText(MarketSeries series)
        => $"{ToCode(series.Kind)}:{series.AssetId:D}{series.ForeignCurrency?.Value}";
}
