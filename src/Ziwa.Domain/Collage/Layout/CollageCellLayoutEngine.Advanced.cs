using System.Collections.Immutable;

namespace Ziwa.Domain.Collage;

public static partial class CollageCellLayoutEngine
{
    /// <summary>تقسيم خلية إلى عدة أجزاء متساوية (من 2 إلى 6) عمودياً أو أفقياً.</summary>
    public static bool TrySplitCellInto(
        ImmutableArray<NormalizedCellSpec> cells,
        int cellIndex,
        CollageSplitAxis axis,
        int parts,
        out ImmutableArray<NormalizedCellSpec> nextCells,
        out ImmutableArray<int> insertedIndices)
    {
        nextCells = cells;
        insertedIndices = [];
        int safeParts = System.Math.Clamp(parts, 2, 6);
        if (cells.IsDefaultOrEmpty ||
            cellIndex < 0 ||
            cellIndex >= cells.Length ||
            cells.Length + (safeParts - 1) > MaxCustomCells)
        {
            return false;
        }

        NormalizedCellSpec target = cells[cellIndex];
        double span = axis == CollageSplitAxis.Vertical ? target.Width : target.Height;
        if (span < MinSplitFraction * safeParts)
        {
            return false;
        }

        ImmutableArray<NormalizedCellSpec>.Builder builder = cells.ToBuilder();
        var added = ImmutableArray.CreateBuilder<int>(safeParts - 1);

        for (int i = 0; i < safeParts; i++)
        {
            double f0 = (double)i / safeParts;
            double f1 = (double)(i + 1) / safeParts;
            NormalizedCellSpec slice = axis == CollageSplitAxis.Vertical
                ? new NormalizedCellSpec(
                    target.Left + (span * f0),
                    target.Top,
                    target.Left + (span * f1),
                    target.Bottom)
                : new NormalizedCellSpec(
                    target.Left,
                    target.Top + (span * f0),
                    target.Right,
                    target.Top + (span * f1));

            if (i == 0)
            {
                builder[cellIndex] = slice;
            }
            else
            {
                int insertAt = cellIndex + i;
                builder.Insert(insertAt, slice);
                added.Add(insertAt);
            }
        }

        nextCells = builder.ToImmutable();
        insertedIndices = added.ToImmutable();
        return true;
    }

    /// <summary>تدوير بنية الخلايا المعيارية 90 درجة باتجاه عقارب الساعة.</summary>
    public static ImmutableArray<NormalizedCellSpec> RotateCells90Cw(ImmutableArray<NormalizedCellSpec> cells)
    {
        if (cells.IsDefaultOrEmpty)
        {
            return cells;
        }

        return [.. cells.Select(c => new NormalizedCellSpec(
            System.Math.Clamp(1.0 - c.Bottom, 0.0, 1.0),
            System.Math.Clamp(c.Left, 0.0, 1.0),
            System.Math.Clamp(1.0 - c.Top, 0.0, 1.0),
            System.Math.Clamp(c.Right, 0.0, 1.0)))];
    }

