using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Ziwa.Domain.Scanner;

namespace Ziwa.App.Controls;

public sealed partial class ScannerQuadCanvasControl
{
    private sealed class QuadDrawOperation : ICustomDrawOperation
    {
        private readonly SKRect _destRect;
        private readonly SKImage? _sourceImage;
        private readonly int _fullImageWidthPx;
        private readonly int _fullImageHeightPx;
        private readonly IReadOnlyList<DetectedDocumentRegion> _regions;
        private readonly int _selectedIndex;
        private readonly int _draggedCornerIndex;
        private readonly bool _showLoupe;
        private readonly Point _loupeCursorDip;
        private readonly SKColor _pasteboard;
        private readonly SKColor _accent;
        private readonly SKColor _secondary;

        public QuadDrawOperation(
            Rect bounds,
            SKRect destRect,
            SKImage? sourceImage,
            int fullImageWidthPx,
            int fullImageHeightPx,
            IReadOnlyList<DetectedDocumentRegion> regions,
            int selectedIndex,
            int draggedCornerIndex,
            bool showLoupe,
            Point loupeCursorDip,
            SKColor pasteboard,
            SKColor accent,
            SKColor secondary)
        {
            Bounds = bounds;
            _destRect = destRect;
            _sourceImage = sourceImage;
            _fullImageWidthPx = fullImageWidthPx;
            _fullImageHeightPx = fullImageHeightPx;
            _regions = regions;
            _selectedIndex = selectedIndex;
            _draggedCornerIndex = draggedCornerIndex;
            _showLoupe = showLoupe;
            _loupeCursorDip = loupeCursorDip;
            _pasteboard = pasteboard;
            _accent = accent;
            _secondary = secondary;
        }

        public Rect Bounds { get; }
        public void Dispose() => _sourceImage?.Dispose();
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
                using var bgPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = _pasteboard };
                canvas.DrawRect(viewport, bgPaint);

                if (_sourceImage is null || _destRect.IsEmpty)
                {
                    return;
                }

