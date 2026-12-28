using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;
using Ziwa.Rendering.Geometry;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering;

public enum RenderQualityMode
{
    InteractivePreview,
    PrintFullResolution,
}

public readonly record struct MeasuredTextMetrics(
    double TightWidthMm,
    double TightHeightMm,
    bool HasOverflow,
    ImmutableArray<string> VisualLines);

public sealed record RenderOptions(
    double Dpi = 96.0,
    RenderQualityMode QualityMode = RenderQualityMode.InteractivePreview,
    bool IsPreScaledToMillimeters = false,
    bool IncludeBleed = false);

public sealed class SceneRenderer : IDisposable
{
    private sealed record CachedStickerPicture(SKPicture? Picture);

    private readonly IRenderAssetProvider _assetProvider;
    private readonly HarfBuzzArabicShaper _shaper;
    private readonly TextOnCurveRenderer _curveRenderer;
    private readonly FontRegistry? _ownedFontRegistry;
    private readonly ConditionalWeakTable<TextNode, StraightTextLayout> _textLayouts = new();
    private readonly ConditionalWeakTable<StickerNode, CachedStickerPicture> _stickerPictures = new();
    private readonly FilteredPreviewCache _filteredPreviewCache = new();

    public SceneRenderer(
        IRenderAssetProvider assetProvider,
        HarfBuzzArabicShaper shaper,
        TextOnCurveRenderer curveRenderer)
    {
        _assetProvider = assetProvider;
        _shaper = shaper;
        _curveRenderer = curveRenderer;
    }

    private SceneRenderer(
        IRenderAssetProvider assetProvider,
        HarfBuzzArabicShaper shaper,
        FontRegistry ownedFontRegistry)
        : this(assetProvider, shaper, new TextOnCurveRenderer(ownedFontRegistry, shaper))
    {
        _ownedFontRegistry = ownedFontRegistry;
    }

    public SceneRenderer(IRenderAssetProvider assetProvider, HarfBuzzArabicShaper shaper)
        : this(assetProvider, shaper, new FontRegistry())
    {
    }

    public AssetImageLease AcquirePreviewImage(AssetId assetId) =>
        _assetProvider.AcquireImage(assetId, RenderQualityMode.InteractivePreview);

    public void RenderPage(SKCanvas canvas, PageModel page, RenderOptions options)
    {
        int rootSave = canvas.Save();
        try
        {
            if (!options.IsPreScaledToMillimeters)
            {
                float pxPerMm = (float)DomainMath.PixelsPerMm(options.Dpi);
                canvas.Scale(pxPerMm, pxPerMm);
            }

            double bleed = options.IncludeBleed ? page.BleedMm : 0.0;
            if (bleed > 0.0)
            {
                canvas.Translate((float)bleed, (float)bleed);
            }

            var pageClipRect = SKRect.Create(
                (float)-bleed,
                (float)-bleed,
                (float)(page.WidthMm + (bleed * 2.0)),
                (float)(page.HeightMm + (bleed * 2.0)));
            canvas.ClipRect(pageClipRect);

            DrawBackground(canvas, page.Background, pageClipRect);

            if (page.CollageLayout is { Slots.IsDefaultOrEmpty: false } collage)
            {
                foreach (CollageSlot slot in collage.Slots)
                {
                    if (!canvas.QuickReject(ComputeSlotCullRect(slot)))
                    {
                        DrawCollageSlot(canvas, slot, options.QualityMode, options.Dpi);
                    }
                }

                if (collage.Spec.ShowPrintCutGuides && collage.Slots.Length > 1)
                {
                    DrawCollagePrintCutGuides(canvas, collage.Slots);
                }
            }

            if (!page.Nodes.IsDefault)
            {
                foreach (SceneNode node in page.Nodes)
                {
                    if (!node.IsVisible || node.Opacity <= 0.0)
                    {
                        continue;
                    }

                    if (TryComputeNodeCullRect(node, out SKRect nodeCullRect) && canvas.QuickReject(nodeCullRect))
                    {
                        continue;
                    }

                    RenderNode(canvas, node, options.QualityMode, options.Dpi);
                }
            }
        }
        finally
        {
            canvas.RestoreToCount(rootSave);
        }
    }

