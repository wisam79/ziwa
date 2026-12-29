using System.Collections.Immutable;
using Ziwa.Domain.Math;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Collage;

/// <summary>مصدر الحقيقة الموحّد لحسابات خانات الكولاج: التوسع الدوراني، الحشوة الداخلية، DPI، الظلال، والهوامش.</summary>
public static class CollageSlotMath
{
    public const double MinInnerContentSizeMm = 0.5;
    public const double MinimumRecommendedPrintDpi = 150.0;

    public static readonly ShadowSpec SoftShadow = new(new ColorRgba(15, 23, 42, 72), 0.7, 1.3, 2.4);
    public static readonly ShadowSpec ElevatedShadow = new(new ColorRgba(15, 23, 42, 105), 1.2, 2.4, 4.5);
    public static readonly ShadowSpec StudioHardShadow = new(new ColorRgba(15, 23, 42, 130), 1.8, 1.8, 0.8);

    /// <summary>معامل تكبير الصورة داخل الخانة عند التدوير الدقيق لضمان تغطية جميع الأركان دون فراغات.</summary>
    public static double ComputeRotationCoverExpand(double logicalWidthMm, double logicalHeightMm, double fineRotationDeg)
    {
        if (!double.IsFinite(fineRotationDeg) || System.Math.Abs(fineRotationDeg) <= 0.0001)
        {
            return 1.0;
        }

        double rad = fineRotationDeg * (System.Math.PI / 180.0);
        double cos = System.Math.Abs(System.Math.Cos(rad));
        double sin = System.Math.Abs(System.Math.Sin(rad));
        double safeW = System.Math.Max(0.001, double.IsFinite(logicalWidthMm) ? logicalWidthMm : 1.0);
        double safeH = System.Math.Max(0.001, double.IsFinite(logicalHeightMm) ? logicalHeightMm : 1.0);
        return System.Math.Max(
            cos + (sin * safeH / safeW),
            cos + (sin * safeW / safeH));
    }

    /// <summary>يحسب المستطيل الفعلي لإطار الخانة بعد تطبيق المقياس (FrameScale) والإزاحة الحرة (OffsetX/Y).</summary>
    public static RectMm ComputeEffectiveBoundsMm(CollageSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);

        RectMm raw = slot.BoundsMm;
        double scale = slot.EffectiveFrameScale;
        double dx = double.IsFinite(slot.OffsetXMm) ? slot.OffsetXMm : 0.0;
        double dy = double.IsFinite(slot.OffsetYMm) ? slot.OffsetYMm : 0.0;

        if (System.Math.Abs(scale - 1.0) <= 0.0001 && System.Math.Abs(dx) <= 0.0001 && System.Math.Abs(dy) <= 0.0001)
        {
            return raw;
        }

