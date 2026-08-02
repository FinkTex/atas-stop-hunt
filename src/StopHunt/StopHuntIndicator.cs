using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ATAS.Indicators;
using OFT.Rendering.Context;
using StopHunt.Core;

namespace StopHunt;

/// <summary>
/// Detects stop hunts: price trades through a liquidity pool, triggering the stops
/// resting there, and returns inside a time window.
///
/// Every tunable number is exposed here and nothing is hardcoded in the logic. The
/// score weights in particular are a reasoned guess rather than a truth, and are meant
/// to be retuned against live charts without a recompile.
/// </summary>
[DisplayName("Stop Hunt")]
[Category("Order Flow")]
public class StopHuntIndicator : Indicator
{
    private readonly StopHuntSettings _settings = new();

    private readonly List<Core.Bar> _bars = [];

    private StopHuntEngine _engine = null!;
    private int _processedUpTo = -1;

    /// <summary>Pools the forming bar is trading through right now. Rebuilt every tick,
    /// read by the renderer for the dimmed armed markers.</summary>
    private IReadOnlyList<LiquidityPool> _provisionalArmed = [];

    // TEMPORARY diagnostic (Task 16 live-testing investigation) - remove once the
    // pan/zoom freeze is confirmed fixed. Proves whether OnRender is even being invoked
    // during a pure pan/zoom, independent of every coordinate/scope calculation above.
    private int _onRenderCallCount;

    public StopHuntIndicator() : base(true)
    {
        DenyToChangePanel = true;
        EnableCustomDrawing = true;

        // DrawingLayouts is a [Flags] enum (reflection-confirmed: None=1, Historical=2,
        // LatestBar=4, Final=8). Subscribing to Final alone only gets OnRender called for
        // the compositing pass, not for panning/scrolling the historical view - which ATAS
        // repaints as its own layer. That left every drawn element frozen at the pixel
        // position of the last real recalculation while the candles scrolled underneath.
        // Historical covers the scrollable historical area our pool lines and sweep zones
        // live in; LatestBar covers the still-forming bar the armed preview marker sits on.
        SubscribeToDrawingEvents(DrawingLayouts.Historical | DrawingLayouts.LatestBar | DrawingLayouts.Final);
        DrawAbovePrice = false;
    }

    // ===================== Modules =====================

    [Display(Name = "Swing / Equal Highs & Lows", GroupName = "Modules", Order = 10)]
    public bool EnableSwingPools
    {
        get => _settings.EnableSwingPools;
        set { _settings.EnableSwingPools = value; RecalculateValues(); }
    }

    [Display(Name = "Session Levels (ONH/ONL, IB, RTH)", GroupName = "Modules", Order = 20)]
    public bool EnableSessionPools
    {
        get => _settings.EnableSessionPools;
        set { _settings.EnableSessionPools = value; RecalculateValues(); }
    }

    [Display(Name = "Reference Levels (PDH/PDL/PDC, PWH/PWL)", GroupName = "Modules", Order = 30)]
    public bool EnableReferenceLevels
    {
        get => _settings.EnableReferenceLevels;
        set { _settings.EnableReferenceLevels = value; RecalculateValues(); }
    }

    // ===================== Pools =====================

    [Display(Name = "Swing Strength (bars)", GroupName = "Pools", Order = 100)]
    [Range(1, 50)]
    public int SwingStrength
    {
        get => _settings.SwingStrength;
        set { _settings.SwingStrength = value; RecalculateValues(); }
    }

