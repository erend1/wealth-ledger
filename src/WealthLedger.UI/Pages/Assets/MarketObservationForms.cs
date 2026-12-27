using System.Globalization;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;
using WealthLedger.UI.Pages.Reconcile;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// The quote and provenance that recording and replacing share.
/// </summary>
public class QuoteForm
{
    /// <summary>The one price of every series except physical gold.</summary>
    public string? Price { get; set; }

    public string? Bid { get; set; }

    public string? Ask { get; set; }

    public string? SourceCode { get; set; }

    public string? SourceLabel { get; set; }

    public string? SourceReference { get; set; }

    /// <summary>A zoneless control value in the display time zone.</summary>
    public string? SourceObservedAt { get; set; }

    public string? IdempotencyKey { get; set; }
}

public sealed class NewObservationForm : QuoteForm
{
    public string? Series { get; set; }

    public string? EffectiveDate { get; set; }

    /// <summary>
    /// The withdrawal this record completes. It only drives navigation and is
    /// never part of the command.
    /// </summary>
    public string? Corrects { get; set; }
}

public sealed class ReplaceObservationForm : QuoteForm
{
    public string? Reason { get; set; }
}

public sealed class WithdrawObservationForm
{
    /// <summary>Continues a correction with a new record.</summary>
    public const string RecordNext = "record";

    public string? Reason { get; set; }

    /// <summary>
    /// Where to go after the withdrawal. It is not part of the command, so it
    /// does not affect a retry.
    /// </summary>
    public string? Next { get; set; }

    public string? IdempotencyKey { get; set; }
}

/// <summary>
/// Everything the shared quote and source fields need to render.
/// </summary>
public sealed record QuoteFields(
    string Prefix,
    QuoteForm Form,
    MarketSeriesKind Kind,
    string QuoteBasis);

public sealed record MarketObservationFormError(string Field, string ResourceKey);

/// <summary>
/// Maps the observation forms onto explicit commands.
/// </summary>
/// <remarks>
/// The checks here only give each field its own message. The use cases still
/// validate every rule, and own the clock and current-revision checks, so an
/// identical retry is answered from its receipt.
/// </remarks>
public static class MarketObservationFormMapper
{
    private static readonly string[] SourceInstantFormats =
        ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"];

    public static bool TryMapRecord(
        NewObservationForm form,
        Guid householdId,
        MarketSeriesSelection series,
        string quoteCurrencyCode,
        DateOnly today,
        DateTimeOffset nowUtc,
        TimeZoneInfo sourceZone,
        out RecordMarketObservationCommand? command,
        out string? idempotencyKey,
        out IReadOnlyList<MarketObservationFormError> errors)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(series);

        var found = new List<MarketObservationFormError>();
        var effectiveDate = ParseEffectiveDate(form.EffectiveDate, today, found);
        var quote = ParseQuote(form, series.Series.QuoteUnit, quoteCurrencyCode, found);
        var source = ParseSource(form, nowUtc, sourceZone, found);

        errors = found;

        if (!TryParseKey(form.IdempotencyKey, found, out idempotencyKey))
        {
            command = null;
            return false;
        }

