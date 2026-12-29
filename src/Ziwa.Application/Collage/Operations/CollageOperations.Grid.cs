using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
    public static ZiwaDocument EnableOrUpdateCollageSpec(ZiwaDocument doc, CollageGridSpec spec)
    {
        PageModel page = doc.ActivePage;
        CollageLayoutModel nextLayout = PhysicalGridBuilder.BuildOrReflowLayout(
            page.WidthMm,
            page.HeightMm,
            spec,
            page.CollageLayout);

        PageModel nextPage = page with { CollageLayout = nextLayout };
        return UpdateActivePage(doc with { Mode = EditorWorkflow.Collage }, nextPage);
    }

    public static ZiwaDocument ApplyCollageSpecToAllPages(ZiwaDocument doc, CollageGridSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (doc.Pages.IsDefaultOrEmpty)
        {
            return doc;
        }

        var nextPages = ImmutableArray.CreateBuilder<PageModel>(doc.Pages.Length);
        foreach (PageModel page in doc.Pages)
        {
            CollageLayoutModel nextLayout = PhysicalGridBuilder.BuildOrReflowLayout(
                page.WidthMm,
                page.HeightMm,
                spec,
                page.CollageLayout);
            nextPages.Add(page with { CollageLayout = nextLayout });
        }

        return doc with
        {
            Mode = EditorWorkflow.Collage,
            Pages = nextPages.ToImmutable(),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static ZiwaDocument AutoPackMaxCellsOnSheet(ZiwaDocument doc, bool allowCellTranspose = true)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageGridSpec packedSpec = PhysicalGridBuilder.ComputeMaxFittingSpec(
            doc.ActivePage.WidthMm,
            doc.ActivePage.HeightMm,
            layout.Spec,
            allowCellTranspose);

        ZiwaDocument updated = EnableOrUpdateCollageSpec(doc, packedSpec);
        return AutoDistributePendingToSlots(updated);
    }

    public static ZiwaDocument TransposeGrid(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageGridSpec s = layout.Spec;
        ImmutableArray<MixedRowBandSpec> transposedBands = default;
        if (!s.MixedBands.IsDefaultOrEmpty)
        {
            var bands = ImmutableArray.CreateBuilder<MixedRowBandSpec>(s.MixedBands.Length);
            foreach (MixedRowBandSpec band in s.MixedBands)
            {
                bands.Add(new MixedRowBandSpec(
                    Columns: band.Rows,
                    CellWidthMm: band.CellHeightMm,
                    CellHeightMm: band.CellWidthMm,
                    Rows: band.Columns));
            }

            transposedBands = bands.ToImmutable();
        }

        ImmutableArray<NormalizedCellSpec> transposedCustom = !s.CustomCells.IsDefaultOrEmpty
            ? CollageCellLayoutEngine.TransposeCells(s.CustomCells)
            : default;

        CollageGridSpec transposed = s with
        {
            PresetId = "custom",
            Rows = s.Columns,
            Columns = s.Rows,
            CellWidthMm = s.CellHeightMm,
            CellHeightMm = s.CellWidthMm,
            GapXMm = s.GapYMm,
            GapYMm = s.GapXMm,
            MixedBands = transposedBands,
            MixedOrientation = s.MixedOrientation == MixedBandsOrientation.VerticalColumns
                ? MixedBandsOrientation.HorizontalRows
                : MixedBandsOrientation.VerticalColumns,
            CustomCells = transposedCustom,
        };

        return EnableOrUpdateCollageSpec(doc, transposed);
    }

    public static ZiwaDocument UpdateCollageLayoutStyle(
        ZiwaDocument doc,
        double? gapXMm = null,
        double? gapYMm = null,
        double? marginMm = null,
        GridAlignment9? alignment = null,
        CollageSizingMode? sizingMode = null,
        double? cellWidthMm = null,
        double? cellHeightMm = null,
        bool? showPrintCutGuides = null)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageGridSpec s = layout.Spec;
        CollageGridSpec nextSpec = s with
        {
            GapXMm = gapXMm is { } gx && double.IsFinite(gx) ? DomainMath.Clamp(gx, 0.0, 25.0) : s.GapXMm,
            GapYMm = gapYMm is { } gy && double.IsFinite(gy) ? DomainMath.Clamp(gy, 0.0, 25.0) : s.GapYMm,
            MarginMm = marginMm is { } m && double.IsFinite(m) ? DomainMath.Clamp(m, 0.0, 30.0) : s.MarginMm,
            Alignment = alignment is { } al && Enum.IsDefined(al) ? al : s.Alignment,
            SizingMode = sizingMode is { } sm && Enum.IsDefined(sm) ? sm : s.SizingMode,
            CellWidthMm = cellWidthMm is { } cw && double.IsFinite(cw) ? DomainMath.Clamp(cw, 10.0, 250.0) : s.CellWidthMm,
            CellHeightMm = cellHeightMm is { } ch && double.IsFinite(ch) ? DomainMath.Clamp(ch, 10.0, 250.0) : s.CellHeightMm,
            ShowPrintCutGuides = showPrintCutGuides ?? s.ShowPrintCutGuides,
        };

        if (Equals(nextSpec, s))
        {
            return doc;
        }

        return EnableOrUpdateCollageSpec(doc, nextSpec);
    }

    public static ZiwaDocument EqualizeCollageCells(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length < 2)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        ImmutableArray<NormalizedCellSpec> equalized = CollageCellLayoutEngine.EqualizeCells(materialized.CustomCells);
        return ApplyCustomCellsPreservingSlots(doc, layout, materialized with { PresetId = "custom", CustomCells = equalized });
    }

    public static ZiwaDocument MirrorCollageLayout(ZiwaDocument doc, bool horizontal)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length < 2)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        ImmutableArray<NormalizedCellSpec> mirrored = horizontal
            ? CollageCellLayoutEngine.MirrorHorizontal(materialized.CustomCells)
            : CollageCellLayoutEngine.MirrorVertical(materialized.CustomCells);

        return ApplyCustomCellsPreservingSlots(doc, layout, materialized with { PresetId = "custom", CustomCells = mirrored });
    }

    public static ZiwaDocument SetPrintCutGuides(ZiwaDocument doc, bool enabled)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Spec.ShowPrintCutGuides == enabled)
        {
            return doc;
        }

        return ReplaceCollageLayout(doc, layout with { Spec = layout.Spec with { ShowPrintCutGuides = enabled } });
    }

    public static ZiwaDocument SmartFitLayoutForPhotoCount(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int filledCount = layout.Slots.Count(s => s.AssignedAssetId is { IsEmpty: false });
        int pendingCount = layout.PendingAssets.IsDefaultOrEmpty ? 0 : layout.PendingAssets.Count(a => !a.IsEmpty);
        int totalPhotos = filledCount + pendingCount;
        if (totalPhotos <= 0)
        {
            totalPhotos = layout.Slots.Length;
        }

        ZiwaDocument compacted = CompactFilledSlots(doc);
        CollageGridSpec smartSpec = CollageCellLayoutEngine.BuildSmartSpecForPhotoCount(
            totalPhotos,
            doc.ActivePage.WidthMm,
            doc.ActivePage.HeightMm,
            layout.Spec);

        ZiwaDocument updated = EnableOrUpdateCollageSpec(compacted, smartSpec);
        return AutoDistributePendingToSlots(updated);
    }

    public static ZiwaDocument ReflowAllPagesCollageAfterPaperChange(ZiwaDocument doc)
    {
        if (doc.Pages.IsDefaultOrEmpty)
        {
            return doc;
        }

        bool anyChanged = false;
        var nextPages = ImmutableArray.CreateBuilder<PageModel>(doc.Pages.Length);
        foreach (PageModel page in doc.Pages)
        {
            if (page.CollageLayout is { } layout)
            {
                CollageLayoutModel reflowed = PhysicalGridBuilder.BuildOrReflowLayout(
                    page.WidthMm,
                    page.HeightMm,
                    layout.Spec,
                    layout);
                nextPages.Add(page with { CollageLayout = reflowed });
                anyChanged = true;
            }
            else
            {
                nextPages.Add(page);
            }
        }

        return anyChanged
            ? doc with { Pages = nextPages.ToImmutable(), UpdatedAtUtc = DateTimeOffset.UtcNow }
            : doc;
    }

    public static ZiwaDocument DisableCollageGrid(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is null)
        {
            return doc;
        }

        PageModel nextPage = doc.ActivePage with { CollageLayout = null };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage);
        EditorWorkflow nextMode = nextPages.Any(p => p.CollageLayout is not null)
            ? EditorWorkflow.Collage
            : EditorWorkflow.Freeform;

        return doc with
        {
            Mode = nextMode,
            Pages = nextPages,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }
}
