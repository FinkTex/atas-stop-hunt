using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class ProvisionalArmedTests
{
    /// <summary>Two equal highs at 20000 with padding, no sweep yet.</summary>
    private static IReadOnlyList<Bar> EqualHighs()
        => BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m)
            .Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m)
            .Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Build();

    private static StopHuntEngine EngineWithPools()
    {
        var bars = EqualHighs();
        var engine = new StopHuntEngine(new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);
        return engine;
    }

    private static Bar FormingBar(decimal high, decimal low)
        => new(99, new DateTime(2026, 1, 5, 1, 0, 0, DateTimeKind.Utc),
               new DateTime(2026, 1, 5, 1, 1, 0, DateTimeKind.Utc),
               (high + low) / 2m, high, low, (high + low) / 2m, 100m, []);

    [Fact]
    public void ReportsAPoolThePriceIsCurrentlyThrough()
    {
        var engine = EngineWithPools();

        var armed = engine.GetProvisionalArmed(FormingBar(20003m, 19995m));

        Assert.Single(armed);
        Assert.Equal(20000m, armed[0].Price);
    }

    [Fact]
    public void ReportsNothingWhilePriceStaysBelowTheLevel()
    {
        var engine = EngineWithPools();

        Assert.Empty(engine.GetProvisionalArmed(FormingBar(19999m, 19990m)));
    }

    [Fact]
    public void RespectsTheMinimumPenetration()
    {
        var engine = EngineWithPools();

        // 0.25 above the level is one tick, below the 2-tick minimum.
        Assert.Empty(engine.GetProvisionalArmed(FormingBar(20000.25m, 19995m)));
        Assert.Single(engine.GetProvisionalArmed(FormingBar(20000.50m, 19995m)));
    }

    [Fact]
    public void ThePreviewChangesNoState()
    {
        // The whole point: this runs on every tick, so it must be free of side effects.
        var engine = EngineWithPools();
        var poolsBefore = engine.Pools.Select(p => (p.Id, p.State, p.TouchCount)).ToList();

        engine.GetProvisionalArmed(FormingBar(20003m, 19995m));
        engine.GetProvisionalArmed(FormingBar(20005m, 19995m));

        Assert.Empty(engine.Events);
        Assert.Empty(engine.ArmedSweeps);
        Assert.Equal(poolsBefore, engine.Pools.Select(p => (p.Id, p.State, p.TouchCount)).ToList());
    }

    [Fact]
    public void DoesNotReportPoolsAlreadyBeingTracked()
    {
        // Once the real tracker has armed a pool, the preview must not draw a second marker.
        var bars = EqualHighs().ToList();
        var engine = new StopHuntEngine(new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);

        // High pierces the level; the low stays above the reclaim buffer (19997.50), so
        // the sweep is still armed rather than already confirmed.
        var sweepBar = new Bar(bars.Count, bars[^1].CloseTimeUtc, bars[^1].CloseTimeUtc.AddMinutes(1),
                               20001m, 20003m, 19999m, 20002m, 100m, []);
        bars.Add(sweepBar);
        engine.ProcessBar(bars, bars.Count - 1);

        Assert.Empty(engine.GetProvisionalArmed(FormingBar(20004m, 19995m)));
    }

    [Fact]
    public void MirrorsOnTheSellSide()
    {
        var bars = BarBuilder.Create()
            .Bar(20010m, 20000m).Bar(20008m, 19998m)
            .Bar(20005m, 19990m)
            .Bar(20008m, 19998m).Bar(20009m, 19999m)
            .Bar(20005m, 19990m)
            .Bar(20008m, 19998m).Bar(20009m, 19999m)
            .Build();

        var engine = new StopHuntEngine(new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);

        var armed = engine.GetProvisionalArmed(FormingBar(20000m, 19989m));

        Assert.Single(armed);
        Assert.Equal(PoolSide.SellSide, armed[0].Side);
    }
}
