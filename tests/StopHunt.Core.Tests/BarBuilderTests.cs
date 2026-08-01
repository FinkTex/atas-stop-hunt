using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class BarBuilderTests
{
    [Fact]
    public void AssignsSequentialIndices()
    {
        var bars = BarBuilder.Create().Bar(10m, 9m).Bar(11m, 10m).Bar(12m, 11m).Build();

        Assert.Equal([0, 1, 2], bars.Select(b => b.Index));
    }

    [Fact]
    public void AdvancesClockByBarLength()
    {
        var bars = BarBuilder.Create()
            .StartingAt(new DateTime(2026, 1, 5, 14, 0, 0, DateTimeKind.Utc))
            .WithBarLength(TimeSpan.FromMinutes(5))
            .Bar(10m, 9m)
            .Bar(11m, 10m)
            .Build();

        Assert.Equal(new DateTime(2026, 1, 5, 14, 0, 0, DateTimeKind.Utc), bars[0].OpenTimeUtc);
        Assert.Equal(new DateTime(2026, 1, 5, 14, 5, 0, DateTimeKind.Utc), bars[1].OpenTimeUtc);
        Assert.Equal(new DateTime(2026, 1, 5, 14, 10, 0, DateTimeKind.Utc), bars[1].CloseTimeUtc);
    }

    [Fact]
    public void DefaultsOpenAndCloseToRangeMidpoint()
    {
        var bar = BarBuilder.Create().Bar(high: 12m, low: 10m).Build()[0];

        Assert.Equal(11m, bar.Open);
        Assert.Equal(11m, bar.Close);
    }

    [Fact]
    public void BarsWithoutLevelsReportNoFootprint()
    {
        var bar = BarBuilder.Create().Bar(10m, 9m).Build()[0];

        Assert.False(bar.HasFootprint);
        Assert.Empty(bar.Levels);
    }

    [Fact]
    public void WithLevelsSortsByPriceAndRecomputesVolume()
    {
        var bar = BarBuilder.Create()
            .Bar(12m, 10m)
            .WithLevels((12m, 5m, 20m), (10m, 30m, 4m), (11m, 8m, 8m))
            .Build()[0];

        Assert.True(bar.HasFootprint);
        Assert.Equal([10m, 11m, 12m], bar.Levels.Select(l => l.Price));
        Assert.Equal(75m, bar.Volume);
    }

    [Fact]
    public void PriceLevelComputesVolumeAndDelta()
    {
        var level = new PriceLevel(100m, BidVolume: 30m, AskVolume: 50m);

        Assert.Equal(80m, level.Volume);
        Assert.Equal(20m, level.Delta);
    }

    [Fact]
    public void WithLevelsBeforeAnyBarThrows()
    {
        Assert.Throws<InvalidOperationException>(
            () => BarBuilder.Create().WithLevels((10m, 1m, 1m)));
    }

    [Fact]
    public void FlatAddsRequestedNumberOfBars()
    {
        var bars = BarBuilder.Create().Flat(4, 10m, 9m).Build();

        Assert.Equal(4, bars.Count);
        Assert.All(bars, b => Assert.Equal(10m, b.High));
    }
}
