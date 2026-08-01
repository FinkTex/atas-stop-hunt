namespace StopHunt.Core;

/// <summary>A price level with suspected stop concentration.</summary>
public sealed class LiquidityPool
{
    public required int Id { get; init; }
    public required PoolSide Side { get; init; }
    public required int CreatedBarIndex { get; init; }
    public required DateTime CreatedTimeUtc { get; init; }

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