        command = new RecordMarketObservationCommand(
            householdId,
            series.ToInput(),
            effectiveDate!.Value,
            quote!,
            source!);
        return true;
    }

    public static bool TryMapReplace(
        ReplaceObservationForm form,
        Guid householdId,
        Guid expectedRevisionId,
        MarketQuoteUnit quoteUnit,
        string quoteCurrencyCode,
        DateTimeOffset nowUtc,
        TimeZoneInfo sourceZone,
        out ReplaceMarketObservationCommand? command,
        out string? idempotencyKey,
        out IReadOnlyList<MarketObservationFormError> errors)
    {
        ArgumentNullException.ThrowIfNull(form);

        var found = new List<MarketObservationFormError>();
        var quote = ParseQuote(form, quoteUnit, quoteCurrencyCode, found);
        var source = ParseSource(form, nowUtc, sourceZone, found);
        var reason = ParseReason(form.Reason, found);

        errors = found;

        if (!TryParseKey(form.IdempotencyKey, found, out idempotencyKey))
        {
            command = null;
            return false;
        }

        command = new ReplaceMarketObservationCommand(
            householdId,
            expectedRevisionId,
            quote!,
            source!,
            reason!);
        return true;
    }

    public static bool TryMapWithdraw(
        WithdrawObservationForm form,
        Guid householdId,
        Guid expectedRevisionId,
        out WithdrawMarketObservationCommand? command,
        out string? idempotencyKey,
        out IReadOnlyList<MarketObservationFormError> errors)
    {
        ArgumentNullException.ThrowIfNull(form);

        var found = new List<MarketObservationFormError>();
        var reason = ParseReason(form.Reason, found);

        errors = found;

        if (!TryParseKey(form.IdempotencyKey, found, out idempotencyKey))
        {
            command = null;
            return false;
        }

        command = new WithdrawMarketObservationCommand(
            householdId,
            expectedRevisionId,
            reason!);
        return true;
    }

    /// <summary>
    /// Reads a page or query date in the exact form a date control submits.
    /// </summary>
    internal static bool TryParseDate(string? value, out DateOnly date)
        => DateOnly.TryParseExact(
            value?.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);

    /// <summary>
    /// Adds the retry-key error last and reports whether the form is valid.
    /// </summary>
    private static bool TryParseKey(
        string? value,
        List<MarketObservationFormError> errors,
        out string? idempotencyKey)
    {
        if (!EvidenceFormMapper.TryParseIdempotencyKey(value, out var key))
        {
            errors.Add(new MarketObservationFormError(
                string.Empty,
                "Evidence_Error_FormExpired"));
        }

        idempotencyKey = errors.Count == 0 ? key : null;
        return errors.Count == 0;
    }

    private static DateOnly? ParseEffectiveDate(
        string? value,
        DateOnly today,
        List<MarketObservationFormError> errors)
    {
        if (!TryParseDate(value, out var date))
        {
            errors.Add(new MarketObservationFormError(
                nameof(NewObservationForm.EffectiveDate),
                "Assets_Validation_Date"));
            return null;
        }

        if (date > today)
        {
            errors.Add(new MarketObservationFormError(
                nameof(NewObservationForm.EffectiveDate),
                MarketReferenceErrorText.ResourceKey(
                    MarketObservationErrorCodes.EffectiveDateInFuture)));
            return null;
        }

        return date;
    }

    private static MarketQuoteInput? ParseQuote(
        QuoteForm form,
        MarketQuoteUnit unit,
        string currencyCode,
        List<MarketObservationFormError> errors)
    {
        if (unit != MarketQuoteUnit.FineGram)
        {
            var price = ParsePrice(form.Price, nameof(form.Price), errors);

            return new MarketQuoteInput(unit, currencyCode, PriceRawE8: price);
        }

        var bid = ParsePrice(form.Bid, nameof(form.Bid), errors);
        var ask = ParsePrice(form.Ask, nameof(form.Ask), errors);

        if (bid > ask)
        {
            errors.Add(new MarketObservationFormError(
                nameof(form.Ask),
                "MarketObservation_Validation_BidAboveAsk"));
        }

        return new MarketQuoteInput(unit, currencyCode, BidRawE8: bid, AskRawE8: ask);
    }

    private static long? ParsePrice(
        string? value,
        string field,
        List<MarketObservationFormError> errors)
    {
        if (ExactDecimalInput.TryParseRawE8(value, out var rawE8) && rawE8 > 0)
        {
            return rawE8;
        }

        errors.Add(new MarketObservationFormError(
            field,
            "MarketObservation_Validation_Price"));
        return null;
    }

    private static MarketQuoteSourceInput ParseSource(
        QuoteForm form,
        DateTimeOffset nowUtc,
        TimeZoneInfo sourceZone,
        List<MarketObservationFormError> errors)
    {
        var code = form.SourceCode?.Trim() ?? string.Empty;

        // The case is never changed: Turkish casing would not give the ASCII
        // letters that a stable code needs.
        if (code.Length is 0 or > MarketQuoteSource.MaximumCodeLength
            || !code.All(character => character is >= 'A' and <= 'Z'
                or >= '0' and <= '9'
                or '-'
                or '_'))
        {
            errors.Add(new MarketObservationFormError(
                nameof(form.SourceCode),
                "MarketObservation_Validation_SourceCode"));
        }

        if (!MarketObservationText.TryNormalize(
                form.SourceLabel,
                MarketQuoteSource.MaximumLabelLength,
                out var label)
            || label is null)
        {
            errors.Add(new MarketObservationFormError(
                nameof(form.SourceLabel),
                "MarketObservation_Validation_SourceLabel"));
        }

        if (!MarketObservationText.TryNormalize(
                form.SourceReference,
                MarketQuoteSource.MaximumReferenceLength,
                out var reference))
        {
            errors.Add(new MarketObservationFormError(
                nameof(form.SourceReference),
                "MarketObservation_Validation_SourceReference"));
        }

        var observedAt = ParseSourceInstant(form.SourceObservedAt, nowUtc, sourceZone, errors);

        return new MarketQuoteSourceInput(code, label ?? string.Empty, reference, observedAt);
    }

    /// <summary>
    /// Reads the zoneless control value in the display time zone. A local time
    /// that a clock change skipped or repeated is refused instead of guessed.
    /// </summary>
    private static DateTimeOffset? ParseSourceInstant(
        string? value,
        DateTimeOffset nowUtc,
        TimeZoneInfo sourceZone,
        List<MarketObservationFormError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!DateTime.TryParseExact(
                value.Trim(),
                SourceInstantFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var local)
            || sourceZone.IsInvalidTime(local)
            || sourceZone.IsAmbiguousTime(local))
        {
            errors.Add(new MarketObservationFormError(
                nameof(QuoteForm.SourceObservedAt),
                "MarketObservation_Validation_SourceInstant"));
            return null;
        }

        var instant = new DateTimeOffset(
            TimeZoneInfo.ConvertTimeToUtc(local, sourceZone));

        if (instant > nowUtc)
        {
            errors.Add(new MarketObservationFormError(
                nameof(QuoteForm.SourceObservedAt),
                MarketReferenceErrorText.ResourceKey(
                    MarketObservationErrorCodes.SourceInstantInFuture)));
        }

        return instant;
    }

    private static string? ParseReason(
        string? value,
        List<MarketObservationFormError> errors)
    {
        if (!MarketObservationText.TryNormalize(
                value,
                MarketObservationText.MaximumReasonLength,
                out var reason)
            || reason is null)
        {
            errors.Add(new MarketObservationFormError(
                nameof(ReplaceObservationForm.Reason),
                "MarketObservation_Validation_Reason"));
        }

        return reason;
    }
}
