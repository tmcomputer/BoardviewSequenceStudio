using System.Text;
using BSS.Core.Interfaces;
using BSS.Core.Models;

namespace BSS.Parsers.Boardview;

/// <summary>
/// Parser for the project's own synthetic .tvw text format. Fields are separated by <c>|</c>:
/// <c>BOARD|&lt;NAME&gt;|&lt;TOP or BOTTOM&gt;</c> (must be the first data line; its side applies to the whole file),
/// <c>COMP|&lt;REFDES&gt;|&lt;X1&gt;|&lt;Y1&gt;|&lt;X2&gt;|&lt;Y2&gt;</c> (two opposite corners),
/// <c>PAD|&lt;REFDES&gt;|&lt;PIN&gt;|&lt;NET&gt;|&lt;X&gt;|&lt;Y&gt;</c> and comments starting with <c>#</c>.
/// </summary>
/// <remarks>
/// Vendor .tvw files have a different layout. They are not supported and fail with <c>UNSUPPORTED_FORMAT</c>.
/// Bad lines are skipped and reported as warnings. Only cancellation throws.
/// </remarks>
public sealed class TvwParser : IBoardviewParser
{
    /// <summary>Keeps a large file of bad lines from filling memory with warnings.</summary>
    private const int MaxWarnings = 1000;

