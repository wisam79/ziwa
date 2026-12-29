using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Validation;

public static partial class SchemaValidator
{
    private static void ValidatePage(PageModel? page, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (page is null)
        {
            errors.Add($"{prefix}: page cannot be null.");
            return;
        }

        if (page.Id.IsEmpty)
        {
            errors.Add($"{prefix}.Id cannot be empty.");
        }

        if (!IsFinitePositive(page.WidthMm) || page.WidthMm > MaxPageDimensionMm)
        {
            errors.Add($"{prefix}.WidthMm must be finite within (0, {MaxPageDimensionMm}].");
        }

        if (!IsFinitePositive(page.HeightMm) || page.HeightMm > MaxPageDimensionMm)
        {
            errors.Add($"{prefix}.HeightMm must be finite within (0, {MaxPageDimensionMm}].");
        }

        if (!IsFiniteNonNegative(page.BleedMm) || page.BleedMm > MaxBleedMm)
        {
            errors.Add($"{prefix}.BleedMm must be finite within [0, {MaxBleedMm}].");
        }

        if (!IsFiniteNonNegative(page.SafeMarginMm))
        {
            errors.Add($"{prefix}.SafeMarginMm must be finite and >= 0.");
        }

        ValidateBackground(page.Background, $"{prefix}.Background", errors);
        ValidateCollageLayout(page.CollageLayout, page.WidthMm, page.HeightMm, $"{prefix}.CollageLayout", errors);

        if (page.Nodes.IsDefault)
        {
            errors.Add($"{prefix}.Nodes cannot be default.");
        }
        else if (page.Nodes.Length > MaxNodes)
        {
            errors.Add($"{prefix}.Nodes contains too many nodes.");
        }
        else
        {
            for (int i = 0; i < page.Nodes.Length; i++)
            {
                ValidateNode(page.Nodes[i], $"{prefix}.Nodes[{i}]", errors, depth: 0);
            }
        }
    }

    private static void ValidateBackground(BackgroundSpec? background, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (background is null)
        {
            errors.Add($"{prefix} cannot be null.");
            return;
        }

        if (background is not (SolidBackground or LinearGradientBackground or RadialGradientBackground or TransparentBackground))
        {
            errors.Add($"{prefix}: unsupported background type.");
        }

        if (background is LinearGradientBackground linear && !double.IsFinite(linear.AngleDeg))
        {
            errors.Add($"{prefix}.AngleDeg must be finite.");
        }
    }

