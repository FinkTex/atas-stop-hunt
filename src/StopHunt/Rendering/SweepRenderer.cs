using System.Drawing;
using OFT.Rendering.Context;
using StopHunt.Core;

namespace StopHunt.Rendering;

/// <summary>
/// Draws the harvest zone for each sweep - the rectangle from the pool level out to the
/// penetration extreme, over the bars from Armed to Confirmed.
///
/// Markers (confirmed triangles + score labels, dimmed armed previews) moved to native
/// TrendLine/DrawingText objects synced from StopHuntIndicator.OnCalculate - see
/// docs/atas-api-notes.md ("RenderContext-based drawing does not reliably track
/// pan/zoom"). No native equivalent was found for a filled, semi-transparent rectangle,
/// so sweep zones are the one thing still drawn here, with the same pan/zoom tracking
/// caveat that motivated moving everything else off this path.
/// </summary>
internal static class SweepRenderer
{
    private const int ZoneAlpha = 45;

    public static void Draw(
        RenderContext context,
        RenderScope scope,
        IReadOnlyList<SweepEvent> events,
        StopHuntSettings settings,
        Color buySide,
        Color sellSide)
    {
        if (!settings.ShowSweepZones)
            return;

        foreach (var sweep in events)
        {
            // MinScore is a display filter only: the event stays recorded, so lowering
            // the filter again brings it back without recalculating anything.
            if (sweep.Score < settings.MinScore)
                continue;

            if (!scope.IsVisible(sweep.ArmBarIndex, sweep.ConfirmBarIndex))
                continue;

            var color = sweep.Side == PoolSide.BuySide ? buySide : sellSide;
            DrawZone(context, scope, sweep, color);
        }
    }

    /// <summary>The rectangle from the pool level out to the extreme of the penetration:
    /// the area in which the stops were collected.</summary>
    private static void DrawZone(RenderContext context, RenderScope scope, SweepEvent sweep, Color color)
    {
        var left = scope.ClampedX(sweep.ArmBarIndex);
        var right = scope.ClampedX(sweep.ConfirmBarIndex);
        var yLevel = scope.YOfPrice(sweep.Pool.Price);
        var yExtreme = scope.YOfPrice(sweep.ExtremePrice);

        var rect = Rectangle.FromLTRB(
            Math.Min(left, right),
            Math.Min(yLevel, yExtreme),
            Math.Max(left, right) + 1,
            Math.Max(yLevel, yExtreme) + 1);

        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        context.FillRectangle(RenderScope.WithAlpha(color, ZoneAlpha), rect);
    }
}
