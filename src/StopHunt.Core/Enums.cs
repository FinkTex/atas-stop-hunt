namespace StopHunt.Core;

/// <summary>Which side of the book the resting stops sit on.</summary>
public enum PoolSide
{
    /// <summary>Above highs. Buy stops (shorts' stops) and breakout buy orders.</summary>
    BuySide,

    /// <summary>Below lows. Sell stops (longs' stops).</summary>
    SellSide
}

/// <summary>Pool origin. Drives the type base weight in the strength formula.</summary>
public enum PoolType
{
    SingleSwing,
    EqualHighLow,
    OvernightHighLow,
    InitialBalance,
    RthHighLow,
    PrevDayHighLow,
    PrevDayClose,
    PrevWeekHighLow
}

public enum PoolState
{
    Active,

    /// <summary>Price traded through the level. The liquidity is gone regardless of
    /// whether a reclaim followed — that only decides the label, not the consumption.</summary>
    Consumed
}

public enum SweepState
{
    Idle,
    Armed,
    Confirmed,
    Expired
}
