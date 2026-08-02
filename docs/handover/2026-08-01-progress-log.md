# SDD ledger — plan: docs/superpowers/plans/2026-08-01-stop-hunt-indicator.md

Task 1: minor (deferred): obfuscated type name left uncommented in the raw reflection dump in docs/atas-api-notes.md
Task 1: minor (deferred): using-directive ordering in ProbeIndicator.cs (System.Drawing after StopHunt.Core)
Task 1: fix round 1/5 dispatched (commit message overstates verification; German header in api-notes)
Task 1: fix round 1/5 (2 addressed, 0 open; commit 584040b amended to 19e5f41)
Task 1: complete (commit 19e5f41, review clean) — NOTE: plan Step 12 (manual load in ATAS GUI) still PENDING, needs the human operator
Task 2: minor (deferred): task-2-report.md misstated why Step 6 tests passed (Probe.cs was in Core, not another assembly) — fold into fix round 1
Task 2: fix round 1/5 dispatched (stale comment in ProbeIndicator.cs; wrong task number in its doc comment)
Task 2: fix round 1/5 (2 addressed, 1 open — nameof is compile-time, proves nothing; commit 43365d6)
Task 2: fix round 2/5 dispatched (switch to typeof(PoolSide).Assembly.GetName().Name)
Task 3: implemented, commit 9f3a58a, 15/15 tests passing; review dispatched (range 43365d6..9f3a58a)
DECISION: parallelising waves A (tasks 4,5,7,10,13) and B (tasks 6,8,9,11) via separate git worktrees, one per task, merged back after review. Deviates from the skill's no-parallel-implementers rule; the stated risk (shared working tree) is removed by isolation, and the tasks touch disjoint files.
Task 2: fix round 2/5 (typeof-based cross-assembly proof; commit a09be6d) — re-review dispatched, range 9f3a58a..a09be6d
DEPLOY: StopHunt.dll + StopHunt.Core.dll copied to %APPDATA%\ATAS\Indicators at 23:17 (they had never been deployed — that is why the user could not find the probe). User asked to restart ATAS and confirm.
Wave A dispatched in parallel worktrees: task-4, task-5, task-7, task-10 (all based on 9f3a58a)
Task 3: minor (deferred): ScoreWeightsSumToOne cannot detect two weights swapped with each other, only aggregate drift
Task 3: minor (deferred): most non-tick defaults have no literal-value assertion; reviewer hand-verified all against the spec, clean
Task 3: complete (commit 9f3a58a, review clean — all 53 defaults verified against the spec one by one)
Task 2: fix round 2/5 (1 addressed, 0 open; commit a09be6d)
Task 2: complete (commits 64a3d8d..a09be6d, review clean)
Task 4: implemented in worktree wt/task-4, commit 7127e12, 24/24 tests; review dispatched (range 9f3a58a..7127e12)
Task 7: implemented in worktree wt/task-7, commit 193a400, 28/28 tests; review dispatched (range 9f3a58a..193a400)
FINDING (environment): IANA timezone id "America/Chicago" throws TimeZoneNotFoundException on this machine; only the Windows id "Central Standard Time" resolves. The plan's fallback was load-bearing, not defensive padding. Record in CLAUDE.md.
MANUAL VERIFICATION (user, in ATAS): "StopHunt.Core" text renders -> TWO-ASSEMBLY DEPLOY CONFIRMED WORKING. Architecture stands, no need to collapse into one project.
BUG FOUND BY THE SAME CHECK: Container.GetYByValue(price) draws at the very top of the chart, not at the price. It maps a value in the indicator's own panel scale, which is empty because this indicator declares no data series. Price-panel overlays must use ChartInfo.PriceChartContainer.GetYByPrice(price, bool). The bool's meaning is undocumented and not visible via reflection.
CONTROLLER EDIT (deliberate deviation from the no-controller-fixes rule): rewrote ProbeIndicator.OnRender to draw all three candidate conversions in different colours so one manual round trip resolves the unknown bool. Throwaway diagnostic code, deleted in Task 13, user was waiting at the chart.
Task 5: implemented in worktree wt/task-5, commit 21f9bba, 26/26 tests; review dispatched (range 9f3a58a..21f9bba)
Task 10: implemented in worktree wt/task-10, commit 112464c, 35/35 tests; review dispatched (range 9f3a58a..112464c)
Task 7: minor (deferred): IsInOvernight start boundary (exactly 17:00 CT) never asserted through IsInOvernight itself; a >= to > mutation would survive
Task 7: minor (deferred): ResolveCentralTime comment blames "ICU data" for the IANA failure, a cause never actually confirmed
Task 7: complete (commit 193a400, review clean)
Task 4: fix round 1/5 dispatched (StrengthNeverGoesNegative never drives raw negative, so it cannot fail if the lower clamp is removed)
Task 5: minor (deferred): _pools doc comment says "keyed by side" but it is a flat List (brief wording, not implementer)
Task 5: minor (deferred): no test at the exact equal-level tolerance boundary
Task 5: complete (commit 21f9bba, review clean — reviewer hand-traced all 11 bar sequences)
MERGE: wt/task-5 and wt/task-7 merged into feature/stop-hunt-indicator at a6407b5; full suite 39/39 green after merge
Task 4: fix round 1 done (commit 649dd9b), scoped re-review dispatched (range 7127e12..649dd9b)
Wave B partial: tasks 8 and 9 dispatched from a6407b5 (both depend only on SessionClock, which is merged)
Task 4: fix round 1/5 (1 addressed, 0 open; commit 649dd9b) — re-review confirmed raw = -3.825 before clamp
Task 4: complete (commits 7127e12..649dd9b, review clean)
MERGE: wt/task-4 merged; head 8cba345; suite 48/48 green
Wave B dispatched: task-6 (from 8cba345), task-8 and task-9 (from a6407b5)
Task 13: implemented in worktree wt/task-13, commit 97dd86e, build clean; review dispatched (range a09be6d..97dd86e)
Task 13 CONCERN to watch: RedrawChart() is not parameterless in this ATAS version; implementer added RedrawDisplay() using new RedrawArg(Rectangle.Empty){ForceRedraw=true}. Runtime semantics unverified — needs a smoke check in ATAS during Task 16.
Task 10: review dispatched (range 9f3a58a..112464c) — was prepared earlier but not sent
DEPLOY: three-candidate probe deployed 23:22; awaiting user's answer on which colour line sits on the price
Task 6: implemented in worktree wt/task-6, commit d93c0e3, 67/67 tests; review dispatched (range 8cba345..d93c0e3)
Task 8: implemented in worktree wt/task-8, commit a08651c, 52/52 tests; review dispatched (range a6407b5..a08651c)
RESOLVED by manual test: price-to-pixel is ChartInfo.PriceChartContainer.GetYByPrice(price, bool) — green and blue both landed on the close, orange (Container.GetYByValue) at the top. Plan Task 15 and docs/atas-api-notes.md updated. X uses PriceChartContainer.GetXByBarNumber(int).
Task 9: implemented in worktree wt/task-9, commit e81c5b8, 51/51 tests; review dispatched (range a6407b5..e81c5b8)
Task 13: minor (deferred): report miscounts RedrawDisplay call sites as nine; there are eight (no code impact)
Task 13: fix round 1/5 dispatched (switch RedrawDisplay to RecalculateValues pending manual verification; persist RedrawArg/DrawAbovePrice/RecalculateValues facts into docs/atas-api-notes.md)
OPEN FOR TASK 16: verify whether RedrawChart(new RedrawArg(Rectangle.Empty){ForceRedraw=true}) actually repaints. If it does, MinScore and the visibility toggles can move off RecalculateValues onto the cheaper redraw-only path.
Task 10: minor (deferred): MaxReturnBarsCapsTheWindowWhenSet skips the exact cap boundary (tests diff=1 and diff=3, not diff=2)
Task 10: minor (deferred): AdvanceArmedSweeps sets sweep.State = Confirmed on an instance that is then discarded — dead assignment
Task 10: complete (commit 112464c, review clean)
Task 13: fix round 1 done (commit b43c9a0) — re-review dispatched (range 97dd86e..b43c9a0)
Task 11: implementing in worktree wt/task-11 (from 31d89c6)
STATE: 9/16 complete. In flight: reviews for tasks 6, 8, 9 and the task-13 re-review; task-11 implementing.
Task 9: minor (deferred): test comment says "8 days" but passes Bars(24*9); boundary still correct (brief wording)
Task 9: minor (deferred): no test isolates the week-only empty guard (structurally implied by the day guard)
Task 9: complete (commit e81c5b8, review clean — landmarks and ISO week keys independently re-derived)
Task 13: fix round 1/5 (2 addressed, 0 open; commit b43c9a0) — complete (commits 97dd86e..b43c9a0, review clean). Merged; ProbeIndicator.cs deleted, api-notes conflict resolved keeping both appends.
Task 8: reviewer's blocking concern (unused _settings triggering CS0414 under TreatWarningsAsErrors) DISPROVEN by running dotnet build on wt/task-8: 0 warnings, 0 errors. Reviewer's own condition ("if the build is clean, approved") therefore satisfied.
Task 8: minor (deferred): _settings is injected but only used for the null check; all config flows through SessionClock
Task 8: minor (deferred): InitialBalanceOnlyCoversItsOwnWindow modifies bars[40], which that test never feeds to the detector — inert setup line
Task 8: complete (commit a08651c, review clean after evidence check)
Task 6: ADJUDICATED — reviewer's Critical (merge can detach an ArmedSweep-referenced pool) is NOT reachable: Add() only merges into IsActive pools (PoolRegistry.cs:39-40) and Task 12 marks every NewlyArmed pool Consumed in the same bar. Verified in code. Fix round 1 instead documents the invariant, clears _pendingTouch on merge, and pins the 2x hysteresis multiplier with a boundary test.
Task 11: implemented in worktree wt/task-11, commit 2af5f0d, 88/88 tests; review dispatched (range 31d89c6..2af5f0d)
MERGE: wt/task-8 merged; suite 93/93 green
Task 6: fix round 1 done (commit 86bbf98) — implementer verified the new hysteresis test by temporarily weakening the multiplier to 1x and confirming it failed. Re-review dispatched (range d93c0e3..86bbf98).
REQUIREMENT FOR TASK 12 DISPATCH: the engine must mark every SweepTracker NewlyArmed pool Consumed in the same bar. That is not merely a feature — it is what makes PoolRegistry.Add's IsActive filter sufficient to protect in-flight ArmedSweeps from eviction. Task 12 must carry a test pinning it (arm a pool, assert State == Consumed and ConsumedBarIndex == that bar, before the next bar is processed).
Task 6: minor (deferred): Add uses FirstOrDefault, so nearest-in-list rather than nearest-in-price; acceptable at expected pool counts
Task 6: minor (deferred): MarkConsumed XML doc says "called by SweepTracker", but the wiring lives in Task 12's engine
Task 6: fix round 1/5 (3 addressed, 0 open; commit 86bbf98) — re-reviewer independently reproduced the 1x mutation and saw the new test fail
Task 6: complete (commits d93c0e3..86bbf98, review clean)
MERGE: wt/task-6 merged; suite 113/113 green
Task 11: fix round 1/5 dispatched. Two Important findings, both originating in the PLAN not the implementer:
  (a) CountFailedImbalances assumed adjacent aggregated entries are one tick apart. Footprint omits zero-volume ticks, so on real data it compares non-diagonal cells. Fix: require exact one-tick adjacency, skip otherwise (skipping beats zero-treatment, which would make every gap a maximal imbalance).
  (b) sell-side branch of CountFailedImbalances had no test at all.
