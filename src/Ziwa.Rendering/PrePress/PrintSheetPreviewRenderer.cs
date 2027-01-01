using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Validation;
using Ziwa.Rendering.Export;

namespace Ziwa.Rendering.PrePress;

public sealed record PrintSheetPreviewSpec(
    double SheetWidthMm,
    double SheetHeightMm,
    double PrintableLeftMm,
    double PrintableTopMm,
    double PrintableWidthMm,
    double PrintableHeightMm,
    double ContentPhysicalLeftMm,
    double ContentPhysicalTopMm,
    double ContentWidthMm,
    double ContentHeightMm,
    bool Borderless,
    bool IncludeBleed,
    bool IncludeCropMarks,
    bool IncludeRegistrationMarks,
    bool IncludeCutContour,
    bool ClipsAtHardwareMargins,
    double PreviewDpi = 150.0,
    double CutContourOffsetMm = 0.0);

public static class PrintSheetPreviewRenderer
{
    private const int MinPreviewEdgePx = 64;

    public static void RenderSheetPreview(
        SKCanvas canvas,
        SceneRenderer renderer,
        PageModel page,
        PrintSheetPreviewSpec spec,
        float pxPerMm = 1f)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(spec);

        SchemaValidator.AssertFinitePositive(spec.SheetWidthMm, nameof(spec.SheetWidthMm));
        SchemaValidator.AssertFinitePositive(spec.SheetHeightMm, nameof(spec.SheetHeightMm));
        SchemaValidator.AssertFinitePositive(spec.ContentWidthMm, nameof(spec.ContentWidthMm));
        SchemaValidator.AssertFinitePositive(spec.ContentHeightMm, nameof(spec.ContentHeightMm));
        SchemaValidator.AssertFinitePositive(spec.PreviewDpi, nameof(spec.PreviewDpi));
        SchemaValidator.AssertFinitePositive(pxPerMm, nameof(pxPerMm));

        int rootSave = canvas.Save();
        try
        {
            var sheetRect = SKRect.Create(0f, 0f, (float)spec.SheetWidthMm, (float)spec.SheetHeightMm);
            canvas.ClipRect(sheetRect);

            using (var sheetPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = false })
            {
                canvas.DrawRect(sheetRect, sheetPaint);
            }

            ExportOutputDimensions natural = PrePressMediaMath.ComputeOutputDimensions(
                page,
                spec.PreviewDpi,
                spec.IncludeBleed,
                spec.IncludeCropMarks,
                spec.IncludeRegistrationMarks);

            float scaleX = (float)(spec.ContentWidthMm / natural.TotalWidthMm);
            float scaleY = (float)(spec.ContentHeightMm / natural.TotalHeightMm);
            RenderScaledContent(canvas, renderer, page, spec, natural, scaleX, scaleY, pxPerMm);

            bool hasPrintableArea = !spec.Borderless && spec.PrintableWidthMm > 0.0 && spec.PrintableHeightMm > 0.0;
            var printableRect = SKRect.Create(
                (float)spec.PrintableLeftMm,
                (float)spec.PrintableTopMm,
                (float)spec.PrintableWidthMm,
                (float)spec.PrintableHeightMm);

            if (hasPrintableArea)
            {
                RenderPrintableAreaGuides(canvas, sheetRect, printableRect, spec.ClipsAtHardwareMargins, pxPerMm);
            }

