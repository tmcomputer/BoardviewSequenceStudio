using System.Globalization;
using System.Security;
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
    public const long MaxFileSizeBytes = 128L * 1024 * 1024;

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
            SplitFields(line) is [var keyword, _, ..] && keyword.ToUpperInvariant() is "BOARD" or "NET" or "PIN");
    }

    public async Task<ParseResult<CanonicalBoard>> ParseAsync(
        string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = new FileStream(
                filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous);
            if (stream.Length > MaxFileSizeBytes)
            {
                return ParseResult<CanonicalBoard>.Fail(
                    "FILE_TOO_LARGE", $"File is {stream.Length} bytes; the limit is {MaxFileSizeBytes} bytes.");
            }

            using var reader = new StreamReader(stream, Encoding.UTF8);
            return await ParseLinesAsync(reader, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return ParseResult<CanonicalBoard>.Fail("FILE_NOT_FOUND", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
            or ArgumentException or NotSupportedException)
        {
            return ParseResult<CanonicalBoard>.Fail("READ_ERROR", ex.Message);
        }
    }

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
            var fields = SplitFields(line);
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
                    GetOrAddNet(nets, fields[1]);
                    break;
                case "PIN":
                    problem = TryParsePin(fields, out var pin);
                    if (pin is not null)
                    {
                        pins.Add(pin);
                        GetOrAddNet(nets, pin.NetName).Pins.Add(pin);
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

        if (!TryParseCoordinate(fields[4], out var x) || !TryParseCoordinate(fields[5], out var y))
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

    private static bool TryParseCoordinate(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary>
    /// The format has no component lines: the position is the middle of the pins, and the side is that of the first pin.
    /// </summary>
    private static BoardComponent CreateComponent(List<BoardPin> pins)
    {
        var x = (pins.Min(pin => pin.X) / 2) + (pins.Max(pin => pin.X) / 2);
        var y = (pins.Min(pin => pin.Y) / 2) + (pins.Max(pin => pin.Y) / 2);
        return new BoardComponent(pins[0].ComponentRefDes, null, x, y, pins[0].Side, pins);
    }

    private static BoardNet GetOrAddNet(Dictionary<string, BoardNet> nets, string name)
    {
        if (!nets.TryGetValue(name, out var net))
        {
            nets[name] = net = new BoardNet(name, []);
        }

        return net;
    }

    private static string[] SplitFields(string line) =>
        line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
