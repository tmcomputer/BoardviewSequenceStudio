using BSS.Core.Layout;

namespace BSS.Parsers.Tests;

public sealed class BoardViewportTests
{
    private static readonly BoardRect Area = new(-100, 50, 300, 250);

    [Fact]
    public void Fit_CentersTheAreaAndKeepsItInside()
    {
        var viewport = Fitted();

        var (centerX, centerY) = viewport.ToScreen(100, 150);
        Assert.Equal(400, centerX, 6);
        Assert.Equal(300, centerY, 6);
        Assert.Equal((12, 788), Rounded(viewport.ToScreen(-100, 0).X, viewport.ToScreen(300, 0).X));
    }

    [Fact]
    public void ToScreen_DrawsHigherYFurtherUp()
    {
        var viewport = Fitted();
        Assert.True(viewport.ToScreen(0, 250).Y < viewport.ToScreen(0, 50).Y);
    }

    [Theory]
    [InlineData(1.2)]
    [InlineData(1 / 1.2)]
    [InlineData(1e9)]
    [InlineData(1e-9)]
    public void ZoomAt_KeepsThePointUnderTheMouse(double factor)
    {
        var viewport = Fitted();
        var before = viewport.ToBoard(123, 456);
        var scale = viewport.Scale;

        viewport.ZoomAt(123, 456, factor);

        var after = viewport.ToBoard(123, 456);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
        Assert.Equal(factor > 1, viewport.Scale > scale);
        Assert.True(double.IsFinite(viewport.Scale) && viewport.Scale > 0);
    }

    [Fact]
    public void PanBy_MovesTheBoardWithTheMouse()
    {
        var viewport = Fitted();
        var before = viewport.ToScreen(0, 100);
        viewport.PanBy(15, -7);
        var after = viewport.ToScreen(0, 100);
        Assert.Equal((15, -7), Rounded(after.X - before.X, after.Y - before.Y));
    }

    [Theory]
    [InlineData(0, 600)]
    [InlineData(800, 0)]
    public void Fit_WithoutAScreenSize_ReturnsFalse(double width, double height) =>
        Assert.False(new BoardViewport().Fit(Area, width, height));

    [Fact]
    public void Fit_AreaTooLargeForADouble_ReturnsFalse() =>
        Assert.False(new BoardViewport().Fit(new BoardRect(-1.7e308, 0, 1.7e308, 1), 800, 600));

    private static BoardViewport Fitted()
    {
        var viewport = new BoardViewport();
        Assert.True(viewport.Fit(Area, 800, 600));
        return viewport;
    }

    private static (int, int) Rounded(double a, double b) => ((int)Math.Round(a), (int)Math.Round(b));
}