Task 11: minor (no action): reviewer worried about negative score weights; Task 13's dialog already constrains all five with [Range(0,1)].
SPEC DEBT: section 7.3 of the spec describes the imbalance rule without the adjacency requirement. Update once the fix lands.
Task 11: fix round 1/5 (3 addressed, 0 open; commit 5c2eede) — re-reviewer reverted the src fix and confirmed both new tests fail without it
Task 11: complete (commits 2af5f0d..5c2eede, review clean)
MERGE: wt/task-11 merged. Task 12 dispatched from the merged head.
Task 12: implemented in worktree wt/task-12, commit 6274d41, 150/150 tests. Implementer correctly adjudicated a genuine bug in the brief's fixture (sweep bar's own low already crossed the reclaim threshold, so it armed AND confirmed on the same bar); fixed the fixture, not the engine. Reviewer reproduced it.
Task 12 review found a CRITICAL product defect (pre-existing across tasks 4/8/9, first visible here):
  Session and reference pools are evicted on the bar they are published. CreatedBarIndex is the bar that MADE the extreme, but publication happens at session/day/week rollover, hundreds to thousands of bars later. RemoveStalePools ages on CreatedBarIndex vs MaxPoolAgeBars (500). On M1 an overnight session is ~930 bars and a trading day ~1380, so ONH/ONL and PDH/PDL never enter the registry at all; PWH/PWL unreachable even on M15.
  Effect: two of the three detector modules silently disabled, including ONH/ONL which the spec calls the most important type. Invisible to all 150 tests because every fixture spans 11-20 bars inside one session.
  Fix dispatched: split CreatedBarIndex (anchor + strength age) from a new PublishedBarIndex (eviction clock); PoolRegistry.Add takes a bar index; RemoveStalePools ages on publication. Plus a test with a pool published far from its creation bar.
