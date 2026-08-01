namespace StopHunt.Core;

/// <summary>
/// A confirmed hunt, geometry only. The orderflow metrics and the score are added
/// separately so the state machine stays independent of how sweeps are graded.
/// </summary>
public sealed record SweepGeometry(
    LiquidityPool Pool,
    PoolSide Side,
    int ArmBarIndex,
    int ConfirmBarIndex,
    DateTime ArmTimeUtc,
    DateTime ConfirmTimeUtc,
    decimal ExtremePrice,
    decimal PenetrationTicks,
    double SecondsBeyond,
    double ReclaimSpeedTicksPerSec);

/// <summary>What one bar did to the tracked sweeps.</summary>
public sealed record SweepTrackerResult(
    IReadOnlyList<LiquidityPool> NewlyArmed,
    IReadOnlyList<SweepGeometry> Confirmed,
    IReadOnlyList<ArmedSweep> Expired);
