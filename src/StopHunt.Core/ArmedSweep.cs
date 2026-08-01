namespace StopHunt.Core;

/// <summary>A penetration in progress: price is through the level and the return clock is running.</summary>
public sealed class ArmedSweep
{
    public required LiquidityPool Pool { get; init; }
    public required int ArmBarIndex { get; init; }
    public required DateTime ArmTimeUtc { get; init; }

    /// <summary>Furthest price reached beyond the level so far.</summary>
    public required decimal ExtremePrice { get; set; }

    public SweepState State { get; set; } = SweepState.Armed;
}