    public string FormatName => "TVW";

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".tvw"];

    /// <summary>Accepts a bad BOARD line, so that the file gets a clear error from <see cref="ParseAsync"/>.</summary>
    public bool CanParse(ReadOnlySpan<byte> headerBytes, string fileExtension)
    {
        if (!SupportedExtensions.Contains(fileExtension, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var header = Encoding.UTF8.GetString(headerBytes).TrimStart('\uFEFF');
        var firstDataLine = header.Split('\r', '\n').FirstOrDefault(line => !IsBlankOrComment(line));
        return firstDataLine is not null && IsBoardLine(SplitFields(firstDataLine));
    }

    public Task<ParseResult<CanonicalBoard>> ParseAsync(string filePath, CancellationToken cancellationToken = default) =>
        BoardText.ReadAsync(filePath, ParseLinesAsync, cancellationToken);

    private async Task<ParseResult<CanonicalBoard>> ParseLinesAsync(TextReader reader, CancellationToken cancellationToken)
    {
        string? boardName = null;
        var side = string.Empty;
        var nets = new Dictionary<string, BoardNet>(StringComparer.OrdinalIgnoreCase);
        var pins = new List<BoardPin>();
        var parts = new Dictionary<string, BoardComponent>(StringComparer.OrdinalIgnoreCase);
        var pinsByRefDes = new Dictionary<string, List<BoardPin>>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        var skippedLines = 0;
        var hasContent = false;

        var lineNumber = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            lineNumber++;
            hasContent |= !string.IsNullOrWhiteSpace(line);
            if (IsBlankOrComment(line))
            {
                continue;
            }

            var fields = SplitFields(line);
            if (boardName is null)
            {
                if (!IsBoardLine(fields))
                {
                    return ParseResult<CanonicalBoard>.Fail(
                        "UNSUPPORTED_FORMAT",
                        "The file does not start with a BOARD| line. Vendor .tvw files are not supported.");
                }

                side = fields[^1].ToUpperInvariant();
                if (fields.Length != 3 || fields[1].Length == 0 || side is not ("TOP" or "BOTTOM"))
                {
                    return ParseResult<CanonicalBoard>.Fail(
                        "INVALID_HEADER", $"Line {lineNumber}: BOARD needs a name and a side, TOP or BOTTOM.");
                }

                boardName = fields[1];
                continue;
            }

            string? problem;
            switch (fields[0].ToUpperInvariant())
            {
                case "COMP":
                    problem = TryParsePart(fields, side, out var part);
                    if (part is not null && !parts.TryAdd(part.RefDes, part))
                    {
                        problem = $"{part.RefDes} already has a COMP line";
                    }

                    break;
                case "PAD":
                    problem = TryParsePin(fields, side, out var pin);
                    if (pin is not null)
                    {
                        pins.Add(pin);
                        BoardText.GetOrAddNet(nets, pin.NetName).Pins.Add(pin);
                        if (!pinsByRefDes.TryGetValue(pin.ComponentRefDes, out var partPins))
                        {
                            pinsByRefDes[pin.ComponentRefDes] = partPins = [];
                        }

                        partPins.Add(pin);
                    }

                    break;
                case "BOARD":
                    problem = "the file already has a BOARD line";
                    break;
                default:
                    problem = "unknown line type";
                    break;
            }

            if (problem is not null && ++skippedLines <= MaxWarnings)
            {
                warnings.Add($"Line {lineNumber}: {problem}; line skipped.");
            }
        }

        if (skippedLines > MaxWarnings)
        {
            warnings.Add($"{skippedLines - MaxWarnings} more lines skipped.");
        }

        if (!hasContent)
        {
            return ParseResult<CanonicalBoard>.Fail("EMPTY_FILE", "The file has no content.");
        }

        if (boardName is null || (parts.Count == 0 && pins.Count == 0))
        {
            return ParseResult<CanonicalBoard>.Fail("NO_VALID_DATA", "The file has no valid COMP or PAD line.", warnings);
        }

        // A cut-off number such as 125 -> 12 still parses, so a missing line break is the only sign of it.
        if (reader is StreamReader { BaseStream: var stream } && !EndsWithLineBreak(stream))
        {
            warnings.Add("The file does not end with a line break; it may be truncated and its last line may be wrong.");
        }

        // PAD lines may come before their COMP line, so the two are joined only now.
        var components = parts.Values
            .Select(part => part with { Pins = pinsByRefDes.GetValueOrDefault(part.RefDes) ?? [] })
            .ToList();
        var pinsWithoutPart = pinsByRefDes.Where(entry => !parts.ContainsKey(entry.Key)).Select(entry => entry.Value).ToList();
        components.AddRange(pinsWithoutPart.Select(CreateComponent));
        if (pinsWithoutPart.Count > 0)
        {
            warnings.Add($"{pinsWithoutPart.Count} parts have no valid COMP line; their position is taken from their pads.");
        }

        var board = new CanonicalBoard
        {
            BoardName = boardName,
            SourceFormat = FormatName,
            Nets = [.. nets.Values],
            Components = components,
            Pins = pins,
        };
        board.RebuildIndex();
        return ParseResult<CanonicalBoard>.Success(board, warnings);
    }

    /// <summary>Call only after all lines are read: it moves the stream.</summary>
    private static bool EndsWithLineBreak(Stream stream)
    {
        if (stream.Length == 0)
        {
            return false;
        }

        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() is '\n' or '\r';
    }

    private static bool IsBlankOrComment(string line)
    {
        var text = line.AsSpan().TrimStart();
        return text.IsEmpty || text[0] == '#';
    }

    private static bool IsBoardLine(string[] fields) =>
        fields.Length >= 2 && fields[0].Equals("BOARD", StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns a description of the problem, or null when the part is valid.</summary>
    private static string? TryParsePart(string[] fields, string side, out BoardComponent? part)
    {
        part = null;
        if (CheckFields(fields) is { } problem)
        {
            return problem;
        }

        if (!BoardText.TryParseCoordinate(fields[2], out var x1) || !BoardText.TryParseCoordinate(fields[3], out var y1)
            || !BoardText.TryParseCoordinate(fields[4], out var x2) || !BoardText.TryParseCoordinate(fields[5], out var y2))
        {
            return "COMP has an invalid coordinate";
        }

        part = new BoardComponent(fields[1], null, BoardText.Middle(x1, x2), BoardText.Middle(y1, y2), side, []);
        return null;
    }

    /// <summary>Returns a description of the problem, or null when the pin is valid.</summary>
    private static string? TryParsePin(string[] fields, string side, out BoardPin? pin)
    {
        pin = null;
        if (CheckFields(fields) is { } problem)
        {
            return problem;
        }

        if (!BoardText.TryParseCoordinate(fields[4], out var x) || !BoardText.TryParseCoordinate(fields[5], out var y))
        {
            return "PAD has an invalid coordinate";
        }

        pin = new BoardPin(fields[1], fields[2], fields[3], x, y, side);
        return null;
    }

    /// <summary>COMP and PAD lines both have five values, and none may be empty.</summary>
    private static string? CheckFields(string[] fields)
    {
        if (fields.Length != 6)
        {
            return $"{fields[0]} needs 5 values, found {fields.Length - 1}";
        }

        return fields.Contains(string.Empty) ? $"{fields[0]} has an empty value" : null;
    }

    private static BoardComponent CreateComponent(List<BoardPin> pins) => new(
        pins[0].ComponentRefDes,
        null,
        BoardText.Middle(pins.Min(pin => pin.X), pins.Max(pin => pin.X)),
        BoardText.Middle(pins.Min(pin => pin.Y), pins.Max(pin => pin.Y)),
        pins[0].Side,
        pins);

    private static string[] SplitFields(string line) => line.Split('|', StringSplitOptions.TrimEntries);
}
