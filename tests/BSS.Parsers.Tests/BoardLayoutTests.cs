using BSS.Core.Layout;
using BSS.Core.Models;

namespace BSS.Parsers.Tests;

public sealed class BoardLayoutTests
{
    [Fact]
    public void Create_BoardWithoutPins_ReturnsNull() =>
        Assert.Null(BoardLayout.Create(new CanonicalBoard { Nets = [new BoardNet("GND", [])] }));

    [Fact]
    public void Create_OutlineAndPartBoxesContainThePins()
    {
        var layout = BoardLayout.Create(Board(Part("U1", (0, 0), (10, 0), (0, 10), (10, 10)), Part("R1", (100, 50), (110, 50))))!;

        Assert.Equal(["U1", "R1"], layout.Parts.Select(part => part.Component.RefDes));
        Assert.All(layout.Parts, part => Assert.All(part.Component.Pins, pin =>
        {
            AssertInside(part.Bounds, pin);
            AssertInside(layout.Outline, pin);
        }));
        Assert.All(layout.Parts, part => Assert.InRange(part.PadRadius, 1, 5));
    }

    [Fact]
    public void Create_OneWidePart_DoesNotGetHugePads()
    {
        var layout = BoardLayout.Create(Board(
            Part("R1", (0, 0), (10, 0)), Part("R2", (0, 20), (10, 20)), Part("L1", (100, 0), (500, 0))))!;

        Assert.InRange(layout.Parts[2].PadRadius, 0.1, 10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Create_AllPinsAtOnePoint_StillHasASize(int pinCount)
    {
        var layout = BoardLayout.Create(Board(Part("TP1", Enumerable.Repeat((5.0, 5.0), pinCount).ToArray())))!;

        Assert.True(layout.Outline.Width > 0);
        Assert.True(layout.Parts[0].PadRadius > 0);
        Assert.True(new BoardViewport().Fit(layout.Outline, 800, 600));
    }

    [Fact]
    public void FindNet_IgnoresCaseAndOuterSpaces()
    {
        var board = new CanonicalBoard { Nets = [new BoardNet("+3VALW", [])] };
        board.RebuildIndex();

        Assert.NotNull(board.FindNet(" +3valw "));
        Assert.Null(board.FindNet("3VALW"));
    }

    private static void AssertInside(BoardRect rect, BoardPin pin)
    {
        Assert.InRange(pin.X, rect.MinX, rect.MaxX);
        Assert.InRange(pin.Y, rect.MinY, rect.MaxY);
    }

    private static CanonicalBoard Board(params BoardComponent[] parts) => new() { Components = [.. parts] };

    private static BoardComponent Part(string refDes, params (double X, double Y)[] pins) =>
        new(refDes, null, 0, 0, "TOP",
            [.. pins.Select((pin, i) => new BoardPin(refDes, $"{i + 1}", "GND", pin.X, pin.Y, "TOP"))]);
}