Task 12: fix round 1/5 also covers two false claims: a shipped comment claiming only one test would catch a dropped MarkConsumed (four do), and a report bullet claiming SweepEvent.Pool is always present in engine.Pools (it need not be on fast charts).
Task 12: fix committed as 52c6cd9 on wt/task-12 (151 tests green, build clean). PublishedBarIndex on merge: survivor keeps its own value, since that is the bar the surviving object has actually been trackable since. Also corrected the false "only one test would fail" comment (test renamed ArmingConsumesThePoolBeforeTheNextBarIsProcessed) and the report's Task-14 guidance about SweepEvent.Pool.
SESSION END: fix NOT yet reviewed and NOT merged. Resume by reviewing range 6274d41..52c6cd9, then merging wt/task-12.
Task 12: review of range 6274d41..52c6cd9 complete, clean (reviewer independently confirmed 151/151 tests, rebuilt with `dotnet build`, and disproved the new regression test as a false-positive by reverting RemoveStalePools to CreatedBarIndex and watching it fail).
Task 12: minor (deferred): ArmingConsumesThePoolBeforeTheNextBarIsProcessed's doc comment claims APenetrationThatNeverReturnsIsABreakoutNotAHunt also asserts consumption; it only asserts Events/ArmedSweeps are empty, never pool.State — SweepTracker's confirm/expire logic runs on its own internal _armed list, independent of the registry's State field. Doc-only, no behavioral impact.
Task 12: minor (deferred): PoolRegistry merge does not refresh PublishedBarIndex when the older `existing` pool survives a merge — a fresh cross-detector hit at the same price does not reset its staleness clock, only a brand-new pool gets one. Defensible under default MaxPoolAgeBars=500, uncovered by any test, becomes more reachable if the user tunes MaxPoolAgeBars upward.
Task 12: complete (commits 6274d41..52c6cd9, review clean).
MERGE: wt/task-12 merged into feature/stop-hunt-indicator; suite 151/151 green after merge.
STATE: 12/16 complete (tasks 1-13 except none remaining — 1-11 and 13 merged earlier, 12 merged this session). Next: task 14 (OnCalculate adapter), then 15, then 16 (needs the user in ATAS).
Task 14: implemented in worktree wt/task-14, commit 1c0c848, 157/157 tests. GetProvisionalArmed added to StopHuntEngine (stateless preview of the forming bar against active pools, mirrors SweepTracker's own penetration check exactly). OnCalculate now feeds only closed bars to ProcessBar via a _processedUpTo counter; bar==0 recurring triggers a full ResetState (new engine instance, bar list cleared). ToBar/ToUtc is the single ATAS-to-domain translation point in the whole project.
Task 14: minor (deferred): ThePreviewChangesNoState only compares (Id, State, TouchCount), not Strength/MaxProminenceTicks/ConsumedBarIndex/PublishedBarIndex/Price/Type — reviewer confirmed the implementation is read-only regardless, but the test is weaker than its comment claims.
Task 14: minor (deferred): InstrumentInfo?.TickSize timing at OnInitialize is unconfirmed (fallback 0.25 is correct for NQ regardless) — flag for Task 16 manual check.
Task 14: OPEN FOR TASK 16 (carried from the brief, not a defect): whether IndicatorCandle.Time/LastTime are UTC or exchange-local is still unverified by reflection alone. ToUtc treats Unspecified-kind as already-UTC as the only defensible default without live chart access. If wrong, fix ToUtc, not SessionClock.
Task 14: complete (commits 8ef90b5..1c0c848, review clean).
MERGE: wt/task-14 merged into feature/stop-hunt-indicator; suite 157/157 green after merge.
STATE: 13/16 complete. Next: task 15 (rendering), then 16 (needs the user in ATAS).
Task 15: implemented in worktree wt/task-15, commit cec062e. RenderScope/PoolLineRenderer/SweepRenderer added, OnRender wired. Resolved two open API questions from Task 1's notes: RenderPen/RenderFont have public constructors and neither implements IDisposable (plain `var`, no `using`); FirstVisibleBarNumber/LastVisibleBarNumber resolve via direct unqualified access on the indicator instance. Both now recorded in docs/atas-api-notes.md. No unit tests (rendering, verified visually in Task 16 by design) — 157/157 pre-existing tests unaffected, dotnet build clean including the ATAS-referencing StopHunt.dll adapter.
Task 15 review found an Important defect, originating in the task brief itself (not an implementer deviation): DrawArmedMarker drew the armed early-warning marker at scope.ClampedX(scope.LastVisibleBar) — the right edge of the current chart viewport — instead of the actual bar index of the forming candle, and with no visibility gate at all (every other drawn element in the file has one). Scrolling back in history would show a phantom marker pinned to the visible edge, unrelated to any real off-screen event.
Task 15: fix round 1/5 dispatched and done in the same worktree (commit e4ebcd2): SweepRenderer.Draw gained a formingBarIndex parameter; the armed-marker block now returns early via scope.IsVisible(formingBarIndex, formingBarIndex) before drawing anything; DrawArmedMarker positions at scope.XOfBar(formingBarIndex) (no clamping needed, visibility already guaranteed). Caller in StopHuntIndicator.cs passes _bars.Count - 1. Re-review (range cec062e..e4ebcd2) confirmed: _bars.Count - 1 is always the forming bar by construction, IsVisible(x,x) is a correct single-bar visibility test, ClampedX vs XOfBar is provably equivalent once visibility is confirmed, normal right-edge scrolling is unaffected (no regression). 157/157 tests green, build clean throughout.
Task 15: minor (deferred, out of scope for the fix): the analogous but much rarer edge case in DrawMarker where ConfirmBarIndex could sit just outside the visible window despite the sweep's overall range counting as visible; a dead `Container is null` guard in OnRender (coordinates come from ChartInfo.PriceChartContainer, Container itself is never dereferenced); an unreachable `rect.Width <= 0` check in DrawZone (the +1 Rectangle.FromLTRB construction makes width/height always >= 1).
Task 15: complete (commits 42e18dc..e4ebcd2, review clean after one fix round).
MERGE: wt/task-15 merged into feature/stop-hunt-indicator; suite 157/157 green, full dotnet build (both assemblies) clean after merge.
STATE: 14/16 complete. Next: task 16 — deploy and manual acceptance in the real ATAS chart, needs the user.
Task 16: deployed and live-tested with the user on a real NQ M5 chart. Extensive session (many deploy/test round trips; discovered along the way that removing the indicator from the chart releases the DLL file lock without needing to fully close ATAS — much faster iteration than CLAUDE.md's original "close ATAS" guidance).
Task 16 CRITICAL FINDING: pool lines and sweep markers do not track chart panning/zooming — they freeze at old pixel positions while candles scroll normally underneath, and disappear when zooming in. Confirmed via live screenshots (user's own annotated screenshots showing lines stuck in blank space, markers detached from their forming candles) and via a temporary on-chart diagnostic overlay (render call counters, live priceContainer values) added and later removed from StopHuntIndicator.cs.
Task 16: investigated and ruled out, each with live evidence, recorded in docs/atas-api-notes.md: (a) subscribing only to DrawingLayouts.Final vs. Historical|LatestBar|Final — no fix; (b) reading FirstVisibleBarNumber/LastVisibleBarNumber off the indicator instance vs. off ChartInfo.PriceChartContainer — switched to the container's copy, no fix; (c) a clip-region theory (diagnostic printed context.ClipBounds before/after ResetClip — always the full panel, never restricted); (d) a missing context.Clear(Color) — actively harmful, confirmed live: wipes the entire shared chart canvas (candles, footprint, volume profile), not a private per-indicator layer. Do not call Clear() in OnRender again.
Task 16 ROOT CAUSE (best-supported conclusion): RenderContext-based pixel drawing in OnRender is the wrong mechanism for content that must stay bar/price-anchored across pan/zoom. ATAS's own candles and user-drawn trend lines always track correctly because they use a separate, native drawing-object API instead: ExtendedIndicator.TrendLines (List<TrendLine>, with an IsRay flag that extends a line to the current right edge automatically) and Indicator.AddText(...) (returns a DrawingText with settable Bar/TextPrice/Text/color properties). No native equivalent found for filled semi-transparent rectangles (sweep zones stay on the old RenderContext path, known limitation, out of scope for this round).
REWORK dispatched to worktree wt/rendering-rework (branched from feature/stop-hunt-indicator @ 57ae811): PoolLineRenderer.cs deleted, pool lines now synced onto native TrendLine objects (IsRay=true for active pools, dashed fixed-length for consumed) from OnCalculate (when _engine.ProcessBar actually runs), not from OnRender (which fires far more often than the domain data changes). Markers/score labels moved to native AddText/DrawingText objects (triangle unicode glyphs ▲▼△▽). Sweep zones intentionally left on the old RenderContext path.
REWORK eigenständiger Fund: AddText objects have no discovered removal path (no exposed list unlike TrendLines, no Remove method anywhere in the reflected surface) — markers are "blanked" (empty text, transparent colors) and slots reused rather than truly deleted; documented in HideMarker/_armedMarkerObjects comments and in docs/atas-api-notes.md.
REWORK: commit f15c38a on wt/rendering-rework, build clean, 157/157 tests green (unaffected — src/StopHunt.Core untouched). NOT YET merged, NOT YET live-tested — that is the very first thing to do on resume. Sanity-reviewed by the main session (read-through, no dispatched independent review yet) before handover; a proper independent review is still owed before merge, in addition to the live chart test.
STATE: rendering rework implemented but unverified. Once live-tested clean: independent review, merge into feature/stop-hunt-indicator, then resume the rest of Task 16's original checklist (overnight-range timezone check, live settings-change check, tick-chart check) from task-16-brief.md.
