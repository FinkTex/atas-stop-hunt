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

        var y = Container.GetYByValue(_lastClose);
        var pen = new RenderPen(Color.Orange, 2);
        context.DrawLine(pen, Container.Region.Left, y, Container.Region.Right, y);

        // typeof(PoolSide) forces runtime type resolution and assembly load. If StopHunt.Core.dll
        // is missing, this line will throw. Seeing the assembly name on screen is proof both loaded.
        context.DrawString(typeof(PoolSide).Assembly.GetName().Name ?? "unknown",
                           new RenderFont("Arial", 12), Color.Orange,
                           Container.Region.Left + 10, Container.Region.Top + 10);
    }
}
