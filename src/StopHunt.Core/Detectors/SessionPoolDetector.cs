namespace StopHunt.Core.Detectors;

/// <summary>
/// Freezes session extremes into pools. Overnight high/low is the important one for
/// index futures: those are the stops the cash open typically reaches for.
///
/// A running session is deliberately not a pool. Its extreme still moves, so arming a
/// sweep against it would mean tracking a level that walks away from the tracker.
/// </summary>
public sealed class SessionPoolDetector
{
    private readonly StopHuntSettings _settings;
    private readonly SessionClock _clock;
    private readonly Func<int> _idGenerator;

    private readonly SessionRange _overnight = new();
    private readonly SessionRange _initialBalance = new();
    private readonly SessionRange _rth = new();

    private DateOnly? _tradingDay;

    public SessionPoolDetector(StopHuntSettings settings, SessionClock clock, Func<int> idGenerator)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _idGenerator = idGenerator ?? throw new ArgumentNullException(nameof(idGenerator));
    }

    public void Reset()
    {
        _overnight.Clear();
        _initialBalance.Clear();
        _rth.Clear();
        _tradingDay = null;
    }

    public IReadOnlyList<LiquidityPool> OnBar(Bar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);

        var created = new List<LiquidityPool>(2);
        var day = _clock.TradingDay(bar.OpenTimeUtc);

        if (_tradingDay is not null && day != _tradingDay)
        {
            // A gap in the data can skip past a session close, so flush before rolling over.
            Freeze(_overnight, PoolType.OvernightHighLow, created);
            Freeze(_initialBalance, PoolType.InitialBalance, created);
            Freeze(_rth, PoolType.RthHighLow, created);
        }

        _tradingDay = day;

        Accumulate(_overnight, PoolType.OvernightHighLow, _clock.IsInOvernight(bar.OpenTimeUtc), bar, created);
        Accumulate(_initialBalance, PoolType.InitialBalance, _clock.IsInInitialBalance(bar.OpenTimeUtc), bar, created);
        Accumulate(_rth, PoolType.RthHighLow, _clock.IsInRth(bar.OpenTimeUtc), bar, created);

        return created;
    }

    private void Accumulate(
        SessionRange range, PoolType type, bool inSession, Bar bar, List<LiquidityPool> created)
    {
        if (inSession)
        {
            range.Add(bar);
            return;
        }

        // First bar outside the window: the session just closed and its extremes are final.
        Freeze(range, type, created);
    }

    private void Freeze(SessionRange range, PoolType type, List<LiquidityPool> created)
    {
        if (!range.HasData)
            return;

        created.Add(MakePool(type, PoolSide.BuySide, range.High, range.HighBarIndex, range.HighTimeUtc));
        created.Add(MakePool(type, PoolSide.SellSide, range.Low, range.LowBarIndex, range.LowTimeUtc));
        range.Clear();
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

    /// <summary>Running high/low of one session, anchored to the bars that made the extremes
    /// so the drawn line starts where the level was formed.</summary>
    private sealed class SessionRange
    {
        public decimal High { get; private set; }
        public decimal Low { get; private set; }
        public int HighBarIndex { get; private set; } = -1;
        public int LowBarIndex { get; private set; } = -1;
        public DateTime HighTimeUtc { get; private set; }
        public DateTime LowTimeUtc { get; private set; }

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
        }

        public void Clear()
        {
            High = 0m;
            Low = 0m;
            HighBarIndex = -1;
            LowBarIndex = -1;
        }
    }
}
