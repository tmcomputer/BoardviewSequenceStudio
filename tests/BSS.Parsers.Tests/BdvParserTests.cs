using System.Text;
using BSS.Core.Models;
using BSS.Parsers.Boardview;

namespace BSS.Parsers.Tests;

public sealed class BdvParserTests : IDisposable
{
    private const string Header = "BDV|1|SYNTH\n";

    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Boardview", "sample_synthetic.bdv");

    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"bss-{Guid.NewGuid():N}.bdv");
    private readonly BdvParser _parser = new();

    public void Dispose() => File.Delete(_filePath);

    [Fact]
    public async Task ParseAsync_SyntheticFixture_ReadsPartsPinsNetsAndCoordinates()
    {
        var result = await _parser.ParseAsync(FixturePath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Contains("assumed to be on TOP", Assert.Single(result.Warnings));
        var board = result.Value!;
        Assert.Equal("BDV", board.SourceFormat);

        // The net name ends with '#', which starts a comment only at the start of a line.
        Assert.Equal([new BoardPin("Q1", "G", "SUSC_EC#", 125, 205, "TOP")], board.Pins);
        Assert.Equal("SUSC_EC#", Assert.Single(board.Nets).Name);
        Assert.Equal(board.Pins, board.NetsByName["susc_ec#"].Pins);

        var part = Assert.Single(board.Components);
        Assert.Equal(("Q1", 130, 210, "TOP"), (part.RefDes, part.X, part.Y, part.Side));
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
            "bdv|1|SYNTH\npin|u1|1|GND|-1.5|2e1\ncomp|U1|10|10|-10|-20\nPIN | U1 | 2 | gnd | 3 | 4\nCOMP|H1|0|0|2|2\n");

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
        Assert.Contains(result.Warnings, warning => warning.StartsWith("1 parts have no valid COMP line"));
    }

    [Theory]
    [InlineData("", "EMPTY_FILE")]
    [InlineData(" \r\n\t\n", "EMPTY_FILE")]
    [InlineData("COMP|U1|0|0|1|1\n", "UNSUPPORTED_FORMAT")]
    [InlineData("BDV|1|OTHER\nCOMP|U1|0|0|1|1\n", "UNSUPPORTED_FORMAT")]
    [InlineData("BDV|1\nCOMP|U1|0|0|1|1\n", "UNSUPPORTED_FORMAT")]
    [InlineData("BDV||SYNTH\nCOMP|U1|0|0|1|1\n", "UNSUPPORTED_VERSION")]
    [InlineData("BDV|2|SYNTH\nCOMP|U1|0|0|1|1\n", "UNSUPPORTED_VERSION")]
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
    [InlineData("PIN|U1|2|GND|abc|20")]
    [InlineData("PIN|U1|2|GND|10|NaN")]
    [InlineData("PIN|U1|2||10|20")]
    [InlineData("COMP|U2|0|0|10")]
    [InlineData("COMP|U2|0|0|10|1e999")]
    [InlineData("COMP|u1|5|5|6|6")]
    [InlineData("BDV|1|SYNTH")]
    [InlineData("garbage")]
    public async Task ParseAsync_BadLine_WarnsAndKeepsGoodLines(string badLine)
    {
        var result = await ParseAsync($"{Header}COMP|U1|0|0|40|40\nPIN|U1|1|+5V|10|20\n{badLine}\nPIN|U1|3|GND|30|20\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(2, result.Warnings.Count);
        Assert.StartsWith("Line 4:", result.Warnings[0]);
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
    [InlineData("missing.bdv", "FILE_NOT_FOUND")]
    [InlineData("", "READ_ERROR")]
    public async Task ParseAsync_UnreadablePath_Fails(string path, string errorCode)
    {
        var result = await _parser.ParseAsync(path);

        Assert.Equal(errorCode, result.ErrorCode);
    }

    [Theory]
    [InlineData("\uFEFF# comment\nBDV|1|SYNTH\n", ".BDV", true)]
    [InlineData("BDV|2|SYNTH\n", ".bdv", true)]
    [InlineData("BDV|1|SYNTH\n", ".bv", false)]
    [InlineData("BDV|1|OTHER\n", ".bdv", false)]
    [InlineData("COMP|U1|0|0|1|1\nBDV|1|SYNTH\n", ".bdv", false)]
    [InlineData("", ".bdv", false)]
    public void CanParse_ChecksExtensionAndFirstDataLine(string header, string extension, bool expected) =>
        Assert.Equal(expected, _parser.CanParse(Encoding.UTF8.GetBytes(header), extension));

    private async Task<ParseResult<CanonicalBoard>> ParseAsync(string content)
    {
        await File.WriteAllTextAsync(_filePath, content);
        return await _parser.ParseAsync(_filePath);
    }
}
