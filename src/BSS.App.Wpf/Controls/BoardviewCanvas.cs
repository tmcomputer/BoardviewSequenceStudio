using System.Windows;
using System.Windows.Input;
using BSS.Core.Layout;
using BSS.Core.Models;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace BSS.App.Wpf.Controls;

/// <summary>
/// Draws a board seen from the top, with both sides overlaid. Drag with the middle or right button to pan, turn
/// the wheel to zoom.
/// </summary>
public sealed class BoardviewCanvas : SKElement
{
    public static readonly DependencyProperty BoardProperty = DependencyProperty.Register(
        nameof(Board), typeof(CanonicalBoard), typeof(BoardviewCanvas),
        new PropertyMetadata(null, (canvas, _) => ((BoardviewCanvas)canvas).OnBoardChanged()));

    public static readonly DependencyProperty SelectedNetProperty = DependencyProperty.Register(
        nameof(SelectedNet), typeof(string), typeof(BoardviewCanvas),
        new PropertyMetadata(null, (canvas, _) => ((BoardviewCanvas)canvas).InvalidateVisual()));

    private const double ZoomPerWheelNotch = 1.2;
    private const float MinHighlightRadius = 4;
    private const float MinRoundPadRadius = 3;
    private const float LabelSize = 12;

    private static readonly SKColor BackgroundColor = new(0x1B, 0x1F, 0x24);
    private static readonly SKColor OutlineColor = new(0x8A, 0x94, 0xA0);
    private static readonly SKColor TopColor = new(0xE0, 0x7A, 0x5F);
    private static readonly SKColor BottomColor = new(0x4F, 0x8F, 0xD6);
    private static readonly SKColor HighlightColor = new(0xFF, 0xE6, 0x00);

    private readonly BoardViewport _viewport = new();
    private BoardLayout? _layout;
    private Point? _dragPosition;

    /// <summary>True until the user pans or zooms: the board then keeps filling the view when it is resized.</summary>
    private bool _keepFitted = true;

    public BoardviewCanvas()
    {
        // Draw in the same units as mouse positions, whatever the display scaling.
        IgnorePixelScaling = true;
        ClipToBounds = true;
    }

    public CanonicalBoard? Board
    {
        get => (CanonicalBoard?)GetValue(BoardProperty);
        set => SetValue(BoardProperty, value);
    }

    public string? SelectedNet
    {
        get => (string?)GetValue(SelectedNetProperty);
        set => SetValue(SelectedNetProperty, value);
    }

    public void FitToView()
    {
        _keepFitted = true;
        if (_layout is not null)
        {
            _viewport.Fit(_layout.Outline, ActualWidth, ActualHeight);
        }

        InvalidateVisual();
    }

    private void OnBoardChanged()
    {
        _layout = Board is { } board ? BoardLayout.Create(board) : null;
        FitToView();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_keepFitted)
        {
            FitToView();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var position = e.GetPosition(this);
        _viewport.ZoomAt(position.X, position.Y, Math.Pow(ZoomPerWheelNotch, e.Delta / (double)Mouse.MouseWheelDeltaForOneLine));
        _keepFitted = false;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton is MouseButton.Middle or MouseButton.Right && CaptureMouse())
        {
            _dragPosition = e.GetPosition(this);
            Cursor = Cursors.SizeAll;
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragPosition is not { } previous)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (position == previous)
        {
            return;
        }

        _viewport.PanBy(position.X - previous.X, position.Y - previous.Y);
        _dragPosition = position;
        _keepFitted = false;
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragPosition is not null && e.MiddleButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragPosition = null;
        Cursor = null;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        canvas.Clear(BackgroundColor);
        if (_layout is null)
        {
            return;
        }

