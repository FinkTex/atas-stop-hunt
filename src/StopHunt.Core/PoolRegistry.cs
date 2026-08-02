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
    /// Merging keeps the chart from filling with bundles of near-identical lines.
    ///
    /// <para><paramref name="barIndex"/> is recorded onto <see cref="LiquidityPool.PublishedBarIndex"/>
    /// — the bar this candidate is entering the registry's active set, which is what
    /// <c>RemoveStalePools</c> ages active pools on. A pool can be created (its
    /// <see cref="LiquidityPool.CreatedBarIndex"/>) long before it is published here: a
    /// session/day/week extreme only publishes when its period closes.</para>
    ///
    /// <para><b>Load-bearing invariant:</b> only <see cref="LiquidityPool.IsActive"/> pools are
    /// ever considered as merge targets or evicted here. A pool with a sweep in progress
    /// (tracked by <c>SweepTracker</c> as an armed pool) is always <see cref="PoolState.Consumed"/>
    /// by the time this runs — the engine calls <see cref="MarkConsumed"/> for every newly-armed
    /// pool in the same bar it arms, before <c>Add</c> can run again. Consumed pools are excluded
    /// from the merge search, so a pool another component still holds by reference (an
    /// <c>ArmedSweep</c>) can never be silently evicted and replaced by a merge here. Do not relax
    /// the <c>IsActive</c> filter below without re-checking that invariant — doing so would let a
    /// sweep in progress end up pointing at a detached object under a dead <see cref="LiquidityPool.Id"/>.</para></summary>
    public void Add(LiquidityPool pool, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(pool);

        // This candidate is entering the registry's active set right now, whether it ends up
        // stored as-is below or as the survivor of a merge.
        pool.PublishedBarIndex = barIndex;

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

        // PublishedBarIndex is deliberately left untouched here rather than reconciled: if
        // `existing` survives, it keeps the bar it originally joined the registry, since it
        // has sat there continuously since then; if the incoming `pool` survives instead, it
        // already carries this bar's index from the assignment above, which is correct
        // because it is only now taking a slot in the registry, regardless of how long ago
        // its level actually formed.

        if (!ReferenceEquals(survivor, existing))
        {
            _pools.Remove(existing);
            _pools.Add(survivor);

            // The absorbed pool is gone; drop any pending-touch bookkeeping keyed on its id so
            // the set does not accumulate ids for pools that no longer exist.
            _pendingTouch.Remove(absorbed.Id);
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
                   && barIndex - p.PublishedBarIndex > _settings.MaxPoolAgeBars;
        });
    }
}
