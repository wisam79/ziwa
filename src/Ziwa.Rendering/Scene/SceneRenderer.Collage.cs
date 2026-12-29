using System.Collections.Immutable;
using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;
using Ziwa.Rendering.Geometry;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering;

public sealed partial class SceneRenderer
{
    private static void DrawCollageSheetFrame(SKCanvas canvas, CollageLayoutModel collage)
    {
        bool hasBg = collage.Spec.SheetBackgroundColor is { A: > 0 };
        StrokeSpec? border = VisibleStroke(collage.Spec.SheetBorder);
        if (!hasBg && border is null)
        {
            return;
        }

        RectMm? outerMmOpt = CollageSlotMath.ComputeSheetOuterBoundsMm(collage.Slots);
        if (outerMmOpt is not { } outerMm)
        {
            return;
        }

        float padMm = Math.Clamp((float)(Math.Max(collage.Spec.GapXMm, collage.Spec.GapYMm) * 0.5), 0.5f, 3.5f);
        SKRect sheetRect = ToSkRect(outerMm);
        sheetRect.Inflate(padMm, padMm);
        float radius = (float)Math.Max(0.0, double.IsFinite(collage.Spec.SheetCornerRadiusMm) ? collage.Spec.SheetCornerRadiusMm : 0.0);

        using var sheetPath = new SKPath();
        if (radius > 0.01f)
        {
            using var rr = new SKRoundRect(sheetRect, radius, radius);
            sheetPath.AddRoundRect(rr);
        }
        else
        {
            sheetPath.AddRect(sheetRect);
        }

        if (collage.Spec.SheetBackgroundColor is { A: > 0 } bg)
        {
            using var bgPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = ToSkColor(bg),
                IsAntialias = true,
            };
            canvas.DrawPath(sheetPath, bgPaint);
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
            canvas.DrawPath(sheetPath, borderPaint);
        }
    }

    private void DrawCollageSlot(SKCanvas canvas, CollageSlot slot, RenderQualityMode qualityMode, double dpi)
    {
        bool hasAsset = slot.AssignedAssetId is { IsEmpty: false };
        bool hasBackground = slot.BackgroundColor is { A: > 0 };
        bool hasMat = slot.HasMatFrame;
        bool hasCaption = slot.HasCaption;
        StrokeSpec? border = VisibleStroke(slot.Border);
        if (!hasAsset && !hasBackground && !hasMat && !hasCaption && border is null)
        {
            return;
        }

        RectMm outerBoundsMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
        SKRect outerRect = ToSkRect(outerBoundsMm);
        using SKPath outerMaskPath = MaskPathBuilder.BuildSlotMaskPath(slot, outerRect);

        int frameSave = canvas.Save();
        try
        {
            if (Math.Abs(slot.FrameRotationDeg) > 0.0001)
            {
                canvas.RotateDegrees((float)slot.FrameRotationDeg, outerRect.MidX, outerRect.MidY);
            }

            if (slot.Shadow is { Color.A: > 0 } shadow)
            {
                DrawOuterDropShadow(canvas, outerMaskPath, shadow);
            }

            if (hasMat)
            {
                ColorRgba matFill = slot.MatColor is { A: > 0 } mc
                    ? mc
                    : (slot.BackgroundColor is { A: > 0 } bc ? bc : ColorRgba.White);
                using var matPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(matFill),
                    IsAntialias = true,
                };
                canvas.DrawPath(outerMaskPath, matPaint);
            }
            else if (slot.BackgroundColor is { A: > 0 } bgColor)
            {
                using var bgPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(bgColor),
                    IsAntialias = true,
                };
                canvas.DrawPath(outerMaskPath, bgPaint);
            }

            RectMm contentBoundsMm = hasMat ? CollageSlotMath.ComputeInnerContentRectMm(slot) : outerBoundsMm;
            SKRect contentRect = hasMat ? ToSkRect(contentBoundsMm) : outerRect;
            double innerCornerRadius = hasMat ? Math.Max(0.0, slot.CornerRadiusMm * 0.45) : slot.CornerRadiusMm;
            using SKPath? ownedInnerMask = hasMat
                ? MaskPathBuilder.BuildSlotMaskPath(slot, contentRect, innerCornerRadius)
                : null;
            SKPath contentMaskPath = ownedInnerMask ?? outerMaskPath;

            if (hasMat && slot.BackgroundColor is { A: > 0 } innerBg)
            {
                using var innerBgPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(innerBg),
                    IsAntialias = true,
                };
                canvas.DrawPath(contentMaskPath, innerBgPaint);
            }

            if (slot.AssignedAssetId is { IsEmpty: false } assetId && slot.EffectiveOpacity > 0.001)
            {
                using AssetImageLease lease = _assetProvider.AcquireImage(assetId, qualityMode);
                if (lease.Image is not null)
                {
                    bool swapsSlotAxes = slot.QuarterTurns is 1 or 3;
                    double logicalSlotW = swapsSlotAxes ? contentBoundsMm.Height : contentBoundsMm.Width;
                    double logicalSlotH = swapsSlotAxes ? contentBoundsMm.Width : contentBoundsMm.Height;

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
                    double coverExpand = useContain
                        ? 1.0
                        : CollageSlotMath.ComputeRotationCoverExpand(logicalSlotW, logicalSlotH, fineRotationDeg);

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
                        canvas.ClipPath(contentMaskPath, SKClipOperation.Intersect, antialias: true);

                        float cx = contentRect.MidX;
                        float cy = contentRect.MidY;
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

            if (hasCaption)
            {
                DrawCollageSlotCaption(canvas, slot, outerMaskPath, outerBoundsMm, contentBoundsMm);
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
                canvas.DrawPath(outerMaskPath, borderPaint);
            }
        }
        finally
        {
            canvas.RestoreToCount(frameSave);
        }
    }

    private void DrawCollageSlotCaption(SKCanvas canvas, CollageSlot slot, SKPath outerMaskPath, RectMm outerBoundsMm, RectMm contentBoundsMm)
    {
        string caption = slot.Caption!.Trim();
        if (caption.Length == 0)
        {
            return;
        }

        double bottomBandMm = outerBoundsMm.Bottom - contentBoundsMm.Bottom;
        bool hasMatSpace = slot.HasMatFrame && bottomBandMm >= 3.2;

        float fontSizeMm = hasMatSpace
            ? (float)Math.Clamp(bottomBandMm * 0.42, 1.8, 5.2)
            : (float)Math.Clamp(Math.Min(outerBoundsMm.Width, outerBoundsMm.Height) * 0.075, 2.0, 4.2);

        ColorRgba effectiveBg = hasMatSpace
            ? (slot.MatColor is { A: > 0 } mc ? mc : (slot.BackgroundColor is { A: > 0 } bc ? bc : ColorRgba.White))
            : new ColorRgba(15, 23, 42, 180);
        ColorRgba textColor = slot.CaptionColor is { A: > 0 } cc
            ? cc
            : CollageSlotMath.PickContrastingTextColor(effectiveBg);

        ShapedLineResult shaped = _shaper.ShapeLine(caption, "Cairo", 600, fontSizeMm, TextDirectionMode.AutoRtl);
        if (shaped.Glyphs.IsDefaultOrEmpty)
        {
            return;
        }

        float maxTextW = (float)Math.Max(2.0, outerBoundsMm.Width - 3.0);
        float textScale = shaped.TotalAdvanceMm > maxTextW && shaped.TotalAdvanceMm > 0.01f
            ? maxTextW / shaped.TotalAdvanceMm
            : 1f;

        FontRegistry.FontEntry fontEntry = _shaper.FontRegistry.ResolveFont("Cairo", 600);
        using var skFont = new SKFont(fontEntry.Typeface, fontSizeMm * textScale)
        {
            Subpixel = true,
            Edging = SKFontEdging.SubpixelAntialias,
        };

        using var builder = new SKTextBlobBuilder();
        SKPositionedRunBuffer run = builder.AllocatePositionedRun(skFont, shaped.Glyphs.Length);
        Span<ushort> glyphs = run.GetGlyphSpan();
        Span<SKPoint> positions = run.GetPositionSpan();
        for (int i = 0; i < shaped.Glyphs.Length; i++)
        {
            ShapedGlyph g = shaped.Glyphs[i];
            glyphs[i] = g.GlyphId;
            positions[i] = new SKPoint(g.XMm * textScale, g.YOffsetMm * textScale);
        }

        using SKTextBlob? blob = builder.Build();
        if (blob is null)
        {
            return;
        }

        float bandHeight = hasMatSpace ? (float)bottomBandMm : Math.Max(4.2f, fontSizeMm * 1.9f);
        float bandTop = (float)outerBoundsMm.Bottom - bandHeight;
        float drawnW = shaped.TotalAdvanceMm * textScale;
        float textX = (float)outerBoundsMm.CenterX - (drawnW * 0.5f);
        float baselineY = bandTop + (bandHeight * 0.5f) + ((shaped.AscentMm - shaped.DescentMm) * textScale * 0.35f);

        int save = canvas.Save();
        try
        {
            canvas.ClipPath(outerMaskPath, SKClipOperation.Intersect, antialias: true);
            if (!hasMatSpace)
            {
                using var stripPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(effectiveBg),
                    IsAntialias = true,
                };
                canvas.DrawRect(
                    (float)outerBoundsMm.X,
                    bandTop,
                    (float)outerBoundsMm.Width,
                    bandHeight,
                    stripPaint);
            }

            using var textPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = ToSkColor(textColor),
                IsAntialias = true,
            };
            canvas.DrawText(blob, textX, baselineY, textPaint);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    private static void DrawCollagePrintCutGuides(SKCanvas canvas, CollageLayoutModel collage)
    {
        ImmutableArray<CollageSlot> slots = collage.Slots;
        CollageCutGuideStyle style = collage.Spec.CutGuideStyle;

        if (style == CollageCutGuideStyle.DashedGrid)
        {
            DrawCutLinesGrid(canvas, slots, dashed: true);
            return;
        }

        if (style == CollageCutGuideStyle.FullHairline)
        {
            DrawCutLinesGrid(canvas, slots, dashed: false);
            return;
        }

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

    private static void DrawCutLinesGrid(SKCanvas canvas, ImmutableArray<CollageSlot> slots, bool dashed)
    {
        RectMm? outerOpt = CollageSlotMath.ComputeSheetOuterBoundsMm(slots);
        if (outerOpt is not { } outer)
        {
            return;
        }

        using SKPathEffect? dashEffect = dashed ? SKPathEffect.CreateDash([1.6f, 1.2f], 0f) : null;
        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            Color = dashed ? new SKColor(100, 116, 139, 195) : new SKColor(71, 85, 105, 175),
            StrokeWidth = dashed ? 0.14f : 0.12f,
            PathEffect = dashEffect,
            IsAntialias = false,
        };

        var xs = new List<double>();
        var ys = new List<double>();
        static void AddUnique(List<double> list, double value)
        {
            if (!list.Any(existing => Math.Abs(existing - value) < 0.08))
            {
                list.Add(value);
            }
        }

        foreach (CollageSlot slot in slots)
        {
            AddUnique(xs, slot.BoundsMm.X);
            AddUnique(xs, slot.BoundsMm.Right);
            AddUnique(ys, slot.BoundsMm.Y);
            AddUnique(ys, slot.BoundsMm.Bottom);
        }

        float extend = dashed ? 0.0f : 2.5f;
        float topY = (float)outer.Y - extend;
        float bottomY = (float)outer.Bottom + extend;
        float leftX = (float)outer.X - extend;
        float rightX = (float)outer.Right + extend;

        foreach (double x in xs)
        {
            canvas.DrawLine((float)x, topY, (float)x, bottomY, paint);
        }

        foreach (double y in ys)
        {
            canvas.DrawLine(leftX, (float)y, rightX, (float)y, paint);
        }
    }

    private static SKRect ComputeSlotCullRect(CollageSlot slot)
    {
        RectMm eff = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
        float pad = (float)(slot.Border?.WidthMm ?? 0.0) + 1.5f;
        if (slot.Shadow is { Color.A: > 0 } shadow)
        {
            pad += ShadowCullPadding(shadow);
        }

        if (Math.Abs(slot.FrameRotationDeg) > 0.0001)
        {
            float diag = (float)Math.Sqrt((eff.Width * eff.Width) + (eff.Height * eff.Height));
            pad += Math.Max(0f, (diag - (float)Math.Min(eff.Width, eff.Height)) * 0.5f);
        }

        SKRect r = ToSkRect(eff);
        r.Inflate(pad, pad);
        return r;
    }
}
