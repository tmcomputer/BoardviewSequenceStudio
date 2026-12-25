using System.Globalization;
using System.Security;
using System.Text;
using BSS.Core.Models;

namespace BSS.Parsers.Boardview;

/// <summary>Shared by the parsers of line-based text formats.</summary>
internal static class BoardText
{
    public const long MaxFileSizeBytes = 128L * 1024 * 1024;

    /// <summary>Opens the file for <paramref name="parse"/> and turns file errors into a failed result.</summary>
    public static async Task<ParseResult<CanonicalBoard>> ReadAsync(
        string filePath,
        Func<TextReader, CancellationToken, Task<ParseResult<CanonicalBoard>>> parse,
        CancellationToken cancellationToken)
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
            return await parse(reader, cancellationToken).ConfigureAwait(false);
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

    public static string[] SplitFields(string line) =>
        line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public static bool TryParseCoordinate(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary>Halves first, so that huge coordinates do not overflow.</summary>
    public static double Middle(double a, double b) => (a / 2) + (b / 2);

    public static BoardNet GetOrAddNet(Dictionary<string, BoardNet> nets, string name)
    {
        if (!nets.TryGetValue(name, out var net))
        {
            nets[name] = net = new BoardNet(name, []);
        }

        return net;
    }
}
