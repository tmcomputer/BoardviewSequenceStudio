using System.Text;
using BSS.Core.Models;
using BSS.Parsers.Boardview;

namespace BSS.Parsers.Tests;

public sealed class BrdParserTests : IDisposable
{
    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"bss-{Guid.NewGuid():N}.brd");
    private readonly BrdParser _parser = new();

    public void Dispose() => File.Delete(_filePath);

    [Fact]
    public async Task ParseAsync_ValidFile_IndexesNetsComponentsAndPins()
    {
        var result = await ParseAsync("""
            BOARD LA-K031P
            NET +3VALW
            NET GND
            NET UNUSED
            PIN U1 1 +3VALW 100 200.5 TOP
            PIN U1 2 gnd 300 -100.5 TOP
            PIN R1 1 GND 50 60 bottom
            PIN R1 A2 VCORE 70 60 BOTTOM
            """);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Empty(result.Warnings);
        var board = result.Value!;
        Assert.Equal("LA-K031P", board.BoardName);
        Assert.Equal("BRD", board.SourceFormat);

        Assert.Equal(4, board.Pins.Count);
        Assert.Equal(new BoardPin("U1", "1", "+3VALW", 100, 200.5, "TOP"), board.Pins[0]);
        Assert.Equal(new BoardPin("R1", "1", "GND", 50, 60, "BOTTOM"), board.Pins[2]);

        // VCORE has no NET line: it is added from its pin.
        Assert.Equal(["+3VALW", "GND", "UNUSED", "VCORE"], board.Nets.Select(net => net.Name));
        Assert.Equal(4, board.NetsByName.Count);
        Assert.Equal([board.Pins[1], board.Pins[2]], board.NetsByName["Gnd"].Pins);
        Assert.Empty(board.NetsByName["UNUSED"].Pins);

        Assert.Equal(["U1", "R1"], board.Components.Select(component => component.RefDes));
        var u1 = board.Components[0];
        Assert.Equal((200, 50, "TOP"), (u1.X, u1.Y, u1.Side));
        Assert.Equal([board.Pins[0], board.Pins[1]], u1.Pins);
        Assert.Equal("BOTTOM", board.Components[1].Side);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t\n")]
    public async Task ParseAsync_EmptyFile_Fails(string content)
    {
        var result = await ParseAsync(content);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Equal("EMPTY_FILE", result.ErrorCode);
    }

    [Theory]
    [InlineData("PIN U1 2 GND 10")]
    [InlineData("PIN U1 2 GND abc 20 TOP")]
    [InlineData("PIN U1 2 GND 10 NaN TOP")]
    [InlineData("PIN U1 2 GND 10 20 LEFT")]
    public async Task ParseAsync_BadPinLine_WarnsAndKeepsGoodLines(string badLine)
    {
        var result = await ParseAsync($"BOARD B1\nPIN U1 1 +5V 10 20 TOP\n{badLine}\nPIN U1 3 GND 30 20 TOP\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.StartsWith("Line 3:", Assert.Single(result.Warnings));
        Assert.Equal(["1", "3"], result.Value!.Pins.Select(pin => pin.PinNumber));
        Assert.Equal(2, result.Value.NetsByName.Count);
    }

    [Fact]
    public async Task ParseAsync_NoValidLine_FailsWithLimitedWarnings()
    {
        var result = await ParseAsync(string.Concat(Enumerable.Repeat("garbage\n", 5000)));

        Assert.False(result.IsSuccess);
        Assert.Equal("NO_VALID_DATA", result.ErrorCode);
        Assert.Equal(1001, result.Warnings.Count);
        Assert.Equal("4000 more lines skipped.", result.Warnings[^1]);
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
    [InlineData("missing.brd", "FILE_NOT_FOUND")]
    [InlineData("", "READ_ERROR")]
    public async Task ParseAsync_UnreadablePath_Fails(string path, string errorCode)
    {
        var result = await _parser.ParseAsync(path);

        Assert.Equal(errorCode, result.ErrorCode);
    }

    [Theory]
    [InlineData("BOARD B1\nNET GND", ".brd", true)]
    [InlineData("\uFEFFpin U1 1 GND 1 2 TOP", ".ASC", true)]
    [InlineData("BOARD B1", ".fz", false)]
    [InlineData("str_length:\n10 10\nvar_data:", ".brd", false)]
    [InlineData("", ".brd", false)]
    public void CanParse_ChecksExtensionAndContent(string header, string extension, bool expected) =>
        Assert.Equal(expected, _parser.CanParse(Encoding.UTF8.GetBytes(header), extension));

    private async Task<ParseResult<CanonicalBoard>> ParseAsync(string content)
    {
        await File.WriteAllTextAsync(_filePath, content);
        return await _parser.ParseAsync(_filePath);
    }
}
