using System.Text;
using BSS.Core.Interfaces;
using BSS.Core.Models;

namespace BSS.Parsers.Boardview;

/// <summary>
/// Parser for the project's own synthetic .bv text format. Fields are separated by <c>|</c>:
/// <c>BV_HDR|SYNTH_BV|1</c> (must be the first data line),
/// <c>PART|&lt;REFDES&gt;|&lt;X1&gt;|&lt;Y1&gt;|&lt;X2&gt;|&lt;Y2&gt;</c> (two opposite corners),
/// <c>PIN|&lt;REFDES&gt;|&lt;PIN&gt;|&lt;NET&gt;|&lt;X&gt;|&lt;Y&gt;</c> and comments starting with <c>#</c>.
/// </summary>
/// <remarks>
/// Vendor .bv files have a different layout. They are not supported and fail with
/// <c>UNSUPPORTED_FORMAT</c>. Bad lines are skipped and reported as warnings. Only cancellation throws.
/// </remarks>
public sealed class BvParser : IBoardviewParser
{
    private const string Signature = "SYNTH_BV";
    private const string SupportedVersion = "1";

    /// <summary>Keeps a large file of bad lines from filling memory with warnings.</summary>
    private const int MaxWarnings = 1000;

    /// <summary>The format does not say which side a part is on, but the board model needs one.</summary>
    private const string AssumedSide = "TOP";

    public string FormatName => "BV";

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".bv"];

    /// <summary>Accepts any version, so that a newer file gets a clear error from <see cref="ParseAsync"/>.</summary>
    public bool CanParse(ReadOnlySpan<byte> headerBytes, string fileExtension)
    {
        if (!SupportedExtensions.Contains(fileExtension, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var header = Encoding.UTF8.GetString(headerBytes).TrimStart('\uFEFF');
        var firstDataLine = header.Split('\r', '\n').FirstOrDefault(line => !IsBlankOrComment(line));
        return firstDataLine is not null && HasSignature(SplitFields(firstDataLine));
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
        var hasHeader = false;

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
            if (!hasHeader)
            {
                if (!HasSignature(fields))
                {
                    return ParseResult<CanonicalBoard>.Fail(
                        "UNSUPPORTED_FORMAT",
                        $"The file does not start with a BV_HDR|{Signature}|<version> line. Vendor .bv files are not supported.");
                }

                if (fields[2] != SupportedVersion)
                {
                    return ParseResult<CanonicalBoard>.Fail(
                        "UNSUPPORTED_VERSION", $"Line {lineNumber}: BV version {fields[2]} is not supported; only {SupportedVersion} is.");
                }

                hasHeader = true;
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
                        AddPin(pin);
                    }

                    break;
                case "BV_HDR":
                    problem = "the file already has a BV_HDR line";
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

        // A cut-off number such as 115 -> 11 still parses, so a missing line break is the only sign of it.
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

        void AddPin(BoardPin pin)
        {
            pins.Add(pin);
            BoardText.GetOrAddNet(nets, pin.NetName).Pins.Add(pin);
            if (!pinsByRefDes.TryGetValue(pin.ComponentRefDes, out var partPins))
            {
                pinsByRefDes[pin.ComponentRefDes] = partPins = [];
            }

            partPins.Add(pin);
        }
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

    private static bool HasSignature(string[] fields) =>
        fields.Length == 3 && fields[0].Equals("BV_HDR", StringComparison.OrdinalIgnoreCase) && fields[1] == Signature;

    /// <summary>Returns a description of the problem, or null when the part is valid.</summary>
    private static string? TryParsePart(string[] fields, out BoardComponent? part)
    {
        part = null;
        if (CheckFields(fields) is { } problem)
        {
            return problem;
        }

        if (!BoardText.TryParseCoordinate(fields[2], out var x1) || !BoardText.TryParseCoordinate(fields[3], out var y1)
            || !BoardText.TryParseCoordinate(fields[4], out var x2) || !BoardText.TryParseCoordinate(fields[5], out var y2))
        {
            return "PART has an invalid coordinate";
        }

        part = new BoardComponent(fields[1], null, BoardText.Middle(x1, x2), BoardText.Middle(y1, y2), AssumedSide, []);
        return null;
    }

    /// <summary>Returns a description of the problem, or null when the pin is valid.</summary>
    private static string? TryParsePin(string[] fields, out BoardPin? pin)
    {
        pin = null;
        if (CheckFields(fields) is { } problem)
        {
            return problem;
        }

        if (!BoardText.TryParseCoordinate(fields[4], out var x) || !BoardText.TryParseCoordinate(fields[5], out var y))
        {
            return "PIN has an invalid coordinate";
        }

        pin = new BoardPin(fields[1], fields[2], fields[3], x, y, AssumedSide);
        return null;
    }

    /// <summary>PART and PIN lines both have five values, and none may be empty.</summary>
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
        AssumedSide,
        pins);

    private static string[] SplitFields(string line) => line.Split('|', StringSplitOptions.TrimEntries);
}
