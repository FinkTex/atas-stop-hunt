using StopHunt.Core;
using StopHunt.Core.Detectors;
using Xunit;

namespace StopHunt.Core.Tests.Detectors;

public class ReferenceLevelDetectorTests
{
    private static readonly DateTime GlobexOpenUtc = new(2026, 1, 15, 23, 0, 0, DateTimeKind.Utc);

    /// <summary>One-hour bars from the Globex open. 24 bars is exactly one trading day,
    /// so bar 24 is the first bar of the next day and triggers the previous day's freeze.</summary>
    private static List<Bar> Bars(int count)
    {
        var builder = BarBuilder.Create()
            .StartingAt(GlobexOpenUtc)
            .WithBarLength(TimeSpan.FromHours(1));

        for (var i = 0; i < count; i++) builder.Bar(20000m, 19990m);
        return builder.Build().ToList();
    }

    private static List<LiquidityPool> Run(IReadOnlyList<Bar> bars, StopHuntSettings? settings = null)
    {
        settings ??= new StopHuntSettings();
        var nextId = 0;
        var detector = new ReferenceLevelDetector(settings, new SessionClock(settings), () => nextId++);

        var pools = new List<LiquidityPool>();
        foreach (var bar in bars) pools.AddRange(detector.OnBar(bar));
        return pools;
    }

    // Landmarks for the 2026-01-16 trading day, in bar indices from the Globex open:
    //   bar 15 = 08:00 CT (overnight, outside RTH)
    //   bar 16 = 09:00 CT (inside RTH)
    //   bar 21 = 14:00 CT (inside RTH, last full RTH hour)
    //   bar 24 = 17:00 CT (Globex open, next trading day)

    [Fact]
    public void TheFirstDayProducesNoPoolsWhileItIsStillRunning()
    {
        Assert.Empty(Run(Bars(23)));
    }

    [Fact]
    public void PreviousDayLevelsAppearOnTheFirstBarOfTheNextTradingDay()
    {
        var pools = Run(Bars(25));

        Assert.Equal(2, pools.Count(p => p.Type == PoolType.PrevDayHighLow));
        Assert.Single(pools, p => p.Type == PoolType.PrevDayClose);
    }

    [Fact]
    public void PreviousDayHighIgnoresOvernightByDefault()
    {
        var bars = Bars(25);
        bars[15] = bars[15] with { High = 20500m };   // overnight spike, must be ignored
        bars[16] = bars[16] with { High = 20100m };   // RTH high

        var pools = Run(bars);

        var pdh = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20100m, pdh.Price);
    }

    [Fact]
    public void PreviousDayHighIncludesOvernightWhenFullSessionIsEnabled()
    {
        var bars = Bars(25);
        bars[15] = bars[15] with { High = 20500m };
        bars[16] = bars[16] with { High = 20100m };

        var pools = Run(bars, new StopHuntSettings { UseFullSessionReferenceLevels = true });

        var pdh = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20500m, pdh.Price);
    }

    [Fact]
    public void PreviousDayLowUsesTheLowestQualifyingBar()
    {
        var bars = Bars(25);
        bars[18] = bars[18] with { Low = 19800m };

        var pools = Run(bars);

        var pdl = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.SellSide);
        Assert.Equal(19800m, pdl.Price);
    }

    [Fact]
    public void PreviousDayCloseIsTheCloseOfTheLastQualifyingBar()
    {
        var bars = Bars(25);
        bars[21] = bars[21] with { Close = 20042m };

        var pools = Run(bars);

        Assert.Equal(20042m, pools.Single(p => p.Type == PoolType.PrevDayClose).Price);
    }

    [Fact]
    public void PreviousDayCloseIsRegisteredAsABuySidePool()
    {
        // PDC is a magnet rather than a one-sided stop cluster. It is filed on the buy
        // side by convention so the renderer has a side to colour it with; strength keeps
        // it visually quiet.
        var pools = Run(Bars(25));

        Assert.Equal(PoolSide.BuySide, pools.Single(p => p.Type == PoolType.PrevDayClose).Side);
    }

    [Fact]
    public void ADayWithNoRthBarsProducesNoPreviousDayLevels()
    {
        // A data gap covering the whole session must not emit a zero-priced level.
        var builder = BarBuilder.Create()
            .StartingAt(GlobexOpenUtc)
            .WithBarLength(TimeSpan.FromHours(1));

        for (var i = 0; i < 8; i++) builder.Bar(20000m, 19990m);   // overnight only
        builder.StartingAt(GlobexOpenUtc.AddDays(1)).Bar(20000m, 19990m);

        Assert.Empty(Run(builder.Build()));
    }

    [Fact]
    public void PreviousWeekLevelsAppearAfterTheWeekRolls()
    {
        // 2026-01-15 is a Thursday, so 8 days of bars crosses one week boundary.
        var pools = Run(Bars(24 * 9));

        Assert.Equal(2, pools.Count(p => p.Type == PoolType.PrevWeekHighLow));
    }

    [Fact]
    public void PreviousWeekHighIsTheHighestOfThatWeek()
    {
        var bars = Bars(24 * 9);
        bars[16] = bars[16] with { High = 20300m };   // Friday RTH of week one

        var pools = Run(bars);

        var pwh = pools.Single(p => p.Type == PoolType.PrevWeekHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20300m, pwh.Price);
    }

    [Fact]
    public void PoolsAnchorToTheBarThatMadeTheExtreme()
    {
        var bars = Bars(25);
        bars[18] = bars[18] with { High = 20200m };

        var pools = Run(bars);

        var pdh = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(18, pdh.CreatedBarIndex);
    }

    [Fact]
    public void ResetDropsTheAccumulatedDay()
    {
        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new ReferenceLevelDetector(settings, new SessionClock(settings), () => nextId++);
        var bars = Bars(25);

        for (var i = 0; i < 24; i++) detector.OnBar(bars[i]);
        detector.Reset();

        Assert.Empty(detector.OnBar(bars[24]));
    }
}