        double w = System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, raw.Width * scale);
        double h = System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, raw.Height * scale);
        double cx = raw.CenterX + dx;
        double cy = raw.CenterY + dy;
        return new RectMm(cx - (w * 0.5), cy - (h * 0.5), w, h);
    }

    /// <summary>يحسب المستطيل الفعلي للصورة داخل الخانة بعد خصم الحشوة الداخلية وحافة البولارويد السفلية.</summary>
    public static RectMm ComputeInnerContentRectMm(CollageSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);

        RectMm outer = ComputeEffectiveBoundsMm(slot);
        double pad = double.IsFinite(slot.InnerPaddingMm) && slot.InnerPaddingMm > 0.0 ? slot.InnerPaddingMm : 0.0;
        double extraBottom = double.IsFinite(slot.BottomMatExtraMm) && slot.BottomMatExtraMm > 0.0 ? slot.BottomMatExtraMm : 0.0;

        if (pad <= 0.0001 && extraBottom <= 0.0001)
        {
            return outer;
        }

        double maxHorizPad = System.Math.Max(0.0, (outer.Width - MinInnerContentSizeMm) * 0.5);
        double effSidePad = System.Math.Min(pad, maxHorizPad);

        double maxVertTotal = System.Math.Max(0.0, outer.Height - MinInnerContentSizeMm);
        double rawTop = pad;
        double rawBottom = pad + extraBottom;
        double vertTotal = rawTop + rawBottom;
        double vertScale = vertTotal > maxVertTotal && vertTotal > 0.0 ? maxVertTotal / vertTotal : 1.0;

        double effTop = rawTop * vertScale;
        double effBottom = rawBottom * vertScale;

        double x = outer.X + effSidePad;
        double y = outer.Y + effTop;
        double w = System.Math.Max(MinInnerContentSizeMm, outer.Width - (2.0 * effSidePad));
        double h = System.Math.Max(MinInnerContentSizeMm, outer.Height - effTop - effBottom);
        return new RectMm(x, y, w, h);
    }

    /// <summary>يحسب الـ DPI الفعال للصورة داخل الخانة مع مراعاة الحشوة، التدوير الدقيق، ووضع Contain.</summary>
    public static double ComputeEffectiveDpi(AssetPixelDimensions dims, CollageSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (dims.WidthPx <= 0 || dims.HeightPx <= 0)
        {
            return 0.0;
        }

        RectMm contentRect = ComputeInnerContentRectMm(slot);
        bool swapsAxes = slot.QuarterTurns is 1 or 3;
        double logicalW = swapsAxes ? contentRect.Height : contentRect.Width;
        double logicalH = swapsAxes ? contentRect.Width : contentRect.Height;
        if (logicalW <= 0.0 || logicalH <= 0.0)
        {
            return 0.0;
        }

        CropSpec crop = slot.EffectiveCrop;
        double cropZoom = System.Math.Max(1.0, double.IsFinite(crop.Zoom) ? crop.Zoom : 1.0);
        double drawW = logicalW;
        double drawH = logicalH;
        double extraZoom = 1.0;

        if (slot.FitMode == CollageFitMode.Contain && crop.Zoom <= 1.0001)
        {
            double imageAspect = (double)dims.WidthPx / dims.HeightPx;
            double slotAspect = logicalW / logicalH;
            if (imageAspect > slotAspect)
            {
                drawW = logicalW;
                drawH = logicalW / imageAspect;
            }
            else
            {
                drawH = logicalH;
                drawW = logicalH * imageAspect;
            }
        }
        else
        {
            extraZoom = ComputeRotationCoverExpand(logicalW, logicalH, slot.RotationDeg);
        }

        double effectiveZoom = cropZoom * extraZoom;
        double dpiX = (dims.WidthPx / effectiveZoom) / (drawW / DomainMath.MmPerInch);
        double dpiY = (dims.HeightPx / effectiveZoom) / (drawH / DomainMath.MmPerInch);
        return System.Math.Min(dpiX, dpiY);
    }

    public static ShadowSpec? ResolveShadowPreset(CollageShadowPreset preset) => preset switch
    {
        CollageShadowPreset.Soft => SoftShadow,
        CollageShadowPreset.Elevated => ElevatedShadow,
        CollageShadowPreset.StudioHard => StudioHardShadow,
        _ => null,
    };

    public static CollageShadowPreset ClassifyShadowPreset(ShadowSpec? shadow)
    {
        if (shadow is not { Color.A: > 0 })
        {
            return CollageShadowPreset.None;
        }

        if (shadow.BlurRadiusMm >= 3.5)
        {
            return CollageShadowPreset.Elevated;
        }

        if (shadow.BlurRadiusMm <= 1.2)
        {
            return CollageShadowPreset.StudioHard;
        }

        return CollageShadowPreset.Soft;
    }

    /// <summary>يعيد الهوامش الأربعة بعد تقييدها لضمان بقاء مساحة كافية لكل صف وعمود (>= 1 مم).</summary>
    public static MarginEdgesMm ResolveClampedMargins(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec,
        int cols,
        int rows)
    {
        double minSpanW = System.Math.Max(1, cols) * PhysicalGridBuilder.MinCellSizeMm;
        double minSpanH = System.Math.Max(1, rows) * PhysicalGridBuilder.MinCellSizeMm;
        double maxTotalX = System.Math.Max(0.0, pageWidthMm - minSpanW);
        double maxTotalY = System.Math.Max(0.0, pageHeightMm - minSpanH);

        double fallback = double.IsFinite(spec.MarginMm) && spec.MarginMm >= 0.0 ? spec.MarginMm : 0.0;
        MarginEdgesMm raw = spec.CustomMargins is { } cm
            ? new MarginEdgesMm(
                SanitizeNonNegative(cm.Top),
                SanitizeNonNegative(cm.Right),
                SanitizeNonNegative(cm.Bottom),
                SanitizeNonNegative(cm.Left))
            : MarginEdgesMm.Uniform(fallback);

        double sumX = raw.Left + raw.Right;
        double scaleX = sumX > maxTotalX && sumX > 0.0 ? maxTotalX / sumX : 1.0;

        double sumY = raw.Top + raw.Bottom;
        double scaleY = sumY > maxTotalY && sumY > 0.0 ? maxTotalY / sumY : 1.0;

        return new MarginEdgesMm(
            Top: raw.Top * scaleY,
            Right: raw.Right * scaleX,
            Bottom: raw.Bottom * scaleY,
            Left: raw.Left * scaleX);
    }

    public static RectMm? ComputeSheetOuterBoundsMm(ImmutableArray<RectMm> rects)
    {
        if (rects.IsDefaultOrEmpty)
        {
            return null;
        }

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        foreach (RectMm r in rects)
        {
            if (r.Width <= 0.0 || r.Height <= 0.0)
            {
                continue;
            }

            minX = System.Math.Min(minX, r.X);
            minY = System.Math.Min(minY, r.Y);
            maxX = System.Math.Max(maxX, r.Right);
            maxY = System.Math.Max(maxY, r.Bottom);
        }

        return double.IsFinite(minX) && maxX > minX && maxY > minY
            ? new RectMm(minX, minY, maxX - minX, maxY - minY)
            : null;
    }

    public static RectMm? ComputeSheetOuterBoundsMm(ImmutableArray<CollageSlot> slots)
    {
        if (slots.IsDefaultOrEmpty)
        {
            return null;
        }

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        foreach (CollageSlot slot in slots)
        {
            RectMm r = slot.BoundsMm;
            if (r.Width <= 0.0 || r.Height <= 0.0)
            {
                continue;
            }

            minX = System.Math.Min(minX, r.X);
            minY = System.Math.Min(minY, r.Y);
            maxX = System.Math.Max(maxX, r.Right);
            maxY = System.Math.Max(maxY, r.Bottom);
        }

        return double.IsFinite(minX) && maxX > minX && maxY > minY
            ? new RectMm(minX, minY, maxX - minX, maxY - minY)
            : null;
    }

    /// <summary>تباين ذكي للنص فوق لون حشوة الخانة.</summary>
    public static ColorRgba PickContrastingTextColor(ColorRgba background)
    {
        if (background.A < 80)
        {
            return new ColorRgba(30, 41, 59, 255);
        }

        double luminance = ((0.299 * background.R) + (0.587 * background.G) + (0.114 * background.B)) / 255.0;
        return luminance > 0.58
            ? new ColorRgba(30, 41, 59, 255)
            : new ColorRgba(248, 250, 252, 255);
    }

    private static double SanitizeNonNegative(double v) => double.IsFinite(v) && v >= 0.0 ? v : 0.0;
}