    [Display(Name = "Equal Level Tolerance (ticks)", GroupName = "Pools", Order = 110)]
    [Range(0, 1000)]
    public int EqualLevelToleranceTicks
    {
        get => _settings.EqualLevelToleranceTicks;
        set { _settings.EqualLevelToleranceTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Merge Tolerance (ticks)", GroupName = "Pools", Order = 120)]
    [Range(0, 1000)]
    public int MergeToleranceTicks
    {
        get => _settings.MergeToleranceTicks;
        set { _settings.MergeToleranceTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Max Pool Age (bars)", GroupName = "Pools", Order = 130)]
    [Range(0, 100000)]
    public int MaxPoolAgeBars
    {
        get => _settings.MaxPoolAgeBars;
        set { _settings.MaxPoolAgeBars = value; RecalculateValues(); }
    }

    [Display(Name = "Age Reference (bars)", GroupName = "Pools", Order = 140)]
    [Range(1, 100000)]
    public int AgeRefBars
    {
        get => _settings.AgeRefBars;
        set { _settings.AgeRefBars = value; RecalculateValues(); }
    }

    [Display(Name = "Prominence Reference (ticks)", GroupName = "Pools", Order = 150)]
    [Range(1, 100000)]
    public int ProminenceRefTicks
    {
        get => _settings.ProminenceRefTicks;
        set { _settings.ProminenceRefTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Touch Bonus", GroupName = "Pools", Order = 160)]
    [Range(0, 5)]
    public decimal TouchBonus
    {
        get => _settings.TouchBonus;
        set { _settings.TouchBonus = value; RecalculateValues(); }
    }

    [Display(Name = "Max Touch Factor", GroupName = "Pools", Order = 170)]
    [Range(1, 10)]
    public decimal MaxTouchFactor
    {
        get => _settings.MaxTouchFactor;
        set { _settings.MaxTouchFactor = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Equal Highs/Lows", GroupName = "Pools", Order = 200)]
    [Range(0, 10)]
    public decimal WeightEqualHighLow
    {
        get => _settings.WeightEqualHighLow;
        set { _settings.WeightEqualHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Prev Week High/Low", GroupName = "Pools", Order = 210)]
    [Range(0, 10)]
    public decimal WeightPrevWeekHighLow
    {
        get => _settings.WeightPrevWeekHighLow;
        set { _settings.WeightPrevWeekHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Overnight High/Low", GroupName = "Pools", Order = 220)]
    [Range(0, 10)]
    public decimal WeightOvernightHighLow
    {
        get => _settings.WeightOvernightHighLow;
        set { _settings.WeightOvernightHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Prev Day High/Low", GroupName = "Pools", Order = 230)]
    [Range(0, 10)]
    public decimal WeightPrevDayHighLow
    {
        get => _settings.WeightPrevDayHighLow;
        set { _settings.WeightPrevDayHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: RTH High/Low", GroupName = "Pools", Order = 240)]
    [Range(0, 10)]
    public decimal WeightRthHighLow
    {
        get => _settings.WeightRthHighLow;
        set { _settings.WeightRthHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Initial Balance", GroupName = "Pools", Order = 250)]
    [Range(0, 10)]
    public decimal WeightInitialBalance
    {
        get => _settings.WeightInitialBalance;
        set { _settings.WeightInitialBalance = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Prev Day Close", GroupName = "Pools", Order = 260)]
    [Range(0, 10)]
    public decimal WeightPrevDayClose
    {
        get => _settings.WeightPrevDayClose;
        set { _settings.WeightPrevDayClose = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Single Swing", GroupName = "Pools", Order = 270)]
    [Range(0, 10)]
    public decimal WeightSingleSwing
    {
        get => _settings.WeightSingleSwing;
        set { _settings.WeightSingleSwing = value; RecalculateValues(); }
    }

    // ===================== Sessions =====================
    // Times are exchange time (CT). US and EU daylight saving switch on different
    // dates, so configuring in local time would silently shift twice a year.

    [Display(Name = "Overnight Start (CT)", GroupName = "Sessions", Order = 300)]
    public TimeSpan OvernightStart
    {
        get => _settings.OvernightStart;
        set { _settings.OvernightStart = value; RecalculateValues(); }
    }

    [Display(Name = "Overnight End (CT)", GroupName = "Sessions", Order = 310)]
    public TimeSpan OvernightEnd
    {
        get => _settings.OvernightEnd;
        set { _settings.OvernightEnd = value; RecalculateValues(); }
    }

    [Display(Name = "RTH Start (CT)", GroupName = "Sessions", Order = 320)]
    public TimeSpan RthStart
    {
        get => _settings.RthStart;
        set { _settings.RthStart = value; RecalculateValues(); }
    }

    [Display(Name = "RTH End (CT)", GroupName = "Sessions", Order = 330)]
    public TimeSpan RthEnd
    {
        get => _settings.RthEnd;
        set { _settings.RthEnd = value; RecalculateValues(); }
    }

    [Display(Name = "Initial Balance (minutes)", GroupName = "Sessions", Order = 340)]
    [Range(1, 1440)]
    public int InitialBalanceMinutes
    {
        get => _settings.InitialBalanceMinutes;
        set { _settings.InitialBalanceMinutes = value; RecalculateValues(); }
    }

    [Display(Name = "Time Zone Offset (minutes)", GroupName = "Sessions", Order = 350)]
    [Range(-1440, 1440)]
    public int SessionTimeZoneOffsetMinutes
    {
        get => _settings.SessionTimeZoneOffsetMinutes;
        set { _settings.SessionTimeZoneOffsetMinutes = value; RecalculateValues(); }
    }

    [Display(Name = "Reference Levels Include Globex", GroupName = "Sessions", Order = 360)]
    public bool UseFullSessionReferenceLevels
    {
        get => _settings.UseFullSessionReferenceLevels;
        set { _settings.UseFullSessionReferenceLevels = value; RecalculateValues(); }
    }

    // ===================== Sweep =====================

    [Display(Name = "Min Penetration (ticks)", GroupName = "Sweep", Order = 400)]
    [Range(1, 1000)]
    public int MinPenetrationTicks
    {
        get => _settings.MinPenetrationTicks;
        set { _settings.MinPenetrationTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Reclaim Buffer (ticks)", GroupName = "Sweep", Order = 410)]
    [Range(0, 1000)]
    public int ReclaimBufferTicks
    {
        get => _settings.ReclaimBufferTicks;
        set { _settings.ReclaimBufferTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Return Window (seconds)", GroupName = "Sweep", Order = 420)]
    [Range(1, 86400)]
    public int ReturnWindowSeconds
    {
        get => _settings.ReturnWindowSeconds;
        set { _settings.ReturnWindowSeconds = value; RecalculateValues(); }
    }

    [Display(Name = "Max Return Bars (0 = off)", GroupName = "Sweep", Order = 430)]
    [Range(0, 10000)]
    public int MaxReturnBars
    {
        get => _settings.MaxReturnBars;
        set { _settings.MaxReturnBars = value; RecalculateValues(); }
    }

    // ===================== Score =====================

    [Display(Name = "Weight: Delta Divergence", GroupName = "Score", Order = 500)]
    [Range(0, 1)]
    public double WeightDeltaDivergence
    {
        get => _settings.WeightDeltaDivergence;
        set { _settings.WeightDeltaDivergence = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Absorption", GroupName = "Score", Order = 510)]
    [Range(0, 1)]
    public double WeightAbsorption
    {
        get => _settings.WeightAbsorption;
        set { _settings.WeightAbsorption = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Volume Spike", GroupName = "Score", Order = 520)]
    [Range(0, 1)]
    public double WeightVolumeSpike
    {
        get => _settings.WeightVolumeSpike;
        set { _settings.WeightVolumeSpike = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Failed Imbalances", GroupName = "Score", Order = 530)]
    [Range(0, 1)]
    public double WeightFailedImbalances
    {
        get => _settings.WeightFailedImbalances;
        set { _settings.WeightFailedImbalances = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Reclaim Speed", GroupName = "Score", Order = 540)]
    [Range(0, 1)]
    public double WeightReclaimSpeed
    {
        get => _settings.WeightReclaimSpeed;
        set { _settings.WeightReclaimSpeed = value; RecalculateValues(); }
    }

    [Display(Name = "Delta Reference Ratio", GroupName = "Score", Order = 550)]
    [Range(0.01, 10)]
    public double DeltaRefRatio
    {
        get => _settings.DeltaRefRatio;
        set { _settings.DeltaRefRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Absorption Reference Ratio", GroupName = "Score", Order = 560)]
    [Range(1.01, 100)]
    public double AbsorptionRefRatio
    {
        get => _settings.AbsorptionRefRatio;
        set { _settings.AbsorptionRefRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Absorption Neighbour Cells", GroupName = "Score", Order = 570)]
    [Range(1, 50)]
    public int AbsorptionNeighbourCells
    {
        get => _settings.AbsorptionNeighbourCells;
        set { _settings.AbsorptionNeighbourCells = value; RecalculateValues(); }
    }

    [Display(Name = "Volume Spike Reference Ratio", GroupName = "Score", Order = 580)]
    [Range(1.01, 100)]
    public double VolumeSpikeRefRatio
    {
        get => _settings.VolumeSpikeRefRatio;
        set { _settings.VolumeSpikeRefRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Volume Average Period (bars)", GroupName = "Score", Order = 590)]
    [Range(1, 1000)]
    public int VolumeAvgPeriod
    {
        get => _settings.VolumeAvgPeriod;
        set { _settings.VolumeAvgPeriod = value; RecalculateValues(); }
    }

    [Display(Name = "Imbalance Ratio", GroupName = "Score", Order = 600)]
    [Range(1, 100)]
    public double ImbalanceRatio
    {
        get => _settings.ImbalanceRatio;
        set { _settings.ImbalanceRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Failed Imbalance Reference", GroupName = "Score", Order = 610)]
    [Range(1, 100)]
    public int FailedImbalanceRef
    {
        get => _settings.FailedImbalanceRef;
        set { _settings.FailedImbalanceRef = value; RecalculateValues(); }
    }

    [Display(Name = "Reclaim Speed Reference (ticks/s)", GroupName = "Score", Order = 620)]
    [Range(0.01, 1000)]
    public double ReclaimSpeedRef
    {
        get => _settings.ReclaimSpeedRef;
        set { _settings.ReclaimSpeedRef = value; RecalculateValues(); }
    }

    // MinScore is conceptually a display filter over already-recorded events, so it
    // should only need a repaint, not a recalculation — RedrawChart(RedrawArg) is the
    // candidate for that (see docs/atas-api-notes.md: the shape of RedrawArg is
    // reflection-verified, but whether it actually repaints the chart in ATAS has never
    // been executed/observed). Until Task 16's manual verification in the platform
    // confirms that, this stays on RecalculateValues() — a wasted recalculation is a far
    // smaller problem than a checkbox that silently stops updating the chart.
    [Display(Name = "Min Score to Display (0 = show all)", GroupName = "Score", Order = 630)]
    [Range(0, 10)]
    public double MinScore
    {
        get => _settings.MinScore;
        set { _settings.MinScore = value; RecalculateValues(); }
    }

    // ===================== Display =====================

    [Display(Name = "Show Pool Lines", GroupName = "Display", Order = 700)]
    public bool ShowPoolLines
    {
        get => _settings.ShowPoolLines;
        set { _settings.ShowPoolLines = value; RecalculateValues(); }
    }

    [Display(Name = "Show Sweep Zones", GroupName = "Display", Order = 710)]
    public bool ShowSweepZones
    {
        get => _settings.ShowSweepZones;
        set { _settings.ShowSweepZones = value; RecalculateValues(); }
    }

    [Display(Name = "Show Markers", GroupName = "Display", Order = 720)]
    public bool ShowMarkers
    {
        get => _settings.ShowMarkers;
        set { _settings.ShowMarkers = value; RecalculateValues(); }
    }

    [Display(Name = "Show Armed Markers", GroupName = "Display", Order = 730)]
    public bool ShowArmedMarkers
    {
        get => _settings.ShowArmedMarkers;
        set { _settings.ShowArmedMarkers = value; RecalculateValues(); }
    }

    [Display(Name = "Show Score Label", GroupName = "Display", Order = 740)]
    public bool ShowScoreLabel
    {
        get => _settings.ShowScoreLabel;
        set { _settings.ShowScoreLabel = value; RecalculateValues(); }
    }

    [Display(Name = "Consumed Pool Visible Bars", GroupName = "Display", Order = 750)]
    [Range(0, 10000)]
    public int ConsumedPoolVisibleBars
    {
        get => _settings.ConsumedPoolVisibleBars;
        set { _settings.ConsumedPoolVisibleBars = value; RecalculateValues(); }
    }

    [Display(Name = "Pool Line Min Width", GroupName = "Display", Order = 760)]
    [Range(1, 10)]
    public int PoolLineMinWidth
    {
        get => _settings.PoolLineMinWidth;
        set { _settings.PoolLineMinWidth = value; RecalculateValues(); }
    }

    [Display(Name = "Pool Line Max Width", GroupName = "Display", Order = 770)]
    [Range(1, 20)]
    public int PoolLineMaxWidth
    {
        get => _settings.PoolLineMaxWidth;
        set { _settings.PoolLineMaxWidth = value; RecalculateValues(); }
    }

    [Display(Name = "Buy-Side Colour", GroupName = "Display", Order = 780)]
    public System.Windows.Media.Color BuySideColor { get; set; } = System.Windows.Media.Colors.OrangeRed;

    [Display(Name = "Sell-Side Colour", GroupName = "Display", Order = 790)]
    public System.Windows.Media.Color SellSideColor { get; set; } = System.Windows.Media.Colors.DodgerBlue;

    protected override void OnInitialize()
    {
        ResetState();
    }

    private void ResetState()
    {
        _settings.TickSize = InstrumentInfo?.TickSize ?? 0.25m;
        _engine = new StopHuntEngine(_settings);
        _bars.Clear();
        _processedUpTo = -1;
        _provisionalArmed = [];
    }

    protected override void OnCalculate(int bar, decimal value)
    {
        // Bar 0 arriving again means ATAS restarted the calculation (settings changed,
        // history reloaded). Everything downstream must start from a clean slate.
        if (bar == 0)
            ResetState();

        SyncBars(bar);

        // Only closed bars are fed to the engine. ATAS re-invokes this for the forming
        // bar on every tick, and consuming it repeatedly would double-count touches and
        // re-fire events.
        while (_processedUpTo < bar - 1)
        {
            _processedUpTo++;
            _engine.ProcessBar(_bars, _processedUpTo);
        }

        _provisionalArmed = _engine.GetProvisionalArmed(_bars[bar]);
    }

    /// <summary>Keeps the POCO bar list in step with the chart, refreshing the forming bar
    /// in place as it develops.</summary>
    private void SyncBars(int bar)
    {
        while (_bars.Count <= bar)
            _bars.Add(ToBar(_bars.Count));

        _bars[bar] = ToBar(bar);
    }

    /// <summary>The single point in the project where an ATAS type becomes a domain type.</summary>
    private Core.Bar ToBar(int index)
    {
        var candle = GetCandle(index);

        var levels = candle.GetAllPriceLevels()
            .Select(level => new PriceLevel(level.Price, level.Bid, level.Ask))
            .OrderBy(level => level.Price)
            .ToList();

        return new Core.Bar(
            Index: index,
            OpenTimeUtc: ToUtc(candle.Time),
            CloseTimeUtc: ToUtc(candle.LastTime),
            Open: candle.Open,
            High: candle.High,
            Low: candle.Low,
            Close: candle.Close,
            Volume: candle.Volume,
            Levels: levels);
    }

    /// <summary>Session logic works in UTC and converts to exchange time itself, so
    /// timestamps must arrive as genuine UTC rather than unlabelled local time.</summary>
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private readonly Dictionary<DrawingLayouts, int> _onRenderCallsByLayout = [];
    private DateTime _lastDiagDrawUtc = DateTime.MinValue;

    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        // DISPROVEN: context.Clear(Color) wipes the entire shared chart canvas (candles,
        // footprint, volume profile - everything), not just this indicator's own previous
        // drawing. Confirmed live: candles disappeared entirely with only our own markers
        // left on an otherwise black chart. Do not call Clear() here again.

        // New hypothesis from live testing: the diagnostic text (fixed to a screen corner)
        // only appeared/disappeared depending on where the mouse cursor was - which points
        // at ATAS calling OnRender with a clip region limited to whatever small area needs
        // repainting (e.g. around the cursor), not the whole panel. Anything outside that
        // clip on a given call would simply be left as whatever was drawn there last time -
        // which would also explain pool lines/markers "freezing" outside the clipped area.
        // RenderContext exposes ResetClip()/SetClip()/ClipBounds; widening the clip (unlike
        // Clear(), this doesn't erase anything) is the candidate fix.
        var clipBeforeReset = context.ClipBounds;
        context.ResetClip();

        // TEMPORARY diagnostic (see field comment above): fixed-screen-corner lines, tied
        // to no bar or price at all, so they must stay visible and update regardless of
        // scroll/zoom if OnRender is really being called each frame for that layout.
        _onRenderCallCount++;
        _onRenderCallsByLayout[layout] = _onRenderCallsByLayout.GetValueOrDefault(layout) + 1;
        // Filtering by layout alone still produced overlapping text, meaning OnRender fires
        // more than once per visual frame even for a single layout (likely once per dirty
        // region/tile ATAS repaints). Throttling by wall-clock time instead guarantees at
        // most one legible draw roughly twice a second, regardless of call multiplicity.
        var now = DateTime.UtcNow;
        if (Container is not null && (now - _lastDiagDrawUtc).TotalMilliseconds > 500)
        {
            _lastDiagDrawUtc = now;
            var font = new OFT.Rendering.Tools.RenderFont("Arial", 11);
            var y = Container.Region.Top + 30;
            context.DrawString(
                $"OnRender #{_onRenderCallCount} @ {DateTime.Now:HH:mm:ss.fff} thisCall.layout={layout}",
                font, System.Drawing.Color.Lime, Container.Region.Left + 10, y);
            y += 16;
            context.DrawString($"  clipBeforeReset={clipBeforeReset}", font, System.Drawing.Color.Cyan,
                Container.Region.Left + 10, y);
            y += 16;
            foreach (var (l, count) in _onRenderCallsByLayout.OrderBy(kv => kv.Key.ToString()))
            {
                context.DrawString($"  layout={l} calls={count}", font, System.Drawing.Color.Lime,
                    Container.Region.Left + 10, y);
                y += 16;
            }

            if (ChartInfo is not null && _bars.Count > 0)
            {
                var pc = ChartInfo.PriceChartContainer;
                var lastBarX = pc.GetXByBarNumber(_bars.Count - 1);
                context.DrawString(
                    $"  priceContainer: First={pc.FirstVisibleBarNumber} Last={pc.LastVisibleBarNumber} " +
                    $"TotalBars={pc.TotalBars} XOfLastBar({_bars.Count - 1})={lastBarX}",
                    font, System.Drawing.Color.Yellow, Container.Region.Left + 10, y);
                y += 16;
                context.DrawString(
                    $"  this.: First={FirstVisibleBarNumber} Last={LastVisibleBarNumber}",
                    font, System.Drawing.Color.Yellow, Container.Region.Left + 10, y);
            }
        }

        if (ChartInfo is null || Container is null || _bars.Count == 0)
            return;

        var priceContainer = ChartInfo.PriceChartContainer;

        // Deliberately reading FirstVisibleBarNumber/LastVisibleBarNumber off priceContainer,
        // not off `this` (the indicator instance also exposes same-named properties). Live
        // testing showed drawn elements freezing at a stale viewport - pool lines stuck at
        // an old right edge, sweep markers culled as "not visible" once zoomed in - while
        // GetXByBarNumber/GetYByPrice on this same priceContainer stayed correct throughout.
        // That points at the indicator-level shortcut lagging the real viewport; the
        // container is the object ATAS's own candles are drawn from, so it can't lag itself.
        var scope = new Rendering.RenderScope(
            FirstVisibleBar: Math.Max(0, priceContainer.FirstVisibleBarNumber),
            LastVisibleBar: Math.Min(_bars.Count - 1, priceContainer.LastVisibleBarNumber),
            XOfBar: priceContainer.GetXByBarNumber,
            YOfPrice: price => priceContainer.GetYByPrice(price, false));

        if (scope.FirstVisibleBar > scope.LastVisibleBar)
            return;

        var buySide = ToDrawingColor(BuySideColor);
        var sellSide = ToDrawingColor(SellSideColor);

        if (_settings.ShowPoolLines)
            Rendering.PoolLineRenderer.Draw(context, scope, _engine.Pools, _settings, buySide, sellSide);

        Rendering.SweepRenderer.Draw(
            context, scope, _engine.Events, _provisionalArmed, _bars.Count - 1, _settings, buySide, sellSide);
    }

    private static System.Drawing.Color ToDrawingColor(System.Windows.Media.Color color)
        => System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
}
