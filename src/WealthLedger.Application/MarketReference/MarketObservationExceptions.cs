namespace WealthLedger.Application.MarketReference;

public enum MarketObservationErrorCategory
{
    NotFound,
    Conflict,
    Validation
}

public static class MarketObservationErrorCodes
{
    public const string SeriesInvalid = "MARKET_OBSERVATION_SERIES_INVALID";
    public const string SeriesNotFound = "MARKET_OBSERVATION_SERIES_NOT_FOUND";
    public const string SeriesUnsupported = "MARKET_OBSERVATION_SERIES_UNSUPPORTED";
    public const string QuoteInvalid = "MARKET_OBSERVATION_QUOTE_INVALID";
    public const string SourceInvalid = "MARKET_OBSERVATION_SOURCE_INVALID";
    public const string ReasonInvalid = "MARKET_OBSERVATION_REASON_INVALID";
    public const string EffectiveDateInFuture =
        "MARKET_OBSERVATION_EFFECTIVE_DATE_IN_FUTURE";
    public const string SourceInstantInFuture =
        "MARKET_OBSERVATION_SOURCE_INSTANT_IN_FUTURE";
    public const string HouseholdNotFound = "MARKET_OBSERVATION_HOUSEHOLD_NOT_FOUND";
    public const string NotFound = "MARKET_OBSERVATION_NOT_FOUND";
    public const string SlotOccupied = "MARKET_OBSERVATION_SLOT_OCCUPIED";
    public const string RevisionNotCurrent = "MARKET_OBSERVATION_REVISION_NOT_CURRENT";
    public const string AlreadyWithdrawn = "MARKET_OBSERVATION_ALREADY_WITHDRAWN";
    public const string CursorInvalid = "MARKET_OBSERVATION_CURSOR_INVALID";
    public const string CursorScopeMismatch =
        "MARKET_OBSERVATION_CURSOR_SCOPE_MISMATCH";
}

/// <summary>
/// A stable, sanitized market observation failure.
/// </summary>
/// <remarks>
/// Messages name the rule only. They never carry quotes, source text,
/// reasons or identities, so they are safe to log.
/// </remarks>
public sealed class MarketObservationException : Exception
{
    public MarketObservationException(
        MarketObservationErrorCategory category,
        string errorCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);

        Category = category;
        ErrorCode = errorCode;
    }

    public MarketObservationErrorCategory Category { get; }

    public string ErrorCode { get; }

    public static MarketObservationException SlotOccupied(
        Exception? innerException = null)
        => new(
            MarketObservationErrorCategory.Conflict,
            MarketObservationErrorCodes.SlotOccupied,
            "The series already has an observation for this date; replace its current revision instead.",
            innerException);

    public static MarketObservationException RevisionNotCurrent(
        Exception? innerException = null)
        => new(
            MarketObservationErrorCategory.Conflict,
            MarketObservationErrorCodes.RevisionNotCurrent,
            "The expected market observation revision is no longer the current one.",
            innerException);

    internal static MarketObservationException Invalid(
        string errorCode,
        string message,
        Exception? innerException = null)
        => new(
            MarketObservationErrorCategory.Validation,
            errorCode,
            message,
            innerException);

    internal static MarketObservationException Missing(
        string errorCode,
        string message)
        => new(MarketObservationErrorCategory.NotFound, errorCode, message);
}

/// <summary>
/// Market observation storage failed, or a stored revision or currency code
/// has an unsupported shape.
/// </summary>
public sealed class MarketObservationPersistenceException : Exception
{
    public MarketObservationPersistenceException(
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
