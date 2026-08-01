using StopHunt.Core;
using StopHunt.Core.Detectors;
using Xunit;

namespace StopHunt.Core.Tests.Detectors;

public class SwingPoolDetectorTests
{
    private static (SwingPoolDetector Detector, List<LiquidityPool> Pools) Run(
        IReadOnlyList<Bar> bars, StopHuntSettings? settings = null)
    {
        settings ??= new StopHuntSettings();
        var nextId = 0;
        var detector = new SwingPoolDetector(settings, () => nextId++);
        var pools = new List<LiquidityPool>();

        for (var i = 0; i < bars.Count; i++)
            pools.AddRange(detector.OnBar(bars, i));

        return (detector, pools);
    }

    [Fact]
    public void DetectsASwingHighOnceTheRightHandBarsConfirmIt()
    {
        // Peak at index 2, two bars of padding either side (SwingStrength = 2).
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)                 // the peak
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        var high = Assert.Single(pools, p => p.Side == PoolSide.BuySide);
        Assert.Equal(20m, high.Price);
        Assert.Equal(PoolType.SingleSwing, high.Type);
        Assert.Equal(2, high.CreatedBarIndex);
    }

    [Fact]
    public void DetectsASwingLow()
    {
        var bars = BarBuilder.Create()
            .Bar(20m, 19m).Bar(19m, 18m)
            .Bar(11m, 10m)                 // the trough
            .Bar(19m, 18m).Bar(20m, 19m)
            .Build();

        var (_, pools) = Run(bars);

        var low = Assert.Single(pools, p => p.Side == PoolSide.SellSide);
        Assert.Equal(10m, low.Price);
        Assert.Equal(2, low.CreatedBarIndex);
    }

    [Fact]
    public void DoesNotEmitASwingBeforeTheRightHandWindowIsComplete()
    {
        // Peak at index 2 but only one bar to its right: not yet confirmable.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m).Bar(20m, 19m).Bar(11m, 10m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Empty(pools);
    }

    [Fact]
    public void PlateauIsNotASwingBecauseTheComparisonIsStrict()
    {
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m).Bar(20m, 19m)   // equal highs side by side
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.DoesNotContain(pools, p => p.Side == PoolSide.BuySide);
    }

    [Fact]
    public void TwoSwingHighsWithinToleranceBecomeOneEqualHighPool()
    {
        // Tolerance 8 ticks x 0.25 = 2.00 points. The two peaks differ by 1.00.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)                 // peak 1
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(21m, 20m)                 // peak 2, 1.00 above peak 1
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        var buySide = pools.Where(p => p.Side == PoolSide.BuySide).ToList();
        Assert.Single(buySide);
        Assert.Equal(PoolType.EqualHighLow, buySide[0].Type);
        Assert.Equal(2, buySide[0].TouchCount);
    }

    [Fact]
    public void AnEqualHighClusterSitsAtTheOutermostExtremeNotTheMean()
    {
        // The stops rest above the highest high, not at the average of the cluster.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(21m, 20m)
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Equal(21m, pools.Single(p => p.Side == PoolSide.BuySide).Price);
    }

    [Fact]
    public void AnEqualLowClusterSitsAtTheLowestLow()
    {
        var bars = BarBuilder.Create()
            .Bar(20m, 19m).Bar(19m, 18m)
            .Bar(11m, 10m)
            .Bar(19m, 18m).Bar(19m, 18m)
            .Bar(10m, 9m)
            .Bar(19m, 18m).Bar(20m, 19m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Equal(9m, pools.Single(p => p.Side == PoolSide.SellSide).Price);
    }

    [Fact]
    public void SwingHighsOutsideToleranceStayTwoSeparatePools()
    {
        // 20.00 and 30.00 are far beyond the 2.00 point tolerance.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(30m, 29m)
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        var buySide = pools.Where(p => p.Side == PoolSide.BuySide).ToList();
        Assert.Equal(2, buySide.Count);
        Assert.All(buySide, p => Assert.Equal(PoolType.SingleSwing, p.Type));
    }

    [Fact]
    public void HighsAndLowsAtTheSamePriceNeverCluster()
    {
        // A swing high and a swing low at the same price hold opposite stops, so they
        // must stay separate pools however close they sit.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)                 // 2: swing high at 20
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(30m, 25m).Bar(31m, 26m)   // lift price so a trough can form at 20
            .Bar(28m, 20m)                 // 7: swing low at 20
            .Bar(32m, 25m).Bar(33m, 26m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Equal(20m, pools.Single(p => p.Side == PoolSide.BuySide).Price);
        Assert.Equal(20m, pools.Single(p => p.Side == PoolSide.SellSide).Price);
        Assert.All(pools, p => Assert.Equal(PoolType.SingleSwing, p.Type));
    }

    [Fact]
    public void ResetClearsClusterMemory()
    {
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m).Bar(20m, 19m).Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new SwingPoolDetector(settings, () => nextId++);

        for (var i = 0; i < bars.Count; i++) detector.OnBar(bars, i);
        detector.Reset();

        var afterReset = new List<LiquidityPool>();
        for (var i = 0; i < bars.Count; i++) afterReset.AddRange(detector.OnBar(bars, i));

        // Same input produces the same fresh pool, not a cluster with the pre-reset one.
        Assert.Single(afterReset);
        Assert.Equal(PoolType.SingleSwing, afterReset[0].Type);
    }

    [Fact]
    public void HonoursACustomSwingStrength()
    {
        var settings = new StopHuntSettings { SwingStrength = 1 };
        var bars = BarBuilder.Create()
            .Bar(11m, 10m).Bar(20m, 19m).Bar(11m, 10m)
            .Build();

        var (_, pools) = Run(bars, settings);

        Assert.Single(pools, p => p.Price == 20m);
    }
}
