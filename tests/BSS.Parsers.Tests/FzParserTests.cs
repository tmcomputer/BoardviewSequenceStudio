using System.Text;
using BSS.Core.Models;
using BSS.Parsers.Boardview;

namespace BSS.Parsers.Tests;

public sealed class FzParserTests : IDisposable
{
    private const string Header = "HDR|BSS_FZ_SYNTH|1\n";

    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Boardview", "sample_synthetic.fz");

    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"bss-{Guid.NewGuid():N}.fz");
    private readonly FzParser _parser = new();

    public void Dispose() => File.Delete(_filePath);

    [Fact]
    public async Task ParseAsync_SyntheticFixture_ReadsPartsPinsNetsAndCoordinates()
    {
        var result = await _parser.ParseAsync(FixturePath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Contains("assumed to be on TOP", Assert.Single(result.Warnings));
        var board = result.Value!;
        Assert.Equal("FZ", board.SourceFormat);

        Assert.Equal(
            [
                new BoardPin("U1", "1", "+3VS5", 105, 105, "TOP"),
                new BoardPin("U1", "2", "SUSC_EC#", 115, 105, "TOP"),
            ],
            board.Pins);

        Assert.Equal(["+3VS5", "SUSC_EC#"], board.Nets.Select(net => net.Name));
        Assert.Equal([board.Pins[1]], board.NetsByName["susc_ec#"].Pins);

        var part = Assert.Single(board.Components);
        Assert.Equal(("U1", 120, 120), (part.RefDes, part.X, part.Y));
        Assert.Equal(board.Pins, part.Pins);
    }

    [Fact]
    public async Task ParseAsync_FixtureCutAtEveryByte_NeverThrowsAndNeverPassesSilently()
    {
        var bytes = await File.ReadAllBytesAsync(FixturePath);
        for (var length = 0; length < bytes.Length; length++)
        {
            await File.WriteAllBytesAsync(_filePath, bytes[..length]);

            var result = await _parser.ParseAsync(_filePath);

            // A cut right after a line break leaves a valid shorter file, which cannot be told apart.
            if (result.IsSuccess && bytes[length - 1] is not ((byte)'\n' or (byte)'\r'))
            {
                Assert.Contains(result.Warnings, warning => warning.Contains("may be truncated"));
            }

            Assert.Equal(result.IsSuccess, result.Value is not null);
            Assert.Equal(result.IsSuccess, result.ErrorCode is null);
        }
    }

    [Fact]
    public async Task ParseAsync_PinBeforeItsPart_IsJoinedAndSharesNetsIgnoringCase()
    {
        var result = await ParseAsync(
            Header + "pin|u1|1|GND|-1.5|2e1\npart|U1|10|10|-10|-20\nPIN | U1 | 2 | gnd | 3 | 4\nPART|H1|0|0|2|2\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var board = result.Value!;
        Assert.Equal(["U1", "H1"], board.Components.Select(part => part.RefDes));
        Assert.Equal((0, -5), (board.Components[0].X, board.Components[0].Y));
        Assert.Equal(board.Pins, board.Components[0].Pins);
        Assert.Empty(board.Components[1].Pins);
        Assert.Equal((-1.5, 20), (board.Pins[0].X, board.Pins[0].Y));
        Assert.Equal(2, Assert.Single(board.Nets).Pins.Count);
    }

    [Fact]
    public async Task ParseAsync_PinsWithoutPart_ArePlacedByTheirPinsWithAWarning()
    {
        var result = await ParseAsync(Header + "PIN|R9|1|GND|10|20\nPIN|R9|2|+5V|30|40\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var part = Assert.Single(result.Value!.Components);
        Assert.Equal(("R9", 20, 30, 2), (part.RefDes, part.X, part.Y, part.Pins.Count));
        Assert.Contains(result.Warnings, warning => warning.StartsWith("1 parts have no valid PART line"));
    }

    [Theory]
    [InlineData("", "EMPTY_FILE")]
    [InlineData(" \r\n\t\n", "EMPTY_FILE")]
    [InlineData("PART|U1|0|0|1|1\n", "UNSUPPORTED_FORMAT")]
    [InlineData("PIN U1 1 GND 1 2\n", "UNSUPPORTED_FORMAT")]
    [InlineData("HDR|OTHER|1\nPART|U1|0|0|1|1\n", "UNSUPPORTED_FORMAT")]
    [InlineData("HDR|BSS_FZ_SYNTH", "UNSUPPORTED_VERSION")]
    [InlineData("HDR|BSS_FZ_SYNTH|2\nPART|U1|0|0|1|1\n", "UNSUPPORTED_VERSION")]
    [InlineData("# only a comment\n", "NO_VALID_DATA")]
    [InlineData(Header, "NO_VALID_DATA")]
    public async Task ParseAsync_EmptyOrWrongFormat_Fails(string content, string errorCode)
    {
        var result = await ParseAsync(content);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Equal(errorCode, result.ErrorCode);
    }

    [Theory]
    [InlineData("PIN|U1|2|GND|10")]
    [InlineData("PIN|U1|2|GND|10|20|TOP")]
    [InlineData("PIN|U1||GND|10|20")]
    [InlineData("PIN|U1|2|GND|abc|20")]
    [InlineData("PIN|U1|2|GND|10|NaN")]
    [InlineData("PART|U2|0|0|10")]
    [InlineData("PART|U2|0|0|10|1e999")]
    [InlineData("PART|u1|5|5|6|6")]
    [InlineData("garbage")]
    public async Task ParseAsync_BadLine_WarnsAndKeepsGoodLines(string badLine)
    {
        var result = await ParseAsync($"{Header}PART|U1|0|0|40|40\nPIN|U1|1|+5V|10|20\n{badLine}\nPIN|U1|3|GND|30|20\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.StartsWith("Line 4:", Assert.Single(result.Warnings, warning => warning.EndsWith("line skipped.")));
        Assert.Equal(["1", "3"], result.Value!.Pins.Select(pin => pin.PinNumber));
        var part = Assert.Single(result.Value.Components);
        Assert.Equal((20, 20), (part.X, part.Y));
    }

    [Fact]
    public async Task ParseAsync_ManyBadLines_LimitsWarnings()
    {
        var result = await ParseAsync(Header + string.Concat(Enumerable.Repeat("garbage\n", 5000)));

        Assert.Equal("NO_VALID_DATA", result.ErrorCode);
        Assert.Equal(1001, result.Warnings.Count);
        Assert.Equal("4000 more lines skipped.", result.Warnings[^1]);
    }

    [Fact]
    public async Task ParseAsync_BinaryFile_FailsAsUnsupported()
    {
        var bytes = new byte[64 * 1024];
        new Random(1).NextBytes(bytes);
        await File.WriteAllBytesAsync(_filePath, bytes);

        var result = await _parser.ParseAsync(_filePath);

        Assert.Equal("UNSUPPORTED_FORMAT", result.ErrorCode);
        Assert.Contains("encrypted", result.ErrorMessage);
    }

    [Fact]
    public async Task ParseAsync_FileOverLimit_Fails()
    {
        await using (var stream = File.Create(_filePath))
        {
            stream.SetLength(BrdParser.MaxFileSizeBytes + 1);
        }

        Assert.Equal("FILE_TOO_LARGE", (await _parser.ParseAsync(_filePath)).ErrorCode);
    }

    [Fact]
    public async Task ParseAsync_UnreadablePath_Fails()
    {
        Assert.Equal("FILE_NOT_FOUND", (await _parser.ParseAsync(_filePath)).ErrorCode);
        Assert.Equal("READ_ERROR", (await _parser.ParseAsync("")).ErrorCode);
    }

    [Theory]
    [InlineData("\uFEFF# note\r\nHDR|BSS_FZ_SYNTH|1\r\n", ".FZ", true)]
    [InlineData("HDR|BSS_FZ_SYNTH|2\n", ".fz", true)]
    [InlineData("HDR|BSS_FZ_SYNTH|1\n", ".brd", false)]
    [InlineData("HDR|OTHER|1\n", ".fz", false)]
    [InlineData("PART|U1|0|0|1|1\nHDR|BSS_FZ_SYNTH|1\n", ".fz", false)]
    [InlineData("\0\u0001\u0002x\u009C", ".fz", false)]
    [InlineData("", ".fz", false)]
    public void CanParse_ChecksExtensionAndHeader(string header, string extension, bool expected) =>
        Assert.Equal(expected, _parser.CanParse(Encoding.UTF8.GetBytes(header), extension));

    private async Task<ParseResult<CanonicalBoard>> ParseAsync(string content)
    {
        await File.WriteAllTextAsync(_filePath, content);
        return await _parser.ParseAsync(_filePath);
    }
}
