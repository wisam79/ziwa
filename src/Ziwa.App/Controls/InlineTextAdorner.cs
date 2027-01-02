using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

// Blinking only invalidates this overlay, not the Skia scene below it.
public sealed class InlineTextAdorner : Control
{
    private readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(530) };
    private bool _showCaret;
    private bool _focused;
    private int _start;
    private int _length;
    private TextNode? _node;
    private ViewportTransform _viewport;
    private TextEditLayout? _layout;
    private IBrush? _accent;

    public InlineTextAdorner()
    {
        _blink.Tick += (_, _) =>
        {
            _showCaret = !_showCaret;
            InvalidateVisual();
        };
    }

    internal void Update(TextNode? node, TextEditLayout? layout, ViewportTransform viewport, IBrush? accent,
        int start, int length, bool focused)
    {
        _node = node;
        _layout = layout;
        _viewport = viewport;
        _accent = accent;
        _start = start;
        _length = length;
        _focused = focused;
        _blink.Stop();
        _showCaret = focused && layout is not null && length == 0;
        if (_showCaret && VisualRoot is not null) { _blink.Start(); }
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _blink.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    internal int? Hit(Point dip, bool nearest)
    {
        if (_node is not { } node || _layout is null) { return null; }
        var (px, py) = _viewport.DipToPageMm(dip.X, dip.Y);
        var frame = node.BoundsMm;
        var (x, y) = HitTestEngine.RotatePoint(px, py, frame.CenterX, frame.CenterY, -node.RotationDeg);
        if (!nearest && !_layout.Contains(x, y) &&
            !(x >= frame.X && x <= frame.Right && y >= frame.Y && y <= frame.Bottom)) { return null; }
        return _layout.HitTest(x, y);
    }

    internal int? MoveVertical(int index, int direction) => _layout?.MoveVertical(index, direction);

    public override void Render(DrawingContext context)
    {
        if (_node is not { } node || _layout is null || _accent is null) { return; }
        var frame = node.BoundsMm;
        double scale = _viewport.DipPerMm;
        var transform = Matrix.CreateTranslation(-frame.CenterX, -frame.CenterY)
            * Matrix.CreateRotation(node.RotationDeg * Math.PI / 180)
            * Matrix.CreateTranslation(frame.CenterX, frame.CenterY)
            * Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation(_viewport.PanXDip, _viewport.PanYDip);
        using var page = context.PushTransform(transform);
        Rect bounds = new(frame.X, frame.Y, frame.Width, frame.Height);
        if (node.WrapToFrame)
        {
            using (context.PushOpacity(0.6)) { context.DrawRectangle(null, new Pen(_accent, 1 / scale), bounds); }
            using (context.PushClip(bounds.Inflate(1 / scale))) { DrawSelection(context, scale); }
        }
        else { DrawSelection(context, scale); }
    }

    private void DrawSelection(DrawingContext context, double scale)
    {
        if (_length > 0)
        {
            using var opacity = context.PushOpacity(_focused ? 0.35 : 0.24);
            foreach (RectMm rect in _layout!.Selection(_start, _length))
            {
                context.FillRectangle(_accent!, new Rect(rect.X, rect.Y, rect.Width, rect.Height));
            }
        }
        else if (_showCaret)
        {
            var caret = _layout!.Caret(_start);
            context.DrawLine(new Pen(_accent!, 1.6 / scale), new Point(caret.X, caret.Y), new Point(caret.X, caret.Bottom));
        }
    }
}
