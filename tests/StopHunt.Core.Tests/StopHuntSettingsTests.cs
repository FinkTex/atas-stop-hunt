using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class StopHuntSettingsTests
{
    [Fact]
    public void DefaultsAreCalibratedForNq()
    {
        var s = new StopHuntSettings();

        Assert.Equal(0.25m, s.TickSize);
        Assert.Equal(8, s.EqualLevelToleranceTicks);
        Assert.Equal(12, s.MergeToleranceTicks);
        Assert.Equal(10, s.ReclaimBufferTicks);
        Assert.Equal(2, s.MinPenetrationTicks);
        Assert.Equal(160, s.ProminenceRefTicks);
        Assert.Equal(300, s.ReturnWindowSeconds);
        Assert.Equal(0, s.MaxReturnBars);
    }

    [Fact]
    public void ScoreWeightsSumToOne()
    {
        var s = new StopHuntSettings();

        Assert.Equal(1.0, s.WeightDeltaDivergence + s.WeightAbsorption + s.WeightVolumeSpike
                          + s.WeightFailedImbalances + s.WeightReclaimSpeed, precision: 6);
    }

    [Fact]
    public void TypeWeightLookupCoversEveryPoolType()
    {
        var s = new StopHuntSettings();

        foreach (var type in Enum.GetValues<PoolType>())
            Assert.True(s.GetTypeWeight(type) > 0m, $"{type} has no weight");
    }

    [Fact]
    public void TypeWeightsRankEqualHighsHighestAndSingleSwingLowest()
    {
        var s = new StopHuntSettings();

        Assert.Equal(7.0m, s.GetTypeWeight(PoolType.EqualHighLow));
        Assert.Equal(3.0m, s.GetTypeWeight(PoolType.SingleSwing));
        Assert.True(s.GetTypeWeight(PoolType.EqualHighLow) > s.GetTypeWeight(PoolType.OvernightHighLow));
        Assert.True(s.GetTypeWeight(PoolType.OvernightHighLow) > s.GetTypeWeight(PoolType.SingleSwing));
    }

    [Fact]
    public void TicksToPriceUsesTickSize()
    {
        var s = new StopHuntSettings { TickSize = 0.25m };

        Assert.Equal(2.00m, s.TicksToPrice(8));
        Assert.Equal(2.50m, s.TicksToPrice(10));
    }

    [Fact]
    public void PriceToTicksIsTheInverse()
    {
        var s = new StopHuntSettings { TickSize = 0.25m };

        Assert.Equal(8m, s.PriceToTicks(2.00m));
        Assert.Equal(40m, s.PriceToTicks(10.00m));
    }

    [Fact]
    public void PriceToTicksReturnsZeroWhenTickSizeIsZero()
    {
        // Guards against a feed that reports no tick size: better a flat zero than a divide-by-zero.
        var s = new StopHuntSettings { TickSize = 0m };

        Assert.Equal(0m, s.PriceToTicks(5m));
    }
}
