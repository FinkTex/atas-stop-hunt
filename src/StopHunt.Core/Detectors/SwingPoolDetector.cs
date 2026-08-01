namespace StopHunt.Core.Detectors;

/// <summary>
/// Finds fractal swing points and merges same-side swings that sit at the same height
/// into a single equal-high/low pool.
///
/// A swing is only confirmed once SwingStrength bars have printed to its right. That
/// lag is inherent to the definition, not a repaint: once confirmed the point is final.
/// </summary>
public sealed class SwingPoolDetector
{
    private readonly StopHuntSettings _settings;
    private readonly Func<int> _idGenerator;

    /// <summary>Pools this detector owns, keyed by side. Held by reference so a later
    /// cluster member can strengthen an already-published pool in place.</summary>
    private readonly List<LiquidityPool> _pools = [];

    public SwingPoolDetector(StopHuntSettings settings, Func<int> idGenerator)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _idGenerator = idGenerator ?? throw new ArgumentNullException(nameof(idGenerator));
    }

    public void Reset() => _pools.Clear();

    /// <summary>Processes one bar. Returns only pools newly created by this bar; pools that
    /// merely gained a cluster member are mutated in place and not re-reported.</summary>
    public IReadOnlyList<LiquidityPool> OnBar(IReadOnlyList<Bar> bars, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(bars);

        var strength = _settings.SwingStrength;
        if (strength < 1)
            return [];

        // The bar we can confirm now sits SwingStrength bars behind the current one.
        var pivot = barIndex - strength;
        if (pivot - strength < 0)
            return [];

        var created = new List<LiquidityPool>(2);

        if (IsSwingHigh(bars, pivot, strength))
            AddOrCluster(bars, pivot, PoolSide.BuySide, bars[pivot].High, created);

        if (IsSwingLow(bars, pivot, strength))
            AddOrCluster(bars, pivot, PoolSide.SellSide, bars[pivot].Low, created);

        return created;
    }

    private static bool IsSwingHigh(IReadOnlyList<Bar> bars, int pivot, int strength)
    {
        var price = bars[pivot].High;

        for (var offset = 1; offset <= strength; offset++)
        {
            // Strict comparison: a plateau of equal highs is not a swing, because there
            // is no single point the market rejected.
            if (bars[pivot - offset].High >= price) return false;
            if (bars[pivot + offset].High >= price) return false;
        }

        return true;
    }

    private static bool IsSwingLow(IReadOnlyList<Bar> bars, int pivot, int strength)
    {
        var price = bars[pivot].Low;

        for (var offset = 1; offset <= strength; offset++)
        {
            if (bars[pivot - offset].Low <= price) return false;
            if (bars[pivot + offset].Low <= price) return false;
        }

        return true;
    }

    private void AddOrCluster(
        IReadOnlyList<Bar> bars, int pivot, PoolSide side, decimal price, List<LiquidityPool> created)
    {
        var tolerance = _settings.TicksToPrice(_settings.EqualLevelToleranceTicks);
        var existing = _pools.FirstOrDefault(
            p => p.Side == side && p.IsActive && Math.Abs(p.Price - price) <= tolerance);

        if (existing is not null)
        {
            // Equal high/low: same visible level probed twice. Promote and keep the
            // outermost extreme, since that is where the stops sit.
            existing.Type = PoolType.EqualHighLow;
            existing.TouchCount++;
            existing.Price = side == PoolSide.BuySide
                ? Math.Max(existing.Price, price)
                : Math.Min(existing.Price, price);
            return;
        }

        var pool = new LiquidityPool
        {
            Id = _idGenerator(),
            Side = side,
            Price = price,
            Type = PoolType.SingleSwing,
            CreatedBarIndex = pivot,
            CreatedTimeUtc = bars[pivot].OpenTimeUtc
        };

        _pools.Add(pool);
        created.Add(pool);
    }
}
