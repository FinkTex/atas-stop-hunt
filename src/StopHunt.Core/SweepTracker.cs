namespace StopHunt.Core;

/// <summary>
/// The state machine: Idle -> Armed on penetration, then Confirmed on reclaim inside
/// the window or Expired when it runs out.
///
/// Penetration depth is deliberately not a filter. The market can take a level by five
/// ticks or fifty and either way the stops behind it are gone; only whether price comes
/// back decides whether it was a hunt or a genuine breakout.
/// </summary>
public sealed class SweepTracker
{
    private readonly StopHuntSettings _settings;
    private readonly List<ArmedSweep> _armed = [];

    public SweepTracker(StopHuntSettings settings)
        => _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public IReadOnlyList<ArmedSweep> ArmedSweeps => _armed;

    public void Reset() => _armed.Clear();

    public SweepTrackerResult OnBar(IReadOnlyList<LiquidityPool> activePools, Bar bar)
    {
        ArgumentNullException.ThrowIfNull(activePools);
        ArgumentNullException.ThrowIfNull(bar);

        var newlyArmed = ArmNewPenetrations(activePools, bar);
        var (confirmed, expired) = AdvanceArmedSweeps(bar);

        return new SweepTrackerResult(newlyArmed, confirmed, expired);
    }

    private List<LiquidityPool> ArmNewPenetrations(IReadOnlyList<LiquidityPool> activePools, Bar bar)
    {
        var minPenetration = _settings.TicksToPrice(_settings.MinPenetrationTicks);
        var armed = new List<LiquidityPool>();

        foreach (var pool in activePools)
        {
            if (!pool.IsActive || _armed.Any(a => a.Pool.Id == pool.Id))
                continue;

            var extreme = pool.Side == PoolSide.BuySide ? bar.High : bar.Low;
            var penetrated = pool.Side == PoolSide.BuySide
                ? extreme >= pool.Price + minPenetration
                : extreme <= pool.Price - minPenetration;

            if (!penetrated)
                continue;

            _armed.Add(new ArmedSweep
            {
                Pool = pool,
                ArmBarIndex = bar.Index,
                ArmTimeUtc = bar.OpenTimeUtc,
                ExtremePrice = extreme
            });

            armed.Add(pool);
        }

        return armed;
    }

    private (List<SweepGeometry> Confirmed, List<ArmedSweep> Expired) AdvanceArmedSweeps(Bar bar)
    {
        var reclaimBuffer = _settings.TicksToPrice(_settings.ReclaimBufferTicks);
        var confirmed = new List<SweepGeometry>();
        var expired = new List<ArmedSweep>();

        foreach (var sweep in _armed.ToList())
        {
            var side = sweep.Pool.Side;

            sweep.ExtremePrice = side == PoolSide.BuySide
                ? Math.Max(sweep.ExtremePrice, bar.High)
                : Math.Min(sweep.ExtremePrice, bar.Low);

            var reclaimed = side == PoolSide.BuySide
                ? bar.Low <= sweep.Pool.Price - reclaimBuffer
                : bar.High >= sweep.Pool.Price + reclaimBuffer;

            // Reclaim is checked before expiry on purpose: if the market came back, it was
            // a hunt, even on the bar that also runs out the clock.
            if (reclaimed)
            {
                sweep.State = SweepState.Confirmed;
                confirmed.Add(BuildGeometry(sweep, bar));
                _armed.Remove(sweep);
                continue;
            }

            if (HasExpired(sweep, bar))
            {
                sweep.State = SweepState.Expired;
                expired.Add(sweep);
                _armed.Remove(sweep);
            }
        }

        return (confirmed, expired);
    }

    private bool HasExpired(ArmedSweep sweep, Bar bar)
    {
        var elapsed = (bar.CloseTimeUtc - sweep.ArmTimeUtc).TotalSeconds;
        if (elapsed > _settings.ReturnWindowSeconds)
            return true;

        return _settings.MaxReturnBars > 0
               && bar.Index - sweep.ArmBarIndex > _settings.MaxReturnBars;
    }

    private SweepGeometry BuildGeometry(ArmedSweep sweep, Bar bar)
    {
        var pool = sweep.Pool;

        var penetration = pool.Side == PoolSide.BuySide
            ? sweep.ExtremePrice - pool.Price
            : pool.Price - sweep.ExtremePrice;

        var penetrationTicks = _settings.PriceToTicks(penetration);
        var seconds = (bar.CloseTimeUtc - sweep.ArmTimeUtc).TotalSeconds;

        // A zero-length window means penetration and reclaim landed in the same instant,
        // which is as fast as a reclaim gets — report the raw tick count rather than
        // dividing by zero.
        var speed = seconds > 0d ? (double)penetrationTicks / seconds : (double)penetrationTicks;

        return new SweepGeometry(
            Pool: pool,
            Side: pool.Side,
            ArmBarIndex: sweep.ArmBarIndex,
            ConfirmBarIndex: bar.Index,
            ArmTimeUtc: sweep.ArmTimeUtc,
            ConfirmTimeUtc: bar.CloseTimeUtc,
            ExtremePrice: sweep.ExtremePrice,
            PenetrationTicks: penetrationTicks,
            SecondsBeyond: seconds,
            ReclaimSpeedTicksPerSec: speed);
    }
}
