namespace StopHunt.Core;

/// <summary>
/// What the footprint says about a sweep. All values are measured over the bars from
/// arming to confirmation, and within those only over the price levels beyond the pool.
/// </summary>
/// <param name="TrappedVolume">Contracts traded beyond the level — the number of traders
/// now offside. The most legible figure in the whole indicator.</param>
/// <param name="SweepDelta">Aggressive buying minus aggressive selling beyond the level.</param>
/// <param name="AbsorptionRatio">Volume in the extreme cell against its neighbours. High
/// values are the fingerprint of a passive bot refilling the level.</param>
/// <param name="VolumeRatio">Per-bar volume in the window against the preceding average.</param>
/// <param name="FailedImbalanceCount">Stacked diagonal imbalances that did not carry.</param>
public sealed record OrderflowMetrics(
    decimal TrappedVolume,
    decimal SweepDelta,
    double AbsorptionRatio,
    double VolumeRatio,
    int FailedImbalanceCount)
{
    public static OrderflowMetrics Empty { get; } = new(0m, 0m, 1d, 1d, 0);
}
