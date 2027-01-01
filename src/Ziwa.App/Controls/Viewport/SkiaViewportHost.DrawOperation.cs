using System.Collections.Immutable;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    private sealed partial class ViewportDrawOperation : ICustomDrawOperation
    {
        private readonly PageModel? _page;
        private readonly SceneRenderer? _renderer;
        private readonly ViewportTransform _viewport;
        private readonly SKColor _pasteboardColor;
        private readonly SKColor _accentColor;
        private readonly ImmutableArray<NodeId> _selectedIds;
        private readonly SlotId? _selectedSlotId;
        private readonly NodeId? _activeCropId;
        private readonly SlotId? _activeCropSlotId;
        private readonly NodeId? _hoveredNodeId;
        private readonly SlotId? _hoveredSlotId;
        private readonly TransformHandleKind _hoveredHandle;
        private readonly string? _dragHudText;
        private readonly ImmutableArray<SnapGuideLine> _snapGuides;
        private readonly RectMm? _marqueeMm;
        private readonly SlotId? _swapSourceSlotId;
        private readonly SlotId? _swapTargetSlotId;
        private readonly bool _isSlotCropActive;
        private readonly CanvasDropTarget? _externalDropTarget;
        private readonly CollageDividerSegment? _displayDivider;
        private readonly bool _isDraggingDivider;
        private readonly double? _dividerSnapGuideNorm;
        private readonly CollageGridFrameMm _dividerFrame;
        private readonly bool _isSlotCopyDrag;
        private readonly Ziwa.Application.Abstractions.IAssetRegistrar? _assetRegistrar;
        private readonly CollageSlotHandleKind _hoveredSlotHandle;
        private readonly DirectNodeHandleKind _hoveredDirectHandle;
        private readonly ImmutableArray<DistanceGuideSegment> _distanceGuides;

        public ViewportDrawOperation(
            Rect bounds,
            PageModel? page,
            SceneRenderer? renderer,
            ViewportTransform viewport,
            SKColor pasteboardColor,
            SKColor accentColor,
            ImmutableArray<NodeId> selectedIds,
            SlotId? selectedSlotId,
            NodeId? activeCropId,
            SlotId? activeCropSlotId,
            NodeId? hoveredNodeId,
            SlotId? hoveredSlotId,
            TransformHandleKind hoveredHandle,
            string? dragHudText,
            ImmutableArray<SnapGuideLine> snapGuides,
            RectMm? marqueeMm,
            SlotId? swapSourceSlotId,
            SlotId? swapTargetSlotId,
            bool isSlotCropActive,
            CanvasDropTarget? externalDropTarget,
            CollageDividerSegment? displayDivider = null,
            bool isDraggingDivider = false,
            double? dividerSnapGuideNorm = null,
            CollageGridFrameMm dividerFrame = default,
            bool isSlotCopyDrag = false,
            Ziwa.Application.Abstractions.IAssetRegistrar? assetRegistrar = null,
            CollageSlotHandleKind hoveredSlotHandle = CollageSlotHandleKind.None,
            DirectNodeHandleKind hoveredDirectHandle = DirectNodeHandleKind.None,
            ImmutableArray<DistanceGuideSegment> distanceGuides = default)
        {
            Bounds = bounds;
            _page = page;
            _renderer = renderer;
            _viewport = viewport;
            _pasteboardColor = pasteboardColor;
            _accentColor = accentColor;
            _selectedIds = selectedIds;
            _selectedSlotId = selectedSlotId;
            _activeCropId = activeCropId;
            _activeCropSlotId = activeCropSlotId;
            _hoveredNodeId = hoveredNodeId;
            _hoveredSlotId = hoveredSlotId;
            _hoveredHandle = hoveredHandle;
            _dragHudText = dragHudText;
            _snapGuides = snapGuides;
            _marqueeMm = marqueeMm;
            _swapSourceSlotId = swapSourceSlotId;
            _swapTargetSlotId = swapTargetSlotId;
            _isSlotCropActive = isSlotCropActive;
            _externalDropTarget = externalDropTarget;
            _displayDivider = displayDivider;
            _isDraggingDivider = isDraggingDivider;
            _dividerSnapGuideNorm = dividerSnapGuideNorm;
            _dividerFrame = dividerFrame;
            _isSlotCopyDrag = isSlotCopyDrag;
            _assetRegistrar = assetRegistrar;
            _hoveredSlotHandle = hoveredSlotHandle;
            _hoveredDirectHandle = hoveredDirectHandle;
            _distanceGuides = distanceGuides;
        }

        public Rect Bounds { get; }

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

            int rootSave = canvas.Save();
            try
            {
                var viewportRect = SKRect.Create(0f, 0f, (float)Bounds.Width, (float)Bounds.Height);
                canvas.ClipRect(viewportRect);

                using var pasteboardPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = _pasteboardColor,
                    IsAntialias = false,
                };
                canvas.DrawRect(viewportRect, pasteboardPaint);

                if (_page is null || _renderer is null)
                {
                    DrawPasteboardDotGrid(canvas, viewportRect, _pasteboardColor, _viewport);
                    return;
                }

                float scale = (float)_viewport.DipPerMm;
                float paperW = (float)_page.WidthMm * scale;
                float paperH = (float)_page.HeightMm * scale;
                var paperRectDip = SKRect.Create((float)_viewport.PanXDip, (float)_viewport.PanYDip, paperW, paperH);

                bool isDarkPasteboard = (_pasteboardColor.Red * 0.299f) + (_pasteboardColor.Green * 0.587f) + (_pasteboardColor.Blue * 0.114f) < 128f;
                bool paperCoversViewport = paperRectDip.Left <= viewportRect.Left &&
                                           paperRectDip.Top <= viewportRect.Top &&
                                           paperRectDip.Right >= viewportRect.Right &&
                                           paperRectDip.Bottom >= viewportRect.Bottom;

                if (!paperCoversViewport)
                {
                    DrawPasteboardDotGrid(canvas, viewportRect, _pasteboardColor, _viewport);
                    byte ambientAlpha = isDarkPasteboard ? (byte)92 : (byte)36;
                    byte contactAlpha = isDarkPasteboard ? (byte)118 : (byte)48;

                    using (var ambientPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(0, 0, 0, ambientAlpha),
                        MaskFilter = AmbientShadowMaskFilter,
                        IsAntialias = true,
                    })
                    {
                        var ambientRect = paperRectDip;
                        ambientRect.Offset(0f, 6f);
                        canvas.DrawRect(ambientRect, ambientPaint);
                    }

                    using (var contactPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(0, 0, 0, contactAlpha),
                        MaskFilter = ContactShadowMaskFilter,
                        IsAntialias = true,
                    })
                    {
                        var contactRect = paperRectDip;
                        contactRect.Offset(0f, 1.5f);
                        canvas.DrawRect(contactRect, contactPaint);
                    }
                }

                int pageSave = canvas.Save();
                try
                {
                    canvas.Translate((float)_viewport.PanXDip, (float)_viewport.PanYDip);
                    canvas.Scale(scale, scale);

                    double effectiveDpi = Math.Max(72.0, 96.0 * _viewport.Zoom * _viewport.DpiScale);
                    _renderer.RenderPage(
                        canvas,
                        _page,
                        new global::Ziwa.Rendering.RenderOptions(
                            Dpi: effectiveDpi,
                            QualityMode: RenderQualityMode.InteractivePreview,
                            IsPreScaledToMillimeters: true,
                            IncludeBleed: false));
                }
                finally
                {
                    canvas.RestoreToCount(pageSave);
                }

                using var framePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = isDarkPasteboard
                        ? new SKColor(255, 255, 255, 42)
                        : new SKColor(15, 23, 42, 46),
                    StrokeWidth = 1f,
                    IsAntialias = false,
                };
                canvas.DrawRect(paperRectDip, framePaint);

                DrawOverlays(canvas, scale);
            }
            finally
            {
                canvas.RestoreToCount(rootSave);
            }
        }

        private static readonly SKMaskFilter AmbientShadowMaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14f);
        private static readonly SKMaskFilter ContactShadowMaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3.5f);
        private static readonly SKBitmap DarkDotTile = BuildDotTile(new SKColor(255, 255, 255, 20));
        private static readonly SKBitmap LightDotTile = BuildDotTile(new SKColor(30, 41, 59, 24));

        private static SKBitmap BuildDotTile(SKColor dotColor)
        {
            const int tileSize = 20;
            var bmp = new SKBitmap(new SKImageInfo(tileSize, tileSize, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var tileCanvas = new SKCanvas(bmp);
            tileCanvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = dotColor,
                IsAntialias = true,
            };
            tileCanvas.DrawCircle(1.0f, 1.0f, 0.9f, paint);
            return bmp;
        }

        private static void DrawPasteboardDotGrid(SKCanvas canvas, SKRect viewportRect, SKColor pasteboardColor, ViewportTransform viewport)
        {
            const float step = 20f;
            bool isDark = (pasteboardColor.Red * 0.299f) + (pasteboardColor.Green * 0.587f) + (pasteboardColor.Blue * 0.114f) < 128f;
            SKBitmap tile = isDark ? DarkDotTile : LightDotTile;

            float offsetX = (float)(viewport.PanXDip % step);
            if (offsetX < 0f)
            {
                offsetX += step;
            }

            float offsetY = (float)(viewport.PanYDip % step);
            if (offsetY < 0f)
            {
                offsetY += step;
            }

            using SKShader shader = SKShader.CreateBitmap(
                tile,
                SKShaderTileMode.Repeat,
                SKShaderTileMode.Repeat,
                SKMatrix.CreateTranslation(offsetX - 1f, offsetY - 1f));
            using var dotPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Shader = shader,
                IsAntialias = false,
            };
            canvas.DrawRect(viewportRect, dotPaint);
        }
    }
}