    private void RenderNode(SKCanvas canvas, SceneNode node, RenderQualityMode qualityMode, double dpi)
    {
        int nodeSave = canvas.Save();
        try
        {
            if (node.Opacity < 0.999)
            {
                byte alpha = (byte)Math.Clamp((int)Math.Round(node.Opacity * 255.0), 0, 255);
                using var layerPaint = new SKPaint { Color = new SKColor(255, 255, 255, alpha) };
                canvas.SaveLayer(layerPaint);
            }

            if (Math.Abs(node.RotationDeg) > 0.0001)
            {
                canvas.RotateDegrees(
                    (float)node.RotationDeg,
                    (float)node.BoundsMm.CenterX,
                    (float)node.BoundsMm.CenterY);
            }

            switch (node)
            {
                case ShapeNode shape:
                    DrawShapeNode(canvas, shape, qualityMode, dpi);
                    break;
                case ImageNode image:
                    DrawImageNode(canvas, image, qualityMode, dpi);
                    break;
                case TextNode text:
                    DrawTextNode(canvas, text);
                    break;
                case SvgNode svg:
                    DrawSvgPicture(canvas, _assetProvider.AcquireSvgPicture(svg.SvgAssetId), svg.BoundsMm, svg.TintColor, svg.Shadow);
                    break;
                case StickerNode sticker:
                    SKPicture? stickerPicture = _stickerPictures.GetValue(sticker, BuildStickerPicture).Picture;
                    DrawSvgPicture(canvas, stickerPicture, sticker.BoundsMm, sticker.SvgTintColor, sticker.Shadow);
                    break;
                case GroupNode group:
                    if (!group.Children.IsDefault)
                    {
                        foreach (SceneNode child in group.Children)
                        {
                            if (child.IsVisible && child.Opacity > 0.0)
                            {
                                RenderNode(canvas, child, qualityMode, dpi);
                            }
                        }
                    }

                    break;
            }
        }
        finally
        {
            canvas.RestoreToCount(nodeSave);
        }
    }

    private void DrawCollageSlot(SKCanvas canvas, CollageSlot slot, RenderQualityMode qualityMode, double dpi)
    {
        bool hasAsset = slot.AssignedAssetId is { IsEmpty: false };
        bool hasBackground = slot.BackgroundColor is { A: > 0 };
        StrokeSpec? border = VisibleStroke(slot.Border);
        if (!hasAsset && !hasBackground && border is null)
        {
            return;
        }

        SKRect destRect = ToSkRect(slot.BoundsMm);
        using SKPath maskPath = MaskPathBuilder.BuildMaskPath(slot.Mask, destRect, slot.CornerRadiusMm);

        if (slot.Shadow is { Color.A: > 0 } shadow)
        {
            DrawOuterDropShadow(canvas, maskPath, shadow);
        }

        if (slot.BackgroundColor is { A: > 0 } bgColor)
        {
            using var bgPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = ToSkColor(bgColor),
                IsAntialias = true,
            };
            canvas.DrawPath(maskPath, bgPaint);
        }

