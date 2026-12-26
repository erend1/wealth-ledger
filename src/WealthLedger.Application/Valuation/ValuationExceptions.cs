namespace WealthLedger.Application.Valuation;

public enum ValuationErrorCategory
{
    NotFound,
    Validation,

    /// <summary>
    /// Stored inputs cannot give a trustworthy result. The caller's request is
    /// not at fault.
    /// </summary>
    Unavailable
}

public static class ValuationErrorCodes
{
    public const string ScopeNotFound = "VALUATION_SCOPE_NOT_FOUND";
    public const string DateInFuture = "VALUATION_DATE_IN_FUTURE";
    public const string ScopeTooLarge = "VALUATION_SCOPE_TOO_LARGE";
    public const string InputInconsistent = "VALUATION_INPUT_INCONSISTENT";
    public const string ArithmeticOverflow = "VALUATION_ARITHMETIC_OVERFLOW";
}

/// <summary>
/// A stable, sanitized valuation failure. It never carries a partial result.
/// </summary>
/// <remarks>
/// Messages name the rule only. They never carry quantities, amounts, quotes
/// or identities, so they are safe to log.
/// </remarks>
public sealed class ValuationException : Exception
{
    private ValuationException(
        ValuationErrorCategory category,
        string errorCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Category = category;
        ErrorCode = errorCode;
    }

    public ValuationErrorCategory Category { get; }

    public string ErrorCode { get; }

    internal static ValuationException ScopeNotFound()
        => new(
            ValuationErrorCategory.NotFound,
            ValuationErrorCodes.ScopeNotFound,
            "The requested valuation scope does not exist.");

    internal static ValuationException DateInFuture()
        => new(
            ValuationErrorCategory.Validation,
            ValuationErrorCodes.DateInFuture,
            "A valuation date cannot be in the future.");

    internal static ValuationException ScopeTooLarge()
        => new(
            ValuationErrorCategory.Validation,
            ValuationErrorCodes.ScopeTooLarge,
            $"The valuation scope holds more than {ValuationPolicy.MaximumLineCount} assets; choose a smaller scope.");

    internal static ValuationException InputInconsistent(
        Exception? innerException = null)
        => new(
            ValuationErrorCategory.Unavailable,
            ValuationErrorCodes.InputInconsistent,
            "Stored valuation inputs contradict each other or their expected shape.",
            innerException);

    internal static ValuationException ArithmeticOverflow(
        OverflowException innerException)
        => new(
            ValuationErrorCategory.Unavailable,
            ValuationErrorCodes.ArithmeticOverflow,
            "A valuation amount or quantity does not fit its supported range.",
            innerException);
}