    private static void ValidateCollageLayout(
        CollageLayoutModel? layout,
        double pageWidthMm,
        double pageHeightMm,
        string prefix,
        ImmutableArray<string>.Builder errors)
    {
        if (layout is null)
        {
            return;
        }

        if (layout.Spec is null)
        {
            errors.Add($"{prefix}.Spec cannot be null.");
        }
        else
        {
            if (!Enum.IsDefined(layout.Spec.SizingMode)) { errors.Add($"{prefix}.Spec.SizingMode is unsupported."); }
            if (!Enum.IsDefined(layout.Spec.Alignment)) { errors.Add($"{prefix}.Spec.Alignment is unsupported."); }
            if (!Enum.IsDefined(layout.Spec.MixedOrientation)) { errors.Add($"{prefix}.Spec.MixedOrientation is unsupported."); }
            if (!Enum.IsDefined(layout.Spec.CutGuideStyle)) { errors.Add($"{prefix}.Spec.CutGuideStyle is unsupported."); }
            if (layout.Spec.CustomMargins is { } cm &&
                (!IsFiniteNonNegative(cm.Top) || cm.Top > MaxPageDimensionMm ||
                 !IsFiniteNonNegative(cm.Right) || cm.Right > MaxPageDimensionMm ||
                 !IsFiniteNonNegative(cm.Bottom) || cm.Bottom > MaxPageDimensionMm ||
                 !IsFiniteNonNegative(cm.Left) || cm.Left > MaxPageDimensionMm))
            {
                errors.Add($"{prefix}.Spec.CustomMargins must be finite within [0, {MaxPageDimensionMm}].");
            }

            if (!IsFiniteNonNegative(layout.Spec.SheetCornerRadiusMm) || layout.Spec.SheetCornerRadiusMm > MaxPageDimensionMm)
            {
                errors.Add($"{prefix}.Spec.SheetCornerRadiusMm must be finite within [0, {MaxPageDimensionMm}].");
            }

            ValidateStroke(layout.Spec.SheetBorder, $"{prefix}.Spec.SheetBorder", errors);
            if (layout.Spec.Rows < 1 || layout.Spec.Columns < 1 ||
                layout.Spec.Rows > CollageCellLayoutEngine.MaxCustomCells ||
                layout.Spec.Columns > CollageCellLayoutEngine.MaxCustomCells)
            {
                errors.Add($"{prefix}.Spec.Rows and Columns must be within [1, {CollageCellLayoutEngine.MaxCustomCells}].");
            }

            if (!IsFinitePositive(layout.Spec.CellWidthMm) || layout.Spec.CellWidthMm > MaxPageDimensionMm ||
                !IsFinitePositive(layout.Spec.CellHeightMm) || layout.Spec.CellHeightMm > MaxPageDimensionMm)
            {
                errors.Add($"{prefix}.Spec cell dimensions must be finite within (0, {MaxPageDimensionMm}].");
            }

            if (!IsFiniteNonNegative(layout.Spec.GapXMm) || layout.Spec.GapXMm > MaxPageDimensionMm ||
                !IsFiniteNonNegative(layout.Spec.GapYMm) || layout.Spec.GapYMm > MaxPageDimensionMm ||
                !IsFiniteNonNegative(layout.Spec.MarginMm) || layout.Spec.MarginMm > MaxPageDimensionMm)
            {
                errors.Add($"{prefix}.Spec gaps and margin must be finite within [0, {MaxPageDimensionMm}].");
            }

            if (!layout.Spec.MixedBands.IsDefaultOrEmpty)
            {
                for (int b = 0; b < layout.Spec.MixedBands.Length; b++)
                {
                    MixedRowBandSpec band = layout.Spec.MixedBands[b];
                    if (band is null || band.Columns < 1 || band.Rows < 1 ||
                        !IsFinitePositive(band.CellWidthMm) || !IsFinitePositive(band.CellHeightMm))
                    {
                        errors.Add($"{prefix}.Spec.MixedBands[{b}] must have finite positive cell size and counts >= 1.");
                    }
                }
            }

            if (!layout.Spec.CustomCells.IsDefaultOrEmpty)
            {
                if (layout.Spec.CustomCells.Length > CollageCellLayoutEngine.MaxCustomCells)
                {
                    errors.Add($"{prefix}.Spec.CustomCells exceeds maximum allowed cell count ({CollageCellLayoutEngine.MaxCustomCells}).");
                }

                for (int c = 0; c < layout.Spec.CustomCells.Length; c++)
                {
                    NormalizedCellSpec cell = layout.Spec.CustomCells[c];
                    if (cell is null ||
                        !double.IsFinite(cell.Left) || !double.IsFinite(cell.Top) ||
                        !double.IsFinite(cell.Right) || !double.IsFinite(cell.Bottom) ||
                        cell.Left < -1e-6 || cell.Top < -1e-6 ||
                        cell.Right > 1.0 + 1e-6 || cell.Bottom > 1.0 + 1e-6 ||
                        cell.Right <= cell.Left + 1e-6 || cell.Bottom <= cell.Top + 1e-6)
                    {
                        errors.Add($"{prefix}.Spec.CustomCells[{c}] must have finite normalized bounds within [0, 1] with Left < Right and Top < Bottom.");
                    }
                }
            }
        }

        if (layout.Slots.IsDefault)
        {
            errors.Add($"{prefix}.Slots cannot be default.");
            return;
        }

        var seenSlotIds = new HashSet<SlotId>();
        var seenSlotIndexes = new HashSet<int>();
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            CollageSlot? slot = layout.Slots[i];
            string slotPrefix = $"{prefix}.Slots[{i}]";
            if (slot is null) { errors.Add($"{slotPrefix}: slot cannot be null."); continue; }

            if (!seenSlotIds.Add(slot.Id))
            {
                errors.Add($"{slotPrefix}.Id is duplicated.");
            }

            if (!seenSlotIndexes.Add(slot.Index))
            {
                errors.Add($"{slotPrefix}.Index is duplicated.");
            }
            if (!Enum.IsDefined(slot.Mask)) { errors.Add($"{slotPrefix}.Mask is unsupported."); }
            if (!Enum.IsDefined(slot.FitMode)) { errors.Add($"{slotPrefix}.FitMode is unsupported."); }
            if (slot.Id.IsEmpty)
            {
                errors.Add($"{slotPrefix}.Id cannot be empty.");
            }

            if (!double.IsFinite(slot.BoundsMm.X) || !double.IsFinite(slot.BoundsMm.Y) ||
                !IsFinitePositive(slot.BoundsMm.Width) || !IsFinitePositive(slot.BoundsMm.Height) ||
                slot.BoundsMm.Width < PhysicalGridBuilder.MinCellSizeMm - 1e-6 ||
                slot.BoundsMm.Height < PhysicalGridBuilder.MinCellSizeMm - 1e-6)
            {
                errors.Add($"{slotPrefix}.BoundsMm must be finite and >= {PhysicalGridBuilder.MinCellSizeMm}mm.");
            }
            else if (double.IsFinite(pageWidthMm) && double.IsFinite(pageHeightMm) &&
                     (slot.BoundsMm.X < -1e-4 || slot.BoundsMm.Y < -1e-4 ||
                      slot.BoundsMm.Right > pageWidthMm + 1e-4 || slot.BoundsMm.Bottom > pageHeightMm + 1e-4))
            {
                errors.Add($"{slotPrefix}.BoundsMm must fit within page bounds.");
            }

            if (slot.Crop is not null)
            {
                ValidateCrop(slot.Crop, $"{slotPrefix}.Crop", errors);
            }

            if (slot.QuarterTurns < 0 || slot.QuarterTurns > 3)
            {
                errors.Add($"{slotPrefix}.QuarterTurns must be within [0, 3].");
            }

            if (!IsFiniteNonNegative(slot.CornerRadiusMm))
            {
                errors.Add($"{slotPrefix}.CornerRadiusMm must be finite and >= 0.");
            }

            if (!IsFiniteNonNegative(slot.InnerPaddingMm) || slot.InnerPaddingMm > MaxPageDimensionMm)
            {
                errors.Add($"{slotPrefix}.InnerPaddingMm must be finite within [0, {MaxPageDimensionMm}].");
            }

            if (!IsFiniteNonNegative(slot.BottomMatExtraMm) || slot.BottomMatExtraMm > MaxPageDimensionMm)
            {
                errors.Add($"{slotPrefix}.BottomMatExtraMm must be finite within [0, {MaxPageDimensionMm}].");
            }

            if (slot.Caption is { Length: > 200 })
            {
                errors.Add($"{slotPrefix}.Caption cannot exceed 200 characters.");
            }

            if (!Enum.IsDefined(slot.Shape))
            {
                errors.Add($"{slotPrefix}.Shape is unsupported.");
            }

            if (slot.CustomCornerRadii is { } ccr &&
                (!IsFiniteNonNegative(ccr.TopLeft) || !IsFiniteNonNegative(ccr.TopRight) ||
                 !IsFiniteNonNegative(ccr.BottomRight) || !IsFiniteNonNegative(ccr.BottomLeft)))
            {
                errors.Add($"{slotPrefix}.CustomCornerRadii values must be finite and >= 0.");
            }

            if (!double.IsFinite(slot.FrameRotationDeg) || slot.FrameRotationDeg < -180.0 || slot.FrameRotationDeg > 180.0)
            {
                errors.Add($"{slotPrefix}.FrameRotationDeg must be finite within [-180, 180].");
            }

            if (!double.IsFinite(slot.FrameScale) ||
                (System.Math.Abs(slot.FrameScale) > 1e-6 && (slot.FrameScale < 0.25 || slot.FrameScale > 2.5)))
            {
                errors.Add($"{slotPrefix}.FrameScale must be 0 (default) or finite within [0.25, 2.5].");
            }

            if (!double.IsFinite(slot.OffsetXMm) || System.Math.Abs(slot.OffsetXMm) > MaxPageDimensionMm ||
                !double.IsFinite(slot.OffsetYMm) || System.Math.Abs(slot.OffsetYMm) > MaxPageDimensionMm)
            {
                errors.Add($"{slotPrefix}.OffsetXMm/OffsetYMm must be finite within [-{MaxPageDimensionMm}, {MaxPageDimensionMm}].");
            }

            if (!double.IsFinite(slot.RotationDeg) || slot.RotationDeg < -180.0 || slot.RotationDeg > 180.0)
            {
                errors.Add($"{slotPrefix}.RotationDeg must be finite within [-180, 180].");
            }

            if (slot.Opacity is { } slotOpacity &&
                (!double.IsFinite(slotOpacity) || slotOpacity < 0.0 || slotOpacity > 1.0))
            {
                errors.Add($"{slotPrefix}.Opacity must be finite within [0, 1].");
            }

            if (slot.AssignedAssetId is { } assigned &&
                (assigned.IsEmpty || assigned.Value.StartsWith("svg-", StringComparison.Ordinal)))
            {
                errors.Add($"{slotPrefix}.AssignedAssetId must identify a non-empty raster asset.");
            }

            if (slot.OriginalAssetId is { } original &&
                (original.IsEmpty || original.Value.StartsWith("svg-", StringComparison.Ordinal)))
            {
                errors.Add($"{slotPrefix}.OriginalAssetId must identify a non-empty raster asset.");
            }

            ValidateFilters(slot.Filters, $"{slotPrefix}.Filters", errors);
            ValidateStroke(slot.Border, $"{slotPrefix}.Border", errors);
            ValidateShadow(slot.Shadow, $"{slotPrefix}.Shadow", errors);
        }

        if (!layout.PendingAssets.IsDefaultOrEmpty)
        {
            for (int i = 0; i < layout.PendingAssets.Length; i++)
            {
                AssetId pending = layout.PendingAssets[i];
                if (pending.IsEmpty || pending.Value.StartsWith("svg-", StringComparison.Ordinal))
                {
                    errors.Add($"{prefix}.PendingAssets[{i}] must identify a non-empty raster asset.");
                }
            }
        }
    }
}
