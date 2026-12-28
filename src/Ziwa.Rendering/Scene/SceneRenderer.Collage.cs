using System.Collections.Immutable;
using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;
using Ziwa.Rendering.Geometry;

namespace Ziwa.Rendering;

public sealed partial class SceneRenderer
{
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
                    double cos = Math.Abs(Math.Cos(rad));
                    double sin = Math.Abs(Math.Sin(rad));
                    double safeW = Math.Max(0.001, logicalSlotW);
                    double safeH = Math.Max(0.001, logicalSlotH);
                    coverExpand = Math.Max(
                        cos + (sin * safeH / safeW),
                        cos + (sin * safeW / safeH));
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
}
