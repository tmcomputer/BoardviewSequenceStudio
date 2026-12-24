using System.Text;
using BSS.Core.Models;
using BSS.Parsers.Boardview;

namespace BSS.Parsers.Tests;

public sealed class TvwParserTests : IDisposable
{
    private const string Header = "BOARD|B1|TOP\n";

    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Boardview", "sample_synthetic.tvw");

    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"bss-{Guid.NewGuid():N}.tvw");
    private readonly TvwParser _parser = new();

    public void Dispose() => File.Delete(_filePath);

    [Fact]
    public async Task ParseAsync_SyntheticFixture_ReadsPartsPinsNetsAndCoordinates()
    {
        var result = await _parser.ParseAsync(FixturePath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Empty(result.Warnings);
        var board = result.Value!;
        Assert.Equal(("SYNTH_TVW", "TVW"), (board.BoardName, board.SourceFormat));

        Assert.Equal(
            [
                new BoardPin("R1", "1", "VCCIN", 185, 125, "TOP"),
                new BoardPin("R1", "2", "GND", 195, 125, "TOP"),
            ],
            board.Pins);

        Assert.Equal(["VCCIN", "GND"], board.Nets.Select(net => net.Name));
        Assert.Equal([board.Pins[1]], board.NetsByName["gnd"].Pins);

        var part = Assert.Single(board.Components);
        Assert.Equal(("R1", 190, 125, "TOP"), (part.RefDes, part.X, part.Y, part.Side));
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
    public async Task ParseAsync_BottomBoard_PadBeforeItsPart_IsJoinedAndSharesNetsIgnoringCase()
    {
        var result = await ParseAsync(
            "board|My Board|bottom\npad|u1|1|GND|-1.5|2e1\ncomp|U1|10|10|-10|-20\nPAD | U1 | 2 | gnd | 3 | 4\nCOMP|H1|0|0|2|2\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var board = result.Value!;
        Assert.Equal("My Board", board.BoardName);
        Assert.Equal(["U1", "H1"], board.Components.Select(part => part.RefDes));
        Assert.Equal((0, -5), (board.Components[0].X, board.Components[0].Y));
        Assert.Equal(board.Pins, board.Components[0].Pins);
        Assert.Empty(board.Components[1].Pins);
        Assert.Equal((-1.5, 20), (board.Pins[0].X, board.Pins[0].Y));
        Assert.Equal(2, Assert.Single(board.Nets).Pins.Count);
        Assert.All(board.Components, part => Assert.Equal("BOTTOM", part.Side));
        Assert.All(board.Pins, pin => Assert.Equal("BOTTOM", pin.Side));
    }

    [Fact]
    public async Task ParseAsync_PadsWithoutPart_ArePlacedByTheirPadsWithAWarning()
    {
        var result = await ParseAsync(Header + "PAD|R9|1|GND|10|20\nPAD|R9|2|+5V|30|40\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var part = Assert.Single(result.Value!.Components);
        Assert.Equal(("R9", 20, 30, 2), (part.RefDes, part.X, part.Y, part.Pins.Count));
        Assert.StartsWith("1 parts have no valid COMP line", Assert.Single(result.Warnings));
    }

    [Theory]
    [InlineData("", "EMPTY_FILE")]
    [InlineData(" \r\n\t\n", "EMPTY_FILE")]
    [InlineData("COMP|U1|0|0|1|1\n", "UNSUPPORTED_FORMAT")]
    [InlineData("BOARD B1\nNET GND\n", "UNSUPPORTED_FORMAT")]
    [InlineData("BOARD|B1\nCOMP|U1|0|0|1|1\n", "INVALID_HEADER")]
    [InlineData("BOARD||TOP\nCOMP|U1|0|0|1|1\n", "INVALID_HEADER")]
    [InlineData("BOARD|B1|LEFT\nCOMP|U1|0|0|1|1\n", "INVALID_HEADER")]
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
    [InlineData("PAD|U1|2|GND|10")]
    [InlineData("PAD|U1|2|GND|10|20|TOP")]
    [InlineData("PAD|U1||GND|10|20")]
    [InlineData("PAD|U1|2|GND|abc|20")]
    [InlineData("PAD|U1|2|GND|10|NaN")]
    [InlineData("COMP|U2|0|0|10")]
    [InlineData("COMP|U2|0|0|10|1e999")]
    [InlineData("COMP|u1|5|5|6|6")]
    [InlineData("BOARD|B2|BOTTOM")]
    [InlineData("garbage")]
    public async Task ParseAsync_BadLine_WarnsAndKeepsGoodLines(string badLine)
    {
        var result = await ParseAsync($"{Header}COMP|U1|0|0|40|40\nPAD|U1|1|+5V|10|20\n{badLine}\nPAD|U1|3|GND|30|20\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.StartsWith("Line 4:", Assert.Single(result.Warnings));
        Assert.Equal("B1", result.Value!.BoardName);
        Assert.Equal(["1", "3"], result.Value.Pins.Select(pin => pin.PinNumber));
        var part = Assert.Single(result.Value.Components);
        Assert.Equal((20, 20, "TOP"), (part.X, part.Y, part.Side));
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
    }

    [Fact]
    public async Task ParseAsync_FileOverLimit_Fails()
    {
        await using (var stream = File.Create(_filePath))
        {
            stream.SetLength(BrdParser.MaxFileSizeBytes + 1);
        }

        var result = await _parser.ParseAsync(_filePath);

        Assert.Equal("FILE_TOO_LARGE", result.ErrorCode);
    }

    [Theory]
    [InlineData("missing.tvw", "FILE_NOT_FOUND")]
    [InlineData("", "READ_ERROR")]
    public async Task ParseAsync_UnreadablePath_Fails(string path, string errorCode)
    {
        var result = await _parser.ParseAsync(path);

        Assert.Equal(errorCode, result.ErrorCode);
    }

    [Theory]
    [InlineData("\uFEFF# comment\nBOARD|B1|TOP\n", ".TVW", true)]
    [InlineData("BOARD|B1|LEFT\n", ".tvw", true)]
    [InlineData("BOARD|B1|TOP\n", ".fz", false)]
    [InlineData("BOARD B1\n", ".tvw", false)]
    [InlineData("COMP|U1|0|0|1|1\nBOARD|B1|TOP\n", ".tvw", false)]
    [InlineData("", ".tvw", false)]
    public void CanParse_ChecksExtensionAndFirstDataLine(string header, string extension, bool expected) =>
        Assert.Equal(expected, _parser.CanParse(Encoding.UTF8.GetBytes(header), extension));

    private async Task<ParseResult<CanonicalBoard>> ParseAsync(string content)
    {
        await File.WriteAllTextAsync(_filePath, content);
        return await _parser.ParseAsync(_filePath);
    }
}
