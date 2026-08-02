namespace StopHunt.Core;

/// <summary>A confirmed stop hunt: geometry, what the footprint said, and the resulting grade.</summary>
public sealed record SweepEvent(SweepGeometry Geometry, OrderflowMetrics Orderflow, double Score)
{
    public LiquidityPool Pool => Geometry.Pool;
    public PoolSide Side => Geometry.Side;
    public int ArmBarIndex => Geometry.ArmBarIndex;
    public int ConfirmBarIndex => Geometry.ConfirmBarIndex;
    public decimal ExtremePrice => Geometry.ExtremePrice;
}