    /// <summary>إضافة صف جديد كامل العرض أسفل التخطيط الحالي مع ضغط الصفوف القائمة تناسبياً.</summary>
    public static bool TryAppendRow(
        ImmutableArray<NormalizedCellSpec> cells,
        double newBandFraction,
        out ImmutableArray<NormalizedCellSpec> nextCells,
        out int insertedIndex)
    {
        nextCells = cells;
        insertedIndex = -1;
        if (cells.IsDefaultOrEmpty || cells.Length >= MaxCustomCells)
        {
            return false;
        }

        double f = double.IsFinite(newBandFraction) ? System.Math.Clamp(newBandFraction, 0.12, 0.5) : 0.28;
        double scale = 1.0 - f;

        double minHeight = cells.Min(c => c.Height) * scale;
        if (minHeight < MinSplitFraction)
        {
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<NormalizedCellSpec>(cells.Length + 1);
        foreach (NormalizedCellSpec c in cells)
        {
            builder.Add(c with { Top = c.Top * scale, Bottom = c.Bottom * scale });
        }

        insertedIndex = builder.Count;
        builder.Add(new NormalizedCellSpec(0.0, scale, 1.0, 1.0));
        nextCells = builder.ToImmutable();
        return true;
    }

    /// <summary>إضافة عمود جديد كامل الارتفاع يمين التخطيط الحالي مع ضغط الأعمدة القائمة تناسبياً.</summary>
    public static bool TryAppendColumn(
        ImmutableArray<NormalizedCellSpec> cells,
        double newBandFraction,
        out ImmutableArray<NormalizedCellSpec> nextCells,
        out int insertedIndex)
    {
        nextCells = cells;
        insertedIndex = -1;
        if (cells.IsDefaultOrEmpty || cells.Length >= MaxCustomCells)
        {
            return false;
        }

        double f = double.IsFinite(newBandFraction) ? System.Math.Clamp(newBandFraction, 0.12, 0.5) : 0.28;
        double scale = 1.0 - f;

        double minWidth = cells.Min(c => c.Width) * scale;
        if (minWidth < MinSplitFraction)
        {
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<NormalizedCellSpec>(cells.Length + 1);
        foreach (NormalizedCellSpec c in cells)
        {
            builder.Add(c with { Left = c.Left * scale, Right = c.Right * scale });
        }

        insertedIndex = builder.Count;
        builder.Add(new NormalizedCellSpec(scale, 0.0, 1.0, 1.0));
        nextCells = builder.ToImmutable();
        return true;
    }

    /// <summary>يجد أقرب خلية مجاورة مكانياً في الاتجاه المحدد للتنقل والتبديل بلوحة المفاتيح.</summary>
    public static int FindAdjacentCellIndex(
        ImmutableArray<Ziwa.Domain.Primitives.RectMm> rects,
        int currentIndex,
        CollageMergeDirection direction)
    {
        if (rects.IsDefaultOrEmpty || currentIndex < 0 || currentIndex >= rects.Length || rects.Length < 2)
        {
            return -1;
        }

        Ziwa.Domain.Primitives.RectMm cur = rects[currentIndex];
        int bestIndex = -1;
        double bestScore = double.PositiveInfinity;

        for (int i = 0; i < rects.Length; i++)
        {
            if (i == currentIndex)
            {
                continue;
            }

            Ziwa.Domain.Primitives.RectMm other = rects[i];
            double dx = other.CenterX - cur.CenterX;
            double dy = other.CenterY - cur.CenterY;

            bool inDirection = direction switch
            {
                CollageMergeDirection.Right => dx > 0.5 && other.Right > cur.Right + 0.1,
                CollageMergeDirection.Left => dx < -0.5 && other.X < cur.X - 0.1,
                CollageMergeDirection.Down => dy > 0.5 && other.Bottom > cur.Bottom + 0.1,
                CollageMergeDirection.Up => dy < -0.5 && other.Y < cur.Y - 0.1,
                _ => false,
            };

            if (!inDirection)
            {
                continue;
            }

            double primary = direction is CollageMergeDirection.Right or CollageMergeDirection.Left ? System.Math.Abs(dx) : System.Math.Abs(dy);
            double secondary = direction is CollageMergeDirection.Right or CollageMergeDirection.Left ? System.Math.Abs(dy) : System.Math.Abs(dx);

            double overlap = direction is CollageMergeDirection.Right or CollageMergeDirection.Left
                ? System.Math.Min(cur.Bottom, other.Bottom) - System.Math.Max(cur.Y, other.Y)
                : System.Math.Min(cur.Right, other.Right) - System.Math.Max(cur.X, other.X);

            double overlapPenalty = overlap > 0.5 ? 0.0 : 400.0;
            double score = primary + (secondary * 1.65) + overlapPenalty;
            if (score < bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    /// <summary>يعيد سلسلة تخطيطات ذكية بديلة لنفس عدد الصور لدعم التدوير بينها بضغطات متتابعة.</summary>
    public static ImmutableArray<CollageGridSpec> GetSmartVariantSpecsForPhotoCount(
        int photoCount,
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec referenceSpec)
    {
        ArgumentNullException.ThrowIfNull(referenceSpec);
        int count = System.Math.Max(1, photoCount);
        bool isLandscape = pageWidthMm > pageHeightMm * 1.08;

        CollageGridSpec ApplyRef(CollageGridSpec spec) => spec with
        {
            GapXMm = referenceSpec.GapXMm,
            GapYMm = referenceSpec.GapYMm,
            MarginMm = referenceSpec.MarginMm,
            CustomMargins = referenceSpec.CustomMargins,
            Alignment = referenceSpec.Alignment,
            ShowPrintCutGuides = referenceSpec.ShowPrintCutGuides,
            CutGuideStyle = referenceSpec.CutGuideStyle,
            SheetBorder = referenceSpec.SheetBorder,
            SheetBackgroundColor = referenceSpec.SheetBackgroundColor,
            SheetCornerRadiusMm = referenceSpec.SheetCornerRadiusMm,
        };

        CollageGridSpec[] variants = count switch
        {
            1 => [referenceSpec with { PresetId = "smart-1", SizingMode = CollageSizingMode.FitGridToPaper, Rows = 1, Columns = 1, MixedBands = default, CustomCells = default }],
            2 => isLandscape
                ? [CollagePresets.CreativeDuoSide1x2, CollagePresets.CreativeStoryStack2x1]
                : [CollagePresets.CreativeStoryStack2x1, CollagePresets.CreativeDuoSide1x2],
            3 => isLandscape
                ? [CollagePresets.CreativeHeroSide1x2, CollagePresets.CreativeTriptych3x1, CollagePresets.CreativePanoramaStack3, CollagePresets.CreativePolaroidTrio3]
                : [CollagePresets.CreativeHeroTop1x2, CollagePresets.CreativePanoramaStack3, CollagePresets.CreativeTriptych3x1, CollagePresets.CreativePolaroidTrio3],
            4 => [CollagePresets.Custom2x2Fit, CollagePresets.CreativeBento4, CollagePresets.CreativeMagazine1Plus3, CollagePresets.CreativeDiagonalFeature4, CollagePresets.CreativeFilmStrip1x4],
            5 => [CollagePresets.CreativeCenterMosaic5, CollagePresets.CreativeGoldenSpiral5],
            6 => isLandscape
                ? [CollagePresets.CreativeEditorialShowcase6, CollagePresets.CreativeGrid2x3Fit]
                : [CollagePresets.CreativeGrid2x3Fit, CollagePresets.CreativeEditorialShowcase6],
            7 => [CollagePresets.CreativeGallery7, CollagePresets.Custom3x3Fit],
            8 => [CollagePresets.CreativeGrid2x4Fit, CollagePresets.Custom3x3Fit],
            9 => [CollagePresets.Custom3x3Fit],
            _ => [BuildBalancedUniformFit(count, isLandscape, referenceSpec)],
        };

        return [.. variants.Select(ApplyRef)];
    }
}
