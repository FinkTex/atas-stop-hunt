namespace StopHunt.Core;

/// <summary>
/// Every tunable number in the indicator. The ATAS settings dialog binds to this
/// and nothing else — a value that only exists in code is a bug, because the whole
/// point is calibrating against live charts without recompiling.
/// Tick defaults are calibrated for NQ (tick size 0.25).
/// </summary>
public sealed class StopHuntSettings
{
    // ---- Instrument (set at runtime from InstrumentInfo, not user-editable) ----

    public decimal TickSize { get; set; } = 0.25m;

    // ---- Modules ----

    public bool EnableSwingPools { get; set; } = true;
    public bool EnableSessionPools { get; set; } = true;
    public bool EnableReferenceLevels { get; set; } = true;

    // ---- Pools ----

    public int SwingStrength { get; set; } = 2;
    public int EqualLevelToleranceTicks { get; set; } = 8;
    public int MergeToleranceTicks { get; set; } = 12;
    public int MaxPoolAgeBars { get; set; } = 500;
    public int AgeRefBars { get; set; } = 200;
    public int ProminenceRefTicks { get; set; } = 160;
    public decimal TouchBonus { get; set; } = 0.20m;
    public decimal MaxTouchFactor { get; set; } = 1.6m;

    // ---- Pool type weights ----

    public decimal WeightEqualHighLow { get; set; } = 7.0m;
    public decimal WeightPrevWeekHighLow { get; set; } = 6.0m;
    public decimal WeightOvernightHighLow { get; set; } = 5.5m;
    public decimal WeightPrevDayHighLow { get; set; } = 5.0m;
    public decimal WeightRthHighLow { get; set; } = 5.0m;
    public decimal WeightInitialBalance { get; set; } = 4.5m;
    public decimal WeightPrevDayClose { get; set; } = 3.5m;
    public decimal WeightSingleSwing { get; set; } = 3.0m;

    // ---- Sessions (exchange time, CT) ----

    public TimeSpan OvernightStart { get; set; } = new(17, 0, 0);
    public TimeSpan OvernightEnd { get; set; } = new(8, 30, 0);
    public TimeSpan RthStart { get; set; } = new(8, 30, 0);
    public TimeSpan RthEnd { get; set; } = new(15, 0, 0);
    public int InitialBalanceMinutes { get; set; } = 60;

    /// <summary>Escape hatch when the feed's timestamps do not line up with exchange time.
    /// US and EU daylight saving switch on different dates, so this is not hypothetical.</summary>
    public int SessionTimeZoneOffsetMinutes { get; set; }

    public bool UseFullSessionReferenceLevels { get; set; }

    // ---- Sweep ----

    public int MinPenetrationTicks { get; set; } = 2;
    public int ReclaimBufferTicks { get; set; } = 10;
    public int ReturnWindowSeconds { get; set; } = 300;

    /// <summary>Optional bar cap on top of the seconds window. 0 disables it.</summary>
    public int MaxReturnBars { get; set; }

    // ---- Score ----

    public double WeightDeltaDivergence { get; set; } = 0.35;
    public double WeightAbsorption { get; set; } = 0.25;
    public double WeightVolumeSpike { get; set; } = 0.20;
    public double WeightFailedImbalances { get; set; } = 0.10;
    public double WeightReclaimSpeed { get; set; } = 0.10;

    public double DeltaRefRatio { get; set; } = 0.30;
    public double AbsorptionRefRatio { get; set; } = 3.0;
    public int AbsorptionNeighbourCells { get; set; } = 3;
    public double VolumeSpikeRefRatio { get; set; } = 2.5;
    public int VolumeAvgPeriod { get; set; } = 20;
    public double ImbalanceRatio { get; set; } = 3.0;
    public int FailedImbalanceRef { get; set; } = 3;
    public double ReclaimSpeedRef { get; set; } = 8.0;

    /// <summary>Display filter only. Events below this are still recorded, just not drawn.</summary>
    public double MinScore { get; set; }

    // ---- Display ----

    public bool ShowPoolLines { get; set; } = true;
    public bool ShowSweepZones { get; set; } = true;
    public bool ShowMarkers { get; set; } = true;
    public bool ShowArmedMarkers { get; set; } = true;
    public bool ShowScoreLabel { get; set; } = true;
    public int ConsumedPoolVisibleBars { get; set; } = 30;
    public int PoolLineMinWidth { get; set; } = 1;
    public int PoolLineMaxWidth { get; set; } = 3;

    // ---- Helpers ----

    public decimal GetTypeWeight(PoolType type) => type switch
    {
        PoolType.EqualHighLow     => WeightEqualHighLow,
        PoolType.PrevWeekHighLow  => WeightPrevWeekHighLow,
        PoolType.OvernightHighLow => WeightOvernightHighLow,
        PoolType.PrevDayHighLow   => WeightPrevDayHighLow,
        PoolType.RthHighLow       => WeightRthHighLow,
        PoolType.InitialBalance   => WeightInitialBalance,
        PoolType.PrevDayClose     => WeightPrevDayClose,
        PoolType.SingleSwing      => WeightSingleSwing,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unmapped pool type")
    };

    public decimal TicksToPrice(int ticks) => ticks * TickSize;

    public decimal PriceToTicks(decimal price) => TickSize == 0m ? 0m : price / TickSize;
}
