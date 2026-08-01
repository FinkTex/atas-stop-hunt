namespace StopHunt.Core;

/// <summary>
/// Owns the live set of liquidity pools: deduplicates them, counts rejected touches,
/// tracks how far price has travelled away, ages them out and refreshes their strength.
/// </summary>
public sealed class PoolRegistry
{
    private readonly StopHuntSettings _settings;
    private readonly List<LiquidityPool> _pools = [];

    /// <summary>Pools price is currently sitting near, awaiting a departure to score the touch.
    /// Kept out of LiquidityPool because it is bookkeeping, not pool identity.</summary>
    private readonly HashSet<int> _pendingTouch = [];

    public PoolRegistry(StopHuntSettings settings)
        => _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public IReadOnlyList<LiquidityPool> AllPools => _pools;

    public IReadOnlyList<LiquidityPool> ActivePools => _pools.Where(p => p.IsActive).ToList();

    public void Reset()
    {
        _pools.Clear();
        _pendingTouch.Clear();
    }

    /// <summary>Adds a pool, or folds it into an existing one within merge tolerance.
    /// Merging keeps the chart from filling with bundles of near-identical lines.</summary>
    public void Add(LiquidityPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);

        var tolerance = _settings.TicksToPrice(_settings.MergeToleranceTicks);

        // Consumed pools are excluded: their liquidity is spent, so a fresh level at the
        // same price is a new pool with its own touch history, not a revival.
        var existing = _pools.FirstOrDefault(
            p => p.IsActive && p.Side == pool.Side && Math.Abs(p.Price - pool.Price) <= tolerance);

        if (existing is null)
        {
            _pools.Add(pool);
            return;
        }

        var survivor = existing.CreatedBarIndex <= pool.CreatedBarIndex ? existing : pool;
        var absorbed = ReferenceEquals(survivor, existing) ? pool : existing;

        survivor.Price = survivor.Side == PoolSide.BuySide
            ? Math.Max(existing.Price, pool.Price)
            : Math.Min(existing.Price, pool.Price);

        if (_settings.GetTypeWeight(absorbed.Type) > _settings.GetTypeWeight(survivor.Type))
            survivor.Type = absorbed.Type;

        survivor.TouchCount = existing.TouchCount + pool.TouchCount;
        survivor.MaxProminenceTicks = Math.Max(existing.MaxProminenceTicks, pool.MaxProminenceTicks);

        if (!ReferenceEquals(survivor, existing))
        {
            _pools.Remove(existing);
            _pools.Add(survivor);
        }
    }

    /// <summary>Called by SweepTracker the moment price trades through the level. The
    /// liquidity is gone at that point regardless of whether a reclaim follows.</summary>
    public void MarkConsumed(LiquidityPool pool, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(pool);

        pool.State = PoolState.Consumed;
        pool.ConsumedBarIndex = barIndex;
        _pendingTouch.Remove(pool.Id);
    }

    public void OnBar(Bar bar, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(bar);

        foreach (var pool in _pools.Where(p => p.IsActive))
        {
            UpdateTouches(pool, bar);
            UpdateProminence(pool, bar);
        }

        RemoveStalePools(barIndex);

        foreach (var pool in _pools)
            pool.Strength = PoolStrengthCalculator.Calculate(pool, barIndex, _settings);
    }

    /// <summary>Two-phase so that chop at the level cannot inflate the count: price must
    /// first come within tolerance, then leave by twice that distance, before it scores.</summary>
    private void UpdateTouches(LiquidityPool pool, Bar bar)
    {
        var tolerance = _settings.TicksToPrice(_settings.EqualLevelToleranceTicks);
        var distance = pool.Side == PoolSide.BuySide
            ? pool.Price - bar.High
            : bar.Low - pool.Price;

        if (distance < 0m)
            return;   // penetrated; SweepTracker owns this pool now

        if (distance <= tolerance)
        {
            _pendingTouch.Add(pool.Id);
            return;
        }

        if (distance > tolerance * 2m && _pendingTouch.Remove(pool.Id))
            pool.TouchCount++;
    }

    private void UpdateProminence(LiquidityPool pool, Bar bar)
    {
        var travel = pool.Side == PoolSide.BuySide
            ? pool.Price - bar.Low
            : bar.High - pool.Price;

        if (travel <= 0m)
            return;

        pool.MaxProminenceTicks = Math.Max(pool.MaxProminenceTicks, _settings.PriceToTicks(travel));
    }

    private void RemoveStalePools(int barIndex)
    {
        _pools.RemoveAll(p =>
        {
            if (p.State == PoolState.Consumed && p.ConsumedBarIndex >= 0)
                return barIndex - p.ConsumedBarIndex > _settings.ConsumedPoolVisibleBars;

            return _settings.MaxPoolAgeBars > 0
                   && barIndex - p.CreatedBarIndex > _settings.MaxPoolAgeBars;
        });
    }
}
