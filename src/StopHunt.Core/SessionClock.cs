namespace StopHunt.Core;

/// <summary>
/// Converts feed timestamps to exchange time and answers which session a bar belongs to.
///
/// Session boundaries are configured in exchange time rather than local time because
/// US and EU daylight saving switch on different dates: for roughly three weeks each
/// spring and autumn the RTH open moves by an hour when viewed from Europe, but stays
/// put when viewed from Chicago.
/// </summary>
public sealed class SessionClock
{
    private readonly StopHuntSettings _settings;
    private readonly TimeZoneInfo _exchangeZone;

    public SessionClock(StopHuntSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _exchangeZone = ResolveCentralTime();
    }

    private static TimeZoneInfo ResolveCentralTime()
    {
        // .NET accepts IANA ids on Windows, but fall back to the Windows id so a machine
        // without the ICU data still works rather than throwing at construction time.
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time"); }
    }

    public DateTime ToExchangeTime(DateTime utc)
    {
        var ct = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(utc, DateTimeKind.Utc), _exchangeZone);

        return ct.AddMinutes(_settings.SessionTimeZoneOffsetMinutes);
    }

    /// <summary>The CME trading day, which begins at the Globex open the previous evening.
    /// A bar at 18:00 CT on Monday belongs to Tuesday's trading day.</summary>
    public DateOnly TradingDay(DateTime utc)
    {
        var ct = ToExchangeTime(utc);
        var date = DateOnly.FromDateTime(ct);

        return ct.TimeOfDay >= _settings.OvernightStart ? date.AddDays(1) : date;
    }

    /// <summary>Globex open through the RTH open. Wraps midnight, so the comparison is a
    /// union rather than a range.</summary>
    public bool IsInOvernight(DateTime utc)
    {
        var time = ToExchangeTime(utc).TimeOfDay;
        var start = _settings.OvernightStart;
        var end = _settings.OvernightEnd;

        return start > end
            ? time >= start || time < end
            : time >= start && time < end;
    }

    public bool IsInRth(DateTime utc)
    {
        var time = ToExchangeTime(utc).TimeOfDay;
        return time >= _settings.RthStart && time < _settings.RthEnd;
    }

    public bool IsInInitialBalance(DateTime utc)
    {
        var time = ToExchangeTime(utc).TimeOfDay;
        var end = _settings.RthStart.Add(TimeSpan.FromMinutes(_settings.InitialBalanceMinutes));

        return time >= _settings.RthStart && time < end;
    }
}