                using var imgPaint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.Medium };
                canvas.DrawImage(_sourceImage, _destRect, imgPaint);

                for (int r = 0; r < _regions.Count; r++)
                {
                    bool isSelected = r == _selectedIndex;
                    SKColor strokeColor = isSelected ? _accent : _secondary;
                    DocumentQuadPx q = _regions[r].Quad;

                    int fullW = _fullImageWidthPx > 0 ? _fullImageWidthPx : _sourceImage.Width;
                    int fullH = _fullImageHeightPx > 0 ? _fullImageHeightPx : _sourceImage.Height;
                    SKPoint[] pts = new SKPoint[4];
                    for (int c = 0; c < 4; c++)
                    {
                        Point d = ImageToDip(q.GetCorner(c), _destRect, fullW, fullH);
                        pts[c] = new SKPoint((float)d.X, (float)d.Y);
                    }

                    using var path = new SKPath();
                    path.MoveTo(pts[0]);
                    path.LineTo(pts[1]);
                    path.LineTo(pts[2]);
                    path.LineTo(pts[3]);
                    path.Close();

                    using var fillPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(strokeColor.Red, strokeColor.Green, strokeColor.Blue, (byte)(isSelected ? 40 : 20)),
                    };
                    canvas.DrawPath(path, fillPaint);

                    using var strokePaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = strokeColor,
                        StrokeWidth = isSelected ? 2.4f : 1.5f,
                        IsAntialias = true,
                    };
                    canvas.DrawPath(path, strokePaint);

                    if (isSelected)
                    {
                        using var handleFill = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = true };
                        using var handleRing = new SKPaint { Style = SKPaintStyle.Stroke, Color = _accent, StrokeWidth = 2.4f, IsAntialias = true };
                        for (int c = 0; c < 4; c++)
                        {
                            float radius = c == _draggedCornerIndex ? 8.5f : 6.5f;
                            canvas.DrawCircle(pts[c], radius, handleFill);
                            canvas.DrawCircle(pts[c], radius, handleRing);
                        }
                    }
                }

                if (_showLoupe &&
                    _draggedCornerIndex is >= 0 and <= 3 &&
                    _selectedIndex >= 0 &&
                    _selectedIndex < _regions.Count)
                {
                    DrawMagnifierLoupe(canvas, _regions[_selectedIndex].Quad);
                }
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }

        private void DrawMagnifierLoupe(SKCanvas canvas, DocumentQuadPx quad)
        {
            if (_sourceImage is null) { return; }

            const float loupeRadius = 58f;
            const float zoomFactor = 3.5f;
            float cx = Math.Clamp((float)_loupeCursorDip.X, loupeRadius + 8f, Math.Max(loupeRadius + 8f, (float)Bounds.Width - loupeRadius - 8f));
            float cy = _loupeCursorDip.Y < 140.0
                ? Math.Min((float)Bounds.Height - loupeRadius - 8f, (float)_loupeCursorDip.Y + 82f)
                : Math.Max(loupeRadius + 8f, (float)_loupeCursorDip.Y - 82f);

            PointPx corner = quad.GetCorner(_draggedCornerIndex);
            PointPx prevCorner = quad.GetCorner((_draggedCornerIndex + 3) % 4);
            PointPx nextCorner = quad.GetCorner((_draggedCornerIndex + 1) % 4);

            float fullW = _fullImageWidthPx > 0 ? _fullImageWidthPx : _sourceImage.Width;
            float fullH = _fullImageHeightPx > 0 ? _fullImageHeightPx : _sourceImage.Height;
            float scaleX = _sourceImage.Width / fullW;
            float scaleY = _sourceImage.Height / fullH;

            float previewCornerX = (float)corner.X * scaleX;
            float previewCornerY = (float)corner.Y * scaleY;
            float previewPrevX = (float)prevCorner.X * scaleX;
            float previewPrevY = (float)prevCorner.Y * scaleY;
            float previewNextX = (float)nextCorner.X * scaleX;
            float previewNextY = (float)nextCorner.Y * scaleY;

            float imgPerDip = Math.Max(_sourceImage.Width / Math.Max(1f, _destRect.Width), _sourceImage.Height / Math.Max(1f, _destRect.Height));
            float sampleHalfSpanPx = (loupeRadius * imgPerDip) / zoomFactor;

            var srcRect = SKRect.Create(previewCornerX - sampleHalfSpanPx, previewCornerY - sampleHalfSpanPx, sampleHalfSpanPx * 2f, sampleHalfSpanPx * 2f);
            var dstRect = SKRect.Create(cx - loupeRadius, cy - loupeRadius, loupeRadius * 2f, loupeRadius * 2f);

            int save = canvas.Save();
            try
            {
                using var clipPath = new SKPath();
                clipPath.AddCircle(cx, cy, loupeRadius);
                canvas.ClipPath(clipPath, SKClipOperation.Intersect, antialias: true);

                using var bgPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = _pasteboard };
                canvas.DrawRect(dstRect, bgPaint);

                using var imgPaint = new SKPaint { IsAntialias = false, FilterQuality = SKFilterQuality.Low };
                canvas.DrawImage(_sourceImage, srcRect, dstRect, imgPaint);

                float pxToLoupeScale = loupeRadius / Math.Max(0.01f, sampleHalfSpanPx);
                var prevPt = new SKPoint(cx + ((previewPrevX - previewCornerX) * pxToLoupeScale), cy + ((previewPrevY - previewCornerY) * pxToLoupeScale));
                var nextPt = new SKPoint(cx + ((previewNextX - previewCornerX) * pxToLoupeScale), cy + ((previewNextY - previewCornerY) * pxToLoupeScale));

                using var edgePaint = new SKPaint { Style = SKPaintStyle.Stroke, Color = _accent, StrokeWidth = 2.0f, IsAntialias = true };
                canvas.DrawLine(prevPt, new SKPoint(cx, cy), edgePaint);
                canvas.DrawLine(new SKPoint(cx, cy), nextPt, edgePaint);

                using var crossPaint = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.White, StrokeWidth = 1.4f };
                canvas.DrawLine(cx - 12f, cy, cx + 12f, cy, crossPaint);
                canvas.DrawLine(cx, cy - 12f, cx, cy + 12f, crossPaint);
            }
            finally
            {
                canvas.RestoreToCount(save);
            }

            using var outerRing = new SKPaint { Style = SKPaintStyle.Stroke, Color = _accent, StrokeWidth = 3.0f, IsAntialias = true };
            canvas.DrawCircle(cx, cy, loupeRadius, outerRing);
        }
    }
}
