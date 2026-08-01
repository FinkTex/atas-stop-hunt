using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class SessionClockTests
{
    private static readonly SessionClock Clock = new(new StopHuntSettings());

    /// <summary>2026-01-15 is firmly inside CST (UTC-6), well away from any DST switch.</summary>
    private static DateTime WinterUtc(int hour, int minute = 0)
        => new(2026, 1, 15, hour, minute, 0, DateTimeKind.Utc);

    /// <summary>2026-07-15 is firmly inside CDT (UTC-5).</summary>
    private static DateTime SummerUtc(int hour, int minute = 0)
        => new(2026, 7, 15, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void ConvertsUtcToCentralStandardTimeInWinter()
    {
        Assert.Equal(new DateTime(2026, 1, 15, 8, 30, 0), Clock.ToExchangeTime(WinterUtc(14, 30)));
    }

    [Fact]
    public void ConvertsUtcToCentralDaylightTimeInSummer()
    {
        // The whole reason session times are configured in exchange time: the UTC offset
        // of the RTH open moves, the exchange-time value does not.
        Assert.Equal(new DateTime(2026, 7, 15, 8, 30, 0), Clock.ToExchangeTime(SummerUtc(13, 30)));
    }

    [Fact]
    public void AppliesTheManualOffsetOnTopOfTheZoneConversion()
    {
        var clock = new SessionClock(new StopHuntSettings { SessionTimeZoneOffsetMinutes = 60 });

        Assert.Equal(new DateTime(2026, 1, 15, 9, 30, 0), clock.ToExchangeTime(WinterUtc(14, 30)));
    }

    [Fact]
    public void RthOpenIsInsideRth()
    {
        Assert.True(Clock.IsInRth(WinterUtc(14, 30)));   // 08:30 CT
    }

    [Fact]
    public void RthCloseIsExclusive()
    {
        Assert.False(Clock.IsInRth(WinterUtc(21, 0)));   // 15:00 CT
    }

    [Fact]
    public void MiddayIsInsideRthButNotInsideOvernight()
    {
        Assert.True(Clock.IsInRth(WinterUtc(18, 0)));    // 12:00 CT
        Assert.False(Clock.IsInOvernight(WinterUtc(18, 0)));
    }

    [Fact]
    public void OvernightSpansMidnight()
    {
        Assert.True(Clock.IsInOvernight(WinterUtc(23, 30)));           // 17:30 CT
        Assert.True(Clock.IsInOvernight(WinterUtc(6, 0)));             // 00:00 CT
        Assert.True(Clock.IsInOvernight(WinterUtc(14, 0)));            // 08:00 CT
    }

    [Fact]
    public void OvernightEndsAtTheRthOpen()
    {
        Assert.False(Clock.IsInOvernight(WinterUtc(14, 30)));          // 08:30 CT
    }

    [Fact]
    public void InitialBalanceCoversTheFirstHourOfRth()
    {
        Assert.True(Clock.IsInInitialBalance(WinterUtc(14, 30)));      // 08:30 CT
        Assert.True(Clock.IsInInitialBalance(WinterUtc(15, 29)));      // 09:29 CT
        Assert.False(Clock.IsInInitialBalance(WinterUtc(15, 30)));     // 09:30 CT
    }

    [Fact]
    public void TradingDayMatchesTheCalendarDayDuringRth()
    {
        Assert.Equal(new DateOnly(2026, 1, 15), Clock.TradingDay(WinterUtc(18, 0)));  // 12:00 CT
    }

    [Fact]
    public void TradingDayRollsForwardAtTheGlobexOpen()
    {
        // 17:00 CT on the 15th already belongs to the 16th's trading day.
        Assert.Equal(new DateOnly(2026, 1, 16), Clock.TradingDay(WinterUtc(23, 0)));
    }

    [Fact]
    public void TradingDayBeforeTheGlobexOpenStillBelongsToTheCurrentDay()
    {
        Assert.Equal(new DateOnly(2026, 1, 15), Clock.TradingDay(WinterUtc(22, 59)));  // 16:59 CT
    }

    [Fact]
    public void EarlyMorningBelongsToTheSameTradingDayAsTheEveningBefore()
    {
        var evening = Clock.TradingDay(new DateTime(2026, 1, 15, 23, 30, 0, DateTimeKind.Utc));
        var morning = Clock.TradingDay(new DateTime(2026, 1, 16, 8, 0, 0, DateTimeKind.Utc));

        Assert.Equal(evening, morning);
    }
}
