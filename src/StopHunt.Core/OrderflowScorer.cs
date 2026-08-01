namespace StopHunt.Core;

/// <summary>
/// Grades a confirmed sweep from its footprint. The score never decides whether an event
/// exists — the geometry does that. It only decides how loudly the event is drawn.
/// </summary>
public sealed class OrderflowScorer
{
    private readonly StopHuntSettings _settings;

    public OrderflowScorer(StopHuntSettings settings)
        => _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public OrderflowMetrics ComputeMetrics(IReadOnlyList<Bar> bars, SweepGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentNullException.ThrowIfNull(geometry);

        var window = WindowBars(bars, geometry);
        if (window.Count == 0)
            return OrderflowMetrics.Empty;

        var aggregated = AggregateLevels(window);
        var beyond = LevelsBeyondPool(aggregated, geometry);

        return new OrderflowMetrics(
            TrappedVolume: beyond.Sum(l => l.Volume),
            SweepDelta: beyond.Sum(l => l.Delta),
            AbsorptionRatio: Absorption(beyond, geometry.Side),
            VolumeRatio: VolumeRatio(bars, geometry, window),
            FailedImbalanceCount: CountFailedImbalances(aggregated, beyond, geometry.Side));
    }

    public double ComputeScore(OrderflowMetrics metrics, SweepGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(geometry);

        var weightSum = _settings.WeightDeltaDivergence + _settings.WeightAbsorption
                      + _settings.WeightVolumeSpike + _settings.WeightFailedImbalances
                      + _settings.WeightReclaimSpeed;

        if (weightSum <= 0d)
            return 0d;

        var weighted = _settings.WeightDeltaDivergence * DeltaDivergence(metrics, geometry.Side)
                     + _settings.WeightAbsorption * Normalise(metrics.AbsorptionRatio, _settings.AbsorptionRefRatio)
                     + _settings.WeightVolumeSpike * Normalise(metrics.VolumeRatio, _settings.VolumeSpikeRefRatio)
                     + _settings.WeightFailedImbalances * Ratio(metrics.FailedImbalanceCount, _settings.FailedImbalanceRef)
                     + _settings.WeightReclaimSpeed * ReclaimSpeed(geometry);

        // Divided by the weight sum so the 0-10 scale survives user-edited weights.
        return 10d * weighted / weightSum;
    }

    // ---- Metric helpers ----

    private static List<Bar> WindowBars(IReadOnlyList<Bar> bars, SweepGeometry geometry)
    {
        var from = Math.Max(0, geometry.ArmBarIndex);
        var to = Math.Min(bars.Count - 1, geometry.ConfirmBarIndex);

        return from > to ? [] : Enumerable.Range(from, to - from + 1).Select(i => bars[i]).ToList();
    }

    /// <summary>Collapses the window's footprints into one price map, so a sweep spanning
    /// several bars is judged on its combined activity at each price.</summary>
    private static List<PriceLevel> AggregateLevels(IReadOnlyList<Bar> window)
    {
        var byPrice = new SortedDictionary<decimal, (decimal Bid, decimal Ask)>();

        foreach (var level in window.SelectMany(b => b.Levels))
        {
            byPrice.TryGetValue(level.Price, out var acc);
            byPrice[level.Price] = (acc.Bid + level.BidVolume, acc.Ask + level.AskVolume);
        }

        return byPrice.Select(kv => new PriceLevel(kv.Key, kv.Value.Bid, kv.Value.Ask)).ToList();
    }

    private static List<PriceLevel> LevelsBeyondPool(
        IReadOnlyList<PriceLevel> aggregated, SweepGeometry geometry)
    {
        var poolPrice = geometry.Pool.Price;

        return geometry.Side == PoolSide.BuySide
            ? aggregated.Where(l => l.Price > poolPrice).ToList()
            : aggregated.Where(l => l.Price < poolPrice).ToList();
    }

    /// <summary>Extreme cell against the cells between it and the pool level. A bot refilling
    /// the level leaves an outsized cell right at the extreme with no price progress.</summary>
    private double Absorption(IReadOnlyList<PriceLevel> beyond, PoolSide side)
    {
        if (beyond.Count == 0)
            return 1d;

        // Ordered outward: the extreme first, then the cells retreating toward the pool.
        var outward = side == PoolSide.BuySide
            ? beyond.OrderByDescending(l => l.Price).ToList()
            : beyond.OrderBy(l => l.Price).ToList();

        var neighbours = outward.Skip(1).Take(_settings.AbsorptionNeighbourCells).ToList();
        if (neighbours.Count == 0)
            return 1d;

        var neighbourAverage = neighbours.Average(l => (double)l.Volume);

        return neighbourAverage <= 0d ? 1d : (double)outward[0].Volume / neighbourAverage;
    }