        var view = new SKRect(0, 0, (float)ActualWidth, (float)ActualHeight);
        var net = SelectedNet is { } name ? Board?.FindNet(name) : null;

        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = OutlineColor };
        canvas.DrawRect(ToScreen(_layout.Outline), paint);

        var visible = _layout.Parts
            .Select(part => (Part: part, Box: ToScreen(part.Bounds)))
            .Where(item => item.Box.IntersectsWith(view))
            .ToList();
        DrawSide(canvas, paint, visible.Where(item => !IsTop(item.Part.Component.Side)), dimmed: net is not null);
        DrawSide(canvas, paint, visible.Where(item => IsTop(item.Part.Component.Side)), dimmed: net is not null);

        if (net is not null)
        {
            DrawHighlight(canvas, paint, visible.Select(item => item.Part), net.Name);
        }
    }

    private void DrawSide(SKCanvas canvas, SKPaint paint, IEnumerable<(PartLayout Part, SKRect Box)> parts, bool dimmed)
    {
        using var font = new SKFont(SKTypeface.Default, LabelSize);
        foreach (var (part, box) in parts)
        {
            var color = IsTop(part.Component.Side) ? TopColor : BottomColor;
            paint.Style = SKPaintStyle.Fill;
            paint.Color = color.WithAlpha(dimmed ? (byte)15 : (byte)40);
            paint.IsAntialias = false;
            canvas.DrawRect(box, paint);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = 1;
            paint.Color = color.WithAlpha(dimmed ? (byte)80 : (byte)200);
            canvas.DrawRect(box, paint);
            paint.IsAntialias = true;

            paint.Style = SKPaintStyle.Fill;
            var radius = (float)(part.PadRadius * _viewport.Scale);
            foreach (var pin in part.Component.Pins)
            {
                paint.Color = (IsTop(pin.Side) ? TopColor : BottomColor).WithAlpha(dimmed ? (byte)90 : (byte)255);
                DrawPad(canvas, paint, pin, radius);
            }

            var refDes = part.Component.RefDes;
            if (box.Height >= LabelSize * 1.5f && font.MeasureText(refDes) <= box.Width)
            {
                paint.Color = SKColors.White.WithAlpha(dimmed ? (byte)110 : (byte)230);
                canvas.DrawText(refDes, box.MidX, box.MidY + (LabelSize / 3), SKTextAlign.Center, font, paint);
            }
        }
    }

    private void DrawHighlight(SKCanvas canvas, SKPaint paint, IEnumerable<PartLayout> parts, string netName)
    {
        paint.Style = SKPaintStyle.Fill;
        foreach (var part in parts)
        {
            // Stay visible even when the whole board is on screen.
            var radius = Math.Max((float)(part.PadRadius * _viewport.Scale) * 1.15f, MinHighlightRadius);
            foreach (var pin in part.Component.Pins)
            {
                if (!string.Equals(pin.NetName, netName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                paint.Color = HighlightColor.WithAlpha(70);
                DrawPad(canvas, paint, pin, radius * 1.8f);
                paint.Color = HighlightColor;
                DrawPad(canvas, paint, pin, radius);
            }
        }
    }

    private void DrawPad(SKCanvas canvas, SKPaint paint, BoardPin pin, float radius)
    {
        var (x, y) = _viewport.ToScreen(pin.X, pin.Y);
        if (x + radius >= 0 && y + radius >= 0 && x - radius <= ActualWidth && y - radius <= ActualHeight)
        {
            // A square looks nearly the same at this size and draws about four times faster, which matters when a whole board is on screen.
            if (radius < MinRoundPadRadius)
            {
                paint.IsAntialias = false;
                canvas.DrawRect((float)x - radius, (float)y - radius, radius * 2, radius * 2, paint);
                paint.IsAntialias = true;
                return;
            }

            canvas.DrawCircle((float)x, (float)y, radius, paint);
        }
    }

    private SKRect ToScreen(BoardRect rect)
    {
        var (left, top) = _viewport.ToScreen(rect.MinX, rect.MaxY);
        var (right, bottom) = _viewport.ToScreen(rect.MaxX, rect.MinY);
        return new SKRect((float)left, (float)top, (float)right, (float)bottom);
    }

    private static bool IsTop(string side) => side.Equals("TOP", StringComparison.OrdinalIgnoreCase);
}
