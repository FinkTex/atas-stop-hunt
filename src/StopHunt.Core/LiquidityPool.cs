namespace StopHunt.Core;

/// <summary>A price level with suspected stop concentration.</summary>
public sealed class LiquidityPool
{
    public required int Id { get; init; }
    public required PoolSide Side { get; init; }
    public required int CreatedBarIndex { get; init; }
    public required DateTime CreatedTimeUtc { get; init; }

    /// <summary>Bar index at which this pool object last entered the registry's active set.
    /// Distinct from <see cref="CreatedBarIndex"/>: a session/day/week extreme is only
    /// published once its period closes, which can be hundreds or thousands of bars after
    /// the bar that actually made the extreme. <c>PoolRegistry</c> ages active pools out by
    /// <c>MaxPoolAgeBars</c> measured from here, not from formation time — a level that took
    /// long to form has not, for that reason alone, had any chance to go stale <em>in the
    /// registry</em>. <c>PoolStrengthCalculator</c> intentionally keeps using
    /// <see cref="CreatedBarIndex"/> for its age factor, because "how old is this level"
    /// there genuinely means since it formed.</summary>
    public int PublishedBarIndex { get; set; }

    /// <summary>The level itself. For merged clusters this is the outermost extreme,
    /// not the mean — that is where the stops actually rest.</summary>
    public required decimal Price { get; set; }

    public required PoolType Type { get; set; }

    /// <summary>Rejected touches, including the one that formed the pool. Starts at 1.</summary>
    public int TouchCount { get; set; } = 1;

    /// <summary>Furthest distance in ticks price has travelled away from this level since it formed.</summary>
    public decimal MaxProminenceTicks { get; set; }

    public PoolState State { get; set; } = PoolState.Active;

    /// <summary>Bar at which price penetrated the level. -1 while still active.</summary>
    public int ConsumedBarIndex { get; set; } = -1;

    /// <summary>Cached strength 0-10, refreshed by PoolRegistry each bar.</summary>
    public decimal Strength { get; set; }

    public bool IsActive => State == PoolState.Active;
}