    /// <summary>Per-bar volume in the window against the average of the bars before it.
    /// Per-bar rather than total, so a slow sweep is not mistaken for a busy one.</summary>
    private double VolumeRatio(IReadOnlyList<Bar> bars, SweepGeometry geometry, IReadOnlyList<Bar> window)
    {
        var historyEnd = Math.Max(0, geometry.ArmBarIndex);
        var historyStart = Math.Max(0, historyEnd - _settings.VolumeAvgPeriod);
        var count = historyEnd - historyStart;

        if (count <= 0)
            return 1d;

        var average = Enumerable.Range(historyStart, count).Average(i => (double)bars[i].Volume);
        if (average <= 0d)
            return 1d;

        var windowPerBar = window.Average(b => (double)b.Volume);
        return windowPerBar / average;
    }

    /// <summary>Diagonal imbalances beyond the level. Buy side compares ask at a price to
    /// bid one tick below; sell side mirrors it. Footprint data omits ticks that traded zero
    /// volume, so consecutive entries in <paramref name="aggregated"/> are not necessarily one
    /// tick apart - a level is only compared against a genuine adjacent neighbour, never against
    /// whatever the next surviving entry happens to be.</summary>
    private int CountFailedImbalances(
        IReadOnlyList<PriceLevel> aggregated, IReadOnlyList<PriceLevel> beyond, PoolSide side)
    {
        if (beyond.Count == 0)
            return 0;

        var beyondPrices = beyond.Select(l => l.Price).ToHashSet();
        var count = 0;

        for (var i = 0; i < aggregated.Count; i++)
        {
            if (!beyondPrices.Contains(aggregated[i].Price))
                continue;

            if (side == PoolSide.BuySide)
            {
                if (i == 0) continue;
                if (!IsOneTickApart(aggregated[i].Price, aggregated[i - 1].Price)) continue;
                if (aggregated[i].AskVolume >= (decimal)_settings.ImbalanceRatio * aggregated[i - 1].BidVolume
                    && aggregated[i].AskVolume > 0m)
                    count++;
            }
            else
            {
                if (i == aggregated.Count - 1) continue;
                if (!IsOneTickApart(aggregated[i].Price, aggregated[i + 1].Price)) continue;
                if (aggregated[i].BidVolume >= (decimal)_settings.ImbalanceRatio * aggregated[i + 1].AskVolume
                    && aggregated[i].BidVolume > 0m)
                    count++;
            }
        }

        return count;
    }

    /// <summary>True when two prices are exactly one tick apart. A missing cell in between
    /// (a zero-volume tick the footprint never recorded) must not be mistaken for a diagonal
    /// neighbour - skipping is the safe direction, since treating the gap as a zero-volume
    /// cell would make any positive volume on the far side look like a maximal imbalance.</summary>
    private bool IsOneTickApart(decimal a, decimal b)
    {
        if (_settings.TickSize <= 0m)
            return false;

        var gap = Math.Abs(a - b);
        var tolerance = _settings.TickSize * 0.1m;
        return Math.Abs(gap - _settings.TickSize) <= tolerance;
    }

    // ---- Score components, each 0-1 ----

    /// <summary>Only aggression in the trapping direction counts. On a buy-side sweep the
    /// aggressive buyers into the high were the stops; aggressive sellers up there mean
    /// something else was happening.</summary>
    private double DeltaDivergence(OrderflowMetrics metrics, PoolSide side)
    {
        if (metrics.TrappedVolume <= 0m)
            return 0d;

        var directional = side == PoolSide.BuySide ? (double)metrics.SweepDelta : -(double)metrics.SweepDelta;
        if (directional <= 0d)
            return 0d;

        var reference = (double)metrics.TrappedVolume * _settings.DeltaRefRatio;
        return reference <= 0d ? 0d : Math.Clamp(directional / reference, 0d, 1d);
    }

    private double ReclaimSpeed(SweepGeometry geometry)
    {
        // Penetration and reclaim in the same instant is as decisive as a reclaim gets.
        if (geometry.SecondsBeyond <= 0d)
            return 1d;

        return _settings.ReclaimSpeedRef <= 0d
            ? 0d
            : Math.Clamp(geometry.ReclaimSpeedTicksPerSec / _settings.ReclaimSpeedRef, 0d, 1d);
    }

    /// <summary>Maps a ratio where 1.0 means "no different from normal" onto 0-1.</summary>
    private static double Normalise(double value, double reference)
        => reference <= 1d ? 0d : Math.Clamp((value - 1d) / (reference - 1d), 0d, 1d);

    private static double Ratio(int value, int reference)
        => reference <= 0 ? 0d : Math.Clamp((double)value / reference, 0d, 1d);
}
