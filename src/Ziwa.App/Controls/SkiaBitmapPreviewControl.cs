using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Ziwa.App.Controls;

public sealed class SkiaBitmapPreviewControl : Control
{
    public static readonly StyledProperty<SKBitmap?> PreviewBitmapProperty =
        AvaloniaProperty.Register<SkiaBitmapPreviewControl, SKBitmap?>(nameof(PreviewBitmap));

    public static readonly StyledProperty<IBrush?> PasteboardBrushProperty =
        AvaloniaProperty.Register<SkiaBitmapPreviewControl, IBrush?>(nameof(PasteboardBrush));

    public static readonly StyledProperty<bool> IsThumbnailProperty =
        AvaloniaProperty.Register<SkiaBitmapPreviewControl, bool>(nameof(IsThumbnail));

    public bool IsThumbnail
    {
        get => GetValue(IsThumbnailProperty);
        set => SetValue(IsThumbnailProperty, value);
    }

    static SkiaBitmapPreviewControl()
    {
        AffectsRender<SkiaBitmapPreviewControl>(PreviewBitmapProperty, PasteboardBrushProperty, IsThumbnailProperty);
    }

    public SkiaBitmapPreviewControl()
    {
        ClipToBounds = true;
        FlowDirection = FlowDirection.LeftToRight;
    }

    public SKBitmap? PreviewBitmap
    {
        get => GetValue(PreviewBitmapProperty);
        set => SetValue(PreviewBitmapProperty, value);
    }

    public IBrush? PasteboardBrush
    {
        get => GetValue(PasteboardBrushProperty);
        set => SetValue(PasteboardBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        SKColor bg = SkiaBrushColor.Resolve(PasteboardBrush, new SKColor(22, 22, 24, 255));

        SKBitmap? bmp = PreviewBitmap;
        SKImage? snapshot = bmp is not null && bmp.Handle != IntPtr.Zero ? SKImage.FromBitmap(bmp) : null;
        context.Custom(new PreviewDrawOperation(new Rect(0, 0, Bounds.Width, Bounds.Height), snapshot, bg, IsThumbnail));
    }

    private sealed class PreviewDrawOperation(Rect bounds, SKImage? image, SKColor bgColor, bool thumbnail) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = bounds;
        public void Dispose() => image?.Dispose();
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
                var viewport = SKRect.Create(0f, 0f, (float)Bounds.Width, (float)Bounds.Height);
                using var bgPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = bgColor };
                canvas.DrawRect(viewport, bgPaint);

                if (image is null || image.Width <= 0 || image.Height <= 0)
                {
                    return;
                }

                if (thumbnail)
                {
                    var fit = FittedImageRect.Compute(Bounds.Width, Bounds.Height, image.Width, image.Height, paddingDip: 1);
                    using var thumbPaint = new SKPaint { FilterQuality = SKFilterQuality.Low };
                    canvas.DrawImage(image, fit, thumbPaint);
                    return;
                }

                SKRect dest = FittedImageRect.Compute(Bounds.Width, Bounds.Height, image.Width, image.Height);

                using (SKImageFilter? blur = SKImageFilter.CreateBlur(5f, 5f))
                using (var shadowPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = new SKColor(0, 0, 0, 44),
                    ImageFilter = blur,
                    IsAntialias = true,
                })
                {
                    var shadowRect = dest;
                    shadowRect.Offset(0f, 2f);
                    canvas.DrawRect(shadowRect, shadowPaint);
                }

                using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
                canvas.DrawImage(image, dest, paint);

                using var borderPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(148, 163, 184, 72),
                    StrokeWidth = 1f,
                    IsAntialias = false,
                };
                canvas.DrawRect(dest, borderPaint);
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }
    }
}
