namespace WealthLedger.Application.Common;

/// <summary>
/// The host's local business date, against which every non-future date rule is
/// checked and which forms offer by default.
/// </summary>
/// <remarks>
/// This is the only place that turns an instant into the operating date. The
/// zone is the host's <see cref="TimeProvider.LocalTimeZone"/>, never the
/// presentation time zone, which only renders recorded timestamps: on a host
/// in another zone it would offer a date the Application refuses as future.
/// </remarks>
public static class OperatingDate
{
    /// <summary>
    /// The operating date at an instant the caller has already captured, so a
    /// command can date-check and timestamp itself from one clock reading.
    /// </summary>
    public static DateOnly At(
        DateTimeOffset instant,
        TimeZoneInfo operatingTimeZone)
    {
        ArgumentNullException.ThrowIfNull(operatingTimeZone);

        return DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(instant, operatingTimeZone).DateTime);
    }

    /// <summary>
    /// The current operating date, for form defaults and pre-checks.
    /// </summary>
    public static DateOnly Today(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        return At(timeProvider.GetUtcNow(), timeProvider.LocalTimeZone);
    }
}
