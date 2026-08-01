namespace StopHunt.Core;

/// <summary>One footprint cell: the volume traded at a single price within one bar.</summary>
public sealed record PriceLevel(decimal Price, decimal BidVolume, decimal AskVolume)
{
    public decimal Volume => BidVolume + AskVolume;

    /// <summary>Aggressive buying minus aggressive selling.</summary>
    public decimal Delta => AskVolume - BidVolume;
}
