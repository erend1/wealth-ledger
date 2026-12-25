using System.Globalization;
using WealthLedger.Application.Common;

namespace WealthLedger.Application.Tests.Common;

public sealed class OperatingDateTests
{
    [Theory]
    [InlineData("2026-09-01T23:59:59Z", 0, "2026-09-01")]
    [InlineData("2026-09-02T00:00:00Z", 0, "2026-09-02")]
    [InlineData("2026-09-01T20:59:59Z", 3, "2026-09-01")]
    [InlineData("2026-09-01T21:00:00Z", 3, "2026-09-02")]
    [InlineData("2026-09-02T04:59:59Z", -5, "2026-09-01")]
    [InlineData("2026-09-02T05:00:00Z", -5, "2026-09-02")]
    // The same instant written with another offset is the same date.
    [InlineData("2026-09-02T01:30:00+03:00", 0, "2026-09-01")]
    public void AtAndToday_UseTheHostZone(
        string instantText,
        int hostOffsetHours,
        string expected)
    {
        var instant = DateTimeOffset.Parse(instantText, CultureInfo.InvariantCulture);
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Synthetic host zone",
            TimeSpan.FromHours(hostOffsetHours),
            displayName: null,
            standardDisplayName: null);
        var expectedDate = DateOnly.ParseExact(
            expected,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture);

        Assert.Equal(expectedDate, OperatingDate.At(instant, zone));
        Assert.Equal(expectedDate, OperatingDate.Today(new HostClock(instant, zone)));
    }

    private sealed class HostClock(DateTimeOffset utcNow, TimeZoneInfo localTimeZone)
        : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;

        public override TimeZoneInfo LocalTimeZone => localTimeZone;
    }
}
