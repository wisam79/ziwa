using System.Runtime.CompilerServices;
using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering;

public sealed partial class SceneRenderer : IDisposable
{
    private sealed record CachedStickerPicture(SKPicture? Picture);

    private readonly IRenderAssetProvider _assetProvider;
    private readonly HarfBuzzArabicShaper _shaper;
    private readonly TextOnCurveRenderer _curveRenderer;
    private readonly RichTextKitRenderer _richTextRenderer;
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
        _richTextRenderer = new RichTextKitRenderer(shaper.FontRegistry);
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

    public SceneRenderer WithAssetProvider(IRenderAssetProvider provider) => new(provider, _shaper, _curveRenderer);

    public IReadOnlyList<string> GetAvailableFontFamilies() => _shaper.FontRegistry.GetAvailableFontFamilies();

    public bool IsFontFamilyAvailable(string family) => _shaper.FontRegistry.IsFontFamilyAvailable(family);

    public IReadOnlyList<int> GetAvailableFontWeights(string family) => _shaper.FontRegistry.GetAvailableWeights(family);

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
                DrawCollageSheetFrame(canvas, collage);

                bool needsZSort = false;
                for (int i = 0; i < collage.Slots.Length; i++)
                {
                    if (collage.Slots[i].ZOrder != 0)
                    {
                        needsZSort = true;
                        break;
                    }
                }

                IEnumerable<CollageSlot> orderedSlots = needsZSort
                    ? collage.Slots.OrderBy(s => s.ZOrder).ThenBy(s => s.Index)
                    : collage.Slots;

                foreach (CollageSlot slot in orderedSlots)
                {
                    if (!canvas.QuickReject(ComputeSlotCullRect(slot)))
                    {
                        DrawCollageSlot(canvas, slot, options.QualityMode, options.Dpi);
                    }
                }

                if (collage.Spec.ShowPrintCutGuides && collage.Slots.Length > 1)
                {
                    DrawCollagePrintCutGuides(canvas, collage);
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
