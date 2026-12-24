using BSS.Core.Models;

namespace BSS.Core.Layout;

public readonly record struct BoardRect(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;

    public BoardRect Inflate(double margin) => new(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);
}

/// <param name="Bounds">Box around the pins, not the real body.</param>
/// <param name="PadRadius">Guessed from the distance between the pins.</param>
public sealed record PartLayout(BoardComponent Component, BoardRect Bounds, double PadRadius);

/// <summary>
/// Shapes to draw for a board. <see cref="CanonicalBoard"/> holds only pin positions, so the outline, the part
/// boxes and the pad sizes are all estimates made from them.
/// </summary>
public sealed class BoardLayout
{
    private const double PadToPitch = 0.35;

    private BoardLayout(BoardRect outline, IReadOnlyList<PartLayout> parts)
    {
        Outline = outline;
        Parts = parts;
    }

    /// <summary>Rectangle around all pins, with a margin.</summary>
    public BoardRect Outline { get; }

    public IReadOnlyList<PartLayout> Parts { get; }

    /// <summary>Returns null when the board has no pins, because then there is nothing to place.</summary>
    public static BoardLayout? Create(CanonicalBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var components = board.Components.Where(component => component.Pins.Count > 0).ToList();
        if (components.Count == 0)
        {
            return null;
        }

        var pinBounds = BoundsOf(components.SelectMany(component => component.Pins));
        var pitches = components.Select(component => FindPitch(component.Pins)).ToList();
        var knownPitches = pitches.OfType<double>().Order().ToList();
        var size = Math.Max(pinBounds.Width, pinBounds.Height);
        var typicalPitch = knownPitches.Count > 0 ? knownPitches[knownPitches.Count / 2]
            : size > 0 ? size / 50
            : 1;

        var parts = new List<PartLayout>(components.Count);
        for (var i = 0; i < components.Count; i++)
        {
            // Large two-pin parts have a wide pitch but not huge pads, hence the upper limit.
            var pitch = Math.Min(pitches[i] ?? typicalPitch, typicalPitch * 2);
            var padRadius = pitch * PadToPitch;
            parts.Add(new PartLayout(components[i], BoundsOf(components[i].Pins).Inflate(padRadius * 1.5), padRadius));
        }

        return new BoardLayout(pinBounds.Inflate(Math.Max(typicalPitch * 2, size * 0.02)), parts);
    }

    private static BoardRect BoundsOf(IEnumerable<BoardPin> pins)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var pin in pins)
        {
            minX = Math.Min(minX, pin.X);
            minY = Math.Min(minY, pin.Y);
            maxX = Math.Max(maxX, pin.X);
            maxY = Math.Max(maxY, pin.Y);
        }

        return new BoardRect(minX, minY, maxX, maxY);
    }

    /// <summary>
    /// Smallest distance between neighbors when the pins are sorted by row and by column. That is the pitch for
    /// pins in rows or grids, without comparing every pair of a large BGA.
    /// </summary>
    private static double? FindPitch(List<BoardPin> pins)
    {
        var pitch = double.PositiveInfinity;
        Scan(pins.OrderBy(pin => pin.X).ThenBy(pin => pin.Y));
        Scan(pins.OrderBy(pin => pin.Y).ThenBy(pin => pin.X));
        return double.IsFinite(pitch) ? pitch : null;

        void Scan(IEnumerable<BoardPin> sorted)
        {
            BoardPin? previous = null;
            foreach (var pin in sorted)
            {
                if (previous is not null)
                {
                    var distance = Math.Sqrt(Math.Pow(pin.X - previous.X, 2) + Math.Pow(pin.Y - previous.Y, 2));
                    if (distance > 0)
                    {
                        pitch = Math.Min(pitch, distance);
                    }
                }

                previous = pin;
            }
        }
    }
}
