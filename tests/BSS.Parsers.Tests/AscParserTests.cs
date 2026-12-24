using System.Text;
using BSS.Core.Models;
using BSS.Parsers.Boardview;

namespace BSS.Parsers.Tests;

public sealed class AscParserTests : IDisposable
{
    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Boardview", "sample_synthetic.asc");

    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"bss-{Guid.NewGuid():N}.asc");
    private readonly AscParser _parser = new();

    public void Dispose() => File.Delete(_filePath);

    [Fact]
    public async Task ParseAsync_SyntheticFixture_ReadsPartsPinsNetsAndCoordinates()
    {
        var result = await _parser.ParseAsync(FixturePath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Contains("assumed to be on TOP", Assert.Single(result.Warnings));
        var board = result.Value!;
        Assert.Equal("ASC", board.SourceFormat);

        Assert.Equal(
            [
                new BoardPin("U1", "1", "+3VS5", 105, 105, "TOP"),
                new BoardPin("U1", "2", "SUSC_EC#", 115, 105, "TOP"),
                new BoardPin("R1", "1", "VCCIN", 185, 125, "TOP"),
            ],
            board.Pins);

        Assert.Equal(["+3VS5", "SUSC_EC#", "VCCIN"], board.Nets.Select(net => net.Name));
        Assert.Equal([board.Pins[1]], board.NetsByName["susc_ec#"].Pins);

        Assert.Equal(
            [("U1", 120.0, 120.0), ("R1", 190.0, 125.0)],
            board.Components.Select(part => (part.RefDes, part.X, part.Y)));
        Assert.Equal([board.Pins[0], board.Pins[1]], board.Components[0].Pins);
        Assert.Equal([board.Pins[2]], board.Components[1].Pins);
    }

    [Fact]
    public async Task ParseAsync_PinBeforeItsPart_IsJoinedAndSharesNetsIgnoringCase()
    {
        var result = await ParseAsync("pin u1 1 GND -1.5 2e1\npart U1 10 10 -10 -20\nPIN U1 2 gnd 3 4\nPART H1 0 0 2 2\n");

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
        var result = await ParseAsync("PIN R9 1 GND 10 20\nPIN R9 2 +5V 30 40\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var part = Assert.Single(result.Value!.Components);
        Assert.Equal(("R9", 20, 30, 2), (part.RefDes, part.X, part.Y, part.Pins.Count));
        Assert.Contains(result.Warnings, warning => warning.StartsWith("1 parts have no valid PART line"));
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
    [InlineData("PIN U1 2 GND 10 20 TOP")]
    [InlineData("PIN U1 2 GND abc 20")]
    [InlineData("PIN U1 2 GND 10 NaN")]
    [InlineData("PART U2 0 0 10")]
    [InlineData("PART U2 0 0 10 1e999")]
    [InlineData("PART u1 5 5 6 6")]
    [InlineData("garbage")]
    public async Task ParseAsync_BadLine_WarnsAndKeepsGoodLines(string badLine)
    {
        var result = await ParseAsync($"PART U1 0 0 40 40\nPIN U1 1 +5V 10 20\n{badLine}\nPIN U1 3 GND 30 20\n");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.StartsWith("Line 3:", Assert.Single(result.Warnings, warning => warning.EndsWith("line skipped.")));
        Assert.Equal(["1", "3"], result.Value!.Pins.Select(pin => pin.PinNumber));
        Assert.Equal((20, 20), (Assert.Single(result.Value.Components).X, result.Value.Components[0].Y));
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
    public async Task ParseAsync_BinaryFile_FailsWithoutThrowing()
    {
        var bytes = new byte[64 * 1024];
        new Random(1).NextBytes(bytes);
        await File.WriteAllBytesAsync(_filePath, bytes);

        var result = await _parser.ParseAsync(_filePath);

        Assert.Equal("NO_VALID_DATA", result.ErrorCode);
    }

    [Fact]
    public async Task ParseAsync_MissingFile_Fails() =>
        Assert.Equal("FILE_NOT_FOUND", (await _parser.ParseAsync(_filePath)).ErrorCode);

    [Theory]
    [InlineData("\uFEFF# note\r\nPART U1 0 0 1 1\r\n", ".ASC", true)]
    [InlineData("PIN U1 1 GND 1 2\n", ".asc", true)]
    [InlineData("PART U1 0 0 1 1", ".brd", false)]
    [InlineData("PIN U1 1 GND 1 2 TOP\nPIN U1 2 GND 1 2", ".asc", false)]
    [InlineData("BOARD B1\nNET GND\nPIN U1 1 GND 1 2", ".asc", false)]
    [InlineData("*PADS-PCB*\n*PART*", ".asc", false)]
    [InlineData("# note", ".asc", false)]
    [InlineData("", ".asc", false)]
    public void CanParse_ChecksExtensionAndFirstDataLine(string header, string extension, bool expected) =>
        Assert.Equal(expected, _parser.CanParse(Encoding.UTF8.GetBytes(header), extension));

    private async Task<ParseResult<CanonicalBoard>> ParseAsync(string content)
    {
        await File.WriteAllTextAsync(_filePath, content);
        return await _parser.ParseAsync(_filePath);
    }
}
