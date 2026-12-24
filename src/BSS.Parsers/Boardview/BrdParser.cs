using System.Text;
using BSS.Core.Interfaces;
using BSS.Core.Models;

namespace BSS.Parsers.Boardview;

/// <summary>
/// Parser for text boardview files made of these lines:
/// <c>BOARD &lt;name&gt;</c>, <c>NET &lt;name&gt;</c> and
/// <c>PIN &lt;REFDES&gt; &lt;PIN&gt; &lt;NET&gt; &lt;X&gt; &lt;Y&gt; &lt;TOP|BOTTOM&gt;</c>.
/// </summary>
/// <remarks>
/// Bad lines are skipped and reported as warnings. Only cancellation throws.
/// </remarks>
public sealed class BrdParser : IBoardviewParser
{
    public const long MaxFileSizeBytes = BoardText.MaxFileSizeBytes;

    /// <summary>Keeps a large file of bad lines from filling memory with warnings.</summary>
    private const int MaxWarnings = 1000;

    public string FormatName => "BRD";

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".brd", ".asc"];

    public bool CanParse(ReadOnlySpan<byte> headerBytes, string fileExtension)
    {
        if (!SupportedExtensions.Contains(fileExtension, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        // Other formats use the same extensions, so the content has to match too.
        var header = Encoding.UTF8.GetString(headerBytes).TrimStart('\uFEFF');
        return header.Split('\r', '\n').Any(line =>
            BoardText.SplitFields(line) is [var keyword, _, ..] && keyword.ToUpperInvariant() is "BOARD" or "NET" or "PIN");
    }

    public Task<ParseResult<CanonicalBoard>> ParseAsync(string filePath, CancellationToken cancellationToken = default) =>
        BoardText.ReadAsync(filePath, ParseLinesAsync, cancellationToken);

    private async Task<ParseResult<CanonicalBoard>> ParseLinesAsync(
        TextReader reader, CancellationToken cancellationToken)
    {
        var boardName = string.Empty;
        var nets = new Dictionary<string, BoardNet>(StringComparer.OrdinalIgnoreCase);
        var pins = new List<BoardPin>();
        var pinsByRefDes = new Dictionary<string, List<BoardPin>>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        var skippedLines = 0;
        var hasContent = false;
        var hasValidLine = false;

        var lineNumber = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            lineNumber++;
            var fields = BoardText.SplitFields(line);
            if (fields.Length == 0)
            {
                continue;
            }

            hasContent = true;
            string? problem = null;
            switch (fields[0].ToUpperInvariant())
            {
                case "BOARD" when fields.Length >= 2:
                    boardName = string.Join(' ', fields.Skip(1));
                    break;
                case "NET" when fields.Length == 2:
                    BoardText.GetOrAddNet(nets, fields[1]);
                    break;
                case "PIN":
                    problem = TryParsePin(fields, out var pin);
                    if (pin is not null)
                    {
                        pins.Add(pin);
                        BoardText.GetOrAddNet(nets, pin.NetName).Pins.Add(pin);
                        if (!pinsByRefDes.TryGetValue(pin.ComponentRefDes, out var componentPins))
                        {
                            pinsByRefDes[pin.ComponentRefDes] = componentPins = [];
                        }

                        componentPins.Add(pin);
                    }

                    break;
                case "BOARD" or "NET":
                    problem = $"{fields[0]} needs a name{(fields.Length > 2 ? " without spaces" : "")}";
                    break;
                default:
                    problem = "unknown line type";
                    break;
            }

            if (problem is null)
            {
                hasValidLine = true;
                continue;
            }

            skippedLines++;
            if (warnings.Count < MaxWarnings)
            {
                warnings.Add($"Line {lineNumber}: {problem}; line skipped.");
            }
        }

        if (skippedLines > warnings.Count)
        {
            warnings.Add($"{skippedLines - warnings.Count} more lines skipped.");
        }

        if (!hasContent)
        {
            return ParseResult<CanonicalBoard>.Fail("EMPTY_FILE", "The file has no content.");
        }

        if (!hasValidLine)
        {
            return ParseResult<CanonicalBoard>.Fail(
                "NO_VALID_DATA", "The file has no valid BOARD, NET or PIN line.", warnings);
        }

        var board = new CanonicalBoard
        {
            BoardName = boardName,
            SourceFormat = FormatName,
            Nets = [.. nets.Values],
            Components = [.. pinsByRefDes.Values.Select(CreateComponent)],
            Pins = pins,
        };
        board.RebuildIndex();
        return ParseResult<CanonicalBoard>.Success(board, warnings);
    }

    /// <summary>Returns a description of the problem, or null when the pin is valid.</summary>
    private static string? TryParsePin(string[] fields, out BoardPin? pin)
    {
        pin = null;
        if (fields.Length != 7)
        {
            return $"PIN needs 6 values, found {fields.Length - 1}";
        }

        if (!BoardText.TryParseCoordinate(fields[4], out var x) || !BoardText.TryParseCoordinate(fields[5], out var y))
        {
            return "PIN has an invalid coordinate";
        }

        var side = fields[6].ToUpperInvariant();
        if (side is not ("TOP" or "BOTTOM"))
        {
            return "PIN side must be TOP or BOTTOM";
        }

        pin = new BoardPin(fields[1], fields[2], fields[3], x, y, side);
        return null;
    }

    /// <summary>
    /// The format has no component lines: the position is the middle of the pins, and the side is that of the first pin.
    /// </summary>
    private static BoardComponent CreateComponent(List<BoardPin> pins)
    {
        var x = BoardText.Middle(pins.Min(pin => pin.X), pins.Max(pin => pin.X));
        var y = BoardText.Middle(pins.Min(pin => pin.Y), pins.Max(pin => pin.Y));
        return new BoardComponent(pins[0].ComponentRefDes, null, x, y, pins[0].Side, pins);
    }
}
