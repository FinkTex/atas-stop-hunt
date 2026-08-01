namespace StopHunt.Core;

/// <summary>
/// Turns a pool's type, touch history, prominence and age into a 0-10 strength.
/// Multiplicative rather than additive so that a weak type cannot be dragged up
/// to a strong one by modifiers alone — the type sets the ceiling, the modifiers
/// move it within a narrow band.
/// </summary>
public static class PoolStrengthCalculator
{
    public static decimal Calculate(LiquidityPool pool, int currentBarIndex, StopHuntSettings settings)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(settings);

        var typeWeight = settings.GetTypeWeight(pool.Type);

        var raw = typeWeight
                  * TouchFactor(pool, settings)
                  * ProminenceFactor(pool, settings)
                  * AgeFactor(pool, currentBarIndex, settings);

        return Math.Clamp(Math.Round(raw, MidpointRounding.AwayFromZero), 0m, 10m);
    }

    /// <summary>Each rejected touch leaves fresh stops behind and attracts breakout orders.
    /// Capped so one repeatedly probed level cannot dominate the chart.</summary>
    private static decimal TouchFactor(LiquidityPool pool, StopHuntSettings settings)
    {
        var extraTouches = Math.Max(0, pool.TouchCount - 1);
        var factor = 1m + settings.TouchBonus * extraTouches;
        return Math.Min(factor, settings.MaxTouchFactor);
    }

    /// <summary>A level the market has travelled far away from is a more visible reference
    /// than one buried in congestion. Range 0.85-1.15.</summary>
    private static decimal ProminenceFactor(LiquidityPool pool, StopHuntSettings settings)
    {
        if (settings.ProminenceRefTicks <= 0)
            return 1.15m;

        var ratio = Math.Min(pool.MaxProminenceTicks / settings.ProminenceRefTicks, 1m);
        return 0.85m + 0.30m * Math.Max(ratio, 0m);
    }

    /// <summary>Grows to a plateau: older levels have accumulated more stops, but the
    /// effect saturates. Range 0.90-1.00.</summary>
    private static decimal AgeFactor(LiquidityPool pool, int currentBarIndex, StopHuntSettings settings)
    {
        if (settings.AgeRefBars <= 0)
            return 1.00m;

        var ageBars = Math.Max(0, currentBarIndex - pool.CreatedBarIndex);
        var ratio = Math.Min((decimal)ageBars / settings.AgeRefBars, 1m);
        return 0.90m + 0.10m * ratio;
    }
}
