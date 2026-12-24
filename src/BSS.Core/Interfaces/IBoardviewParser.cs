using BSS.Core.Models;
namespace BSS.Core.Interfaces;
public interface IBoardviewParser
{
    string FormatName { get; }
    IReadOnlyCollection<string> SupportedExtensions { get; }
    bool CanParse(ReadOnlySpan<byte> headerBytes, string fileExtension);
    Task<ParseResult<CanonicalBoard>> ParseAsync(string filePath, CancellationToken cancellationToken = default);
}
