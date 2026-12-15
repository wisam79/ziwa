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

                bool swapsAxes = slot.QuarterTurns is 1 or 3;
                double logicalW = swapsAxes ? slot.BoundsMm.Height : slot.BoundsMm.Width;
                double logicalH = swapsAxes ? slot.BoundsMm.Width : slot.BoundsMm.Height;

                double rotationRad = slot.RotationDeg * Math.PI / 180.0;
                double rotationZoomFactor = double.IsFinite(slot.RotationDeg)
                    ? Math.Abs(Math.Cos(rotationRad)) + Math.Abs(Math.Sin(rotationRad))
                    : 1.0;

                CheckAssetDpi(
                    issues,
                    pageIndex,
                    nodeId: null,
                    slotId: slot.Id,
                    assetId,
                    logicalW,
                    logicalH,
                    slot.EffectiveCrop,
                    targetExportDpi,
                    assetDimensionResolver,
                    rotationZoomFactor);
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
                CheckNodeRecursive(issues, node, page, pageIndex, safeDistMm, targetExportDpi, assetDimensionResolver, hasTextOverflow);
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
        Func<TextNode, bool>? hasTextOverflow)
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
                    foreach (SceneNode child in group.Children)
                    {
                        CheckNodeRecursive(issues, child, page, pageIndex, safeDistMm, targetExportDpi, assetDimensionResolver, hasTextOverflow);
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

                RectMm b = text.BoundsMm;
                double distMm = Math.Min(
                    Math.Min(b.X, page.WidthMm - b.Right),
                    Math.Min(b.Y, page.HeightMm - b.Bottom));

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
        double zoomMultiplier = 1.0)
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
        double effectiveZoom = cropZoom * extraZoom;
        double dpiX = (dims.WidthPx / effectiveZoom) / (widthMm / DomainMath.MmPerInch);
        double dpiY = (dims.HeightPx / effectiveZoom) / (heightMm / DomainMath.MmPerInch);
        double effDpi = Math.Min(dpiX, dpiY);

        if (effDpi < MinimumRecommendedPrintDpi)
        {
            string targetHint = double.IsFinite(targetExportDpi) && targetExportDpi > 0.0
                ? $" (هدف التصدير {targetExportDpi:F0} DPI)"
                : string.Empty;

            issues.Add(new PreflightIssue(
                PageIndex: pageIndex,
                NodeId: nodeId,
                SlotId: slotId,
                Severity: PreflightSeverity.Warning,
                Kind: PreflightIssueKind.LowEffectiveImageDpi,
                MessageAr: $"دقة الصورة الفعّالة منخفضة ({effDpi:F0} DPI)، والحد الأدنى الموصى به للطباعة هو {MinimumRecommendedPrintDpi:F0} DPI{targetHint}.",
                EffectiveDpi: effDpi));
        }
    }
}
