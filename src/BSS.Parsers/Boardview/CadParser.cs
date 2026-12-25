using System.Text;
using BSS.Core.Interfaces;
using BSS.Core.Models;

namespace BSS.Parsers.Boardview;

/// <summary>
/// Parser for the project's own synthetic .cad text format. Fields are separated by whitespace:
/// <c>CAD_VER 1.0</c> (must be the first data line),
/// <c>PART &lt;REFDES&gt; &lt;X1&gt; &lt;Y1&gt; &lt;X2&gt; &lt;Y2&gt;</c> (two opposite corners),
/// <c>PIN &lt;REFDES&gt; &lt;PIN&gt; &lt;NET&gt; &lt;X&gt; &lt;Y&gt;</c> and comments starting with <c>#</c>.
/// </summary>
/// <remarks>
/// Vendor .cad files, GenCAD included, have a different layout. They are not supported and fail with
/// <c>UNSUPPORTED_FORMAT</c>. Bad lines are skipped and reported as warnings. Only cancellation throws.
/// </remarks>
public sealed class CadParser : IBoardviewParser
{
    /// <summary>Keeps a large file of bad lines from filling memory with warnings.</summary>
    private const int MaxWarnings = 1000;

    /// <summary>The format does not say which side a part is on, but the board model needs one.</summary>
    private const string AssumedSide = "TOP";

    private const string SupportedVersion = "1.0";

    public string FormatName => "CAD";

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".cad"];

    /// <summary>Accepts any CAD_VER line, so that a wrong version gets a clear error from <see cref="ParseAsync"/>.</summary>
    public bool CanParse(ReadOnlySpan<byte> headerBytes, string fileExtension)
    {
        if (!SupportedExtensions.Contains(fileExtension, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var header = Encoding.UTF8.GetString(headerBytes).TrimStart('\uFEFF');
        var fields = header.Split('\r', '\n').Select(BoardText.SplitFields).FirstOrDefault(fields => !IsBlankOrComment(fields));
        return fields is not null && IsVersionLine(fields);
    }

    public Task<ParseResult<CanonicalBoard>> ParseAsync(string filePath, CancellationToken cancellationToken = default) =>
        BoardText.ReadAsync(filePath, ParseLinesAsync, cancellationToken);

    private async Task<ParseResult<CanonicalBoard>> ParseLinesAsync(TextReader reader, CancellationToken cancellationToken)
    {
        var nets = new Dictionary<string, BoardNet>(StringComparer.OrdinalIgnoreCase);
        var pins = new List<BoardPin>();
        var parts = new Dictionary<string, BoardComponent>(StringComparer.OrdinalIgnoreCase);
        var pinsByRefDes = new Dictionary<string, List<BoardPin>>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        var skippedLines = 0;
        var hasContent = false;
        var hasVersion = false;

        var lineNumber = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            lineNumber++;
            var fields = BoardText.SplitFields(line);
            hasContent |= fields.Length > 0;
            if (IsBlankOrComment(fields))
            {
                continue;
            }

            if (!hasVersion)
            {
                if (!IsVersionLine(fields))
                {
                    return ParseResult<CanonicalBoard>.Fail(
                        "UNSUPPORTED_FORMAT",
                        "The file does not start with a CAD_VER line. Vendor .cad files such as GenCAD are not supported.");
                }

                if (fields.Length != 2)
                {
                    return ParseResult<CanonicalBoard>.Fail(
                        "INVALID_HEADER", $"Line {lineNumber}: CAD_VER needs one version number.");
                }

                if (fields[1] != SupportedVersion)
                {
                    return ParseResult<CanonicalBoard>.Fail(
                        "UNSUPPORTED_VERSION",
                        $"Line {lineNumber}: CAD_VER {fields[1]} is not supported; only {SupportedVersion} is.");
                }

                hasVersion = true;
                continue;
            }

            string? problem;
            switch (fields[0].ToUpperInvariant())
            {
                case "PART":
                    problem = TryParsePart(fields, out var part);
                    if (part is not null && !parts.TryAdd(part.RefDes, part))
                    {
                        problem = $"{part.RefDes} already has a PART line";
                    }

                    break;
                case "PIN":
                    problem = TryParsePin(fields, out var pin);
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
                case "CAD_VER":
                    problem = "the file already has a CAD_VER line";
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

        if (parts.Count == 0 && pins.Count == 0)
        {
            return ParseResult<CanonicalBoard>.Fail("NO_VALID_DATA", "The file has no valid PART or PIN line.", warnings);
        }

        // A cut-off number such as 125 -> 12 still parses, so a missing line break is the only sign of it.
        if (reader is StreamReader { BaseStream: var stream } && !EndsWithLineBreak(stream))
        {
            warnings.Add("The file does not end with a line break; it may be truncated and its last line may be wrong.");
        }

        // PIN lines may come before their PART line, so the two are joined only now.
        var components = parts.Values
            .Select(part => part with { Pins = pinsByRefDes.GetValueOrDefault(part.RefDes) ?? [] })
            .ToList();
        var pinsWithoutPart = pinsByRefDes.Where(entry => !parts.ContainsKey(entry.Key)).Select(entry => entry.Value).ToList();
        components.AddRange(pinsWithoutPart.Select(CreateComponent));
        if (pinsWithoutPart.Count > 0)
        {
            warnings.Add($"{pinsWithoutPart.Count} parts have no valid PART line; their position is taken from their pins.");
        }

        warnings.Add($"The format has no board side; all parts and pins are assumed to be on {AssumedSide}.");

        var board = new CanonicalBoard
        {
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

    private static bool IsVersionLine(string[] fields) => fields[0].Equals("CAD_VER", StringComparison.OrdinalIgnoreCase);

    private static bool IsBlankOrComment(string[] fields) => fields.Length == 0 || fields[0].StartsWith('#');

    /// <summary>Returns a description of the problem, or null when the part is valid.</summary>
    private static string? TryParsePart(string[] fields, out BoardComponent? part)
    {
        part = null;
        if (fields.Length != 6)
        {
            return $"PART needs 5 values, found {fields.Length - 1}";
        }

        if (!BoardText.TryParseCoordinate(fields[2], out var x1) || !BoardText.TryParseCoordinate(fields[3], out var y1)
            || !BoardText.TryParseCoordinate(fields[4], out var x2) || !BoardText.TryParseCoordinate(fields[5], out var y2))
        {
            return "PART has an invalid coordinate";
        }

        part = new BoardComponent(
            fields[1], null, BoardText.Middle(x1, x2), BoardText.Middle(y1, y2), AssumedSide, []);
        return null;
    }

    /// <summary>Returns a description of the problem, or null when the pin is valid.</summary>
    private static string? TryParsePin(string[] fields, out BoardPin? pin)
    {
        pin = null;
        if (fields.Length != 6)
        {
            return $"PIN needs 5 values, found {fields.Length - 1}";
        }

        if (!BoardText.TryParseCoordinate(fields[4], out var x) || !BoardText.TryParseCoordinate(fields[5], out var y))
        {
            return "PIN has an invalid coordinate";
        }

        pin = new BoardPin(fields[1], fields[2], fields[3], x, y, AssumedSide);
        return null;
    }

    private static BoardComponent CreateComponent(List<BoardPin> pins) => new(
        pins[0].ComponentRefDes,
        null,
        BoardText.Middle(pins.Min(pin => pin.X), pins.Max(pin => pin.X)),
        BoardText.Middle(pins.Min(pin => pin.Y), pins.Max(pin => pin.Y)),
        AssumedSide,
        pins);
}
