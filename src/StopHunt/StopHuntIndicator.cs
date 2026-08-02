using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Drawing;
using System.Drawing.Drawing2D;
using ATAS.Indicators;
using ATAS.Indicators.Drawing;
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

    // ------------------------------------------------------------------------------
    // Native drawing objects (see docs/atas-api-notes.md, "RenderContext-based drawing
    // does not reliably track pan/zoom"). Pool lines and markers are now TrendLine/
    // DrawingText objects that ATAS itself repositions every frame, instead of raw
    // RenderContext pixel calls recomputed in OnRender. They are synced from OnCalculate,
    // where the underlying domain state (_engine.Pools / _engine.Events / _provisionalArmed)
    // actually changes - not from OnRender, which fires far more often than that.
    // ------------------------------------------------------------------------------

    /// <summary>One TrendLine per live pool, keyed by LiquidityPool.Id. TrendLines is a
    /// real, mutable, ATAS-owned list (ExtendedIndicator.TrendLines), so entries can be
    /// truly removed - unlike the AddText-based markers below.</summary>
    private readonly Dictionary<int, TrendLine> _poolLineObjects = [];

    /// <summary>One DrawingText per confirmed sweep that was actually shown (ShowMarkers
    /// on, score above MinScore). _engine.Events only ever grows, so this only ever grows
    /// too; _syncedEventCount is the separate cursor into _engine.Events that decides which
    /// events are "new" - the two are not index-aligned, since filtered-out events never
    /// get an object at all.</summary>
    private readonly List<DrawingText> _confirmedMarkerObjects = [];
    private int _syncedEventCount;

    /// <summary>Pooled slots for the armed-preview triangles. _provisionalArmed is replaced
    /// wholesale every tick (not additive like Events), but AddText has no discovered
    /// removal path at all (see docs/atas-api-notes.md) - no exposed list, no Remove method.
    /// So slots are never destroyed, only blanked and reused: the pool grows to the highest
    /// number of simultaneously-armed pools ever seen in one tick and stays there.</summary>
    private readonly List<DrawingText> _armedMarkerObjects = [];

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
        _syncedEventCount = 0;

        // Bar 0 arriving again means the whole calculation restarted (settings changed,
        // history reloaded) and _engine above was just replaced - but TrendLines and every
        // DrawingText object belong to this ATAS indicator instance, not to _engine, and
        // are NOT cleared by any of that. Without this, every ResetState would leave the
        // previous run's objects on the chart forever and pile a fresh, duplicate set on
        // top as bars replay.
        foreach (var line in _poolLineObjects.Values)
        {
            TrendLines.Remove(line);
            line.Pen.Dispose();
        }
        _poolLineObjects.Clear();

        // AddText's objects have no discovered removal path at all (no exposed list, no
        // Remove method - see docs/atas-api-notes.md). Blanking (empty text, fully
        // transparent colors) is the best available substitute for "remove".
        //
        // Confirmed markers: nothing will ever revisit an old object again after this -
        // a future SweepEvent at the same bar/pool is a different event - so blank them
        // and drop the references; any marker still needed gets a brand new object as
        // bars replay.
        foreach (var marker in _confirmedMarkerObjects)
            HideMarker(marker);
        _confirmedMarkerObjects.Clear();

        // Armed-marker slots are deliberately NOT cleared: SyncArmedMarkers blanks and
        // reuses them every tick regardless, and RecalculateValues (hence ResetState) can
        // fire repeatedly while the user is dragging a settings slider - dropping the pool
        // here would mean re-creating a fresh batch of objects on every single one of those.
        foreach (var marker in _armedMarkerObjects)
            HideMarker(marker);
    }

    private static void HideMarker(DrawingText marker)
    {
        marker.Text = string.Empty;
        marker.Textcolor = Color.Transparent;
        marker.Outlinecolor = Color.Transparent;
        marker.FillColor = Color.Transparent;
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
        var processedNewBar = false;
        while (_processedUpTo < bar - 1)
        {
            _processedUpTo++;
            _engine.ProcessBar(_bars, _processedUpTo);
            processedNewBar = true;
        }

        // Pool lines and confirmed markers reflect state that only changes when a bar
        // actually closes - syncing them on every tick (OnCalculate fires on every one)
        // would be pure waste, recomputing pens/colors for data that has not moved.
        if (processedNewBar)
        {
            SyncPoolLines();
            SyncConfirmedMarkers();
        }

        // The armed preview is different: it reflects the still-forming bar and is
        // genuinely live, so it has to resync on every tick regardless.
        _provisionalArmed = _engine.GetProvisionalArmed(_bars[bar]);
        SyncArmedMarkers(bar);
    }

    // ===================== Native rendering sync =====================

    private const int PoolLineMinAlpha = 60;
    private const int PoolLineMaxAlpha = 235;
    private const int PoolLineConsumedAlpha = 55;

    /// <summary>Adds/updates a TrendLine per live pool and drops the ones for pools the
    /// registry has aged out (or removes all of them if pool lines are switched off).
    /// Ported from the old PoolLineRenderer's opacity/width-by-strength formula.</summary>
    private void SyncPoolLines()
    {
        var buySide = ToDrawingColor(BuySideColor);
        var sellSide = ToDrawingColor(SellSideColor);
        var seenPoolIds = new HashSet<int>();

        if (_settings.ShowPoolLines)
        {
            foreach (var pool in _engine.Pools)
            {
                seenPoolIds.Add(pool.Id);

                if (!_poolLineObjects.TryGetValue(pool.Id, out var line))
                {
                    line = new TrendLine(pool.CreatedBarIndex, pool.Price, pool.CreatedBarIndex + 1, pool.Price,
                        new Pen(Color.Gray, 1));
                    _poolLineObjects[pool.Id] = line;
                    TrendLines.Add(line);
                }

                UpdatePoolLine(line, pool, buySide, sellSide);
            }
        }

        List<int>? stale = null;
        foreach (var id in _poolLineObjects.Keys)
            if (!seenPoolIds.Contains(id))
                (stale ??= []).Add(id);

        if (stale is null)
            return;

        foreach (var id in stale)
        {
            var line = _poolLineObjects[id];
            TrendLines.Remove(line);
            line.Pen.Dispose();
            _poolLineObjects.Remove(id);
        }
    }

    /// <summary>Mutates the line's existing Pen in place (Color/Width/DashStyle are all
    /// settable) rather than allocating a new one every sync: System.Drawing.Pen is a real
    /// IDisposable GDI object, unlike the old RenderPen, and this is called once per closed
    /// bar per pool for as long as the pool lives - a fresh Pen every time would be a slow
    /// GDI handle leak over a long session.</summary>
    private void UpdatePoolLine(TrendLine line, LiquidityPool pool, Color buySide, Color sellSide)
    {
        line.FirstBar = pool.CreatedBarIndex;
        line.FirstPrice = pool.Price;
        line.SecondPrice = pool.Price;

        var baseColor = pool.Side == PoolSide.BuySide ? buySide : sellSide;
        var strength = (double)Math.Clamp(pool.Strength, 0m, 10m) / 10d;
        var pen = line.Pen;

        if (pool.State == PoolState.Consumed)
        {
            line.IsRay = false;
            line.SecondBar = pool.ConsumedBarIndex + _settings.ConsumedPoolVisibleBars;
            pen.Color = Rendering.RenderScope.WithAlpha(Color.Gray, PoolLineConsumedAlpha);
            pen.Width = 1;
            pen.DashStyle = DashStyle.Dash;
        }
        else
        {
            // IsRay draws from FirstBar out to whatever the current right edge is, so an
            // active pool's line always reaches "now" without us ever tracking what the
            // current bar is - SecondBar only has to point in the right direction.
            line.IsRay = true;
            line.SecondBar = pool.CreatedBarIndex + 1;

            var alpha = (int)(PoolLineMinAlpha + strength * (PoolLineMaxAlpha - PoolLineMinAlpha));
            var width = _settings.PoolLineMinWidth
                        + (int)Math.Round(strength * (_settings.PoolLineMaxWidth - _settings.PoolLineMinWidth));
            pen.Color = Rendering.RenderScope.WithAlpha(baseColor, alpha);
            pen.Width = Math.Max(1, width);
            pen.DashStyle = DashStyle.Solid;
        }
    }

    private const int MarkerBaseAlpha = 80;
    private const int MarkerAlphaRange = 175;
    private const int ArmedMarkerAlpha = 90;

    /// <summary>_engine.Events only ever grows, so only genuinely new events (from
    /// _syncedEventCount onward) need a look - already-synced ones never change.</summary>
    private void SyncConfirmedMarkers()
    {
        var events = _engine.Events;

        for (; _syncedEventCount < events.Count; _syncedEventCount++)
        {
            var sweep = events[_syncedEventCount];

            // MinScore/ShowMarkers are display filters over an event that stays recorded
            // regardless - but since changing either setting triggers RecalculateValues
            // (a full ResetState + replay), the filter only actually needs to be applied
            // once, right here, at the moment each event is first created.
            if (!_settings.ShowMarkers || sweep.Score < _settings.MinScore)
                continue;

            _confirmedMarkerObjects.Add(CreateConfirmedMarker(sweep));
        }
    }

    private DrawingText CreateConfirmedMarker(SweepEvent sweep)
    {
        var pointsDown = sweep.Side == PoolSide.BuySide;
        var baseColor = pointsDown ? ToDrawingColor(BuySideColor) : ToDrawingColor(SellSideColor);
        var alpha = MarkerBaseAlpha + (int)(Math.Clamp(sweep.Score, 0d, 10d) / 10d * MarkerAlphaRange);
        var color = Rendering.RenderScope.WithAlpha(baseColor, alpha);
        var text = ComposeMarkerText(pointsDown, sweep.Score);

        // The overload's parameter *names* are not recoverable via reflection (see
        // docs/atas-api-notes.md) - only positions/types, resolved empirically against the
        // compiler. Whatever this call actually did with them, Bar/TextPrice/Text/Textcolor
        // are re-asserted through their real, unambiguous property setters right after.
        var marker = AddText(
            $"stophunt-confirm-{sweep.ConfirmBarIndex}-{sweep.Pool.Id}",
            text,
            pointsDown,
            sweep.ConfirmBarIndex,
            sweep.Pool.Price,
            0,
            0,
            color,
            Color.Transparent,
            Color.Transparent,
            9f,
            DrawingText.TextAlign.Center,
            true);

        marker.Bar = sweep.ConfirmBarIndex;
        marker.TextPrice = sweep.Pool.Price;
        marker.Text = text;
        marker.Textcolor = color;
        marker.Outlinecolor = Color.Transparent;
        marker.FillColor = Color.Transparent;

        return marker;
    }

    private string ComposeMarkerText(bool pointsDown, double score)
    {
        var arrow = pointsDown ? "▼" : "▲"; // "▼" buy-side (level above, rejected down) / "▲" sell-side
        return _settings.ShowScoreLabel ? $"{arrow} {score:0.#}" : arrow;
    }

    /// <summary>_provisionalArmed is replaced wholesale every tick. Reuses as many pooled
    /// slots as there are currently-armed pools, growing the pool the first time it needs
    /// to; any slots left over from a tick with more armed pools than this one are blanked,
    /// not discarded (see the _armedMarkerObjects field comment for why).</summary>
    private void SyncArmedMarkers(int formingBarIndex)
    {
        var armed = _provisionalArmed;

        for (var i = 0; i < armed.Count; i++)
        {
            var marker = GetOrCreateArmedSlot(i);

            if (!_settings.ShowArmedMarkers)
            {
                HideMarker(marker);
                continue;
            }

            var pool = armed[i];
            var pointsDown = pool.Side == PoolSide.BuySide;
            var baseColor = pointsDown ? ToDrawingColor(BuySideColor) : ToDrawingColor(SellSideColor);

            marker.Bar = formingBarIndex;
            marker.TextPrice = pool.Price;
            marker.Text = pointsDown ? "▽" : "△"; // hollow triangle: not confirmed yet
            marker.Textcolor = Rendering.RenderScope.WithAlpha(baseColor, ArmedMarkerAlpha);
            marker.Outlinecolor = Color.Transparent;
            marker.FillColor = Color.Transparent;
        }

        for (var i = armed.Count; i < _armedMarkerObjects.Count; i++)
            HideMarker(_armedMarkerObjects[i]);
    }

    private DrawingText GetOrCreateArmedSlot(int index)
    {
        if (index < _armedMarkerObjects.Count)
            return _armedMarkerObjects[index];

        var marker = AddText(
            $"stophunt-armed-{index}",
            string.Empty,
            true,
            0,
            0m,
            0,
            0,
            Color.Transparent,
            Color.Transparent,
            Color.Transparent,
            9f,
            DrawingText.TextAlign.Center,
            true);

        _armedMarkerObjects.Add(marker);
        return marker;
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

    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        // Pool lines and markers no longer go through here at all - they are native
        // TrendLine/DrawingText objects (see SyncPoolLines/SyncConfirmedMarkers/
        // SyncArmedMarkers, synced from OnCalculate) that ATAS repositions itself every
        // frame. Only the sweep zones remain: filled, semi-transparent rectangles, for
        // which no native equivalent was found (see docs/atas-api-notes.md) - they stay on
        // raw RenderContext drawing, with the same known pan/zoom caveat as before.
        //
        // DISPROVEN during live testing: context.Clear(Color) wipes the entire shared chart
        // canvas (candles, footprint, volume profile - everything), not just this
        // indicator's own previous drawing. Do not call Clear() here.
        context.ResetClip();

        if (ChartInfo is null || Container is null || _bars.Count == 0)
            return;

        var priceContainer = ChartInfo.PriceChartContainer;

        // Deliberately reading FirstVisibleBarNumber/LastVisibleBarNumber off priceContainer,
        // not off `this` (the indicator instance also exposes same-named properties) - see
        // docs/atas-api-notes.md, the indicator-level shortcut was found to lag the real
        // viewport during live pan/zoom testing while the container's own copy did not.
        var scope = new Rendering.RenderScope(
            FirstVisibleBar: Math.Max(0, priceContainer.FirstVisibleBarNumber),
            LastVisibleBar: Math.Min(_bars.Count - 1, priceContainer.LastVisibleBarNumber),
            XOfBar: priceContainer.GetXByBarNumber,
            YOfPrice: price => priceContainer.GetYByPrice(price, false));

        if (scope.FirstVisibleBar > scope.LastVisibleBar)
            return;

        var buySide = ToDrawingColor(BuySideColor);
        var sellSide = ToDrawingColor(SellSideColor);

        Rendering.SweepRenderer.Draw(context, scope, _engine.Events, _settings, buySide, sellSide);
    }

    private static Color ToDrawingColor(System.Windows.Media.Color color)
        => Color.FromArgb(color.A, color.R, color.G, color.B);
}
