using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.PrePress;

public static class PreflightChecker
{
    public const double MinimumRecommendedPrintDpi = 150.0;
    public const double MinimumTrimClearanceMm = 2.5;

    public static ImmutableArray<PreflightIssue> CheckPage(
        PageModel page,
        int pageIndex,
        double targetExportDpi,
        Func<AssetId, AssetPixelDimensions?>? assetDimensionResolver = null,
        Func<TextNode, bool>? hasTextOverflow = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        var issues = ImmutableArray.CreateBuilder<PreflightIssue>();
        double safeDistMm = Math.Max(
            MinimumTrimClearanceMm,
            page.SafeMarginMm > 0.0 ? Math.Min(page.SafeMarginMm, 3.0) : MinimumTrimClearanceMm);

        if (page.CollageLayout is { Slots.IsDefaultOrEmpty: false } collage)
        {
            int emptySlotCount = 0;
            foreach (CollageSlot slot in collage.Slots)
            {
                if (slot.AssignedAssetId is not { IsEmpty: false } assetId)
                {
                    emptySlotCount++;
                    continue;
                }

                if (assetDimensionResolver is null)
                {
                    continue;
                }

                CheckSlotAssetDpi(issues, pageIndex, slot, targetExportDpi, assetDimensionResolver);
            }

            if (emptySlotCount > 0)
            {
                issues.Add(new PreflightIssue(
                    PageIndex: pageIndex,
                    NodeId: null,
                    SlotId: null,
                    Severity: PreflightSeverity.Info,
                    Kind: PreflightIssueKind.EmptyCollageSlots,
                    MessageAr: $"توجد {emptySlotCount} خانة كولاج فارغة في هذه الصفحة؛ ستُطبع فارغة كما هي."));
            }

            int pendingCount = collage.PendingAssets.IsDefaultOrEmpty
                ? 0
                : collage.PendingAssets.Count(a => !a.IsEmpty);
            if (pendingCount > 0)
            {
                issues.Add(new PreflightIssue(
                    PageIndex: pageIndex,
                    NodeId: null,
                    SlotId: null,
                    Severity: PreflightSeverity.Warning,
                    Kind: PreflightIssueKind.CollagePendingNotDistributed,
                    MessageAr: $"توجد {pendingCount} صورة في قائمة انتظار الكولاج لم تُوزع بعد ولن تُطبع. وزّعها على الخانات أو الصفحات."));
            }
        }

        if (!page.Nodes.IsDefaultOrEmpty)
        {
            foreach (SceneNode node in page.Nodes)
            {
                CheckNodeRecursive(issues, node, page, pageIndex, safeDistMm, targetExportDpi, assetDimensionResolver, hasTextOverflow, []);
            }
        }

        return issues.ToImmutable();
    }

    public static ImmutableArray<PreflightIssue> CheckDocument(
        ZiwaDocument document,
        Func<AssetId, AssetPixelDimensions?>? assetDimensionResolver = null,
        Func<TextNode, bool>? hasTextOverflow = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.Pages.IsDefaultOrEmpty)
        {
            return [];
        }

        double targetExportDpi = document.PrintSettings.ExportDpi;
        var issues = ImmutableArray.CreateBuilder<PreflightIssue>();

        for (int i = 0; i < document.Pages.Length; i++)
        {
            issues.AddRange(CheckPage(document.Pages[i], i, targetExportDpi, assetDimensionResolver, hasTextOverflow));
        }

