using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Controls;

/// <summary>معاينة هندسية مصغّرة لبنية خلايا قالب الكولاج متكيفة مع الثيم الفاتح والداكن.</summary>
public sealed class CollagePresetThumbControl : Control
{
    public static readonly StyledProperty<CollageGridSpec?> SpecProperty =
        AvaloniaProperty.Register<CollagePresetThumbControl, CollageGridSpec?>(nameof(Spec));

    public static readonly StyledProperty<IBrush?> CellFillProperty =
        AvaloniaProperty.Register<CollagePresetThumbControl, IBrush?>(nameof(CellFill));

    public static readonly StyledProperty<IBrush?> CellStrokeProperty =
        AvaloniaProperty.Register<CollagePresetThumbControl, IBrush?>(nameof(CellStroke));

    public static readonly StyledProperty<IBrush?> SheetFillProperty =
        AvaloniaProperty.Register<CollagePresetThumbControl, IBrush?>(nameof(SheetFill));

    public static readonly StyledProperty<IBrush?> SheetBorderProperty =
        AvaloniaProperty.Register<CollagePresetThumbControl, IBrush?>(nameof(SheetBorder));

    public static readonly StyledProperty<double> PageAspectRatioProperty =
        AvaloniaProperty.Register<CollagePresetThumbControl, double>(nameof(PageAspectRatio), 100.0 / 136.0);

    static CollagePresetThumbControl()
    {
        AffectsRender<CollagePresetThumbControl>(
            SpecProperty,
            CellFillProperty,
            CellStrokeProperty,
            SheetFillProperty,
            SheetBorderProperty,
            PageAspectRatioProperty);
    }

    public CollageGridSpec? Spec
    {
        get => GetValue(SpecProperty);
        set => SetValue(SpecProperty, value);
    }

    public IBrush? CellFill
    {
        get => GetValue(CellFillProperty);
        set => SetValue(CellFillProperty, value);
    }

    public IBrush? CellStroke
    {
        get => GetValue(CellStrokeProperty);
        set => SetValue(CellStrokeProperty, value);
    }

    public IBrush? SheetFill
    {
        get => GetValue(SheetFillProperty);
        set => SetValue(SheetFillProperty, value);
    }

    public IBrush? SheetBorder
    {
        get => GetValue(SheetBorderProperty);
        set => SetValue(SheetBorderProperty, value);
    }

    public double PageAspectRatio
    {
        get => GetValue(PageAspectRatioProperty);
        set => SetValue(PageAspectRatioProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w < 8.0 || h < 8.0)
        {
            return;
        }

        double aspect = double.IsFinite(PageAspectRatio) ? Math.Clamp(PageAspectRatio, 0.45, 2.2) : (100.0 / 136.0);
        double previewPageW = aspect >= 1.0 ? 136.0 : 136.0 * aspect;
        double previewPageH = aspect >= 1.0 ? 136.0 / aspect : 136.0;
        double scale = Math.Min((w - 2.0) / previewPageW, (h - 2.0) / previewPageH);
        double sheetW = previewPageW * scale;
        double sheetH = previewPageH * scale;
        double ox = (w - sheetW) * 0.5;
        double oy = (h - sheetH) * 0.5;

        var sheetRect = new Rect(ox, oy, sheetW, sheetH);
        IBrush sheetBg = SheetFill ?? Brushes.Transparent;
        IPen? sheetPen = SheetBorder is not null ? new Pen(SheetBorder, 0.85) : null;
        context.DrawRectangle(sheetBg, sheetPen, sheetRect, 2.5, 2.5);

        if (Spec is null)
        {
            return;
        }

        CollageGridSpec previewSpec = Spec with
        {
            MarginMm = Math.Clamp(Spec.MarginMm, 2.5, 7.0),
            GapXMm = Math.Clamp(Spec.GapXMm, 1.5, 4.5),
            GapYMm = Math.Clamp(Spec.GapYMm, 1.5, 4.5),
        };

        ImmutableArray<RectMm> rects = PhysicalGridBuilder.BuildSlotRects(previewPageW, previewPageH, previewSpec);
        IBrush fill = CellFill ?? Brushes.SteelBlue;
        IPen? stroke = CellStroke is not null ? new Pen(CellStroke, 0.75) : null;

        foreach (RectMm r in rects)
        {
            double rx = ox + (r.X * scale);
            double ry = oy + (r.Y * scale);
            double rw = Math.Max(1.5, r.Width * scale);
            double rh = Math.Max(1.5, r.Height * scale);
            context.DrawRectangle(fill, stroke, new Rect(rx, ry, rw, rh), 1.4, 1.4);
        }
    }
}
