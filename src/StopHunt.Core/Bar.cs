namespace StopHunt.Core;

/// <summary>
/// The adapter boundary. Everything in StopHunt.Core consumes bars in this shape,
/// so the domain logic never sees an ATAS type and stays testable without the platform.
/// </summary>
/// <param name="Levels">Footprint cells, ascending by price. Empty when the feed has no
/// footprint for this bar — the scorer degrades to geometry in that case.</param>
public sealed record Bar(
    int Index,
    DateTime OpenTimeUtc,
    DateTime CloseTimeUtc,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume,
    IReadOnlyList<PriceLevel> Levels)
{
    public bool HasFootprint => Levels.Count > 0;
}