        return issues.ToImmutable();
    }

    private static void CheckNodeRecursive(
        ImmutableArray<PreflightIssue>.Builder issues,
        SceneNode node,
        PageModel page,
        int pageIndex,
        double safeDistMm,
        double targetExportDpi,
        Func<AssetId, AssetPixelDimensions?>? assetDimensionResolver,
        Func<TextNode, bool>? hasTextOverflow,
        ImmutableArray<RotationAround> ancestorRotations)
    {
        if (!node.IsVisible)
        {
            return;
        }

        switch (node)
        {
            case GroupNode group:
                if (!group.Children.IsDefaultOrEmpty)
                {
                    ImmutableArray<RotationAround> childRotations = ancestorRotations;
                    if (double.IsFinite(group.RotationDeg) && Math.Abs(group.RotationDeg) > 0.0001)
                    {
                        childRotations = childRotations.Add(new RotationAround(
                            group.BoundsMm.CenterX,
                            group.BoundsMm.CenterY,
                            group.RotationDeg));
                    }

                    foreach (SceneNode child in group.Children)
                    {
                        CheckNodeRecursive(issues, child, page, pageIndex, safeDistMm, targetExportDpi, assetDimensionResolver, hasTextOverflow, childRotations);
                    }
                }

                break;

            case ImageNode img when assetDimensionResolver is not null:
                CheckAssetDpi(
                    issues,
                    pageIndex,
                    nodeId: img.Id,
                    slotId: null,
                    img.CurrentAssetId,
                    img.BoundsMm.Width,
                    img.BoundsMm.Height,
                    img.Crop,
                    targetExportDpi,
                    assetDimensionResolver);
                break;

            case ShapeNode shape when assetDimensionResolver is not null && shape.Fill is ImageShapeFill imgFill:
                CheckAssetDpi(
                    issues,
                    pageIndex,
                    nodeId: shape.Id,
                    slotId: null,
                    imgFill.CurrentAssetId,
                    shape.BoundsMm.Width,
                    shape.BoundsMm.Height,
                    imgFill.Crop,
                    targetExportDpi,
                    assetDimensionResolver);
                break;

            case TextNode text:
                if (text.WrapToFrame && hasTextOverflow?.Invoke(text) == true)
                {
                    issues.Add(new PreflightIssue(
                        pageIndex, text.Id, null, PreflightSeverity.Warning, PreflightIssueKind.TextFrameOverflow,
                        $"النص «{text.Name}» يتجاوز إطاره ولن يُطبع بالكامل. كبّر الإطار أو قلّل حجم الخط."));
                }

                double distMm = ComputeDistanceToTrim(
                    text.BoundsMm,
                    text.RotationDeg,
                    ancestorRotations,
                    page.WidthMm,
                    page.HeightMm);

                if (distMm < safeDistMm)
                {
                    issues.Add(new PreflightIssue(
                        PageIndex: pageIndex,
                        NodeId: text.Id,
                        SlotId: null,
                        Severity: PreflightSeverity.Warning,
                        Kind: PreflightIssueKind.TextNearTrimLine,
                        MessageAr: $"النص قريب جداً من خط القص ({distMm:F1} مم، الحد الآمن الموصى به {safeDistMm:F1} مم).",
                        DistanceToTrimMm: distMm));
                }

                break;
        }
    }

    private readonly record struct RotationAround(double CenterX, double CenterY, double Deg);

    private static double ComputeDistanceToTrim(
        RectMm bounds,
        double rotationDeg,
        ImmutableArray<RotationAround> ancestorRotations,
        double pageWidthMm,
        double pageHeightMm)
    {
        double[] xs = [bounds.X, bounds.Right, bounds.Right, bounds.X];
        double[] ys = [bounds.Y, bounds.Y, bounds.Bottom, bounds.Bottom];

        static void Rotate(double[] x, double[] y, double cx, double cy, double deg)
        {
            double rad = deg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            for (int i = 0; i < x.Length; i++)
            {
                double dx = x[i] - cx;
                double dy = y[i] - cy;
                x[i] = cx + (dx * cos) - (dy * sin);
                y[i] = cy + (dx * sin) + (dy * cos);
            }
        }

        if (double.IsFinite(rotationDeg) && Math.Abs(rotationDeg) > 0.0001)
        {
            Rotate(xs, ys, bounds.CenterX, bounds.CenterY, rotationDeg);
        }

        for (int i = ancestorRotations.Length - 1; i >= 0; i--)
        {
            RotationAround rotation = ancestorRotations[i];
            Rotate(xs, ys, rotation.CenterX, rotation.CenterY, rotation.Deg);
        }

        double minX = Math.Min(Math.Min(xs[0], xs[1]), Math.Min(xs[2], xs[3]));
        double maxX = Math.Max(Math.Max(xs[0], xs[1]), Math.Max(xs[2], xs[3]));
        double minY = Math.Min(Math.Min(ys[0], ys[1]), Math.Min(ys[2], ys[3]));
        double maxY = Math.Max(Math.Max(ys[0], ys[1]), Math.Max(ys[2], ys[3]));
        return Math.Min(
            Math.Min(minX, pageWidthMm - maxX),
            Math.Min(minY, pageHeightMm - maxY));
    }

    private static void CheckSlotAssetDpi(
        ImmutableArray<PreflightIssue>.Builder issues,
        int pageIndex,
        CollageSlot slot,
        double targetExportDpi,
        Func<AssetId, AssetPixelDimensions?> assetDimensionResolver)
    {
        if (slot.AssignedAssetId is not { IsEmpty: false } assetId)
        {
            return;
        }

        AssetPixelDimensions? dimsOpt = assetDimensionResolver(assetId);
        if (dimsOpt is not { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return;
        }

        double effDpi = CollageSlotMath.ComputeEffectiveDpi(dims, slot);
        if (effDpi < MinimumRecommendedPrintDpi)
        {
            static string Ltr(string value) => $"\u200E{value}\u200E";
            string targetHint = double.IsFinite(targetExportDpi) && targetExportDpi > 0.0
                ? $" · هدف التصدير {Ltr($"{targetExportDpi:F0} DPI")}"
                : string.Empty;
            string effDpiText = Ltr($"{effDpi:F0} DPI");
            string minDpiText = Ltr($"{MinimumRecommendedPrintDpi:F0} DPI");

            issues.Add(new PreflightIssue(
                PageIndex: pageIndex,
                NodeId: null,
                SlotId: slot.Id,
                Severity: PreflightSeverity.Warning,
                Kind: PreflightIssueKind.LowEffectiveImageDpi,
                MessageAr: $"دقة الصورة الفعّالة منخفضة ({effDpiText})، والحد الأدنى الموصى به للطباعة هو {minDpiText}{targetHint}.",
                EffectiveDpi: effDpi));
        }
    }

    private static void CheckAssetDpi(
        ImmutableArray<PreflightIssue>.Builder issues,
        int pageIndex,
        NodeId? nodeId,
        SlotId? slotId,
        AssetId assetId,
        double widthMm,
        double heightMm,
        CropSpec crop,
        double targetExportDpi,
        Func<AssetId, AssetPixelDimensions?> assetDimensionResolver,
        double zoomMultiplier = 1.0,
        CollageFitMode fitMode = CollageFitMode.Cover)
    {
        if (assetId.IsEmpty || widthMm <= 0.0 || heightMm <= 0.0)
        {
            return;
        }

        AssetPixelDimensions? dimsOpt = assetDimensionResolver(assetId);
        if (dimsOpt is not { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return;
        }

        double cropZoom = Math.Max(1.0, double.IsFinite(crop.Zoom) ? crop.Zoom : 1.0);
        double extraZoom = double.IsFinite(zoomMultiplier) && zoomMultiplier > 1.0 ? zoomMultiplier : 1.0;
        double drawWidthMm = widthMm;
        double drawHeightMm = heightMm;

        // Mirror SceneRenderer: Contain applies only at crop zoom <= 1.0001 and draws the image
        // fitted inside the slot (letterboxed), so its effective DPI uses the fitted dimensions.
        if (fitMode == CollageFitMode.Contain && crop.Zoom <= 1.0001)
        {
            double imageAspect = (double)dims.WidthPx / dims.HeightPx;
            double slotAspect = widthMm / heightMm;
            if (imageAspect > slotAspect)
            {
                drawWidthMm = widthMm;
                drawHeightMm = widthMm / imageAspect;
            }
            else
            {
                drawHeightMm = heightMm;
                drawWidthMm = heightMm * imageAspect;
            }

            extraZoom = 1.0;
        }

        double effectiveZoom = cropZoom * extraZoom;
        double dpiX = (dims.WidthPx / effectiveZoom) / (drawWidthMm / DomainMath.MmPerInch);
        double dpiY = (dims.HeightPx / effectiveZoom) / (drawHeightMm / DomainMath.MmPerInch);
        double effDpi = Math.Min(dpiX, dpiY);

        if (effDpi < MinimumRecommendedPrintDpi)
        {
            // LRM isolates keep numbers, × and the trailing period in LTR order inside the Arabic paragraph.
            static string Ltr(string value) => $"\u200E{value}\u200E";

            string targetHint = double.IsFinite(targetExportDpi) && targetExportDpi > 0.0
                ? $" · هدف التصدير {Ltr($"{targetExportDpi:F0} DPI")}"
                : string.Empty;

            string effDpiText = Ltr($"{effDpi:F0} DPI");
            string minDpiText = Ltr($"{MinimumRecommendedPrintDpi:F0} DPI");

            issues.Add(new PreflightIssue(
                PageIndex: pageIndex,
                NodeId: nodeId,
                SlotId: slotId,
                Severity: PreflightSeverity.Warning,
                Kind: PreflightIssueKind.LowEffectiveImageDpi,
                MessageAr: $"دقة الصورة الفعّالة منخفضة ({effDpiText})، والحد الأدنى الموصى به للطباعة هو {minDpiText}{targetHint}.",
                EffectiveDpi: effDpi));
        }
    }
}
