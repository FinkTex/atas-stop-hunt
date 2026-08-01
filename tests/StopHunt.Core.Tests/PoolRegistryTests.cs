using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class PoolRegistryTests
{
    private static LiquidityPool Pool(
        decimal price,
        PoolSide side = PoolSide.BuySide,
        PoolType type = PoolType.SingleSwing,
        int id = 1,
        int createdBar = 0,
        int touches = 1) => new()
    {
        Id = id,
        Side = side,
        Price = price,
        Type = type,
        CreatedBarIndex = createdBar,
        CreatedTimeUtc = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc),
        TouchCount = touches
    };

    // ---- Merging ----

    [Fact]
    public void PoolsWithinMergeToleranceCollapseIntoOne()
    {
        // Merge tolerance 12 ticks x 0.25 = 3.00 points.
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1), 0);
        registry.Add(Pool(20002m, id: 2), 0);

        Assert.Single(registry.ActivePools);
    }

    [Fact]
    public void PoolsOutsideMergeToleranceStaySeparate()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1), 0);
        registry.Add(Pool(20010m, id: 2), 0);

        Assert.Equal(2, registry.ActivePools.Count);
    }

    [Fact]
    public void PoolsOnOppositeSidesNeverMerge()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, PoolSide.BuySide, id: 1), 0);
        registry.Add(Pool(20000m, PoolSide.SellSide, id: 2), 0);

        Assert.Equal(2, registry.ActivePools.Count);
    }

    [Fact]
    public void MergedPoolKeepsTheOutermostPriceOnTheBuySide()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, PoolSide.BuySide, id: 1), 0);
        registry.Add(Pool(20002m, PoolSide.BuySide, id: 2), 0);

        Assert.Equal(20002m, registry.ActivePools[0].Price);
    }

    [Fact]
    public void MergedPoolKeepsTheOutermostPriceOnTheSellSide()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, PoolSide.SellSide, id: 1), 0);
        registry.Add(Pool(19998m, PoolSide.SellSide, id: 2), 0);

        Assert.Equal(19998m, registry.ActivePools[0].Price);
    }

    [Fact]
    public void MergedPoolAdoptsTheStrongerType()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, type: PoolType.SingleSwing, id: 1), 0);
        registry.Add(Pool(20001m, type: PoolType.OvernightHighLow, id: 2), 0);

        Assert.Equal(PoolType.OvernightHighLow, registry.ActivePools[0].Type);
    }

    [Fact]
    public void MergedPoolSumsTouchCounts()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1, touches: 2), 0);
        registry.Add(Pool(20001m, id: 2, touches: 3), 0);

        Assert.Equal(5, registry.ActivePools[0].TouchCount);
    }

    [Fact]
    public void MergeSurvivorIsTheOlderPool()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1, createdBar: 50), 0);
        registry.Add(Pool(20001m, id: 2, createdBar: 10), 0);

        Assert.Equal(10, registry.ActivePools[0].CreatedBarIndex);
    }

    [Fact]
    public void ConsumedPoolsDoNotAbsorbNewOnes()
    {
        // A fresh swing at a swept level is a new pool with its own touch history,
        // not a revival of the one whose liquidity is already gone.
        var registry = new PoolRegistry(new StopHuntSettings());
        var old = Pool(20000m, id: 1);
        registry.Add(old, 0);
        registry.MarkConsumed(old, barIndex: 5);

        registry.Add(Pool(20001m, id: 2), 0);

        Assert.Single(registry.ActivePools);
        Assert.Equal(2, registry.ActivePools[0].Id);
        Assert.Equal(1, registry.ActivePools[0].TouchCount);
    }

    // ---- Touch counting ----

    [Fact]
    public void ApproachingAndLeavingALevelCountsAsOneTouch()
    {
        var settings = new StopHuntSettings();
        var registry = new PoolRegistry(settings);
        registry.Add(Pool(20000m, PoolSide.BuySide), 0);

        // Approach: high within tolerance (2.00) but below the level.
        registry.OnBar(BarBuilder.Create().Bar(19999m, 19995m).Build()[0], 1);
        // Depart: more than 2 x tolerance (4.00) away.
        registry.OnBar(BarBuilder.Create().Bar(19990m, 19985m).Build()[0], 2);

        Assert.Equal(2, registry.ActivePools[0].TouchCount);
    }

    [Fact]
    public void SawingAtTheLevelDoesNotInflateTheTouchCount()
    {
        // The hysteresis exists precisely for this: without it, chop at the level
        // would make every pool look heavily defended.
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide), 0);

        for (var i = 1; i <= 10; i++)
            registry.OnBar(BarBuilder.Create().Bar(19999m, 19998m).Build()[0], i);

        Assert.Equal(1, registry.ActivePools[0].TouchCount);
    }

    [Fact]
    public void LeavingWithoutApproachingDoesNotCount()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide), 0);

        registry.OnBar(BarBuilder.Create().Bar(19950m, 19940m).Build()[0], 1);

        Assert.Equal(1, registry.ActivePools[0].TouchCount);
    }

    [Fact]
    public void DepartingLessThanTwiceToleranceDoesNotCountTheTouchYet()
    {
        // Tolerance is 8 ticks x 0.25 = 2.00 points, so the 2x threshold sits at 4.00.
        // A departure of 3.00 clears the 1x tolerance but not the 2x threshold: a naive
        // implementation using `distance > tolerance` would wrongly score this as a touch.
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide), 0);

        // Approach: high within tolerance (2.00) but below the level.
        registry.OnBar(BarBuilder.Create().Bar(19999m, 19995m).Build()[0], 1);
        // Depart 3.00 points: past 1x tolerance (2.00), short of the 2x threshold (4.00).
        registry.OnBar(BarBuilder.Create().Bar(19997m, 19996m).Build()[0], 2);

        Assert.Equal(1, registry.ActivePools[0].TouchCount);

        // Depart further, past the 2x threshold: the pending touch is still live and now scores.
        registry.OnBar(BarBuilder.Create().Bar(19995m, 19994m).Build()[0], 3);

        Assert.Equal(2, registry.ActivePools[0].TouchCount);
    }

    // ---- Prominence ----

    [Fact]
    public void ProminenceTracksHowFarPriceTravelledAwayFromABuySidePool()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide), 0);

        registry.OnBar(BarBuilder.Create().Bar(19990m, 19980m).Build()[0], 1);

        // 20000 - 19980 = 20.00 points = 80 ticks
        Assert.Equal(80m, registry.ActivePools[0].MaxProminenceTicks);
    }

    [Fact]
    public void ProminenceOnlyEverGrows()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide), 0);

        registry.OnBar(BarBuilder.Create().Bar(19990m, 19980m).Build()[0], 1);
        registry.OnBar(BarBuilder.Create().Bar(19999m, 19998m).Build()[0], 2);

        Assert.Equal(80m, registry.ActivePools[0].MaxProminenceTicks);
    }

    [Fact]
    public void ProminenceTracksUpwardTravelForASellSidePool()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.SellSide), 0);

        registry.OnBar(BarBuilder.Create().Bar(20020m, 20010m).Build()[0], 1);

        Assert.Equal(80m, registry.ActivePools[0].MaxProminenceTicks);
    }

    // ---- Ageing ----

    [Fact]
    public void PoolsOlderThanMaxPoolAgeAreRemoved()
    {
        var settings = new StopHuntSettings { MaxPoolAgeBars = 10 };
        var registry = new PoolRegistry(settings);
        registry.Add(Pool(20000m, createdBar: 0), 0);

        registry.OnBar(BarBuilder.Create().Bar(20000m, 19999m).Build()[0], 11);

        Assert.Empty(registry.AllPools);
    }

    [Fact]
    public void APoolPublishedLongAfterItFormedSurvivesItsPublicationBar()
    {
        // Session and reference-level pools only publish when their period closes -- a PDH
        // can form at bar 0 and not enter the registry until bar 1380. Ageing must measure
        // staleness from when the pool was published (this Add call), not from when its
        // level formed (CreatedBarIndex): against the old CreatedBarIndex-based eviction,
        // barIndex(500) - createdBar(0) = 500 > MaxPoolAgeBars(10) would have dropped this
        // pool on the very bar it arrived.
        var settings = new StopHuntSettings { MaxPoolAgeBars = 10 };
        var registry = new PoolRegistry(settings);

        registry.Add(Pool(20000m, createdBar: 0), 500);

        registry.OnBar(BarBuilder.Create().Bar(20000m, 19999m).Build()[0], 500);

        Assert.Single(registry.AllPools);
    }

    [Fact]
    public void ConsumedPoolsStayVisibleForTheConfiguredNumberOfBars()
    {
        var settings = new StopHuntSettings { ConsumedPoolVisibleBars = 5 };
        var registry = new PoolRegistry(settings);
        var pool = Pool(20000m);
        registry.Add(pool, 0);
        registry.MarkConsumed(pool, barIndex: 10);

        registry.OnBar(BarBuilder.Create().Bar(20000m, 19999m).Build()[0], 14);
        Assert.Single(registry.AllPools);
        Assert.Empty(registry.ActivePools);

        registry.OnBar(BarBuilder.Create().Bar(20000m, 19999m).Build()[0], 16);
        Assert.Empty(registry.AllPools);
    }

    // ---- Strength ----

    [Fact]
    public void StrengthIsRefreshedEachBar()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, type: PoolType.EqualHighLow), 0);

        Assert.Equal(0m, registry.ActivePools[0].Strength);

        registry.OnBar(BarBuilder.Create().Bar(19900m, 19800m).Build()[0], 1);

        Assert.True(registry.ActivePools[0].Strength > 0m);
    }

    [Fact]
    public void ResetClearsEverything()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m), 0);

        registry.Reset();

        Assert.Empty(registry.AllPools);
    }
}
