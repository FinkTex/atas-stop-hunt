using System.Drawing;
using OFT.Rendering.Context;
using OFT.Rendering.Tools;
using StopHunt.Core;

namespace StopHunt.Rendering;

/// <summary>
/// Draws one horizontal line per pool from the bar that formed it.
///
/// Opacity and thickness follow strength, so strong pools read at a glance and weak ones
/// stay in the background. Consumed pools are kept on the chart, dashed and faded, rather
/// than removed - the point is to see that liquidity was harvested there.
/// </summary>
internal static class PoolLineRenderer
{
    private const int MinAlpha = 60;
    private const int MaxAlpha = 235;
    private const int ConsumedAlpha = 55;

    public static void Draw(
        RenderContext context,
        RenderScope scope,
        IReadOnlyList<LiquidityPool> pools,
        StopHuntSettings settings,
        Color buySide,
        Color sellSide)
    {
        foreach (var pool in pools)
        {
            var lastBar = pool.State == PoolState.Consumed
                ? pool.ConsumedBarIndex + settings.ConsumedPoolVisibleBars
                : scope.LastVisibleBar;

            if (!scope.IsVisible(pool.CreatedBarIndex, lastBar))
                continue;

            var baseColor = pool.Side == PoolSide.BuySide ? buySide : sellSide;
            var strength = (double)Math.Clamp(pool.Strength, 0m, 10m) / 10d;

            var color = pool.State == PoolState.Consumed
                ? RenderScope.WithAlpha(Color.Gray, ConsumedAlpha)
                : RenderScope.WithAlpha(baseColor, (int)(MinAlpha + strength * (MaxAlpha - MinAlpha)));

            var width = settings.PoolLineMinWidth
                        + (int)Math.Round(strength * (settings.PoolLineMaxWidth - settings.PoolLineMinWidth));

            var pen = new RenderPen(color, Math.Max(1, width))
            {
                DashStyle = pool.State == PoolState.Consumed
                    ? System.Drawing.Drawing2D.DashStyle.Dash
                    : System.Drawing.Drawing2D.DashStyle.Solid
            };

            var y = scope.YOfPrice(pool.Price);
            context.DrawLine(pen, scope.ClampedX(pool.CreatedBarIndex), y, scope.ClampedX(lastBar), y);
        }
    }
}
