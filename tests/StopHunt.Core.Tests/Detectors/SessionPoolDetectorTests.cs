using StopHunt.Core;
using StopHunt.Core.Detectors;
using Xunit;

namespace StopHunt.Core.Tests.Detectors;

public class SessionPoolDetectorTests
{
    /// <summary>Globex open on 2026-01-15 (17:00 CT = 23:00 UTC in winter). Everything
    /// from here belongs to the 2026-01-16 trading day.</summary>
    private static readonly DateTime GlobexOpenUtc = new(2026, 1, 15, 23, 0, 0, DateTimeKind.Utc);

    // 30-minute bars from the Globex open. Landmark indices:
    //   0  = 17:00 CT, overnight opens
    //   31 = 08:30 CT, RTH and IB open  -> overnight freezes here
    //   33 = 09:30 CT, IB closes        -> IB freezes here
    //   44 = 15:00 CT, RTH closes       -> RTH freezes here
    private const int OvernightFreezeBar = 31;
    private const int IbFreezeBar = 33;
    private const int RthFreezeBar = 44;

    private static List<Bar> Bars(int count = 46)
    {
        var builder = BarBuilder.Create()
            .StartingAt(GlobexOpenUtc)
            .WithBarLength(TimeSpan.FromMinutes(30));

        for (var i = 0; i < count; i++) builder.Bar(20000m, 19990m);
        return builder.Build().ToList();
    }

    private static List<LiquidityPool> RunUpTo(IReadOnlyList<Bar> bars, int lastIndex)
    {
        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new SessionPoolDetector(settings, new SessionClock(settings), () => nextId++);

        var pools = new List<LiquidityPool>();
        for (var i = 0; i <= lastIndex; i++) pools.AddRange(detector.OnBar(bars[i]));
        return pools;
    }

    [Fact]
    public void ARunningOvernightSessionProducesNoPool()
    {
        // The extreme is still moving, so there is nothing to hunt yet.
        var pools = RunUpTo(Bars(), OvernightFreezeBar - 1);

        Assert.Empty(pools);
    }

    [Fact]
    public void OvernightFreezesIntoTwoPoolsAtTheRthOpen()
    {
        var pools = RunUpTo(Bars(), OvernightFreezeBar);

        var overnight = pools.Where(p => p.Type == PoolType.OvernightHighLow).ToList();
        Assert.Equal(2, overnight.Count);
        Assert.Contains(overnight, p => p.Side == PoolSide.BuySide);
        Assert.Contains(overnight, p => p.Side == PoolSide.SellSide);
    }

    [Fact]
    public void OvernightHighTakesTheHighestHighOfTheSession()
    {
        var bars = Bars();
        bars[10] = bars[10] with { High = 20050m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onh = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20050m, onh.Price);
    }

    [Fact]
    public void OvernightLowTakesTheLowestLowOfTheSession()
    {
        var bars = Bars();
        bars[12] = bars[12] with { Low = 19900m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onl = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.SellSide);
        Assert.Equal(19900m, onl.Price);
    }

    [Fact]
    public void ThePoolIsAnchoredToTheBarThatMadeTheExtreme()
    {
        // The line should start where the level was formed, not where the session ended.
        var bars = Bars();
        bars[10] = bars[10] with { High = 20050m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onh = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(10, onh.CreatedBarIndex);
    }

    [Fact]
    public void InitialBalanceFreezesAfterTheConfiguredMinutes()
    {
        var beforeClose = RunUpTo(Bars(), IbFreezeBar - 1);
        Assert.DoesNotContain(beforeClose, p => p.Type == PoolType.InitialBalance);

        var afterClose = RunUpTo(Bars(), IbFreezeBar);
        Assert.Equal(2, afterClose.Count(p => p.Type == PoolType.InitialBalance));
    }

    [Fact]
    public void InitialBalanceOnlyCoversItsOwnWindow()
    {
        var bars = Bars();
        bars[31] = bars[31] with { High = 20040m };   // inside the IB window
        bars[40] = bars[40] with { High = 20080m };   // later in RTH, must not count

        var pools = RunUpTo(bars, IbFreezeBar);

        var ibh = pools.Single(p => p.Type == PoolType.InitialBalance && p.Side == PoolSide.BuySide);
        Assert.Equal(20040m, ibh.Price);
    }

    [Fact]
    public void RthFreezesAtTheClose()
    {
        var beforeClose = RunUpTo(Bars(), RthFreezeBar - 1);
        Assert.DoesNotContain(beforeClose, p => p.Type == PoolType.RthHighLow);

        var afterClose = RunUpTo(Bars(), RthFreezeBar);
        Assert.Equal(2, afterClose.Count(p => p.Type == PoolType.RthHighLow));
    }

    [Fact]
    public void RthRangeSpansTheWholeSessionNotJustTheInitialBalance()
    {
        var bars = Bars();
        bars[31] = bars[31] with { High = 20040m };
        bars[40] = bars[40] with { High = 20080m };

        var pools = RunUpTo(bars, RthFreezeBar);

        var rthHigh = pools.Single(p => p.Type == PoolType.RthHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20080m, rthHigh.Price);
    }

    [Fact]
    public void EachSessionFreezesExactlyOnce()
    {
        var pools = RunUpTo(Bars(), 45);

        Assert.Equal(2, pools.Count(p => p.Type == PoolType.OvernightHighLow));
        Assert.Equal(2, pools.Count(p => p.Type == PoolType.InitialBalance));
        Assert.Equal(2, pools.Count(p => p.Type == PoolType.RthHighLow));
    }

    [Fact]
    public void ANewTradingDayStartsFreshAccumulators()
    {
        // 96 half-hour bars covers two Globex opens, so the overnight session runs twice.
        var pools = RunUpTo(Bars(100), 99);

        Assert.Equal(4, pools.Count(p => p.Type == PoolType.OvernightHighLow));
    }

    [Fact]
    public void PoolsCarryTheTimestampOfTheExtremeBar()
    {
        var bars = Bars();
        bars[10] = bars[10] with { High = 20050m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onh = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(bars[10].OpenTimeUtc, onh.CreatedTimeUtc);
    }

    [Fact]
    public void ResetDropsPartiallyAccumulatedSessions()
    {
        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new SessionPoolDetector(settings, new SessionClock(settings), () => nextId++);
        var bars = Bars();

        for (var i = 0; i < OvernightFreezeBar; i++) detector.OnBar(bars[i]);
        detector.Reset();

        // The overnight accumulator is gone, so the RTH open has nothing to freeze.
        var pools = detector.OnBar(bars[OvernightFreezeBar]);

        Assert.DoesNotContain(pools, p => p.Type == PoolType.OvernightHighLow);
    }
}
