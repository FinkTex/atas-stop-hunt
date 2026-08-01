using StopHunt.Core;

namespace StopHunt.Core.Tests;

/// <summary>Builds synthetic bar sequences for tests. Times advance by one minute per bar
/// unless overridden, which keeps second-based window assertions easy to reason about.</summary>
public sealed class BarBuilder
{
    private readonly List<Bar> _bars = [];
    private DateTime _clock = new(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
    private TimeSpan _barLength = TimeSpan.FromMinutes(1);

    public static BarBuilder Create() => new();

    public BarBuilder StartingAt(DateTime utc) { _clock = utc; return this; }

    public BarBuilder WithBarLength(TimeSpan length) { _barLength = length; return this; }

    /// <summary>Adds a bar. Open and close default to the midpoint of the range.</summary>
    public BarBuilder Bar(decimal high, decimal low, decimal? open = null, decimal? close = null,
                          decimal volume = 100m, IReadOnlyList<PriceLevel>? levels = null)
    {
        var mid = (high + low) / 2m;
        var bar = new Bar(
            Index: _bars.Count,
            OpenTimeUtc: _clock,
            CloseTimeUtc: _clock + _barLength,
            Open: open ?? mid,
            High: high,
            Low: low,
            Close: close ?? mid,
            Volume: volume,
            Levels: levels ?? []);

        _bars.Add(bar);
        _clock += _barLength;
        return this;
    }

    /// <summary>Adds <paramref name="count"/> flat bars at the given level. Useful padding
    /// around swing points so the fractal window has room.</summary>
    public BarBuilder Flat(int count, decimal high, decimal low)
    {
        for (var i = 0; i < count; i++) Bar(high, low);
        return this;
    }

    /// <summary>Attaches a footprint to the most recently added bar.</summary>
    public BarBuilder WithLevels(params (decimal Price, decimal Bid, decimal Ask)[] cells)
    {
        if (_bars.Count == 0)
            throw new InvalidOperationException("Add a bar before attaching levels.");

        var levels = cells
            .OrderBy(c => c.Price)
            .Select(c => new PriceLevel(c.Price, c.Bid, c.Ask))
            .ToList();

        var last = _bars[^1];
        _bars[^1] = last with { Levels = levels, Volume = levels.Sum(l => l.Volume) };
        return this;
    }

    public IReadOnlyList<Bar> Build() => _bars;
}
