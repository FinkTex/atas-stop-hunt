using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class PoolStrengthCalculatorTests
{
    private static readonly StopHuntSettings Settings = new();

    private static LiquidityPool Pool(
        PoolType type = PoolType.SingleSwing,
        int touches = 1,
        decimal prominenceTicks = 0m,
        int createdBar = 0) => new()
    {
        Id = 1,
        Side = PoolSide.BuySide,
        Price = 20000m,
        Type = type,
        CreatedBarIndex = createdBar,
        CreatedTimeUtc = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc),
        TouchCount = touches,
        MaxProminenceTicks = prominenceTicks
    };

    [Fact]
    public void BareSwingWithNoModifiersScoresItsTypeWeightTimesTheFloor()
    {
        // 3.0 (SingleSwing) x 1.0 (one touch) x 0.85 (no prominence) x 0.90 (no age) = 2.295 -> 2
        var strength = PoolStrengthCalculator.Calculate(Pool(), currentBarIndex: 0, Settings);

        Assert.Equal(2m, strength);
    }

    [Fact]
    public void EqualHighsOutrankSingleSwingsAtEqualConditions()
    {
        var swing = PoolStrengthCalculator.Calculate(Pool(PoolType.SingleSwing), 0, Settings);
        var equal = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow), 0, Settings);

        Assert.True(equal > swing);
    }

    [Fact]
    public void EachAdditionalTouchRaisesStrength()
    {
        var one = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow, touches: 1), 0, Settings);
        var two = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow, touches: 2), 0, Settings);
        var four = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow, touches: 4), 0, Settings);

        Assert.True(two > one);
        Assert.True(four > two);
    }

    [Fact]
    public void TouchFactorIsCappedSoOneLevelCannotRunAway()
    {
        // MaxTouchFactor 1.6 is reached at 4 touches (1 + 0.20 * 3). Further touches add nothing.
        var atCap = PoolStrengthCalculator.Calculate(Pool(PoolType.SingleSwing, touches: 4), 0, Settings);
        var beyond = PoolStrengthCalculator.Calculate(Pool(PoolType.SingleSwing, touches: 30), 0, Settings);

        Assert.Equal(atCap, beyond);
    }

    [Fact]
    public void ProminenceFactorPlateausAtTheReferenceDistance()
    {
        var atRef = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, prominenceTicks: Settings.ProminenceRefTicks), 0, Settings);
        var farBeyond = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, prominenceTicks: Settings.ProminenceRefTicks * 10), 0, Settings);

        Assert.Equal(atRef, farBeyond);
    }

    [Fact]
    public void AgeFactorPlateausAtAgeRefBars()
    {
        var atRef = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 0), currentBarIndex: Settings.AgeRefBars, Settings);
        var older = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 0), currentBarIndex: Settings.AgeRefBars * 5, Settings);

        Assert.Equal(atRef, older);
    }

    [Fact]
    public void StrongestPossiblePoolClampsAtTen()
    {
        // 7.0 x 1.6 x 1.15 x 1.00 = 12.88, deliberately clamped: a heavily touched,
        // prominent equal high should score the maximum.
        var strength = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, touches: 10, prominenceTicks: 1000m, createdBar: 0),
            currentBarIndex: 1000,
            Settings);

        Assert.Equal(10m, strength);
    }

    [Fact]
    public void LowerClampEnforcesMinimumOfZero()
    {
        // Drive raw genuinely negative through multiplication: negative type weight
        // (unguarded degenerate setting) produces -5 × 1.0 × 0.85 × 0.90 = -3.825.
        // The lower bound of Math.Clamp(..., 0m, 10m) is the only reason the result is 0.
        var settings = new StopHuntSettings { WeightSingleSwing = -5m };

        var strength = PoolStrengthCalculator.Calculate(Pool(), 0, settings);

        Assert.Equal(0m, strength);
    }

    [Fact]
    public void NegativeAgeIsTreatedAsZero()
    {
        // Defensive: a pool should never be older than the current bar, but a bad
        // caller must not produce a negative age factor.
        var strength = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 100), currentBarIndex: 0, Settings);

        var atZeroAge = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 0), currentBarIndex: 0, Settings);

        Assert.Equal(atZeroAge, strength);
    }
}
