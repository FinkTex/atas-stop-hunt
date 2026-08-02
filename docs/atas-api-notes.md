## Native drawing objects (TrendLine/AddText) — implemented, reflection-confirmed shapes now exercised by the compiler (2026-08-02)

Follow-up to the section immediately below this one: the rendering layer was rewritten to
use `TrendLines`/`AddText` instead of raw `RenderContext` drawing for pool lines and
markers (`StopHuntIndicator.SyncPoolLines`/`SyncConfirmedMarkers`/`SyncArmedMarkers`, all
called from `OnCalculate`). What follows is settled by successful compilation against the
real `ATAS.Indicators.dll` reference (`<Private>false</Private>`, so it compiles against
the real types even though the assembly isn't copied to output) — not yet by a live chart.

**`AddText` — the working overload.** Of the four overloads found, the one actually used
is declared on `ExtendedIndicator` (13 parameters) and its position/type order matches
`BaseDrawingText`'s/`DrawingText`'s own settable properties one-to-one, in this order:

```csharp
DrawingText AddText(string tag, string text, bool isAbovePrice, int bar, decimal price,
    int xOffset, int yOffset, Color textColor, Color outlineColor, Color fillColor,
    float fontSize, DrawingText.TextAlign align, bool autoSize)
```

Compiles and resolves unambiguously with `Color` = `System.Drawing.Color` (not WPF's).
`DrawingText.TextAlign` is a nested enum with literal values `Left`, `Right`, `Center`
(confirmed via `MetadataLoadContext`, see PART 27 in a since-reverted probe run — the
technique from the Task 13/15 entries below, no permanent change to `ApiProbe`). Parameter
*names* are still not recoverable from metadata (`MetadataLoadContext` never sees IL/PDB
info), so the code additionally re-asserts `Bar`/`TextPrice`/`Text`/`Textcolor` through
their real property setters immediately after the call, as insurance against a
misidentified position — cheap, and it compiled clean either way.

**No removal path exists for `AddText`'s objects — load-bearing finding.** Reflection was
extended (temporary `ApiProbe` additions, PART 20–26, reverted after use) specifically
hunting for whatever `TrendLines` is to `AddText`'s output: a list, a collection, a
`Remove`/`Delete` method, anything. Result: **nothing found.** No `Texts` property, no
`DrawingTexts` property, no `Remove*Text*`/`Delete*` method anywhere across
`ATAS.Indicators`/`ATAS.Indicators.Technical`/`OFT.Rendering`/`OFT.Attributes`/
`ATAS.DataFeedsCore`. `BaseDrawingText` does expose a settable `Tag` (`string`) property,
which is plausibly meant for exactly this (some upsert-by-tag mechanism), but nothing in
the reflected API surface confirms or denies that — it was not relied upon.

Consequence for the implementation: `DrawingText` objects, once added, are never destroyed
— only "soft-hidden" by blanking (`Text = ""`, `Textcolor`/`Outlinecolor`/`FillColor` all
set to `Color.Transparent`) via `StopHuntIndicator.HideMarker`. Confirmed-sweep markers are
hidden-then-abandoned on `ResetState()` (nothing ever revisits an old one afterwards).
Armed-preview markers use a pooled-slot design instead (`_armedMarkerObjects`, grows to the
high-water mark of simultaneously-armed pools and is reused forever, slots blanked rather
than freed) specifically so `ResetState()` — which `RecalculateValues()` can trigger
repeatedly while a user drags a settings slider — doesn't leak a fresh batch of objects
every time. **Whether blanking actually renders as fully invisible (no residual outline/
fill box, no stray empty-string glyph) is unverified — this needs the live chart.**

**`TrendLine`/`Pen` — real, removable, and mutable in place.** `ExtendedIndicator.TrendLines`
is a genuine `List<TrendLine>`: `Add`/`Remove` work as expected and were used for real
removal (pools the registry ages out, and the full cleanup in `ResetState()`).
`TrendLine.Pen` is `System.Drawing.Pen` — a real `IDisposable` GDI object, unlike
`RenderPen`. Two consequences acted on: (1) removed `TrendLine`s have their `Pen` disposed
explicitly (`line.Pen.Dispose()`) right after `TrendLines.Remove(line)`; (2) rather than
allocating a new `Pen` every sync (called once per closed bar per live pool, for as long as
the pool lives), `Pen.Color`/`Width`/`DashStyle` are mutated in place on the existing `Pen`
— avoids a slow GDI-handle leak over a long session without needing to dispose-and-replace
on every single sync.

**Open items for live verification (Task 16), all flagged in code comments too:**
- Does a `TrendLine` with `IsRay = true` actually extend to the current right edge on pan/
  zoom, as its name and the reflected shape suggest? This is the entire point of switching
  to it.
- Does a blanked (`Text=""`, fully transparent colors) `DrawingText` render as truly
  invisible?
- Is the guessed 13-parameter `AddText` position mapping actually correct at runtime (as
  opposed to merely compiling)? The immediate post-call property re-assignment is a safety
  net for this, but only a live chart proves it either was or wasn't necessary.
- `isAbovePrice` was passed as `pointsDown` for confirmed markers (a guess: "true" for a
  buy-side hunt, since that pool sits above the highs) — purely cosmetic if wrong, worth a
  glance on the live chart.

## RenderContext-based drawing does not reliably track pan/zoom — root cause found, Task 16 live testing (2026-08-02)

**Symptom, extensively live-tested:** pool lines and sweep markers, drawn via raw `RenderContext`
calls in `OnRender` (`PoolLineRenderer`/`SweepRenderer`), stay visually frozen at old pixel
positions while panning/zooming the chart, even though every value feeding the coordinate math
(`priceContainer.FirstVisibleBarNumber`/`LastVisibleBarNumber`/`GetXByBarNumber`/`GetYByPrice`)
was confirmed live and correct on every call (a diagnostic overlay proved `OnRender` fires
continuously with fresh, changing values). Ruled out along the way, each with live evidence:
- Subscribing to only `DrawingLayouts.Final` — fixed nothing by itself; subscribing to
  `Historical | LatestBar | Final` did not fix the freeze either, though it may still be correct/needed.
- Reading `FirstVisibleBarNumber`/`LastVisibleBarNumber` off the indicator instance instead of
  `priceContainer` — switched to the container's copy, no change in the freeze behaviour.
- A clip-region restriction (`context.ClipBounds`) limiting redraws to a small area near the
  mouse — disproven: `clipBeforeReset` was the full panel rectangle on every sampled call.
- Missing `context.Clear(Color)` before drawing — **actively harmful**, not the fix: `Clear`
  wipes the *entire shared chart canvas* (candles, footprint, volume profile, everything), not
  a private per-indicator layer. Confirmed live: candles vanished entirely, leaving only our own
  markers on an otherwise black chart. Do not call `Clear()` on the `OnRender` context again.

**Actual root cause (best-supported conclusion):** `RenderContext`/`OnRender` is the wrong
mechanism entirely for content that must stay bar/price-anchored across pans and zooms. ATAS's
own candles, footprint and volume profile always tracked correctly because they are *not* drawn
this way internally — and neither are user-drawn trend lines, which is why those always pan
correctly. There is a second, completely separate drawing mechanism for exactly this purpose:
**native, bar/price-anchored drawing objects** that ATAS itself is responsible for positioning
every frame, added once and left for the platform to manage.

**Discovered API surface (reflection-confirmed shape, not yet executed against a live chart):**

- `ExtendedIndicator.TrendLines` — `List<ATAS.Indicators.Drawing.TrendLine>`. `TrendLine` has
  `FirstBar`/`FirstPrice`/`SecondBar`/`SecondPrice` (int/decimal), `Pen` (`System.Drawing.Pen`,
  the plain BCL type, not `RenderPen`), and `IsRay` (`bool`) — a ray drawn from the first point
  and extended indefinitely past the edge of the chart, which sidesteps ever needing to know
  "what is the current bar" for a still-active pool's line at all.
- `ExtendedIndicator.HorizontalLinesTillTouch` — `List<ATAS.Indicators.Drawing.LineTillTouch>`,
  a `TrendLine` subclass with its own `CheckIfTouched(decimal, decimal, int, int)` and `Finished`.
  Not used here: this project already has its own touch/consumption detection
  (`PoolRegistry`/`SweepTracker`), so a plain `TrendLine` with full manual control is the better
  fit than re-deriving state from this type's built-in touch logic.
- `Indicator.AddText(...)` (four overloads, exact parameter *names* not recoverable via
  `MetadataLoadContext` — only shapes; resolve empirically against the compiler, the established
  pattern in this project for exactly this situation) returns a `Drawing.DrawingText`, which has
  `Bar` (int), `TextPrice` (decimal), `Text` (string), `Textcolor`/`Outlinecolor`/`FillColor`
  (`System.Drawing.Color`), `IsAbovePrice` (bool), `XOffset`/`YOffset` (int), `FontSize` (float),
  `AutoSize` (bool), `Align` (`DrawingText.TextAlign`). Candidate mechanism for score labels and
  (via a triangle glyph, e.g. "▲"/"▼", as the text) the confirm/armed markers, replacing
  `context.DrawString`/`FillPolygon`.
- No native equivalent was found for a filled, semi-transparent rectangle (the sweep zones).
  `TrendLines`/`HorizontalLinesTillTouch` are lines only, `AddText` is text only. Sweep zones may
  need to stay on raw `RenderContext.FillRectangle` (same freeze risk applies) or be redesigned.
- `IDrawingObjectsListInfo` (`ChartInfo.DrawingObjectsListInfo`) only exposes `HorizontalLines`/
  `HorizontalChannels` as read-only `IEnumerable` — for *reading* what the user has manually
  drawn, not a mechanism for an indicator to add its own objects. Not useful here.

**Design implication for the fix:** since these native objects are positioned by ATAS every
frame regardless of when we touch them, the natural sync point is wherever the underlying data
actually changes (i.e. after `_engine.ProcessBar(...)` inside `OnCalculate`), not inside
`OnRender` — `OnRender` fires far more often than the domain state changes, and native objects
do not need re-positioning on every paint the way raw pixel drawing did.

## DrawingLayouts is a [Flags] enum — resolved during Task 16 live testing (2026-08-02)

Reflection-confirmed numeric values: `None=1`, `Historical=2`, `LatestBar=4`, `Final=8`
(has `[FlagsAttribute]`, so these combine with `|`).

**Symptom that led here:** in live testing on a real NQ M5 chart, all drawn elements (pool
lines, sweep zones, markers) stayed frozen at their last-rendered screen position when the
user panned/scrolled the chart with the mouse — they only updated on a real recalculation
(e.g. a settings change). The candles themselves scrolled normally underneath.

**Cause:** `StopHuntIndicator`'s constructor called `SubscribeToDrawingEvents(DrawingLayouts.Final)`
only (copied from the Task 1 plan template, never tested against panning specifically — the
Task 1 probe only confirmed a line and text appeared once, on initial load). ATAS evidently
renders the scrollable historical chart area as its own layer (`Historical`) that repaints
independently on pan/zoom without a full recalculation; an indicator subscribed only to
`Final` never gets an `OnRender` call for that repaint, so its last-drawn pixels just sit
there while the candles move.

**Fix:** subscribe to `DrawingLayouts.Historical | DrawingLayouts.LatestBar | DrawingLayouts.Final`
instead of `Final` alone. `Historical` is what makes pool lines/sweep zones track panning of
past bars; `LatestBar` is presumably what the armed-preview marker on the still-forming bar
needs. Not independently verified which single flag is strictly necessary vs. which are
belt-and-braces — subscribing to all three was the pragmatic fix given the cost of an extra
`OnRender` call is negligible for this indicator's draw volume. If this needs revisiting,
the numeric values above make it easy to test flags individually.

## Indicator.FirstVisibleBarNumber/LastVisibleBarNumber lag the real viewport — resolved during Task 16 live testing (2026-08-02)

After the `DrawingLayouts` fix above, panning improved but two symptoms remained: pool lines
for still-active pools stayed truncated at some old right edge instead of reaching the current
bar (visually "trailing left", sometimes floating entirely off in blank space to the left of
the visible candles), and sweep markers/zones progressively disappeared the further the user
zoomed in on the same time range.

**Cause:** `OnRender` built `RenderScope` from `FirstVisibleBarNumber`/`LastVisibleBarNumber`
read directly off the indicator instance (`this.FirstVisibleBarNumber`, inherited from
`ATAS.Indicators.Indicator`). Reflection (`ApiProbe` PART 17-19, temporary, reverted after)
confirms this pair exists as a **separate** property declared independently on `Indicator`
*and* on `IChartContainer` (the runtime type of `ChartInfo.PriceChartContainer`, the object
already used for `GetXByBarNumber`/`GetYByPrice`). The indicator-level pair does not reliably
track the live viewport on pure pan/zoom — it appears to reflect a snapshot from around the
last real recalculation rather than the current screen. `IChartContainer`'s own copy did not
show this problem: since `GetXByBarNumber`/`GetYByPrice` on that same container object were
already positioning elements correctly when they rendered at all, its visible-range properties
are the trustworthy source, not `this`'s.

**Fix:** read `priceContainer.FirstVisibleBarNumber`/`priceContainer.LastVisibleBarNumber`
instead of the indicator-level shortcut, using the same `ChartInfo.PriceChartContainer`
instance already captured for the coordinate delegates. `IChartContainer` additionally exposes
`TotalBars` and `GetVisibleBarsCount` if a future task needs them.

# ATAS API notes

Generated by `tools/ApiProbe` (a throwaway reflection probe, see Task 1). Since
`Assembly.LoadFrom` cannot execute ATAS.Indicators.dll outside the ATAS process (it
depends on WPF assemblies - WindowsBase, PresentationCore - that aren't resolvable
for execution in a plain console app), the probe uses `System.Reflection.MetadataLoadContext`
instead: it reads assembly metadata without ever executing code, so unresolvable
runtime dependencies don't matter, only that the files are findable on disk. The
resolver was seeded with the ATAS Platform directory, the
`Microsoft.NETCore.App.Ref` and `Microsoft.WindowsDesktop.App.Ref` 10.0.10 reference
packs, and `System.Private.CoreLib.dll` from the 10.0.10 shared runtime (needed as
the MetadataLoadContext's designated core assembly).

## Verified on 2026-08-01

- Two-assembly deploy (StopHunt.dll + StopHunt.Core.dll): PENDING — awaiting manual load in ATAS
- ATAS version: 8.0.14.396

## The six questions (Step 9), answered from verified signatures

1. **`OnCalculate` exact signature.** `protected abstract void OnCalculate(int bar, decimal value)`,
   declared on `ATAS.Indicators.BaseIndicator` (two levels above `Indicator` itself: `Indicator` :
   `ExtendedIndicator` : `BaseIndicator`). Matches the plan's assumption exactly. `IsAbstract=True`,
   so every indicator must override it - there is no default no-op.

2. **`OnRender` exact signature.** `protected virtual void OnRender(RenderContext context, DrawingLayouts layout)`,
   declared on `ATAS.Indicators.ExtendedIndicator`. Second parameter is indeed `ATAS.Indicators.DrawingLayouts`
   (not `OFT.Rendering.DrawingLayouts` or similar) - the plan's assumption was correct. `IsAbstract=False`
   (has a base implementation), `IsVirtual=True`.

   Note: `DrawingLayouts` reports `IsEnum=False` when inspected under `MetadataLoadContext`,
   which looks alarming at first - but its actual shape (`base=System.Enum`, a `value__` int
   field, and static literal fields `None`/`Historical`/`LatestBar`/`Final` all of type
   `DrawingLayouts`) is the textbook layout of an ordinary CLR enum. This is almost certainly a
   `MetadataLoadContext` quirk in how it resolves `System.Enum` identity across the synthetic
   core-assembly setup used here, not a real API oddity. `DrawingLayouts.Final` is used in
   `ProbeIndicator.cs` exactly as the plan assumed and it compiles fine against the real
   `ATAS.Indicators.dll` reference, confirming it behaves as a normal enum at compile time.

3. **Candle access.** `protected IndicatorCandle GetCandle(int bar)`, declared on `ExtendedIndicator`
   (non-virtual, `protected`). Returns `ATAS.Indicators.IndicatorCandle`. Matches the plan.

4. **Footprint access on `IndicatorCandle`.** `GetAllPriceLevels()` → `IEnumerable<PriceVolumeInfo>`,
   plus an overload `GetAllPriceLevels(PriceVolumeInfo)`. Also present: `GetPriceVolumeInfo(decimal)`
   and `GetPriceVolumeInfo(decimal, PriceVolumeInfo)` for looking up a single price level directly.
   Matches the plan's assumption exactly.

5. **`PriceVolumeInfo` properties.** `Price` (decimal), `Bid` (decimal), `Ask` (decimal), `Volume`
   (decimal), `Ticks` (int), `Time` (int), `Between` (decimal, likely volume traded between bid/ask -
   i.e. at neither the best bid nor best ask). All properties have public setters too (mutable POCO).
   Matches the plan's assumption of `Price`/`Bid`/`Ask` availability.

6. **`TickSize` and candle timestamp/timezone.**
   - `TickSize`: available directly as a shortcut property on `Indicator` itself -
     `Indicator.TickSize` (decimal) - no need to go through `InstrumentInfo`. It's also reachable via
     `Indicator.InstrumentInfo.TickSize` (`InstrumentInfo` is typed `IInstrumentInfo`).
   - Candle timestamp: `IndicatorCandle.Time` (`DateTime`) and `IndicatorCandle.LastTime` (`DateTime`,
     presumably the time of the last trade/update within the bar).
   - Timezone: `IInstrumentInfo.TimeZone` (`int`) via `Indicator.InstrumentInfo.TimeZone`. The plan
     didn't assume a concrete member for this; the probe found it's an `int`, not a `TimeZoneInfo` -
     likely a raw UTC offset or an internal timezone id. Needs confirmation against real chart data
     in a later task if timezone-sensitive session logic (ONH/ONL, RTH windows) depends on its exact
     meaning.

## Discrepancies found vs. the plan's assumed API (fixed in `ProbeIndicator.cs`)

1. **`DisplayNameAttribute` needs its own `using`.** It is not an `OFT.Attributes` type (that
   assembly has no `DisplayNameAttribute` at all - see Part 10 below). It resolves to the BCL's
   `System.ComponentModel.DisplayNameAttribute`, confirmed by inspecting the actual attribute
   metadata on a real ATAS indicator (`DomV10.MainIndicator`, tagged
   `[DisplayNameAttribute("MBO DOM")]` and `[CategoryAttribute("Order Book")]`, both
   `System.ComponentModel`). Added `using System.ComponentModel;` to `ProbeIndicator.cs`.

2. **No `ChartInfo.GetYByPrice(decimal)`.** `IChart` (the `ChartInfo` type) has no such member.
   The price-to-pixel conversion the plan assumed instead lives on `IChartContainer` as
   `GetYByPrice(decimal, bool)` — two args, not one — reachable only via
   `ChartInfo.PriceChartContainer.GetYByPrice(price, someBool)`. The meaning of the bool parameter
   wasn't investigated (not needed - see below). Simpler alternative found and used instead: the
   indicator's own `Container` (`IIndicatorContainer`, already used in the plan's code for
   `Container.Region`) exposes `GetYByValue(decimal)` — single arg, no boolean — which is the more
   natural fit since `ProbeIndicator` already holds a reference to `Container`. `ProbeIndicator.cs`
   now uses `Container.GetYByValue(_lastClose)`.

3. **`Container` is a nullable property.** `IIndicatorContainer? Container` — under
   `Nullable enable` this produces `CS8602` if dereferenced without a check. Added `Container is null`
   to the existing guard in `OnRender`, and dropped the now-unneeded `ChartInfo is null` check (the
   method no longer touches `ChartInfo`).

4. **`RenderPen` does not implement `IDisposable`.** The plan's `using var pen = new RenderPen(...)`
   fails to compile (`CS1674`). Changed to a plain `var pen = new RenderPen(...)` with no `using`.

None of these affect `StopHunt.Core` - they're all adapter-side (`ProbeIndicator.cs`), exactly as the
plan anticipated ("weicht etwas von den Annahmen ... ab, werden dort die Signaturen angepasst").

## Raw reflection dump

The sections below (`PART 1` onward) are the unedited output of `tools/ApiProbe`, kept for
reference when writing Tasks 12-15. `PART 1`-`PART 2` correspond to Step 8/9 of the brief; `PART 3`
onward were added while chasing down the answers above (base-hierarchy walks, real usage samples,
etc.) once the plain declared-only, `Indicator`-only search in `PART 1` turned out to miss most of
what's actually declared on `ExtendedIndicator`/`BaseIndicator`.

### PART 1: public instance members declared directly on the named type

### ATAS.Indicators.Indicator  (base: ExtendedIndicator)
  Property System.String Category
  Property ATAS.Indicators.IChart ChartInfo
  Property System.String ChartType
  Property System.String DataPath
  Method   System.String get_Category()
  Method   ATAS.Indicators.IChart get_ChartInfo()
  Method   System.String get_ChartType()
  Method   System.String get_DataPath()
  Method   System.Boolean get_IgnoreHistoryScale()
  Method   System.String get_Instrument()
  Method   ATAS.Indicators.IPlatformSettings get_PlatformSettings()
  Method   System.String get_TimeFrame()
  Method   ATAS.DataFeedsCore.Statistics.ITradingStatisticsProvider get_TradingStatisticsProvider()
  Method   System.Int32 get_ValueAreaPercent()
  Property System.Boolean IgnoreHistoryScale
  Property System.String Instrument
  Property ATAS.Indicators.IPlatformSettings PlatformSettings
  Method   System.Void RefreshData()
  Method   System.Void set_IgnoreHistoryScale(System.Boolean)
  Property System.String TimeFrame
  Property ATAS.DataFeedsCore.Statistics.ITradingStatisticsProvider TradingStatisticsProvider
  Property System.Int32 ValueAreaPercent

### ATAS.Indicators.IndicatorCandle  (base: Object)
  Constructor System.Void .ctor(ATAS.Indicators.ISupportedPriceInfo, ATAS.Indicators.IIntCandle, System.Decimal)
  Property System.Decimal Ask
  Property System.Decimal Betweens
  Property System.Decimal Bid
  Property System.Decimal Close
  Property System.Decimal Delta
  Method   System.Decimal get_Ask()
  Method   System.Decimal get_Betweens()
  Method   System.Decimal get_Bid()
  Method   System.Decimal get_Close()
  Method   System.Decimal get_Delta()
  Method   System.Decimal get_High()
  Method   System.DateTime get_LastTime()
  Method   System.Decimal get_Low()
  Method   ATAS.Indicators.PriceVolumeInfo get_MaxAskPriceInfo()
  Method   ATAS.Indicators.PriceVolumeInfo get_MaxBidPriceInfo()
  Method   System.Decimal get_MaxDelta()
  Method   ATAS.Indicators.PriceVolumeInfo get_MaxNegativeDeltaPriceInfo()
  Method   System.Decimal get_MaxOI()
  Method   ATAS.Indicators.PriceVolumeInfo get_MaxPositiveDeltaPriceInfo()
  Method   ATAS.Indicators.PriceVolumeInfo get_MaxTickPriceInfo()
  Method   ATAS.Indicators.PriceVolumeInfo get_MaxTimePriceInfo()
  Method   ATAS.Indicators.PriceVolumeInfo get_MaxVolumePriceInfo()
  Method   System.Decimal get_MinDelta()
  Method   System.Decimal get_MinOI()
  Method   System.Decimal get_OI()
  Method   System.Decimal get_Open()
  Method   System.Decimal get_Ticks()
  Method   System.DateTime get_Time()
  Method   ATAS.Indicators.ValueArea get_ValueArea()
  Method   System.Decimal get_Volume()
  Method   System.Decimal get_VWAP()
  Method   System.Collections.Generic.IEnumerable`1[ATAS.Indicators.PriceVolumeInfo] GetAllPriceLevels()
  Method   System.Collections.Generic.IEnumerable`1[ATAS.Indicators.PriceVolumeInfo] GetAllPriceLevels(ATAS.Indicators.PriceVolumeInfo)
  Method   ATAS.Indicators.PriceVolumeInfo GetPriceVolumeInfo(System.Decimal)
  Method   ATAS.Indicators.PriceVolumeInfo GetPriceVolumeInfo(System.Decimal, ATAS.Indicators.PriceVolumeInfo)
  Property System.Decimal High
  Property System.DateTime LastTime
  Property System.Decimal Low
  Property ATAS.Indicators.PriceVolumeInfo MaxAskPriceInfo
  Property ATAS.Indicators.PriceVolumeInfo MaxBidPriceInfo
  Property System.Decimal MaxDelta
  Property ATAS.Indicators.PriceVolumeInfo MaxNegativeDeltaPriceInfo
  Property System.Decimal MaxOI
  Property ATAS.Indicators.PriceVolumeInfo MaxPositiveDeltaPriceInfo
  Property ATAS.Indicators.PriceVolumeInfo MaxTickPriceInfo
  Property ATAS.Indicators.PriceVolumeInfo MaxTimePriceInfo
  Property ATAS.Indicators.PriceVolumeInfo MaxVolumePriceInfo
  Property System.Decimal MinDelta
  Property System.Decimal MinOI
  Property System.Decimal OI
  Property System.Decimal Open
  Property System.Decimal Ticks
  Property System.DateTime Time
  Property ATAS.Indicators.ValueArea ValueArea
  Property System.Decimal Volume
  Property System.Decimal VWAP

### ATAS.Indicators.PriceVolumeInfo  (base: Object)
  Constructor System.Void .ctor()
  Property System.Decimal Ask
  Property System.Decimal Between
  Property System.Decimal Bid
  Method   System.Decimal get_Ask()
  Method   System.Decimal get_Between()
  Method   System.Decimal get_Bid()
  Method   System.Decimal get_Price()
  Method   System.Int32 get_Ticks()
  Method   System.Int32 get_Time()
  Method   System.Decimal get_Volume()
  Property System.Decimal Price
  Method   System.Void set_Ask(System.Decimal)
  Method   System.Void set_Between(System.Decimal)
  Method   System.Void set_Bid(System.Decimal)
  Method   System.Void set_Price(System.Decimal)
  Method   System.Void set_Ticks(System.Int32)
  Method   System.Void set_Time(System.Int32)
  Method   System.Void set_Volume(System.Decimal)
  Property System.Int32 Ticks
  Property System.Int32 Time
  Property System.Decimal Volume

### ATAS.Indicators.InstrumentInfo  (base: Object)
  Constructor System.Void .ctor(System.String, System.String, System.Decimal, System.Int32)
  Property System.String Exchange
  Method   System.String get_Exchange()
  Method   System.String get_Instrument()
  Method   System.Decimal get_TickSize()
  Method   System.Int32 get_TimeZone()
  Property System.String Instrument
  Method   System.Void set_TimeZone(System.Int32)
  Property System.Decimal TickSize
  Property System.Int32 TimeZone

### OFT.Rendering.Context.RenderContext
  System.Void BeginRender()
  System.Int32 Clear(System.Drawing.Color)
  OFT.Rendering.Context.RenderContext CreateLayoutRenderContext(OFT.Rendering.DrawingLayout)
  System.Int32 DrawCachedHeatmap(OFT.Rendering.Heatmap.HeatmapControl, System.Drawing.Rectangle)
  System.Int32 DrawEllipse(OFT.Rendering.Tools.RenderPen, System.Drawing.Rectangle)
  System.Int32 DrawFillRectangle(OFT.Rendering.Tools.RenderPen, System.Drawing.Color, System.Drawing.Rectangle)
  System.Int32 DrawFillRectangle(OFT.Rendering.Tools.RenderPen, System.Drawing.Color, System.Drawing.Rectangle, System.Int32)
  System.Int32 DrawHeatmap(OFT.Rendering.Heatmap.HeatmapControl, System.Drawing.Rectangle)
  System.Int32 DrawLayout(OFT.Rendering.DrawingLayout, System.Drawing.Point)
  System.Int32 DrawLine(OFT.Rendering.Tools.RenderPen, System.Int32, System.Int32, System.Int32, System.Int32)
  System.Int32 DrawLines(OFT.Rendering.Tools.RenderPen, System.Drawing.Point[])
  System.Int32 DrawPolygon(OFT.Rendering.Tools.RenderPen, System.Drawing.Point[])
  System.Int32 DrawQuadraticSpline(OFT.Rendering.Tools.RenderPen, System.Drawing.Point[])
  System.Int32 DrawRectangle(OFT.Rendering.Tools.RenderPen, System.Drawing.Rectangle)
  System.Int32 DrawRectangle(OFT.Rendering.Tools.RenderPen, System.Drawing.Rectangle, System.Int32)
  System.Int32 DrawSmoothedLine(OFT.Rendering.Tools.RenderPen, System.Drawing.Point[])
  System.Int32 DrawStaticImage(System.Drawing.Image, System.Drawing.Rectangle)
  System.Int32 DrawStaticImage(OFT.Rendering.IBitmapImage, System.Drawing.Rectangle)
  System.Int32 DrawString(System.String, OFT.Rendering.Tools.RenderFont, System.Drawing.Color, System.Int32, System.Int32)
  System.Int32 DrawString(System.String, OFT.Rendering.Tools.RenderFont, System.Drawing.Color, System.Int32, System.Int32, OFT.Rendering.Tools.RenderStringFormat)
  System.Int32 DrawString(System.String, OFT.Rendering.Tools.RenderFont, System.Drawing.Color, System.Drawing.Rectangle)
  System.Int32 DrawString(System.String, OFT.Rendering.Tools.RenderFont, System.Drawing.Color, System.Drawing.Rectangle, OFT.Rendering.Tools.RenderStringFormat)
  System.Void EndRender()
  System.Int32 FillEllipse(System.Drawing.Color, System.Drawing.Rectangle)
  System.Int32 FillHistogram(System.Drawing.Color, System.Drawing.Point[])
  System.Int32 FillPie(System.Drawing.Color, System.Drawing.Rectangle, System.Single, System.Single)
  System.Int32 FillPolygon(System.Drawing.Color, System.Drawing.Point[])
  System.Int32 FillPolygon(System.Drawing.Color, System.Drawing.Color, System.Drawing.Point[], System.Boolean)
  System.Int32 FillRectangle(System.Drawing.Color, System.Drawing.Color, System.Drawing.Rectangle)
  System.Int32 FillRectangle(System.Drawing.Color, System.Drawing.Rectangle)
  System.Int32 FillRectangle(System.Drawing.Color, System.Drawing.Rectangle, System.Int32)
  System.Int32 FillRectangle(System.Drawing.Color, System.Drawing.Color, System.Drawing.Rectangle, System.Boolean)
  System.Drawing.Rectangle get_ClipBounds()
  System.Single get_FontAntiAliasingMinSize()
  System.Boolean get_IsValid()
  OFT.Rendering.Context.IRenderContextSettings get_Settings()
  System.Drawing.Size get_Size()
  System.Drawing.Size MeasureString(System.String, OFT.Rendering.Tools.RenderFont)
  System.Drawing.Rectangle MeasureStringWithOverhang(System.String, OFT.Rendering.Tools.RenderFont)
  System.Int32 PrepareCachedHeatmap(OFT.Rendering.Heatmap.HeatmapControl)
  System.Int32 ResetClip()
  System.Void set_FontAntiAliasingMinSize(System.Single)
  System.Int32 SetClip(System.Drawing.Rectangle)
  System.Int32 SetInterpolationMode(OFT.Rendering.Context.RenderInterpolationModes)
  System.Int32 SetSmoothingMode(OFT.Rendering.Context.RenderSmoothingModes)
  System.Int32 SetTextRenderingHint(OFT.Rendering.Context.RenderTextRenderingHint)
  System.Int32 TranslateTransform(System.Int32, System.Int32)

### OFT.Rendering.Tools.RenderPen
  System.Boolean Equals(OFT.Rendering.Tools.RenderPen)
  System.Boolean Equals(System.Object)
  System.Drawing.Color get_Color()
  OFT.Rendering.Tools.RenderAdjustableArrowCap get_CustomEndCap()
  OFT.Rendering.Tools.RenderAdjustableArrowCap get_CustomStartCap()
  System.Single[] get_DashPattern()
  System.Drawing.Drawing2D.DashStyle get_DashStyle()
  System.Single get_Width()
  System.Int32 GetHashCode()
  System.Void set_CustomEndCap(OFT.Rendering.Tools.RenderAdjustableArrowCap)
  System.Void set_CustomStartCap(OFT.Rendering.Tools.RenderAdjustableArrowCap)
  System.Void set_DashPattern(System.Single[])
  System.Void set_DashStyle(System.Drawing.Drawing2D.DashStyle)
  System.Void set_Width(System.Single)

### OFT.Rendering.Tools.RenderFont
  System.Boolean Equals(OFT.Rendering.Tools.RenderFont)
  System.Boolean Equals(System.Object)
  System.Boolean get_Bold()
  System.String get_FontFamily()
  System.Boolean get_Italic()
  System.Single get_Size()
  System.Drawing.FontStyle get_Style()
  System.Drawing.GraphicsUnit get_Unit()
  System.Int32 GetHashCode()
  System.String ToString()


### PART 2: Indicator's full base-type chain

  ATAS.Indicators.Indicator  (ATAS.Indicators)
  ATAS.Indicators.ExtendedIndicator  (ATAS.Indicators)
  ATAS.Indicators.BaseIndicator  (ATAS.Indicators)
  ATAS.Indicators.ChartObject  (ATAS.Indicators)
  ATAS.Indicators.Filters.TrackedPropertyBase  (ATAS.Indicators)
  System.Object  (System.Runtime)

### PART 3: OnCalculate / OnRender / GetCandle / SubscribeToDrawingEvents across the whole hierarchy (public+protected, declared at any level)

  [ExtendedIndicator] Method   ATAS.Indicators.IIndicatorContainer get_Container()
  [ExtendedIndicator] Method   System.Void set_Container(ATAS.Indicators.IIndicatorContainer)
  [ExtendedIndicator] Method   System.Void OnContainerChanged(ATAS.Indicators.IIndicatorContainer)
  [ExtendedIndicator] Method   System.Void OnRender(OFT.Rendering.Context.RenderContext, ATAS.Indicators.DrawingLayouts)
  [ExtendedIndicator] Method   System.Void SubscribeToDrawingEvents(ATAS.Indicators.DrawingLayouts)
  [ExtendedIndicator] Method   ATAS.Indicators.IndicatorCandle GetCandle(System.Int32)
  [ExtendedIndicator] Property ATAS.Indicators.IIndicatorContainer Container
  [BaseIndicator] Method   System.Void OnCalculate(System.Int32, System.Decimal)

### PART 4: DrawingLayouts type

  ATAS.Indicators.DrawingLayouts  (IsEnum=False, IsValueType=False, base=System.Enum)
  static public/internal fields:
    DrawingLayouts None
    DrawingLayouts Historical
    DrawingLayouts LatestBar
    DrawingLayouts Final
  static public/internal properties:
  instance members:
    Field    System.Int32 value__

### PART 5: IChart interface (ChartInfo type) - looking for GetYByPrice

  ATAS.Indicators.IChart
    Method   ATAS.Indicators.IChartColorsStore get_ColorsStore()
    Method   ATAS.Indicators.IChartCoordinatesManager get_CoordinatesManager()
    Method   ATAS.Indicators.IMouseLocationInfo get_MouseLocationInfo()
    Method   ATAS.Indicators.IKeyboardInfo get_KeyboardInfo()
    Method   ATAS.Indicators.IDrawingObjectsListInfo get_DrawingObjectsListInfo()
    Method   ATAS.Indicators.IChartContainer get_PriceChartContainer()
    Method   ATAS.Indicators.IContainer get_ChartContainer()
    Method   OFT.Rendering.Tools.RenderFont get_PriceAxisFont()
    Method   System.String get_StringFormat()
    Method   System.String get_ChartType()
    Method   System.String get_TimeFrame()
    Method   System.Collections.Generic.IEnumerable`1[ATAS.Indicators.TradingSessionDescription] get_TradingSessionDescriptions()
    Method   ATAS.Indicators.ChartVisualModes get_ChartVisualMode()
    Method   System.Void set_ChartVisualMode(ATAS.Indicators.ChartVisualModes)
    Method   ATAS.Indicators.FootprintContentModes get_FootprintContentMode()
    Method   System.Void set_FootprintContentMode(ATAS.Indicators.FootprintContentModes)
    Method   ATAS.Indicators.FootprintVisualModes get_FootprintVisualMode()
    Method   System.Void set_FootprintVisualMode(ATAS.Indicators.FootprintVisualModes)
    Method   ATAS.Indicators.FootprintColorSchemes get_FootprintColorScheme()
    Method   System.Void set_FootprintColorScheme(ATAS.Indicators.FootprintColorSchemes)
    Method   System.Boolean get_HidePriceAxis()
    Method   System.Void set_HidePriceAxis(System.Boolean)
    Method   System.Int32 get_StatusLineHorizontalOffset()
    Method   System.Void set_StatusLineHorizontalOffset(System.Int32)
    Method   System.Int32 get_IndicatorsListVerticalOffset()
    Method   System.Void set_IndicatorsListVerticalOffset(System.Int32)
    Method   System.Int32 get_IndicatorsListHorizontalOffset()
    Method   System.Void set_IndicatorsListHorizontalOffset(System.Int32)
    Method   System.Decimal get_DpiY()
    Method   System.Decimal get_DpiX()
    Method   System.String TryGetMinimizedVolumeString(System.Decimal)
    Method   System.String TryGetMinimizedVolumeString(System.Decimal, System.Decimal)
    Method   System.String GetPriceString(System.Decimal)
    Property ATAS.Indicators.IChartColorsStore ColorsStore
    Property ATAS.Indicators.IChartCoordinatesManager CoordinatesManager
    Property ATAS.Indicators.IMouseLocationInfo MouseLocationInfo
    Property ATAS.Indicators.IKeyboardInfo KeyboardInfo
    Property ATAS.Indicators.IDrawingObjectsListInfo DrawingObjectsListInfo
    Property ATAS.Indicators.IChartContainer PriceChartContainer
    Property ATAS.Indicators.IContainer ChartContainer
    Property OFT.Rendering.Tools.RenderFont PriceAxisFont
    Property System.String StringFormat
    Property System.String ChartType
    Property System.String TimeFrame
    Property System.Collections.Generic.IEnumerable`1[ATAS.Indicators.TradingSessionDescription] TradingSessionDescriptions
    Property ATAS.Indicators.ChartVisualModes ChartVisualMode
    Property ATAS.Indicators.FootprintContentModes FootprintContentMode
    Property ATAS.Indicators.FootprintVisualModes FootprintVisualMode
    Property ATAS.Indicators.FootprintColorSchemes FootprintColorScheme
    Property System.Boolean HidePriceAxis
    Property System.Int32 StatusLineHorizontalOffset
    Property System.Int32 IndicatorsListVerticalOffset
    Property System.Int32 IndicatorsListHorizontalOffset
    Property System.Decimal DpiY
    Property System.Decimal DpiX

### PART 6: DisplayNameAttribute location


### PART 7: Indicator constructors

  System.Void .ctor(System.Boolean)
  System.Void .ctor(ATAS.Indicators.DataSeriesType)

### PART 8: EnableCustomDrawing / DenyToChangePanel across hierarchy

  [ExtendedIndicator] Method   System.Boolean get_DenyToChangePanel()
  [ExtendedIndicator] Method   System.Void set_DenyToChangePanel(System.Boolean)
  [ExtendedIndicator] Method   System.Boolean get_EnableCustomDrawing()
  [ExtendedIndicator] Method   System.Void set_EnableCustomDrawing(System.Boolean)
  [ExtendedIndicator] Property System.Boolean DenyToChangePanel
  [ExtendedIndicator] Property System.Boolean EnableCustomDrawing

### PART 9: TickSize / InstrumentInfo access from the indicator side (across whole hierarchy + IIndicatorContainer)

  [Indicator] Method   ATAS.Indicators.IInstrumentInfo get_InstrumentInfo()
  [Indicator] Method   System.Decimal get_TickSize()
  [Indicator] Property ATAS.Indicators.IInstrumentInfo InstrumentInfo
  [Indicator] Property System.Decimal TickSize
  --- ATAS.Indicators.IIndicatorContainer members ---
    Method   System.Void add_OnChange(System.Action`1[System.Drawing.Rectangle])
    Method   System.Void remove_OnChange(System.Action`1[System.Drawing.Rectangle])
    Method   System.Decimal get_Maximum()
    Method   System.Decimal get_Minimum()
    Method   System.Drawing.Rectangle get_RelativeRegion()
    Method   System.Void set_RelativeRegion(System.Drawing.Rectangle)
    Method   System.Int32 GetYByValue(System.Decimal)
    Property System.Decimal Maximum
    Property System.Decimal Minimum
    Property System.Drawing.Rectangle RelativeRegion
    Event    System.Action`1[System.Drawing.Rectangle] OnChange

  --- any type anywhere with 'TickSize' member ---
  [#=zJMt4VwNW9Zuc03Ugvim6u_I3PMLxJqxvFDJvZS2Z2g7uHyRCXRwpeio=] Method   System.Decimal get_TickSize()
  [#=zJMt4VwNW9Zuc03Ugvim6u_I3PMLxJqxvFDJvZS2Z2g7uHyRCXRwpeio=] Property System.Decimal TickSize
  [ATAS.Indicators.Drawing.DrawingText] Method   System.Decimal get_TickSize()
  [ATAS.Indicators.Drawing.DrawingText] Property System.Decimal TickSize
  [ATAS.Indicators.Heatmap.IHeatmapIndicatorContext] Method   System.Decimal get_TickSize()
  [ATAS.Indicators.Heatmap.IHeatmapIndicatorContext] Property System.Decimal TickSize
  [ATAS.Indicators.IInstrumentInfo] Method   System.Decimal get_TickSize()
  [ATAS.Indicators.IInstrumentInfo] Property System.Decimal TickSize
  [ATAS.Indicators.Indicator] Method   System.Decimal get_TickSize()
  [ATAS.Indicators.Indicator] Property System.Decimal TickSize
  [ATAS.Indicators.InstrumentInfo] Method   System.Decimal get_TickSize()
  [ATAS.Indicators.InstrumentInfo] Property System.Decimal TickSize
  [OFT.Rendering.Heatmap.HeatmapIndicatorContext] Method   System.Decimal get_TickSize()
  [OFT.Rendering.Heatmap.HeatmapIndicatorContext] Property System.Decimal TickSize
  [ATAS.DataFeedsCore.IPriceFormatter] Method   System.Decimal get_TickSize()
  [ATAS.DataFeedsCore.IPriceFormatter] Property System.Decimal TickSize
  [ATAS.DataFeedsCore.Security] Method   System.Decimal get_TickSize()
  [ATAS.DataFeedsCore.Security] Property System.Decimal TickSize

### PART 10: All public types in OFT.Attributes.dll

  OFT.Attributes.DataSeriesTypes
  OFT.Attributes.Editors.CheckEditorAttribute
  OFT.Attributes.Editors.ComboBoxEditorAttribute
  OFT.Attributes.Editors.DataSeriesEditorAttribute
  OFT.Attributes.Editors.IsExpandedAttribute
  OFT.Attributes.Editors.MaskAttribute
  OFT.Attributes.Editors.MaskTypes
  OFT.Attributes.Editors.NumericEditorAttribute
  OFT.Attributes.Editors.NumericEditorTypes
  OFT.Attributes.Editors.PostValueModeAttribute
  OFT.Attributes.Editors.PostValueModes
  OFT.Attributes.Editors.SelectAllOnModes
  OFT.Attributes.Editors.SelectDirectoryEditorAttribute
  OFT.Attributes.Editors.SelectFileEditorAttribute
  OFT.Attributes.Editors.SelectFileTypes
  OFT.Attributes.Editors.SoundComboBoxEditorAttribute
  OFT.Attributes.Editors.TextEditorAttribute
  OFT.Attributes.Extensions
  OFT.Attributes.FeatureIdAttribute
  OFT.Attributes.HelpLinkAttribute
  OFT.Attributes.IgnoreCloneAttribute
  OFT.Attributes.LogoAttribute
  OFT.Attributes.MappingAttribute
  OFT.Attributes.ModuleHelpLinkAttribute
  OFT.Attributes.ParameterAttribute
  OFT.Attributes.ReferralLinkAttribute
  OFT.Attributes.RegisterLinkAttribute
  OFT.Attributes.SupportedExchangesAttribute
  OFT.Attributes.TabAttribute
  OFT.Attributes.VisibleWhenAttribute

### PART 11: Attributes applied to a real Indicator subclass in ATAS.Indicators.Technical, to see real usage pattern

  Sample type: DomV10.MainIndicator
    [System.Runtime.CompilerServices.NullableContextAttribute((Byte)1)]
    [System.Runtime.CompilerServices.NullableAttribute((Byte)0)]
    [System.ComponentModel.DisplayNameAttribute((String)MBO DOM)]
    [OFT.Attributes.HelpLinkAttribute((String)https://help.atas.net/support/solutions/articles/72000633231)]
    [System.ComponentModel.CategoryAttribute((String)Order Book)]

### PART 12: Does System.ComponentModel.DisplayNameAttribute exist and resolve? (BCL attribute, not OFT-specific)

  Not resolvable from loaded assemblies (expected - it lives in System.ComponentModel.Primitives, not loaded here).

### PART 13: IChartCoordinatesManager (GetYByPrice?) and IContainer/IIndicatorContainer.Region shape

  ATAS.Indicators.IChartCoordinatesManager
    Method   System.Void ScrollPrice(System.Int32)
    Method   System.Void ChangeRowsHeight(System.Decimal)
    Method   System.Void StartScaling(System.Int32)
    Method   System.Void EndScaling()
    Method   System.Void UpdateChartYScaleOnMouseMove(System.Int32, System.Int32)
    Method   System.Void UpdateChartYScaleOnMouseWheel(System.Int32)
    Method   System.Void MoveChartUpAndDown(System.Int32)
    Method   System.Void EnableAutoScale()

  ATAS.Indicators.IContainer
    Method   System.Drawing.Rectangle get_Region()
    Property System.Drawing.Rectangle Region

### PART 14: OnCalculate / OnRender exact modifiers (virtual/abstract/family)

  OnCalculate: IsVirtual=True, IsAbstract=True, IsFamily=True, IsPublic=False, IsFamilyOrAssembly=False
  OnRender: IsVirtual=True, IsAbstract=False, IsFamily=True, IsPublic=False, IsFamilyOrAssembly=False
  GetCandle: IsVirtual=False, IsFamily=True, IsPublic=False

### PART 15: search everywhere for GetYBy* (price->pixel conversion), since GetYByPrice was not found on IChart

  [ATAS.Indicators.IChartContainer] Method   System.Int32 GetYByPrice(System.Decimal, System.Boolean)
  [ATAS.Indicators.IChartContainer] Method   System.Int32 GetXByBarNumber(System.Int32)
  [ATAS.Indicators.IChartContainer] Method   System.Int32 GetXByBar(System.Int32, System.Boolean)
  [ATAS.Indicators.IIndicatorContainer] Method   System.Int32 GetYByValue(System.Decimal)

### PART 16: IInstrumentInfo members (TimeZone?)

    Method   System.String get_Instrument()
    Method   System.String get_Exchange()
    Method   System.Decimal get_TickSize()
    Method   System.Int32 get_TimeZone()
    Property System.String Instrument
    Property System.String Exchange
    Property System.Decimal TickSize
    Property System.Int32 TimeZone

---

## Price-to-pixel conversion — settled by manual test on a live NQ chart, 2026-08-01

The plan assumed `ChartInfo.GetYByPrice(decimal)`. That member does not exist. Task 1 substituted
the indicator's own `Container.GetYByValue(decimal)`, which compiled but was **wrong**: it maps a
value inside the indicator's private panel scale, and an indicator that declares no data series has
an empty scale, so every line was drawn at the very top of the chart.

The probe was then rebuilt to draw all three candidates at once in distinct colours. Result reported
by the operator: **green and blue both land exactly on the close; orange sits at the top of the
chart.**

Conclusion for the renderers:

```csharp
var priceContainer = ChartInfo.PriceChartContainer;   // IChartContainer
int y = priceContainer.GetYByPrice(price, false);     // both bool values worked; false is fine
int x = priceContainer.GetXByBarNumber(barIndex);
```

The second argument to `GetYByPrice` made no visible difference on a linear price axis. It most
likely selects linear versus logarithmic scaling, so it would only matter on a log-scaled chart.

**Do not use `IIndicatorContainer.GetYByValue` for price-panel overlays.**

---

## Visible-bar range — name-level check only, 2026-08-01

The plan's Task 15 reads `FirstVisibleBarNumber` / `LastVisibleBarNumber` directly on the indicator.
A metadata string scan of `ATAS.Indicators.dll` confirms both names exist, and `get_FirstVisibleBarNumber`
confirms at least one of them is a property rather than a field or a local. `FirstVisibleBar`,
`LastVisibleBar`, `VisibleBarsCount` and `BarsWidth` also exist as names.

**This is existence, not a signature.** The declaring type was not established — they may live on
`Indicator`/`ExtendedIndicator` or on `IChartContainer` (reachable via `ChartInfo.PriceChartContainer`,
which is where the coordinate conversions turned out to live). Whoever implements the renderers should
let the compiler settle it and record the answer here, rather than assuming the plan guessed the
receiver correctly — it guessed wrong for `GetYByPrice`.
---

## Additions from Task 13 (2026-08-01): RedrawChart, DrawAbovePrice, RecalculateValues

Found while writing `StopHuntIndicator.cs`, which needed a redraw-only call for
display-only settings (e.g. `MinScore`, the `Show*` toggles) so a settings change
doesn't force a full re-run of detection just to hide a marker. The plan assumed a
parameterless `RedrawChart()`; that doesn't exist. Verified with the same
`MetadataLoadContext` technique as the rest of this file, via a temporary addition to
`tools/ApiProbe/Program.cs` that was reverted afterward (no permanent change to that
tool) — so this section is the only record of these findings.

**Verified (reflection-confirmed shape, not executed):**

- `ExtendedIndicator.RedrawChart(RedrawArg)` — takes a mandatory `RedrawArg`, no
  parameterless overload and no other overload of `RedrawChart` exists on
  `ExtendedIndicator` or anywhere in its base chain.
- `ATAS.Indicators.RedrawArg` — reference type, one constructor:
  `RedrawArg(System.Drawing.Rectangle region)`. Two public, publicly-settable
  properties: `RedrawRegion` (`System.Drawing.Rectangle`) and `ForceRedraw` (`bool`).
- `ExtendedIndicator.RecalculateValues()` — parameterless, exactly as the plan assumed.
  No changes needed at any call site for this one.
- `ExtendedIndicator.DrawAbovePrice` — `bool`, public getter and setter. Exists exactly
  as the plan's constructor code assumed (`DrawAbovePrice = false;`).

**Unverified / inferred — flagging explicitly so it isn't mistaken for a tested fact:**

- What `ForceRedraw = true` actually does at runtime, and whether `Rectangle.Empty`
  combined with it produces a full repaint (as opposed to, say, no-op on an empty
  region). Reflection only gives shape, never behavior — this was never executed
  inside a running ATAS instance. Until confirmed, `StopHuntIndicator` does **not**
  use `RedrawChart` at all: every settings property, including the display-only ones,
  calls `RecalculateValues()`. The reasoning (from code review during Task 13): a
  wasted recalculation per toggle is a negligible cost, whereas a display toggle that
  silently stops updating the chart (if the `RedrawChart` guess were wrong) would look
  to the user like a broken indicator with no way to tell it apart from a bad setting.
- Task 16 (manual verification in the ATAS platform) is the place to actually load the
  indicator, flip a `Show*` checkbox, and confirm whether `RedrawChart(new
  RedrawArg(Rectangle.Empty) { ForceRedraw = true })` repaints the chart. If it does,
  swapping the display-only setters from `RecalculateValues()` to that call becomes a
  safe, verified optimization for whichever task touches `StopHuntIndicator.cs` next.

---

## Visible-bar range — resolved in Task 15

The name-level check above left it open whether `FirstVisibleBarNumber` /
`LastVisibleBarNumber` are declared on the indicator itself or only reachable through
`ChartInfo.PriceChartContainer`. Re-ran `tools/ApiProbe` with a temporary block (added,
run, then reverted — no permanent change to that tool, same pattern as the Task 13
`RedrawChart` investigation) searching all loaded assemblies for members containing
`VisibleBar`. Result: **both** exist, declared independently in two places:

- `ATAS.Indicators.Indicator` declares its own `FirstVisibleBarNumber` (`int`, get-only),
  `LastVisibleBarNumber` (`int`, get-only), and `VisibleBarsCount` (`int`, get-only).
- `ATAS.Indicators.IChartContainer` (reachable via `ChartInfo.PriceChartContainer`, same
  place the coordinate conversions live) separately declares `FirstVisibleBarNumber`,
  `LastVisibleBarNumber`, `GetVisibleBarsCount`, and `BarsWidth`.

Confirmed by compilation, not just reflection: `StopHuntIndicator.OnRender` reads the
unqualified `FirstVisibleBarNumber` / `LastVisibleBarNumber` directly on `this` (the
indicator instance) and the project builds with 0 warnings/errors — so the direct,
un-prefixed form the plan assumed is correct and resolves to `Indicator`'s own
properties. No need to go through `ChartInfo.PriceChartContainer` for this one, even
though that type happens to expose equivalent members too.

```csharp
var scope = new Rendering.RenderScope(
    FirstVisibleBar: Math.Max(0, FirstVisibleBarNumber),
    LastVisibleBar: Math.Min(_bars.Count - 1, LastVisibleBarNumber),
    XOfBar: priceContainer.GetXByBarNumber,
    YOfPrice: price => priceContainer.GetYByPrice(price, false));
```

## RenderPen / RenderFont constructors — resolved in Task 15

The raw reflection dump above (`PART 1`) lists only `Equals`/getters/setters for
`RenderPen` and `RenderFont`, with no `.ctor` line — an artifact of the probe's original
member filter for that section (`GetMethods`, which excludes constructors), not evidence
that the types lack public constructors. Resolved by compilation instead: both

```csharp
var pen = new RenderPen(color, width);          // Color, float/int width
var font = new RenderFont("Arial", 9);           // family name, size
```

compile cleanly with a plain `var` (no `using`) in `PoolLineRenderer.cs` and
`SweepRenderer.cs`. This also settles the open question from the earlier `RenderPen`
entry above: `RenderFont` likewise does not require (and does not support) `using var` —
the compiler accepted the plain form, consistent with `RenderPen` not implementing
`IDisposable`.
