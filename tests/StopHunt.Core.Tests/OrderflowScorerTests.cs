using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class OrderflowScorerTests
{
    private const decimal Level = 20000m;

    private static LiquidityPool Pool(PoolSide side = PoolSide.BuySide) => new()
    {
        Id = 1,
        Side = side,
        Price = Level,
        Type = PoolType.EqualHighLow,
        CreatedBarIndex = 0,
        CreatedTimeUtc = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc)
    };

    private static SweepGeometry Geometry(
        int armBar = 1,
        int confirmBar = 1,
        decimal extreme = Level + 1m,
        PoolSide side = PoolSide.BuySide,
        double seconds = 60d,
        double speed = 0.5d)
    {
        var start = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
        return new SweepGeometry(
            Pool(side), side, armBar, confirmBar,
            start.AddMinutes(armBar), start.AddMinutes(confirmBar + 1),
            extreme, PenetrationTicks: 4m, SecondsBeyond: seconds, ReclaimSpeedTicksPerSec: speed);
    }

    /// <summary>Bar 0 is padding for the volume average; bar 1 carries the sweep footprint.</summary>
    private static IReadOnlyList<Bar> BarsWithSweepLevels(
        params (decimal Price, decimal Bid, decimal Ask)[] cells)
        => BarBuilder.Create()
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m)
            .WithLevels(cells)
            .Build();

    // ---- Trapped volume and delta ----

    [Fact]
    public void TrappedVolumeCountsOnlyLevelsBeyondThePool()
    {
        var bars = BarsWithSweepLevels(
            (Level - 0.25m, 50m, 50m),     // below the level, not trapped
            (Level, 10m, 10m),             // at the level, not beyond
            (Level + 0.25m, 20m, 30m),
            (Level + 0.50m, 5m, 15m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry());

        Assert.Equal(70m, metrics.TrappedVolume);   // 50 + 20
    }

    [Fact]
    public void SweepDeltaSumsAggressionBeyondTheLevel()
    {
        var bars = BarsWithSweepLevels(
            (Level + 0.25m, 20m, 30m),     // delta +10
            (Level + 0.50m, 5m, 15m));     // delta +10

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry());

        Assert.Equal(20m, metrics.SweepDelta);
    }

    [Fact]
    public void SellSideCountsLevelsBelowThePool()
    {
        var bars = BarBuilder.Create()
            .Bar(Level + 5m, Level, volume: 100m)
            .Bar(Level + 2m, Level - 2m)
            .WithLevels((Level - 0.50m, 30m, 10m), (Level, 5m, 5m), (Level + 0.25m, 9m, 9m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(side: PoolSide.SellSide, extreme: Level - 0.50m));

        Assert.Equal(40m, metrics.TrappedVolume);
        Assert.Equal(-20m, metrics.SweepDelta);
    }

    [Fact]
    public void MetricsAggregateAcrossEveryBarInTheWindow()
    {
        var bars = BarBuilder.Create()
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 10m, 10m))
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 10m, 10m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 1, confirmBar: 2));

        Assert.Equal(40m, metrics.TrappedVolume);
    }

    // ---- Absorption ----

    [Fact]
    public void AbsorptionRatioComparesTheExtremeCellToItsNeighbours()
    {
        // Extreme cell 300 against three neighbours averaging 100 -> ratio 3.
        var bars = BarsWithSweepLevels(
            (Level + 0.25m, 50m, 50m),
            (Level + 0.50m, 50m, 50m),
            (Level + 0.75m, 50m, 50m),
            (Level + 1.00m, 150m, 150m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 1.00m));

        Assert.Equal(3d, metrics.AbsorptionRatio, precision: 6);
    }

    [Fact]
    public void AbsorptionIsNeutralWhenThereAreNoNeighbourCells()
    {
        var bars = BarsWithSweepLevels((Level + 0.25m, 100m, 100m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 0.25m));

        Assert.Equal(1d, metrics.AbsorptionRatio);
    }

    // ---- Failed imbalances ----

    [Fact]
    public void CountsStackedBuyImbalancesAboveTheLevel()
    {
        // Ask at price p against bid at p-1: 90 vs 10 and 90 vs 10 are both 3x or better.
        var bars = BarsWithSweepLevels(
            (Level, 10m, 10m),
            (Level + 0.25m, 10m, 90m),
            (Level + 0.50m, 10m, 90m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 0.50m));

        Assert.Equal(2, metrics.FailedImbalanceCount);
    }

    [Fact]
    public void BalancedFootprintProducesNoImbalances()
    {
        var bars = BarsWithSweepLevels(
            (Level, 50m, 50m),
            (Level + 0.25m, 50m, 50m),
            (Level + 0.50m, 50m, 50m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 0.50m));

        Assert.Equal(0, metrics.FailedImbalanceCount);
    }

    [Fact]
    public void ImbalancesAcrossAGapInTheFootprintAreNotCounted()
    {
        // Level+0.50 is missing - a zero-volume tick the footprint never recorded. The
        // cell at Level+0.75 is therefore two ticks from its nearest surviving neighbour
        // (Level+0.25), not one, and must not be counted even though the ratio would
        // otherwise qualify (90 vs 10).
        var bars = BarsWithSweepLevels(
            (Level, 10m, 10m),
            (Level + 0.25m, 10m, 90m),
            (Level + 0.75m, 10m, 90m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 0.75m));

        Assert.Equal(1, metrics.FailedImbalanceCount);   // only the genuinely adjacent pair
    }

    [Fact]
    public void CountsStackedSellImbalancesBelowTheLevel()
    {
        // Mirrors the buy-side stacking test, and also covers the adjacency fix: Level-0.75
        // is missing, so the extreme cell at Level-1.00 is two ticks from its nearest
        // surviving neighbour and must not count despite an otherwise qualifying ratio.
        var bars = BarBuilder.Create()
            .Bar(Level + 5m, Level, volume: 100m)
            .Bar(Level + 2m, Level - 2m)
            .WithLevels(
                (Level, 10m, 10m),
                (Level - 0.25m, 90m, 10m),
                (Level - 0.50m, 90m, 10m),
                (Level - 1.00m, 90m, 10m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(side: PoolSide.SellSide, extreme: Level - 1.00m));

        Assert.Equal(2, metrics.FailedImbalanceCount);
    }

    // ---- Volume ratio ----

    [Fact]
    public void VolumeRatioComparesPerBarVolumeAgainstThePrecedingAverage()
    {
        var bars = BarBuilder.Create()
            .Flat(0, 0m, 0m)
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 125m, 125m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 2, confirmBar: 2));

        Assert.Equal(2.5d, metrics.VolumeRatio, precision: 6);
    }

    [Fact]
    public void VolumeRatioIsNeutralWhenThereIsNoHistory()
    {
        var bars = BarBuilder.Create()
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 50m, 50m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 0, confirmBar: 0));

        Assert.Equal(1d, metrics.VolumeRatio);
    }

    [Fact]
    public void ALongerSweepIsNotTreatedAsAVolumeSpikeForItsLengthAlone()
    {
        // Two bars at exactly the average rate must still score a ratio of 1.
        var bars = BarBuilder.Create()
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 50m, 50m))
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 50m, 50m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 2, confirmBar: 3));

        Assert.Equal(1d, metrics.VolumeRatio, precision: 6);
    }

    // ---- Score ----

    [Fact]
    public void ScoreIsZeroWhenNothingConfirms()
    {
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(0m, 0m, AbsorptionRatio: 1d, VolumeRatio: 1d, 0);

        Assert.Equal(0d, scorer.ComputeScore(metrics, Geometry(speed: 0d)));
    }

    [Fact]
    public void ScoreIsTenWhenEveryComponentSaturates()
    {
        var settings = new StopHuntSettings();
        var scorer = new OrderflowScorer(settings);
        var metrics = new OrderflowMetrics(
            TrappedVolume: 1000m,
            SweepDelta: 1000m,
            AbsorptionRatio: 10d,
            VolumeRatio: 10d,
            FailedImbalanceCount: 10);

        Assert.Equal(10d, scorer.ComputeScore(metrics, Geometry(speed: 100d)), precision: 6);
    }

    [Fact]
    public void OnlyDeltaInTheDirectionOfTheTrapCounts()
    {
        // Buy-side sweep: aggressive buying into the high is the signal that those buyers
        // were the stops. Aggressive selling up there means something else happened.
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var trapped = new OrderflowMetrics(100m, SweepDelta: 100m, 1d, 1d, 0);
        var inverted = new OrderflowMetrics(100m, SweepDelta: -100m, 1d, 1d, 0);

        Assert.True(scorer.ComputeScore(trapped, Geometry(speed: 0d)) > 0d);
        Assert.Equal(0d, scorer.ComputeScore(inverted, Geometry(speed: 0d)));
    }

    [Fact]
    public void SellSideDeltaDivergenceUsesTheOppositeSign()
    {
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(100m, SweepDelta: -100m, 1d, 1d, 0);

        Assert.True(scorer.ComputeScore(metrics, Geometry(side: PoolSide.SellSide, speed: 0d)) > 0d);
    }

    [Fact]
    public void ScoreStaysOnTheZeroToTenScaleWhenWeightsAreEdited()
    {
        // The user is expected to retune these against live charts, so the scale must
        // survive weights that do not sum to one.
        var settings = new StopHuntSettings
        {
            WeightDeltaDivergence = 3.0,
            WeightAbsorption = 3.0,
            WeightVolumeSpike = 3.0,
            WeightFailedImbalances = 3.0,
            WeightReclaimSpeed = 3.0
        };
        var metrics = new OrderflowMetrics(1000m, 1000m, 10d, 10d, 10);

        Assert.Equal(10d, new OrderflowScorer(settings).ComputeScore(metrics, Geometry(speed: 100d)),
                     precision: 6);
    }

    [Fact]
    public void ScoreIsZeroWhenAllWeightsAreZero()
    {
        var settings = new StopHuntSettings
        {
            WeightDeltaDivergence = 0, WeightAbsorption = 0, WeightVolumeSpike = 0,
            WeightFailedImbalances = 0, WeightReclaimSpeed = 0
        };
        var metrics = new OrderflowMetrics(1000m, 1000m, 10d, 10d, 10);

        Assert.Equal(0d, new OrderflowScorer(settings).ComputeScore(metrics, Geometry(speed: 100d)));
    }

    // ---- Degradation ----

    [Fact]
    public void BarsWithoutFootprintYieldZeroedOrderflowMetrics()
    {
        var bars = BarBuilder.Create().Bar(Level, Level - 5m).Bar(Level + 2m, Level - 2m).Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry());

        Assert.Equal(0m, metrics.TrappedVolume);
        Assert.Equal(0m, metrics.SweepDelta);
        Assert.Equal(1d, metrics.AbsorptionRatio);
        Assert.Equal(1d, metrics.VolumeRatio);
        Assert.Equal(0, metrics.FailedImbalanceCount);
    }

    [Fact]
    public void ReclaimSpeedStillScoresWhenFootprintIsMissing()
    {
        // The geometry is sound even without footprint, so the event should not be
        // silently graded as worthless.
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(0m, 0m, 1d, 1d, 0);

        Assert.True(scorer.ComputeScore(metrics, Geometry(speed: 100d)) > 0d);
    }

    [Fact]
    public void AnInstantReclaimScoresFullSpeed()
    {
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(0m, 0m, 1d, 1d, 0);
        var settings = new StopHuntSettings();

        var score = scorer.ComputeScore(metrics, Geometry(seconds: 0d, speed: 0d));

        Assert.Equal(10d * settings.WeightReclaimSpeed, score, precision: 6);
    }
}