        if (slot.AssignedAssetId is { IsEmpty: false } assetId && slot.EffectiveOpacity > 0.001)
        {
            using AssetImageLease lease = _assetProvider.AcquireImage(assetId, qualityMode);
            if (lease.Image is not null)
            {
                bool swapsSlotAxes = slot.QuarterTurns is 1 or 3;
                double logicalSlotW = swapsSlotAxes ? slot.BoundsMm.Height : slot.BoundsMm.Width;
                double logicalSlotH = swapsSlotAxes ? slot.BoundsMm.Width : slot.BoundsMm.Height;

                bool useContain = slot.FitMode == CollageFitMode.Contain && slot.EffectiveCrop.Zoom <= 1.0001;
                SKRect srcRect = useContain
                    ? SKRect.Create(0f, 0f, lease.Image.Width, lease.Image.Height)
                    : CropViewportMath.ComputeCoverSourceRect(
                        lease.Image.Width,
                        lease.Image.Height,
                        logicalSlotW,
                        logicalSlotH,
                        slot.EffectiveCrop);

                double fineRotationDeg = double.IsFinite(slot.RotationDeg) ? slot.RotationDeg : 0.0;
                double coverExpand = 1.0;
                if (!useContain && Math.Abs(fineRotationDeg) > 0.0001)
                {
                    double rad = fineRotationDeg * Math.PI / 180.0;
                    coverExpand = Math.Abs(Math.Cos(rad)) + Math.Abs(Math.Sin(rad));
                }

                double drawW = logicalSlotW * coverExpand;
                double drawH = logicalSlotH * coverExpand;
                SKRect drawRect = useContain
                    ? CropViewportMath.ComputeContainDestRect(lease.Image.Width, lease.Image.Height, logicalSlotW, logicalSlotH)
                    : SKRect.Create(
                        -(float)(drawW * 0.5),
                        -(float)(drawH * 0.5),
                        (float)drawW,
                        (float)drawH);

                using ImageFilterPipeline filtered = ImageFilterPipeline.Prepare(
                    lease.Image,
                    srcRect,
                    drawRect.Width,
                    drawRect.Height,
                    dpi,
                    slot.EffectiveFilters,
                    qualityMode,
                    _filteredPreviewCache);

                int clipSave = canvas.Save();
                try
                {
                    canvas.ClipPath(maskPath, SKClipOperation.Intersect, antialias: true);

                    float cx = destRect.MidX;
                    float cy = destRect.MidY;
                    canvas.Translate(cx, cy);
                    if (slot.FlipHorizontal || slot.FlipVertical)
                    {
                        canvas.Scale(slot.FlipHorizontal ? -1f : 1f, slot.FlipVertical ? -1f : 1f);
                    }

                    if (slot.QuarterTurns != 0)
                    {
                        canvas.RotateDegrees(slot.QuarterTurns * 90f);
                    }

                    if (Math.Abs(fineRotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)fineRotationDeg);
                    }

                    byte imageAlpha = (byte)Math.Clamp((int)Math.Round(slot.EffectiveOpacity * 255.0), 0, 255);
                    using var paint = new SKPaint
                    {
                        IsAntialias = filtered.FilterQuality != SKFilterQuality.None,
                        FilterQuality = filtered.FilterQuality,
                        ColorFilter = filtered.ColorFilter,
                        ImageFilter = filtered.ImageFilter,
                        Color = new SKColor(255, 255, 255, imageAlpha),
                    };
                    canvas.DrawImage(filtered.Image, filtered.SourceRect, drawRect, paint);
                }
                finally
                {
                    canvas.RestoreToCount(clipSave);
                }
            }
        }

        if (border is not null)
        {
            using var borderPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = ToSkColor(border.Color),
                StrokeWidth = (float)border.WidthMm,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
            };
            canvas.DrawPath(maskPath, borderPaint);
        }
    }

    private static void DrawCollagePrintCutGuides(SKCanvas canvas, ImmutableArray<CollageSlot> slots)
    {
        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            Color = new SKColor(120, 132, 148, 190),
            StrokeWidth = 0.14f,
            IsAntialias = false,
        };

        foreach (CollageSlot slot in slots)
        {
            RectMm b = slot.BoundsMm;
            float l = (float)b.X;
            float t = (float)b.Y;
            float r = (float)b.Right;
            float bm = (float)b.Bottom;
            float tick = (float)Math.Clamp(Math.Min(b.Width, b.Height) * 0.12, 1.2, 3.2);

            canvas.DrawLine(l, t + tick, l, t, paint);
            canvas.DrawLine(l, t, l + tick, t, paint);
            canvas.DrawLine(r - tick, t, r, t, paint);
            canvas.DrawLine(r, t, r, t + tick, paint);
            canvas.DrawLine(l, bm - tick, l, bm, paint);
            canvas.DrawLine(l, bm, l + tick, bm, paint);
            canvas.DrawLine(r - tick, bm, r, bm, paint);
            canvas.DrawLine(r, bm, r, bm - tick, paint);
        }
    }

    private static void DrawBackground(SKCanvas canvas, BackgroundSpec background, SKRect rect)
    {
        switch (background)
        {
            case TransparentBackground:
                break;

            case SolidBackground solid:
                {
                    using var paint = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = ToSkColor(solid.Color),
                        IsAntialias = false,
                    };
                    canvas.DrawRect(rect, paint);
                    break;
                }

            case LinearGradientBackground linear:
                {
                    using SKShader shader = CreateLinearGradientShader(rect, linear.StartColor, linear.EndColor, linear.AngleDeg);
                    using var paint = new SKPaint { Style = SKPaintStyle.Fill, Shader = shader };
                    canvas.DrawRect(rect, paint);
                    break;
                }

            case RadialGradientBackground radial:
                {
                    float radius = Math.Max(rect.Width, rect.Height) * 0.5f;
                    using var shader = SKShader.CreateRadialGradient(
                        new SKPoint(rect.MidX, rect.MidY),
                        Math.Max(1f, radius),
                        [ToSkColor(radial.CenterColor), ToSkColor(radial.EdgeColor)],
                        SKShaderTileMode.Clamp);
                    using var paint = new SKPaint { Style = SKPaintStyle.Fill, Shader = shader };
                    canvas.DrawRect(rect, paint);
                    break;
                }
        }
    }

    private void DrawShapeNode(SKCanvas canvas, ShapeNode shape, RenderQualityMode qualityMode, double dpi)
    {
        SKRect rect = ToSkRect(shape.BoundsMm);
        using SKPath path = MaskPathBuilder.BuildShapePath(shape);
        bool isOpenStrokeShape = shape.Kind is ShapeKind.Line or ShapeKind.Arc;

        if (!isOpenStrokeShape && shape.Shadow is { Color.A: > 0 } shadow)
        {
            DrawOuterDropShadow(canvas, path, shadow);
        }

        if (!isOpenStrokeShape)
        {
            switch (shape.Fill)
            {
                case SolidShapeFill solid when solid.Color.A > 0:
                    {
                        using var fillPaint = new SKPaint
                        {
                            Style = SKPaintStyle.Fill,
                            Color = ToSkColor(solid.Color),
                            IsAntialias = true,
                        };
                        canvas.DrawPath(path, fillPaint);
                        break;
                    }

                case LinearGradientShapeFill linear:
                    {
                        using SKShader shader = CreateLinearGradientShader(rect, linear.StartColor, linear.EndColor, linear.AngleDeg);
                        using var fillPaint = new SKPaint
                        {
                            Style = SKPaintStyle.Fill,
                            Shader = shader,
                            IsAntialias = true,
                        };
                        canvas.DrawPath(path, fillPaint);
                        break;
                    }

                case ImageShapeFill imgFill:
                    {
                        using AssetImageLease lease = _assetProvider.AcquireImage(imgFill.CurrentAssetId, qualityMode);
                        if (lease.Image is not null)
                        {
                            SKRect srcRect = CropViewportMath.ComputeCoverSourceRect(
                                lease.Image.Width,
                                lease.Image.Height,
                                shape.BoundsMm.Width,
                                shape.BoundsMm.Height,
                                imgFill.Crop);

                            using ImageFilterPipeline filtered = ImageFilterPipeline.Prepare(
                                lease.Image,
                                srcRect,
                                shape.BoundsMm.Width,
                                shape.BoundsMm.Height,
                                dpi,
                                imgFill.EffectiveFilters,
                                qualityMode,
                                _filteredPreviewCache);

                            DrawClippedImage(canvas, path, rect, filtered, imgFill.FlipHorizontal, imgFill.FlipVertical);
                        }

                        break;
                    }
            }
        }

        if (VisibleStroke(shape.Stroke) is { } stroke)
        {
            using var strokePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = ToSkColor(stroke.Color),
                StrokeWidth = (float)stroke.WidthMm,
                StrokeCap = isOpenStrokeShape ? SKStrokeCap.Round : SKStrokeCap.Butt,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
            };
            canvas.DrawPath(path, strokePaint);
        }
    }

    private void DrawImageNode(SKCanvas canvas, ImageNode imageNode, RenderQualityMode qualityMode, double dpi)
    {
        SKRect destRect = ToSkRect(imageNode.BoundsMm);

        // Sacred pipeline order:
        // 1) Pixel & Color filters -> 2) Geometric mask clip + CropViewportMath ->
        // 3) Border stroke -> 4) Single unclipped outer DropShadow
        using SKPath maskPath = MaskPathBuilder.BuildMaskPath(imageNode.Mask, destRect, imageNode.CornerRadiusMm);

        using AssetImageLease lease = _assetProvider.AcquireImage(imageNode.CurrentAssetId, qualityMode);
        if (lease.Image is not null)
        {
            SKRect srcRect = CropViewportMath.ComputeCoverSourceRect(
                lease.Image.Width,
                lease.Image.Height,
                imageNode.BoundsMm.Width,
                imageNode.BoundsMm.Height,
                imageNode.Crop);

            using ImageFilterPipeline filtered = ImageFilterPipeline.Prepare(
                lease.Image,
                srcRect,
                imageNode.BoundsMm.Width,
                imageNode.BoundsMm.Height,
                dpi,
                imageNode.EffectiveFilters,
                qualityMode,
                _filteredPreviewCache);

            DrawClippedImage(canvas, maskPath, destRect, filtered, imageNode.FlipHorizontal, imageNode.FlipVertical);
        }

        if (VisibleStroke(imageNode.Border) is { } border)
        {
            using var borderPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = ToSkColor(border.Color),
                StrokeWidth = (float)border.WidthMm,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
            };
            canvas.DrawPath(maskPath, borderPaint);
        }

        if (imageNode.Shadow is { Color.A: > 0 } shadow)
        {
            DrawOuterDropShadow(canvas, maskPath, shadow);
        }
    }

    private static void DrawClippedImage(
        SKCanvas canvas,
        SKPath clipPath,
        SKRect destRect,
        ImageFilterPipeline filtered,
        bool flipHorizontal,
        bool flipVertical)
    {
        int clipSave = canvas.Save();
        try
        {
            canvas.ClipPath(clipPath, SKClipOperation.Intersect, antialias: true);
            SKRect drawRect = destRect;
            if (flipHorizontal || flipVertical)
            {
                canvas.Translate(destRect.MidX, destRect.MidY);
                canvas.Scale(flipHorizontal ? -1f : 1f, flipVertical ? -1f : 1f);
                drawRect = SKRect.Create(
                    -(destRect.Width * 0.5f),
                    -(destRect.Height * 0.5f),
                    destRect.Width,
                    destRect.Height);
            }

            using var imagePaint = new SKPaint
            {
                IsAntialias = filtered.FilterQuality != SKFilterQuality.None,
                FilterQuality = filtered.FilterQuality,
                ColorFilter = filtered.ColorFilter,
                ImageFilter = filtered.ImageFilter,
            };
            canvas.DrawImage(filtered.Image, filtered.SourceRect, drawRect, imagePaint);
        }
        finally
        {
            canvas.RestoreToCount(clipSave);
        }
    }

    private static void DrawSvgPicture(
        SKCanvas canvas,
        SKPicture? picture,
        RectMm boundsMm,
        ColorRgba? tintColor,
        ShadowSpec? shadow)
    {
        if (picture is null)
        {
            return;
        }

        SKRect cull = picture.CullRect;
        if (cull.Width <= 0f || cull.Height <= 0f)
        {
            return;
        }

        SKRect dest = ToSkRect(boundsMm);
        if (shadow is { Color.A: > 0 } s)
        {
            DrawSvgDropShadow(canvas, picture, cull, dest, s);
        }

        int save = canvas.Save();
        try
        {
            if (tintColor is ColorRgba tint)
            {
                using SKColorFilter tintFilter = SKColorFilter.CreateBlendMode(ToSkColor(tint), SKBlendMode.SrcIn);
                using var layerPaint = new SKPaint { ColorFilter = tintFilter };
                canvas.SaveLayer(dest, layerPaint);
            }

            float scaleX = dest.Width / cull.Width;
            float scaleY = dest.Height / cull.Height;
            canvas.Translate(dest.Left, dest.Top);
            canvas.Scale(scaleX, scaleY);
            canvas.Translate(-cull.Left, -cull.Top);
            canvas.DrawPicture(picture);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    private static void DrawSvgDropShadow(
        SKCanvas canvas,
        SKPicture picture,
        SKRect cull,
        SKRect dest,
        ShadowSpec shadow)
    {
        float sigma = (float)Math.Max(0.0, shadow.BlurRadiusMm * 0.5);
        using SKImageFilter? blur = sigma > 0.001f ? SKImageFilter.CreateBlur(sigma, sigma) : null;
        using SKColorFilter tint = SKColorFilter.CreateBlendMode(ToSkColor(shadow.Color), SKBlendMode.SrcIn);
        using var shadowPaint = new SKPaint
        {
            ColorFilter = tint,
            ImageFilter = blur,
            IsAntialias = true,
        };

        int save = canvas.Save();
        try
        {
            canvas.Translate((float)shadow.OffsetXMm, (float)shadow.OffsetYMm);
            canvas.SaveLayer(shadowPaint);
            try
            {
                canvas.Translate(dest.Left, dest.Top);
                canvas.Scale(dest.Width / cull.Width, dest.Height / cull.Height);
                canvas.Translate(-cull.Left, -cull.Top);
                canvas.DrawPicture(picture);
            }
            finally
            {
                canvas.Restore();
            }
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    /// <summary>Whether the shaped text (not its decorations) exceeds an active straight text frame.</summary>
    public bool HasTextOverflow(TextNode node) =>
        node.WrapToFrame && !HasActiveCurve(node) && !string.IsNullOrEmpty(node.Text) &&
        GetStraightLayout(node).HasOverflow;

    /// <summary>Measures shaped bounds, overflow status, and wrapped visual lines for straight text nodes.</summary>
    public MeasuredTextMetrics MeasureTextMetrics(TextNode node)
    {
        double fallbackLineHeight = Math.Max(1.0, DomainMath.PtToMm(node.FontSizePt) * node.LineHeight);
        if (string.IsNullOrEmpty(node.Text))
        {
            return new MeasuredTextMetrics(0.0, fallbackLineHeight, false, []);
        }

        StraightTextLayout layout = GetStraightLayout(node);
        ImmutableArray<string> visualLines = layout.Lines.Select(static l => l.Text).ToImmutableArray();
        return new MeasuredTextMetrics(
            layout.WidthMm,
            layout.HeightMm,
            node.WrapToFrame && !HasActiveCurve(node) && layout.HasOverflow,
            visualLines);
    }

    private static bool HasActiveCurve(TextNode node) => node.Curve is { Kind: not TextCurveKind.None };

    private StraightTextLayout GetStraightLayout(TextNode node) =>
        _textLayouts.GetValue(node, CreateStraightLayout);

    private StraightTextLayout CreateStraightLayout(TextNode node) => StraightTextLayout.Create(node, _shaper);

    private CachedStickerPicture BuildStickerPicture(StickerNode sticker)
    {
        string svgXml = ParametricStickerCatalog.BuildSvgXml(sticker);
        return new CachedStickerPicture(_assetProvider.GetOrBuildSvgPicture(svgXml));
    }

    public void Dispose()
    {
        _filteredPreviewCache.Dispose();
        _ownedFontRegistry?.Dispose();
    }

    private void DrawTextNode(SKCanvas canvas, TextNode textNode)
    {
        if (string.IsNullOrWhiteSpace(textNode.Text))
        {
            return;
        }

        using var textPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = ToSkColor(textNode.Color),
            IsAntialias = true,
        };

        if (HasActiveCurve(textNode))
        {
            _curveRenderer.DrawCurvedText(canvas, textNode, textPaint);
            return;
        }

        StraightTextLayout layout = GetStraightLayout(textNode);
        if (textNode.WrapToFrame)
        {
            // RenderNode saves/restores the already rotated canvas. Clip *before* all effects.
            canvas.ClipRect(ToSkRect(textNode.BoundsMm), SKClipOperation.Intersect, antialias: true);
        }

        var lineBlobs = new List<SKTextBlob>(layout.Lines.Length);
        var decorationRects = (textNode.IsUnderline || textNode.IsStrikethrough) ? new List<SKRect>(layout.Lines.Length * 2) : null;
        try
        {
            float decThickness = Math.Max(0.18f, (float)layout.FontSizeMm * 0.065f);
            float underlineOffset = (float)layout.FontSizeMm * 0.14f;
            float strikeOffset = -(float)layout.FontSizeMm * 0.28f;

            foreach (StraightTextLayout.Line line in layout.Lines)
            {
                SKTextBlob? blob = _shaper.BuildTextBlob(line.Shape, textNode.FontFamily, textNode.FontWeight,
                    layout.FontSizeMm, line.OriginXMm, line.BaselineYMm, textNode.IsItalic);
                if (blob is not null)
                {
                    lineBlobs.Add(blob);
                }

                if (decorationRects is not null && line.Shape.TotalAdvanceMm > 0.01f)
                {
                    if (textNode.IsUnderline)
                    {
                        decorationRects.Add(SKRect.Create(
                            line.OriginXMm,
                            line.BaselineYMm + underlineOffset - (decThickness * 0.5f),
                            line.Shape.TotalAdvanceMm,
                            decThickness));
                    }

                    if (textNode.IsStrikethrough)
                    {
                        decorationRects.Add(SKRect.Create(
                            line.OriginXMm,
                            line.BaselineYMm + strikeOffset - (decThickness * 0.5f),
                            line.Shape.TotalAdvanceMm,
                            decThickness));
                    }
                }
            }

            TextEffectSpec effects = textNode.EffectiveEffects;

            if (effects.PillBackgroundColor is { A: > 0 } pillBg && lineBlobs.Count > 0)
            {
                float pad = (float)effects.PillPaddingMm;
                float pillWidth = layout.WidthMm + (pad * 2f);
                float pillX = StraightTextLayout.AlignedX(textNode, layout.WidthMm) - pad;
                var pillRect = SKRect.Create(pillX, (float)textNode.BoundsMm.Y - pad, pillWidth, layout.HeightMm + (pad * 2f));
                float radius = (float)effects.PillCornerRadiusMm;
                using var pillPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(pillBg),
                    IsAntialias = true,
                };
                canvas.DrawRoundRect(pillRect, radius, radius, pillPaint);
            }

            if (effects.Shadow is { Color.A: > 0 } shadow)
            {
                float sigma = (float)Math.Max(0.0, shadow.BlurRadiusMm * 0.5);
                using SKImageFilter? blur = sigma > 0.001f ? SKImageFilter.CreateBlur(sigma, sigma) : null;
                using var shadowPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(shadow.Color),
                    IsAntialias = true,
                    ImageFilter = blur,
                };
                foreach (SKTextBlob blob in lineBlobs)
                {
                    canvas.DrawText(blob, (float)shadow.OffsetXMm, (float)shadow.OffsetYMm, shadowPaint);
                }

                if (decorationRects is not null)
                {
                    foreach (SKRect dr in decorationRects)
                    {
                        SKRect shifted = dr;
                        shifted.Offset((float)shadow.OffsetXMm, (float)shadow.OffsetYMm);
                        canvas.DrawRect(shifted, shadowPaint);
                    }
                }
            }

            if (VisibleStroke(effects.Outline) is { } outline)
            {
                using var outlinePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = ToSkColor(outline.Color),
                    StrokeWidth = (float)(outline.WidthMm * 2.0),
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true,
                };
                foreach (SKTextBlob blob in lineBlobs)
                {
                    canvas.DrawText(blob, 0f, 0f, outlinePaint);
                }

                if (decorationRects is not null)
                {
                    foreach (SKRect dr in decorationRects)
                    {
                        canvas.DrawRect(dr, outlinePaint);
                    }
                }
            }

            foreach (SKTextBlob blob in lineBlobs)
            {
                canvas.DrawText(blob, 0f, 0f, textPaint);
            }

            if (decorationRects is not null)
            {
                foreach (SKRect dr in decorationRects)
                {
                    canvas.DrawRect(dr, textPaint);
                }
            }
        }
        finally
        {
            foreach (SKTextBlob blob in lineBlobs)
            {
                blob.Dispose();
            }
        }
    }

    private static SKShader CreateLinearGradientShader(SKRect rect, ColorRgba start, ColorRgba end, double angleDeg)
    {
        double rad = angleDeg * Math.PI / 180.0;
        float cx = rect.MidX;
        float cy = rect.MidY;
        float dx = (float)(Math.Cos(rad) * rect.Width * 0.5);
        float dy = (float)(Math.Sin(rad) * rect.Height * 0.5);
        return SKShader.CreateLinearGradient(
            new SKPoint(cx - dx, cy - dy),
            new SKPoint(cx + dx, cy + dy),
            [ToSkColor(start), ToSkColor(end)],
            SKShaderTileMode.Clamp);
    }

    private static void DrawOuterDropShadow(SKCanvas canvas, SKPath subjectPath, ShadowSpec shadow)
    {
        if (shadow.Color.A == 0)
        {
            return;
        }

        float sigma = (float)Math.Max(0.0, shadow.BlurRadiusMm * 0.5);
        using SKImageFilter? blur = sigma > 0.001f ? SKImageFilter.CreateBlur(sigma, sigma) : null;
        using var shadowPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = ToSkColor(shadow.Color),
            IsAntialias = true,
            ImageFilter = blur,
        };

        int save = canvas.Save();
        try
        {
            canvas.ClipPath(subjectPath, SKClipOperation.Difference, antialias: true);
            canvas.Translate((float)shadow.OffsetXMm, (float)shadow.OffsetYMm);
            canvas.DrawPath(subjectPath, shadowPaint);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    private static SKRect ComputeSlotCullRect(CollageSlot slot)
    {
        float pad = (float)(slot.Border?.WidthMm ?? 0.0) + 1f;
        if (slot.Shadow is { Color.A: > 0 } shadow)
        {
            pad += ShadowCullPadding(shadow);
        }

        SKRect r = ToSkRect(slot.BoundsMm);
        r.Inflate(pad, pad);
        return r;
    }

    private static float ShadowCullPadding(ShadowSpec shadow) =>
        (float)(Math.Max(Math.Abs(shadow.OffsetXMm), Math.Abs(shadow.OffsetYMm)) + (shadow.BlurRadiusMm * 2.0) + 2.0);

    private static bool TryComputeNodeCullRect(SceneNode node, out SKRect cullRect)
    {
        // Straight and curved text, plus groups, can extend beyond BoundsMm; never cull them prematurely.
        if (node is TextNode or GroupNode)
        {
            cullRect = default;
            return false;
        }

        float pad = 1f;
        ShadowSpec? shadow = null;
        switch (node)
        {
            case ShapeNode shape:
                pad += (float)(shape.Stroke?.WidthMm ?? 0.0);
                shadow = shape.Shadow;
                break;

            case ImageNode img:
                pad += (float)(img.Border?.WidthMm ?? 0.0);
                shadow = img.Shadow;
                break;

            case SvgNode svg:
                shadow = svg.Shadow;
                break;

            case StickerNode sticker:
                shadow = sticker.Shadow;
                break;
        }

        if (shadow is { Color.A: > 0 } s)
        {
            pad += ShadowCullPadding(s);
        }

        RectMm b = node.BoundsMm;
        if (Math.Abs(node.RotationDeg) > 0.0001)
        {
            float halfDiag = (float)(Math.Sqrt((b.Width * b.Width) + (b.Height * b.Height)) * 0.5) + pad;
            float cx = (float)b.CenterX;
            float cy = (float)b.CenterY;
            cullRect = new SKRect(cx - halfDiag, cy - halfDiag, cx + halfDiag, cy + halfDiag);
            return true;
        }

        cullRect = ToSkRect(b);
        cullRect.Inflate(pad, pad);
        return true;
    }

    private static StrokeSpec? VisibleStroke(StrokeSpec? stroke) =>
        stroke is { WidthMm: > 0.0 } && stroke.Color.A > 0 ? stroke : null;

    private static SKRect ToSkRect(RectMm r) => SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    private static SKColor ToSkColor(ColorRgba c) => new(c.R, c.G, c.B, c.A);
}
