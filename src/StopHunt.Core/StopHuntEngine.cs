using StopHunt.Core.Detectors;

namespace StopHunt.Core;

/// <summary>
/// Wires the pipeline: detectors feed the registry, the registry feeds the tracker,
/// confirmed sweeps get scored. Holds no ATAS types, so the whole detection path can
/// be exercised against synthetic bars.
/// </summary>
public sealed class StopHuntEngine
{
    private readonly StopHuntSettings _settings;
    private readonly PoolRegistry _registry;
    private readonly SweepTracker _tracker;
    private readonly OrderflowScorer _scorer;

    private readonly SwingPoolDetector _swings;
    private readonly SessionPoolDetector _sessions;
    private readonly ReferenceLevelDetector _references;

    private readonly List<SweepEvent> _events = [];
    private int _nextPoolId;

    public StopHuntEngine(StopHuntSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        var clock = new SessionClock(_settings);
        _registry = new PoolRegistry(_settings);
        _tracker = new SweepTracker(_settings);
        _scorer = new OrderflowScorer(_settings);

        _swings = new SwingPoolDetector(_settings, NextPoolId);
        _sessions = new SessionPoolDetector(_settings, clock, NextPoolId);
        _references = new ReferenceLevelDetector(_settings, clock, NextPoolId);
    }

    public IReadOnlyList<LiquidityPool> Pools => _registry.AllPools;
    public IReadOnlyList<SweepEvent> Events => _events;
    public IReadOnlyList<ArmedSweep> ArmedSweeps => _tracker.ArmedSweeps;

    private int NextPoolId() => _nextPoolId++;

    public void Reset()
    {
        _registry.Reset();
        _tracker.Reset();
        _swings.Reset();
        _sessions.Reset();
        _references.Reset();
        _events.Clear();
        _nextPoolId = 0;
    }

    public void ProcessBar(IReadOnlyList<Bar> bars, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(bars);

        if (barIndex < 0 || barIndex >= bars.Count)
            throw new ArgumentOutOfRangeException(nameof(barIndex));

        var bar = bars[barIndex];

        CollectPools(bars, barIndex, bar);

        // Touch counts, prominence, ageing and strength, before the tracker looks at the set.
        _registry.OnBar(bar, barIndex);

        var result = _tracker.OnBar(_registry.ActivePools, bar);

        // Penetration consumes the liquidity whether or not a reclaim follows.
        foreach (var pool in result.NewlyArmed)
            _registry.MarkConsumed(pool, barIndex);

        foreach (var geometry in result.Confirmed)
        {
            var metrics = _scorer.ComputeMetrics(bars, geometry);
            _events.Add(new SweepEvent(geometry, metrics, _scorer.ComputeScore(metrics, geometry)));
        }
    }

    /// <summary>
    /// Which pools the still-forming bar is currently trading through. Pure: it changes
    /// nothing, because ATAS calls into the indicator on every tick and the engine must
    /// only ever consume a bar once it is closed.
    ///
    /// This is what makes the armed stage a real-time early warning rather than something
    /// that appears a bar late.
    /// </summary>
    public IReadOnlyList<LiquidityPool> GetProvisionalArmed(Bar formingBar)
    {
        ArgumentNullException.ThrowIfNull(formingBar);

        var minPenetration = _settings.TicksToPrice(_settings.MinPenetrationTicks);
        var alreadyTracked = _tracker.ArmedSweeps.Select(a => a.Pool.Id).ToHashSet();

        return _registry.ActivePools
            .Where(pool => !alreadyTracked.Contains(pool.Id))
            .Where(pool => pool.Side == PoolSide.BuySide
                ? formingBar.High >= pool.Price + minPenetration
                : formingBar.Low <= pool.Price - minPenetration)
            .ToList();
    }

    private void CollectPools(IReadOnlyList<Bar> bars, int barIndex, Bar bar)
    {
        // Swing pools are published retroactively, anchored SwingStrength bars back. That
        // cannot miss a sweep: a confirmed swing high is strictly the highest of its window,
        // so the bars between the pivot and now never traded through it.
        if (_settings.EnableSwingPools)
            foreach (var pool in _swings.OnBar(bars, barIndex))
                _registry.Add(pool, barIndex);

        if (_settings.EnableSessionPools)
            foreach (var pool in _sessions.OnBar(bar))
                _registry.Add(pool, barIndex);

        if (_settings.EnableReferenceLevels)
            foreach (var pool in _references.OnBar(bar))
                _registry.Add(pool, barIndex);
    }
}
