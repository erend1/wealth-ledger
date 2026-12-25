using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Application.MarketReference;

/// <summary>
/// Names one observation series: an asset for fund NAV and equity close, a
/// foreign currency for FX, and neither for physical gold.
/// </summary>
public sealed record MarketSeriesInput(
    MarketSeriesKind Kind,
    Guid? AssetId = null,
    string? ForeignCurrencyCode = null);

/// <summary>
/// One quote in raw E8 with its explicit unit and currency. Physical gold
/// supplies a bid and an ask; every other series supplies a price.
/// </summary>
/// <remarks>
/// An FX price is the household base currency amount for one unit of the
/// foreign currency, so its currency is always the household base currency.
/// </remarks>
public sealed record MarketQuoteInput(
    MarketQuoteUnit Unit,
    string CurrencyCode,
    long? PriceRawE8 = null,
    long? BidRawE8 = null,
    long? AskRawE8 = null)
{
    // Commands carry quotes and operator text; never print them.
    public override string ToString() => nameof(MarketQuoteInput);
}

/// <summary>
/// Operator-attributed provenance. The instant is supplied only when the
/// source states one; a date-only source leaves it null.
/// </summary>
public sealed record MarketQuoteSourceInput(
    string Code,
    string Label,
    string? Reference = null,
    DateTimeOffset? ObservedAt = null)
{
    public override string ToString() => nameof(MarketQuoteSourceInput);
}

public sealed record RecordMarketObservationCommand(
    Guid HouseholdId,
    MarketSeriesInput Series,
    DateOnly EffectiveDate,
    MarketQuoteInput Quote,
    MarketQuoteSourceInput Source)
{
    public override string ToString() => nameof(RecordMarketObservationCommand);
}

/// <summary>
/// Replaces the expected current revision of a slot, including a withdrawal,
/// which restores the slot.
/// </summary>
public sealed record ReplaceMarketObservationCommand(
    Guid HouseholdId,
    Guid ExpectedCurrentRevisionId,
    MarketQuoteInput Quote,
    MarketQuoteSourceInput Source,
    string Reason)
{
    public override string ToString() => nameof(ReplaceMarketObservationCommand);
}

public sealed record WithdrawMarketObservationCommand(
    Guid HouseholdId,
    Guid ExpectedCurrentRevisionId,
    string Reason)
{
    public override string ToString() => nameof(WithdrawMarketObservationCommand);
}

/// <summary>
/// The revision that the command created, also when a retry is answered after
/// later revisions.
/// </summary>
public sealed record MarketObservationCommandResult(Guid ObservationId);

public sealed record GetMarketObservationQuery(
    Guid HouseholdId,
    Guid ObservationId);

public sealed record ListMarketObservationHistoryQuery(
    Guid HouseholdId,
    MarketSeriesInput Series,
    string? Cursor = null);

/// <summary>
/// One stored revision and its position in the slot's revision chain. The
/// predecessor is on the observation itself.
/// </summary>
public sealed record MarketObservationRevision(
    MarketObservation Observation,
    Guid? SuccessorId)
{
    public bool IsCurrent => SuccessorId is null;

    public override string ToString() => nameof(MarketObservationRevision);
}

public sealed record MarketObservationHistoryPage(
    IReadOnlyList<MarketObservationRevision> Items,
    string? NextCursor);
