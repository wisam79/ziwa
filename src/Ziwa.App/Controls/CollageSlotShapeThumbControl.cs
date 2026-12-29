using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Geometry;

namespace Ziwa.App.Controls;

/// <summary>معاينة مصغّرة دقيقة لشكل خانة الكولاج عبر GPU/Skia مطابقة 100% لرسم المحرك.</summary>
public sealed class CollageSlotShapeThumbControl : Control
{
    public static readonly StyledProperty<CollageSlotShapeKind> SlotShapeProperty =
        AvaloniaProperty.Register<CollageSlotShapeThumbControl, CollageSlotShapeKind>(nameof(SlotShape));

    public static readonly StyledProperty<MaskShapeKind> FallbackMaskProperty =
        AvaloniaProperty.Register<CollageSlotShapeThumbControl, MaskShapeKind>(nameof(FallbackMask));

    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<CollageSlotShapeThumbControl, IBrush?>(nameof(FillBrush));

    public static readonly StyledProperty<IBrush?> StrokeBrushProperty =
        AvaloniaProperty.Register<CollageSlotShapeThumbControl, IBrush?>(nameof(StrokeBrush));

    static CollageSlotShapeThumbControl()
    {
        AffectsRender<CollageSlotShapeThumbControl>(
            SlotShapeProperty,
            FallbackMaskProperty,
            FillBrushProperty,
            StrokeBrushProperty);
    }

    public CollageSlotShapeKind SlotShape
    {
        get => GetValue(SlotShapeProperty);
        set => SetValue(SlotShapeProperty, value);
    }

    public MaskShapeKind FallbackMask
    {
        get => GetValue(FallbackMaskProperty);
        set => SetValue(FallbackMaskProperty, value);
    }

    public IBrush? FillBrush
    {
        get => GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public IBrush? StrokeBrush
    {
        get => GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width < 6.0 || Bounds.Height < 6.0)
        {
            return;
        }

        SKColor fill = SkiaBrushColor.Resolve(FillBrush, new SKColor(59, 130, 246, 56));
        SKColor stroke = SkiaBrushColor.Resolve(StrokeBrush, new SKColor(59, 130, 246, 220));
        context.Custom(new ShapeThumbDrawOperation(
            new Rect(0, 0, Bounds.Width, Bounds.Height),
            SlotShape,
            FallbackMask,
            fill,
            stroke));
    }

    private sealed class ShapeThumbDrawOperation(
        Rect bounds,
        CollageSlotShapeKind shape,
        MaskShapeKind fallbackMask,
        SKColor fillColor,
        SKColor strokeColor) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = bounds;

        public void Dispose()
        {
        }

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            ISkiaSharpApiLeaseFeature? leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            using ISkiaSharpApiLease lease = leaseFeature.Lease();
            SKCanvas canvas = lease.SkCanvas;
            int save = canvas.Save();
            try
            {
                float pad = 2.5f;
                float size = Math.Min((float)Bounds.Width, (float)Bounds.Height) - (pad * 2f);
                if (size < 4f)
                {
                    return;
                }

                float ox = ((float)Bounds.Width - size) * 0.5f;
                float oy = ((float)Bounds.Height - size) * 0.5f;
                var rect = SKRect.Create(ox, oy, size, size);

                using SKPath path = MaskPathBuilder.BuildShapeKindPath(
                    shape,
                    fallbackMask,
                    rect,
                    cornerRadiusMm: shape == CollageSlotShapeKind.InheritMask && fallbackMask == MaskShapeKind.None ? 1.5 : 0.0);

                using var fillPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = fillColor,
                    IsAntialias = true,
                };
                using var strokePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = strokeColor,
                    StrokeWidth = 1.35f,
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true,
                };
                canvas.DrawPath(path, fillPaint);
                canvas.DrawPath(path, strokePaint);
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }
    }
}
