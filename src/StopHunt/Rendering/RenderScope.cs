using System.Drawing;

namespace StopHunt.Rendering;

/// <summary>
/// What the renderers need to know about the visible chart, expressed without ATAS types.
/// Coordinate conversion arrives as delegates so the drawing code stays independent of
/// how the platform maps bars and prices onto pixels.
/// </summary>
internal sealed record RenderScope(
    int FirstVisibleBar,
    int LastVisibleBar,
    Func<int, int> XOfBar,
    Func<decimal, int> YOfPrice)
{
    /// <summary>Clamps a bar index into the visible range so a line that starts off-screen
    /// still reaches the edge instead of being dropped.</summary>
    public int ClampedX(int bar)
        => XOfBar(Math.Clamp(bar, FirstVisibleBar, LastVisibleBar));

    public bool IsVisible(int fromBar, int toBar)
        => toBar >= FirstVisibleBar && fromBar <= LastVisibleBar;

    public static Color WithAlpha(Color color, int alpha)
        => Color.FromArgb(Math.Clamp(alpha, 0, 255), color.R, color.G, color.B);
}