            if (spec.ClipsAtHardwareMargins)
            {
                RenderClipWarning(canvas, spec, printableRect, hasPrintableArea, pxPerMm);
            }
        }
        finally
        {
            canvas.RestoreToCount(rootSave);
        }
    }

    private static void RenderScaledContent(
        SKCanvas canvas,
        SceneRenderer renderer,
        PageModel page,
        PrintSheetPreviewSpec spec,
        ExportOutputDimensions natural,
        float scaleX,
        float scaleY,
        float pxPerMm)
    {
        int contentSave = canvas.Save();
        try
        {
            canvas.Translate((float)spec.ContentPhysicalLeftMm, (float)spec.ContentPhysicalTopMm);
            canvas.Scale(scaleX, scaleY);

            TiledRasterRenderer.RenderPageWithMarksOnMmCanvas(
                canvas,
                renderer,
                page,
                spec.PreviewDpi,
                spec.IncludeBleed,
                spec.IncludeCropMarks,
                spec.IncludeRegistrationMarks,
                spec.IncludeCutContour,
                qualityMode: RenderQualityMode.InteractivePreview,
                cutContourOffsetMm: spec.CutContourOffsetMm);

            float effectiveScale = pxPerMm * Math.Max(0.1f, Math.Min(scaleX, scaleY));
            float trimInset = (float)(natural.MarksMarginMm + natural.BleedMm);
            var trimRect = SKRect.Create(trimInset, trimInset, (float)page.WidthMm, (float)page.HeightMm);
            using var trimPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(100, 116, 139, 96),
                StrokeWidth = Math.Max(0.2f, 0.75f / effectiveScale),
                IsAntialias = true,
            };
            canvas.DrawRect(trimRect, trimPaint);
        }
        finally
        {
            canvas.RestoreToCount(contentSave);
        }
    }

    private static void RenderPrintableAreaGuides(
        SKCanvas canvas,
        SKRect sheetRect,
        SKRect printableRect,
        bool clipsAtHardwareMargins,
        float pxPerMm)
    {
        int marginSave = canvas.Save();
        try
        {
            canvas.ClipRect(printableRect, SKClipOperation.Difference);
            using var marginShadePaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = clipsAtHardwareMargins
                    ? new SKColor(220, 38, 38, 46)
                    : new SKColor(100, 116, 139, 44),
                IsAntialias = false,
            };
            canvas.DrawRect(sheetRect, marginShadePaint);
        }
        finally
        {
            canvas.RestoreToCount(marginSave);
        }

        float dashOn = Math.Max(1.2f, 5.5f / pxPerMm);
        float dashOff = Math.Max(0.9f, 4.0f / pxPerMm);
        using SKPathEffect dashEffect = SKPathEffect.CreateDash([dashOn, dashOff], 0f);
        using var printableDashPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            Color = clipsAtHardwareMargins
                ? new SKColor(217, 70, 38, 225)
                : new SKColor(100, 116, 139, 175),
            StrokeWidth = Math.Max(0.35f, 1.0f / pxPerMm),
            PathEffect = dashEffect,
            IsAntialias = true,
        };
        canvas.DrawRect(printableRect, printableDashPaint);
    }

    private static void RenderClipWarning(
        SKCanvas canvas,
        PrintSheetPreviewSpec spec,
        SKRect printableRect,
        bool hasPrintableArea,
        float pxPerMm)
    {
        float warnStroke = Math.Max(0.85f, 2.4f / pxPerMm);
        SKRect warnRect = hasPrintableArea
            ? printableRect
            : SKRect.Create(
                warnStroke * 0.5f,
                warnStroke * 0.5f,
                Math.Max(1f, (float)spec.SheetWidthMm - warnStroke),
                Math.Max(1f, (float)spec.SheetHeightMm - warnStroke));

        using var warningFramePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            Color = new SKColor(220, 38, 38, 235),
            StrokeWidth = warnStroke,
            IsAntialias = true,
        };
        canvas.DrawRect(warnRect, warningFramePaint);

        float contentDashOn = Math.Max(1.2f, 5.0f / pxPerMm);
        float contentDashOff = Math.Max(0.9f, 3.5f / pxPerMm);
        using SKPathEffect contentDash = SKPathEffect.CreateDash([contentDashOn, contentDashOff], 0f);
        using var contentWarnPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            Color = new SKColor(217, 70, 38, 200),
            StrokeWidth = Math.Max(0.45f, 1.3f / pxPerMm),
            PathEffect = contentDash,
            IsAntialias = true,
        };
        var contentRect = SKRect.Create(
            (float)spec.ContentPhysicalLeftMm,
            (float)spec.ContentPhysicalTopMm,
            (float)spec.ContentWidthMm,
            (float)spec.ContentHeightMm);
        canvas.DrawRect(contentRect, contentWarnPaint);
    }

    public static SKBitmap RenderSheetPreviewBitmap(
        SceneRenderer renderer,
        PageModel page,
        PrintSheetPreviewSpec spec,
        int maxEdgePx = 720)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(spec);
        SchemaValidator.AssertFinitePositive(spec.SheetWidthMm, nameof(spec.SheetWidthMm));
        SchemaValidator.AssertFinitePositive(spec.SheetHeightMm, nameof(spec.SheetHeightMm));

        int clampedMaxEdge = Math.Max(MinPreviewEdgePx, maxEdgePx);
        double scale = clampedMaxEdge / Math.Max(spec.SheetWidthMm, spec.SheetHeightMm);
        int bmpW = Math.Max(1, (int)Math.Round(spec.SheetWidthMm * scale, MidpointRounding.AwayFromZero));
        int bmpH = Math.Max(1, (int)Math.Round(spec.SheetHeightMm * scale, MidpointRounding.AwayFromZero));

        var bitmap = new SKBitmap(bmpW, bmpH, SKColorType.Rgba8888, SKAlphaType.Premul);
        try
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            canvas.Scale((float)scale, (float)scale);
            RenderSheetPreview(canvas, renderer, page, spec, (float)scale);
            canvas.Flush();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }
}
