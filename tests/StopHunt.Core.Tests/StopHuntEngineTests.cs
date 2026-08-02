using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class StopHuntEngineTests
{
    private static StopHuntEngine Run(IReadOnlyList<Bar> bars, StopHuntSettings? settings = null)
    {
        var engine = new StopHuntEngine(settings ?? new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);
        return engine;
    }

    /// <summary>Two equal highs at 20000, a dip, then a sweep through to 20003 that
    /// reclaims below 19997.50 on the next bar. Footprint on the sweep bar shows
    /// aggressive buying into the high — the classic trapped-longs signature.</summary>
    private static IReadOnlyList<Bar> EqualHighsThenSweep()
        => BarBuilder.Create()
            .Bar(19990m, 19980m)
            .Bar(19992m, 19985m)
            .Bar(20000m, 19990m)            // 2: first high
            .Bar(19992m, 19985m)
            .Bar(19991m, 19984m)
            .Bar(20000m, 19990m)            // 5: second high, equal
            .Bar(19992m, 19985m)
            .Bar(19991m, 19984m)
            .Bar(19993m, 19986m)
            .Bar(20003m, 19998m)            // 9: sweeps through, low stays above the reclaim
                                             // buffer (19997.50) so the reclaim genuinely
                                             // happens on bar 10, not inside this same bar
                .WithLevels(
                    (20000.25m, 10m, 120m),
                    (20000.50m, 8m, 100m),
                    (20002.00m, 5m, 60m),
                    (20003.00m, 4m, 150m))
            .Bar(19999m, 19990m)            // 10: reclaims past the buffer
            .Build();

    [Fact]
    public void DetectsAFullStopHuntEndToEnd()
    {
        var engine = Run(EqualHighsThenSweep());

        var sweep = Assert.Single(engine.Events);
        Assert.Equal(PoolSide.BuySide, sweep.Geometry.Side);
        Assert.Equal(9, sweep.Geometry.ArmBarIndex);
        Assert.Equal(10, sweep.Geometry.ConfirmBarIndex);
    }

    [Fact]
    public void TheHuntedPoolIsTheEqualHighCluster()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.Equal(PoolType.EqualHighLow, engine.Events[0].Geometry.Pool.Type);
        Assert.Equal(20000m, engine.Events[0].Geometry.Pool.Price);
    }

    [Fact]
    public void TrappedBuyersProduceANonZeroScore()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.True(engine.Events[0].Score > 0d);
        Assert.True(engine.Events[0].Orderflow.TrappedVolume > 0m);
        Assert.True(engine.Events[0].Orderflow.SweepDelta > 0m);
    }

    [Fact]
    public void ScoreAlwaysLandsOnTheZeroToTenScale()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.InRange(engine.Events[0].Score, 0d, 10d);
    }

    [Fact]
    public void TheSweptPoolIsMarkedConsumed()
    {
        var engine = Run(EqualHighsThenSweep());

        var pool = engine.Events[0].Geometry.Pool;
        Assert.Equal(PoolState.Consumed, pool.State);
        Assert.Equal(9, pool.ConsumedBarIndex);
    }

    [Fact]
    public void APenetrationThatNeverReturnsIsABreakoutNotAHunt()
    {
        // Same setup, but price stays above the level past the return window.
        var builder = BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m).Bar(19993m, 19986m)
            .Bar(20003m, 19998m);   // low stays above the reclaim buffer, so it never comes back

        for (var i = 0; i < 10; i++) builder.Bar(20010m, 20005m);

        var engine = Run(builder.Build());

        Assert.Empty(engine.Events);
        Assert.Empty(engine.ArmedSweeps);
    }

    [Fact]
    public void ABreakoutStillConsumesTheLiquidity()
    {
        // The stops were taken either way; the reclaim only decides the label.
        var builder = BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m).Bar(19993m, 19986m)
            .Bar(20003m, 19998m);   // low stays above the reclaim buffer, so it never comes back

        for (var i = 0; i < 10; i++) builder.Bar(20010m, 20005m);

        var engine = Run(builder.Build());

        Assert.Contains(engine.Pools, p => p.State == PoolState.Consumed);
    }

    [Fact]
    public void DisabledModulesProduceNoPoolsOfThatKind()
    {
        var settings = new StopHuntSettings
        {
            EnableSwingPools = false,
            EnableSessionPools = false,
            EnableReferenceLevels = false
        };

        var engine = Run(EqualHighsThenSweep(), settings);

        Assert.Empty(engine.Pools);
        Assert.Empty(engine.Events);
    }

    [Fact]
    public void PoolsCarryARefreshedStrength()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.All(engine.Pools, p => Assert.InRange(p.Strength, 0m, 10m));
    }

    [Fact]
    public void EveryPoolGetsAUniqueId()
    {
        var engine = Run(EqualHighsThenSweep());

        var ids = engine.Pools.Select(p => p.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void MinScoreDoesNotSuppressEventRecording()
    {
        // MinScore is a display filter. Raising it must not change what was detected,
        // so lowering it again brings the events back without recalculating.
        var engine = Run(EqualHighsThenSweep(), new StopHuntSettings { MinScore = 10d });

        Assert.Single(engine.Events);
    }

    [Fact]
    public void ResetClearsPoolsAndEvents()
    {
        var engine = Run(EqualHighsThenSweep());

        engine.Reset();

        Assert.Empty(engine.Pools);
        Assert.Empty(engine.Events);
        Assert.Empty(engine.ArmedSweeps);
    }

    [Fact]
    public void ReprocessingFromScratchAfterResetIsDeterministic()
    {
        var bars = EqualHighsThenSweep();
        var engine = Run(bars);
        var firstScore = engine.Events[0].Score;

        engine.Reset();
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);

        Assert.Single(engine.Events);
        Assert.Equal(firstScore, engine.Events[0].Score, precision: 9);
    }

    [Fact]
    public void BarsWithoutFootprintStillProduceAnEvent()
    {
        // Historical data without footprint must degrade to geometry, not vanish.
        var bars = BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m).Bar(19993m, 19986m)
            .Bar(20003m, 19998m)   // low stays above the reclaim buffer; reclaim is bar 10
            .Bar(19999m, 19990m)
            .Build();

        var engine = Run(bars);

        Assert.Single(engine.Events);
        Assert.Equal(0m, engine.Events[0].Orderflow.TrappedVolume);
    }

    /// <summary>Pins the invariant documented on <see cref="PoolRegistry.Add"/>: a pool must
    /// already be <see cref="PoolState.Consumed"/> before the next bar is processed, not
    /// merely by the time a full run finishes. <see cref="TheSweptPoolIsMarkedConsumed"/>,
    /// <see cref="ABreakoutStillConsumesTheLiquidity"/> and
    /// <see cref="APenetrationThatNeverReturnsIsABreakoutNotAHunt"/> also assert consumption,
    /// but only after the whole sequence has run to completion or expiry — each of those would
    /// still pass even if <c>MarkConsumed</c> ran late (say, only once the sweep confirms).
    /// This test is the one that pins the timing itself, by stopping mid-run right after the
    /// arming bar: consumption must land in that same bar, which is what protects the pool
    /// from a merge in a later bar's <c>Add</c> call before <c>SweepTracker</c> is done with
    /// it. (Note: this test observes the timing directly; it does not itself construct a
    /// scenario where a later <c>Add</c> would attempt a merge at this pool's price.)</summary>
    [Fact]
    public void ArmingConsumesThePoolBeforeTheNextBarIsProcessed()
    {
        var bars = EqualHighsThenSweep();
        var engine = new StopHuntEngine(new StopHuntSettings());

        // Process only up to the arming bar (index 9). Do not process bar 10 (the reclaim) —
        // the assertion below must hold the instant the pool arms, not after confirmation.
        for (var i = 0; i <= 9; i++) engine.ProcessBar(bars, i);

        var armed = Assert.Single(engine.ArmedSweeps);
        Assert.Equal(PoolState.Consumed, armed.Pool.State);
        Assert.Equal(9, armed.Pool.ConsumedBarIndex);
    }
}
