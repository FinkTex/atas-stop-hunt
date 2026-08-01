using System.Globalization;

namespace StopHunt.Core.Detectors;

/// <summary>
/// Previous day high/low/close and previous week high/low.
///
/// For index futures "yesterday's high" is ambiguous: the RTH high and the full-session
/// high including Globex are different prices, and both are levels traders watch.
/// UseFullSessionReferenceLevels picks which one this detector reports.
/// </summary>
public sealed class ReferenceLevelDetector
{
    private readonly StopHuntSettings _settings;
    private readonly SessionClock _clock;
    private readonly Func<int> _idGenerator;

    private readonly PeriodRange _day = new();
    private readonly PeriodRange _week = new();

    private DateOnly? _tradingDay;
    private int? _weekKey;

    public ReferenceLevelDetector(StopHuntSettings settings, SessionClock clock, Func<int> idGenerator)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _idGenerator = idGenerator ?? throw new ArgumentNullException(nameof(idGenerator));
    }

    public void Reset()
    {
        _day.Clear();
        _week.Clear();
        _tradingDay = null;
        _weekKey = null;
    }

    public IReadOnlyList<LiquidityPool> OnBar(Bar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);

        var created = new List<LiquidityPool>(3);
        var day = _clock.TradingDay(bar.OpenTimeUtc);
        var week = WeekKey(day);

        if (_tradingDay is not null && day != _tradingDay)
            FreezeDay(created);

        if (_weekKey is not null && week != _weekKey)
            FreezeWeek(created);

        _tradingDay = day;
        _weekKey = week;

        if (Qualifies(bar))
        {
            _day.Add(bar);
            _week.Add(bar);
        }

        return created;
    }

    /// <summary>Whether a bar counts toward the reference levels. RTH-only by default,
    /// because that is the range most participants quote.</summary>
    private bool Qualifies(Bar bar)
        => _settings.UseFullSessionReferenceLevels || _clock.IsInRth(bar.OpenTimeUtc);

    private static int WeekKey(DateOnly day)
    {
        var date = day.ToDateTime(TimeOnly.MinValue);
        var week = ISOWeek.GetWeekOfYear(date);
        return ISOWeek.GetYear(date) * 100 + week;
    }

    private void FreezeDay(List<LiquidityPool> created)
    {
        if (!_day.HasData)
            return;

        created.Add(MakePool(PoolType.PrevDayHighLow, PoolSide.BuySide,
                             _day.High, _day.HighBarIndex, _day.HighTimeUtc));
        created.Add(MakePool(PoolType.PrevDayHighLow, PoolSide.SellSide,
                             _day.Low, _day.LowBarIndex, _day.LowTimeUtc));

        // PDC is a magnet rather than a one-sided stop cluster; it is filed on the buy
        // side purely so the renderer has a side to colour it with.
        created.Add(MakePool(PoolType.PrevDayClose, PoolSide.BuySide,
                             _day.Close, _day.CloseBarIndex, _day.CloseTimeUtc));

        _day.Clear();
    }

    private void FreezeWeek(List<LiquidityPool> created)
    {
        if (!_week.HasData)
            return;

        created.Add(MakePool(PoolType.PrevWeekHighLow, PoolSide.BuySide,
                             _week.High, _week.HighBarIndex, _week.HighTimeUtc));
        created.Add(MakePool(PoolType.PrevWeekHighLow, PoolSide.SellSide,
                             _week.Low, _week.LowBarIndex, _week.LowTimeUtc));

        _week.Clear();
    }

    private LiquidityPool MakePool(
        PoolType type, PoolSide side, decimal price, int barIndex, DateTime timeUtc) => new()
    {
        Id = _idGenerator(),
        Side = side,
        Price = price,
        Type = type,
        CreatedBarIndex = barIndex,
        CreatedTimeUtc = timeUtc
    };

    /// <summary>Running high/low/close over an arbitrary period, anchored to the bars
    /// that produced each value.</summary>
    private sealed class PeriodRange
    {
        public decimal High { get; private set; }
        public decimal Low { get; private set; }
        public decimal Close { get; private set; }
        public int HighBarIndex { get; private set; } = -1;
        public int LowBarIndex { get; private set; } = -1;
        public int CloseBarIndex { get; private set; } = -1;
        public DateTime HighTimeUtc { get; private set; }
        public DateTime LowTimeUtc { get; private set; }
        public DateTime CloseTimeUtc { get; private set; }

        public bool HasData => HighBarIndex >= 0;

        public void Add(Bar bar)
        {
            if (!HasData || bar.High > High)
            {
                High = bar.High;
                HighBarIndex = bar.Index;
                HighTimeUtc = bar.OpenTimeUtc;
            }

            if (LowBarIndex < 0 || bar.Low < Low)
            {
                Low = bar.Low;
                LowBarIndex = bar.Index;
                LowTimeUtc = bar.OpenTimeUtc;
            }

            Close = bar.Close;
            CloseBarIndex = bar.Index;
            CloseTimeUtc = bar.OpenTimeUtc;
        }

        public void Clear()
        {
            High = 0m;
            Low = 0m;
            Close = 0m;
            HighBarIndex = -1;
            LowBarIndex = -1;
            CloseBarIndex = -1;
        }
    }
}
