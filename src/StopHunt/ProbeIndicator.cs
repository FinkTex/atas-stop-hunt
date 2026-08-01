using System.ComponentModel;
using ATAS.Indicators;
using OFT.Rendering.Context;
using OFT.Rendering.Tools;
using StopHunt.Core;
using System.Drawing;

namespace StopHunt;

/// <summary>
/// Throwaway probe. Proves three things at once: the build works, ATAS loads a
/// two-assembly indicator, and the render pipeline reaches the chart.
/// Deleted in Task 13.
/// </summary>
/// <remarks>
/// Corrections versus the plan's assumed API, found via reflection (see
/// docs/atas-api-notes.md):
/// 1. DisplayNameAttribute is System.ComponentModel.DisplayNameAttribute (a BCL
///    attribute, confirmed by inspecting a real ATAS indicator's metadata), not an
///    OFT.Attributes type - so it needs its own using directive.
/// 2. There is no ChartInfo.GetYByPrice(decimal). The price-to-pixel conversion the
///    plan assumed lives on IChartContainer as GetYByPrice(decimal, bool) - reachable
///    only via ChartInfo.PriceChartContainer. The indicator's own Container
///    (IIndicatorContainer) exposes the same conversion more directly as
///    GetYByValue(decimal), which is what's used below.
/// 3. Container is a nullable property (IIndicatorContainer?), so it needs an
///    explicit null check under Nullable-enable before use in OnRender.
/// 4. RenderPen does not implement IDisposable - no "using" around it.
/// </remarks>
[DisplayName("StopHunt Probe")]
public class ProbeIndicator : Indicator
{
    private decimal _lastClose;

    public ProbeIndicator() : base(true)
    {
        DenyToChangePanel = true;
        EnableCustomDrawing = true;
        SubscribeToDrawingEvents(DrawingLayouts.Final);
    }

    protected override void OnCalculate(int bar, decimal value)
    {
        _lastClose = GetCandle(bar).Close;
    }

    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        if (_lastClose == 0m || Container is null)
            return;

        var left = Container.Region.Left;
        var right = Container.Region.Right;
        var font = new RenderFont("Arial", 11);

        // Manual verification showed Container.GetYByValue puts the line at the very top of the
        // chart rather than on the price. That method maps a value inside the indicator's OWN
        // panel scale, and this indicator declares no data series, so its scale is empty. The
        // price panel needs IChartContainer.GetYByPrice instead - but the meaning of its second
        // argument is not documented and reflection cannot reveal it.
        //
        // So draw all three candidates at once and let the operator report which one lands on
        // the price. One round trip instead of three. The winner becomes the conversion used by
        // the real renderers; the losers and this whole file are deleted afterwards.
        DrawCandidate(context, Color.Orange, left, right,
                      Container.GetYByValue(_lastClose), "1 orange: Container.GetYByValue", font);

        var priceContainer = ChartInfo?.PriceChartContainer;
        if (priceContainer is not null)
        {
            DrawCandidate(context, Color.LimeGreen, left, right,
                          priceContainer.GetYByPrice(_lastClose, false),
                          "2 green: GetYByPrice(price, false)", font);

            DrawCandidate(context, Color.DeepSkyBlue, left, right,
                          priceContainer.GetYByPrice(_lastClose, true),
                          "3 blue: GetYByPrice(price, true)", font);
        }

        // typeof(PoolSide) forces runtime type resolution and assembly load. If StopHunt.Core.dll
        // is missing, this line will throw. Seeing the assembly name on screen is proof both loaded.
        context.DrawString($"{typeof(PoolSide).Assembly.GetName().Name ?? "unknown"} | close {_lastClose}",
                           font, Color.White, left + 10, Container.Region.Top + 10);
    }

    private static void DrawCandidate(
        RenderContext context, Color color, int left, int right, int y, string label, RenderFont font)
    {
        context.DrawLine(new RenderPen(color, 2), left, y, right, y);
        context.DrawString(label, font, color, left + 10, y - 16);
    }
}
