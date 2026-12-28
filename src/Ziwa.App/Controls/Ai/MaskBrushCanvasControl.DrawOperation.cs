using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Ziwa.Domain.Ai;
using Ziwa.Rendering.Ai;

namespace Ziwa.App.Controls;

public sealed partial class MaskBrushCanvasControl
{
    private sealed class MaskDrawOperation : ICustomDrawOperation
    {
        private readonly SKRect _destRect;
        private readonly SKImage? _originalImage;
        private readonly SKImage? _cutoutImage;
        private readonly MaskPreviewMode _previewMode;
        private readonly float _splitRatio;
        private readonly SKColor _pasteboardColor;
        private readonly SKColor _accentColor;
        private readonly Point? _cursorDip;
        private readonly float _brushRadiusDip;

        public MaskDrawOperation(
            Rect bounds,
            SKRect destRect,
            SKImage? originalImage,
            SKImage? cutoutImage,
            MaskPreviewMode previewMode,
            float splitRatio,
            SKColor pasteboardColor,
            SKColor accentColor,
            Point? cursorDip,
            float brushRadiusDip)
        {
            Bounds = bounds;
            _destRect = destRect;
            _originalImage = originalImage;
            _cutoutImage = cutoutImage;
            _previewMode = previewMode;
            _splitRatio = splitRatio;
            _pasteboardColor = pasteboardColor;
            _accentColor = accentColor;
            _cursorDip = cursorDip;
            _brushRadiusDip = brushRadiusDip;
        }

        public Rect Bounds { get; }
        public void Dispose()
        {
            _originalImage?.Dispose();
            _cutoutImage?.Dispose();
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
                var viewport = SKRect.Create(0f, 0f, (float)Bounds.Width, (float)Bounds.Height);
                using var bgPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = _pasteboardColor };
                canvas.DrawRect(viewport, bgPaint);

                if (_originalImage is not null && _cutoutImage is not null && !_destRect.IsEmpty)
                {
                    AlphaMaskCompositor.RenderPreview(
                        canvas,
                        _destRect,
                        _originalImage,
                        _cutoutImage,
                        _previewMode,
                        _splitRatio);
                }

                if (_cursorDip is { } c && _brushRadiusDip > 1f)
                {
                    using var ringPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = _accentColor,
                        StrokeWidth = 1.5f,
                        IsAntialias = true,
                    };
                    canvas.DrawCircle((float)c.X, (float)c.Y, _brushRadiusDip, ringPaint);
                }
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }
    }
}
