using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class SweepTrackerTests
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

    /// <summary>One-minute bars starting at a fixed time, so a 300 second window is
    /// exactly five bars and the boundary cases are easy to line up.</summary>
    private static Bar BarAt(int index, decimal high, decimal low)
    {
        var open = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc).AddMinutes(index);
        return new Bar(index, open, open.AddMinutes(1), (high + low) / 2m, high, low,
                       (high + low) / 2m, 100m, []);
    }

    private static (SweepTracker Tracker, StopHuntSettings Settings) NewTracker(
        StopHuntSettings? settings = null)
    {
        settings ??= new StopHuntSettings();
        return (new SweepTracker(settings), settings);
    }

    // ---- Arming ----

    [Fact]
    public void ArmsWhenPenetrationReachesTheMinimumExactly()
    {
        // MinPenetrationTicks 2 x 0.25 = 0.50 above the level.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        var result = tracker.OnBar([pool], BarAt(1, Level + 0.50m, Level - 1m));

        Assert.Single(result.NewlyArmed);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void DoesNotArmOneTickShortOfTheMinimum()
    {
        var (tracker, _) = NewTracker();

        var result = tracker.OnBar([Pool()], BarAt(1, Level + 0.25m, Level - 1m));

        Assert.Empty(result.NewlyArmed);
        Assert.Empty(tracker.ArmedSweeps);
    }

    [Fact]
    public void DoesNotArmOnATouchThatStopsAtTheLevel()
    {
        var (tracker, _) = NewTracker();

        var result = tracker.OnBar([Pool()], BarAt(1, Level, Level - 5m));

        Assert.Empty(result.NewlyArmed);
    }

    [Fact]
    public void ArmsOnlyOncePerPool()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level - 1m));
        var second = tracker.OnBar([pool], BarAt(2, Level + 3m, Level - 1m));

        Assert.Empty(second.NewlyArmed);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void IgnoresPoolsThatAreAlreadyConsumed()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();
        pool.State = PoolState.Consumed;

        var result = tracker.OnBar([pool], BarAt(1, Level + 5m, Level - 1m));

        Assert.Empty(result.NewlyArmed);
    }

    // ---- Confirming ----

    [Fact]
    public void ConfirmsWhenReclaimReachesTheBufferExactly()
    {
        // ReclaimBufferTicks 10 x 0.25 = 2.50 below the level.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 1m, Level - 2.50m));

        Assert.Single(result.Confirmed);
        Assert.Empty(tracker.ArmedSweeps);
    }

    [Fact]
    public void DoesNotConfirmOneTickShortOfTheBuffer()
    {
        // The buffer exists to filter chop right at the edge, so 'nearly back' is not back.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 1m, Level - 2.25m));

        Assert.Empty(result.Confirmed);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void ArmAndReclaimInsideOneBarStillConfirms()
    {
        var (tracker, _) = NewTracker();

        var result = tracker.OnBar([Pool()], BarAt(1, Level + 5m, Level - 5m));

        Assert.Single(result.NewlyArmed);
        Assert.Single(result.Confirmed);
    }

    // ---- Expiry ----

    [Fact]
    public void ExpiresOnceTheWindowIsExceeded()
    {
        // Window 300s. Armed at bar 1 (00:01), bar 6 closes at 00:07 = 360s later.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        for (var i = 2; i <= 5; i++) tracker.OnBar([pool], BarAt(i, Level + 2m, Level + 1m));

        var result = tracker.OnBar([pool], BarAt(6, Level + 2m, Level + 1m));

        Assert.Single(result.Expired);
        Assert.Empty(tracker.ArmedSweeps);
    }

    [Fact]
    public void SurvivesExactlyAtTheWindowBoundary()
    {
        // Armed at 00:01, bar 5 closes at 00:06 = exactly 300s. The check is strictly
        // greater than, so this is still alive.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        for (var i = 2; i <= 4; i++) tracker.OnBar([pool], BarAt(i, Level + 2m, Level + 1m));

        var result = tracker.OnBar([pool], BarAt(5, Level + 2m, Level + 1m));

        Assert.Empty(result.Expired);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void ReclaimBeatsExpiryWhenBothLandOnTheSameBar()
    {
        // Deliberate precedence: if the market came back, it was a hunt, even if the
        // bar that brought it back is also the one that runs out the clock.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        for (var i = 2; i <= 5; i++) tracker.OnBar([pool], BarAt(i, Level + 2m, Level + 1m));

        var result = tracker.OnBar([pool], BarAt(6, Level + 2m, Level - 5m));

        Assert.Single(result.Confirmed);
        Assert.Empty(result.Expired);
    }

    [Fact]
    public void MaxReturnBarsCapsTheWindowWhenSet()
    {
        var (tracker, _) = NewTracker(new StopHuntSettings { MaxReturnBars = 2 });
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        tracker.OnBar([pool], BarAt(2, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(4, Level + 2m, Level + 1m));

        Assert.Single(result.Expired);
    }

    [Fact]
    public void MaxReturnBarsIsIgnoredWhenZero()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 2m, Level + 1m));

        Assert.Empty(result.Expired);
    }

    // ---- Metrics ----

    [Fact]
    public void TracksTheFurthestExtremeReached()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        tracker.OnBar([pool], BarAt(2, Level + 7m, Level + 1m));
        tracker.OnBar([pool], BarAt(3, Level + 3m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(4, Level + 1m, Level - 5m));

        Assert.Equal(Level + 7m, result.Confirmed[0].ExtremePrice);
    }

    [Fact]
    public void ReportsPenetrationInTicks()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 5m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 1m, Level - 5m));

        Assert.Equal(20m, result.Confirmed[0].PenetrationTicks);   // 5.00 / 0.25
    }

    [Fact]
    public void ReportsSecondsBeyondTheLevel()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 5m, Level + 1m));   // opens 00:01
        var result = tracker.OnBar([pool], BarAt(3, Level + 1m, Level - 5m));   // closes 00:04

        Assert.Equal(180d, result.Confirmed[0].SecondsBeyond);
    }

    [Fact]
    public void ReclaimSpeedIsPenetrationOverDuration()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 5m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(3, Level + 1m, Level - 5m));

        Assert.Equal(20d / 180d, result.Confirmed[0].ReclaimSpeedTicksPerSec, precision: 6);
    }

    // ---- Sell side ----

    [Fact]
    public void MirrorsTheWholeCycleOnTheSellSide()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool(PoolSide.SellSide);

        var armed = tracker.OnBar([pool], BarAt(1, Level - 1m, Level - 0.50m));
        Assert.Single(armed.NewlyArmed);

        var confirmed = tracker.OnBar([pool], BarAt(2, Level + 2.50m, Level - 1m));
        Assert.Single(confirmed.Confirmed);
        Assert.Equal(PoolSide.SellSide, confirmed.Confirmed[0].Side);
    }

    [Fact]
    public void SellSideExtremeIsTheLowestLow()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool(PoolSide.SellSide);

        tracker.OnBar([pool], BarAt(1, Level - 1m, Level - 3m));
        tracker.OnBar([pool], BarAt(2, Level - 1m, Level - 9m));
        var result = tracker.OnBar([pool], BarAt(3, Level + 3m, Level - 2m));

        Assert.Equal(Level - 9m, result.Confirmed[0].ExtremePrice);
        Assert.Equal(36m, result.Confirmed[0].PenetrationTicks);
    }

    [Fact]
    public void ResetClearsArmedSweeps()
    {
        var (tracker, _) = NewTracker();
        tracker.OnBar([Pool()], BarAt(1, Level + 2m, Level + 1m));

        tracker.Reset();

        Assert.Empty(tracker.ArmedSweeps);
    }
}
