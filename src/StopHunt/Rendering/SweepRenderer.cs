using System.Drawing;
using OFT.Rendering.Context;
using OFT.Rendering.Tools;
using StopHunt.Core;

namespace StopHunt.Rendering;

/// <summary>
/// Draws the harvest zone and the confirmation marker for each sweep, plus dimmed
/// hollow markers for penetrations that are still running.
/// </summary>
internal static class SweepRenderer
{
    private const int ZoneAlpha = 45;
    private const int ArmedAlpha = 90;
    private const int MarkerHalfWidth = 6;
    private const int MarkerHeight = 10;
    private const int MarkerGap = 4;

    public static void Draw(
        RenderContext context,
        RenderScope scope,
        IReadOnlyList<SweepEvent> events,
        IReadOnlyList<LiquidityPool> provisionalArmed,
        int formingBarIndex,
        StopHuntSettings settings,
        Color buySide,
        Color sellSide)
    {
        foreach (var sweep in events)
        {
            // MinScore is a display filter only: the event stays recorded, so lowering
            // the filter again brings it back without recalculating anything.
            if (sweep.Score < settings.MinScore)
                continue;

            if (!scope.IsVisible(sweep.ArmBarIndex, sweep.ConfirmBarIndex))
                continue;

            var color = sweep.Side == PoolSide.BuySide ? buySide : sellSide;

            if (settings.ShowSweepZones)
                DrawZone(context, scope, sweep, color);

            if (settings.ShowMarkers)
                DrawMarker(context, scope, sweep, color, settings);
        }

        if (!settings.ShowArmedMarkers)
            return;

        if (!scope.IsVisible(formingBarIndex, formingBarIndex))
            return;

        foreach (var pool in provisionalArmed)
        {
            var color = pool.Side == PoolSide.BuySide ? buySide : sellSide;
            DrawArmedMarker(context, scope, pool, formingBarIndex, color);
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

    private static void DrawMarker(
        RenderContext context, RenderScope scope, SweepEvent sweep, Color color, StopHuntSettings settings)
    {
        var x = scope.ClampedX(sweep.ConfirmBarIndex);
        var y = scope.YOfPrice(sweep.Pool.Price);
        var pointsDown = sweep.Side == PoolSide.BuySide;

        // Intensity tracks the score, so a weak hunt whispers and a strong one shouts.
        var alpha = 80 + (int)(Math.Clamp(sweep.Score, 0d, 10d) / 10d * 175d);
        context.FillPolygon(RenderScope.WithAlpha(color, alpha), Triangle(x, y, pointsDown));

        if (!settings.ShowScoreLabel)
            return;

        var labelY = pointsDown ? y + MarkerHeight + MarkerGap : y - MarkerHeight - MarkerGap - 12;
        var font = new RenderFont("Arial", 9);
        context.DrawString(sweep.Score.ToString("0.#"), font, color, x - MarkerHalfWidth, labelY);
    }

    /// <summary>Hollow and dimmed: this penetration has not returned yet and may turn out
    /// to be a genuine breakout, in which case the marker disappears again.</summary>
    private static void DrawArmedMarker(
        RenderContext context, RenderScope scope, LiquidityPool pool, int formingBarIndex, Color color)
    {
        // No ClampedX here: the IsVisible check above already guarantees formingBarIndex
        // is within [FirstVisibleBar, LastVisibleBar], and clamping an in-range bar would
        // be a no-op anyway — clamping would only mislead a future reader into thinking
        // this marker can be pinned to the edge, which it must never be (see Draw's guard).
        var x = scope.XOfBar(formingBarIndex);
        var y = scope.YOfPrice(pool.Price);

        var pen = new RenderPen(RenderScope.WithAlpha(color, ArmedAlpha), 1);
        context.DrawPolygon(pen, Triangle(x, y, pool.Side == PoolSide.BuySide));
    }

    private static Point[] Triangle(int x, int y, bool pointsDown)
    {
        var tip = pointsDown ? y + MarkerHeight : y - MarkerHeight;
        var baseY = pointsDown ? y + MarkerGap : y - MarkerGap;

        return
        [
            new Point(x, tip),
            new Point(x - MarkerHalfWidth, baseY),
            new Point(x + MarkerHalfWidth, baseY)
        ];
    }
}
