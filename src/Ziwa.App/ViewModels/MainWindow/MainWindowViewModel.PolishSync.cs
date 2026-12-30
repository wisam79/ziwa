using System.Collections.Immutable;
using Avalonia.Media;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private void SyncInspectorPolishFields()
    {
        _isSyncingInspectorFields = true;
        try
        {
            PageWidthInputMm = ActivePage.WidthMm;
            PageHeightInputMm = ActivePage.HeightMm;
            PageBleedInputMm = ActivePage.BleedMm;
            SelectedPaperPreset = AvailablePaperPresets.FirstOrDefault(p =>
                Math.Abs(p.WidthMm - ActivePage.WidthMm) < 0.5 &&
                Math.Abs(p.HeightMm - ActivePage.HeightMm) < 0.5);

            if (ActivePage.CollageLayout is { } layout)
            {
                if (!Equals(_syncedCollageSpec, layout.Spec))
                {
                    CollageGridSpec? prevSpec = _syncedCollageSpec;
                    CollageGridSpec nextSpec = layout.Spec;
                    _syncedCollageSpec = nextSpec;

                    if (prevSpec is null || !string.Equals(prevSpec.PresetId, nextSpec.PresetId, StringComparison.OrdinalIgnoreCase))
                    {
                        SelectedCollagePresetOption = AvailableCollagePresetOptions.FirstOrDefault(p =>
                            string.Equals(p.PresetId, nextSpec.PresetId, StringComparison.OrdinalIgnoreCase));
                    }

                    if (prevSpec is null || prevSpec.SizingMode != nextSpec.SizingMode)
                    {
                        SelectedCollageSizingOption = AvailableCollageSizingOptions.FirstOrDefault(s => s.Mode == nextSpec.SizingMode)
                            ?? AvailableCollageSizingOptions[0];
                    }

                    if (prevSpec is null || prevSpec.Alignment != nextSpec.Alignment)
                    {
                        SelectedCollageAlignmentOption = AvailableCollageAlignmentOptions.FirstOrDefault(a => a.Alignment == nextSpec.Alignment)
                            ?? AvailableCollageAlignmentOptions[0];
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.CellWidthMm - nextSpec.CellWidthMm) > 0.0001)
                    {
                        CollageCellWidthInputMm = Math.Round(nextSpec.CellWidthMm, 1);
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.CellHeightMm - nextSpec.CellHeightMm) > 0.0001)
                    {
                        CollageCellHeightInputMm = Math.Round(nextSpec.CellHeightMm, 1);
                    }

                    if (prevSpec is null || prevSpec.Rows != nextSpec.Rows)
                    {
                        CollageRowsInput = nextSpec.Rows;
                    }

                    if (prevSpec is null || prevSpec.Columns != nextSpec.Columns)
                    {
                        CollageColumnsInput = nextSpec.Columns;
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.GapXMm - nextSpec.GapXMm) > 0.0001)
                    {
                        CollageGapInputMm = nextSpec.GapXMm;
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.GapYMm - nextSpec.GapYMm) > 0.0001)
                    {
                        CollageGapYInputMm = nextSpec.GapYMm;
                    }

                    if (prevSpec is null ||
                        Math.Abs(prevSpec.GapXMm - nextSpec.GapXMm) > 0.0001 ||
                        Math.Abs(prevSpec.GapYMm - nextSpec.GapYMm) > 0.0001)
                    {
                        IsCollageGapLinked = Math.Abs(nextSpec.GapXMm - nextSpec.GapYMm) < 0.05;
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.MarginMm - nextSpec.MarginMm) > 0.0001)
                    {
                        CollageMarginInputMm = nextSpec.MarginMm;
                    }

                    if (prevSpec is null || prevSpec.ShowPrintCutGuides != nextSpec.ShowPrintCutGuides)
                    {
                        CollageShowPrintCutGuides = nextSpec.ShowPrintCutGuides;
                    }
                }

                if (SelectedCollageSlot is { } slot)
                {
                    bool slotChanged = _syncedCollageSlotId != slot.Id;
                    if (slotChanged || Math.Abs(_syncedSlotCornerRadiusMm - slot.CornerRadiusMm) > 0.0001)
                    {
                        _syncedSlotCornerRadiusMm = slot.CornerRadiusMm;
                        CollageSlotCornerRadiusMm = Math.Round(slot.CornerRadiusMm, 1);
                    }

                    if (slotChanged || !Equals(_syncedSlotBorder, slot.Border))
                    {
                        _syncedSlotBorder = slot.Border;
                        if (slot.Border is { } sb)
                        {
                            CollageSlotBorderWidthMm = Math.Round(sb.WidthMm, 1);
                            CollageSlotBorderColor = ToAvaloniaColor(sb.Color);
                        }
                        else
                        {
                            CollageSlotBorderWidthMm = 0.0;
                        }
                    }

                    if (slotChanged || Math.Abs(_syncedSlotRotationDeg - slot.RotationDeg) > 0.0001)
                    {
                        _syncedSlotRotationDeg = slot.RotationDeg;
                        CollageSlotRotationDeg = Math.Round(slot.RotationDeg, 1);
                    }

                    double slotOpacityPercent = Math.Round(slot.EffectiveOpacity * 100.0, 1);
                    if (slotChanged || Math.Abs(_syncedSlotOpacityPercent - slotOpacityPercent) > 0.0001)
                    {
                        _syncedSlotOpacityPercent = slotOpacityPercent;
                        CollageSlotOpacityPercent = slotOpacityPercent;
                    }

                    CollageSlotHasBackground = slot.BackgroundColor is { A: > 0 };
                    if (slot.BackgroundColor is { A: > 0 } bg)
                    {
                        CollageSlotBackgroundColor = ToAvaloniaColor(bg);
                    }

                    CollageSlotHasShadow = slot.Shadow is { Color.A: > 0 };

                    int slotIdx = -1;
                    for (int i = 0; i < layout.Slots.Length; i++)
                    {
                        if (layout.Slots[i].Id == slot.Id)
                        {
                            slotIdx = i;
                            break;
                        }
                    }

                    if (slotIdx >= 0)
                    {
                        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(ActivePage.WidthMm, ActivePage.HeightMm, layout.Spec);
                        ImmutableArray<NormalizedCellSpec> cells = materialized.CustomCells;
                        CanMergeSlotRight = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Right).IsDefaultOrEmpty;
                        CanMergeSlotLeft = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Left).IsDefaultOrEmpty;
                        CanMergeSlotDown = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Down).IsDefaultOrEmpty;
                        CanMergeSlotUp = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Up).IsDefaultOrEmpty;
                        CanDeleteSelectedSlot = CollageCellLayoutEngine.CanDeleteCell(cells, slotIdx);

                        CellSizeRangeInfo wRange = CollageCellLayoutEngine.ComputeCellSizeRange(ActivePage.WidthMm, ActivePage.HeightMm, materialized, slotIdx, CollageSplitAxis.Vertical);
                        CanResizeSelectedSlotWidth = wRange.CanResize;
                        SelectedSlotWidthMinPercent = wRange.MinPercent;
                        SelectedSlotWidthMaxPercent = wRange.MaxPercent;
                        if (slotChanged || Math.Abs(_syncedSlotWidthPercent - wRange.CurrentPercent) > 0.05)
                        {
                            _syncedSlotWidthPercent = wRange.CurrentPercent;
                            SelectedSlotWidthPercent = wRange.CurrentPercent;
                        }

                        CellSizeRangeInfo hRange = CollageCellLayoutEngine.ComputeCellSizeRange(ActivePage.WidthMm, ActivePage.HeightMm, materialized, slotIdx, CollageSplitAxis.Horizontal);
                        CanResizeSelectedSlotHeight = hRange.CanResize;
                        SelectedSlotHeightMinPercent = hRange.MinPercent;
                        SelectedSlotHeightMaxPercent = hRange.MaxPercent;
                        if (slotChanged || Math.Abs(_syncedSlotHeightPercent - hRange.CurrentPercent) > 0.05)
                        {
                            _syncedSlotHeightPercent = hRange.CurrentPercent;
                            SelectedSlotHeightPercent = hRange.CurrentPercent;
                        }
                    }
                    else
                    {
                        ResetSelectedSlotStructureState();
                    }

                    _syncedCollageSlotId = slot.Id;
                }
                else
                {
                    _syncedCollageSlotId = null;
                    ResetSelectedSlotStructureState();
                }
            }
            else
            {
                _syncedCollageSpec = null;
                _syncedCollageSlotId = null;
                ResetSelectedSlotStructureState();
                SelectedCollagePresetOption ??= AvailableCollagePresetOptions.FirstOrDefault(p =>
                    string.Equals(p.PresetId, "id-40x60", StringComparison.OrdinalIgnoreCase))
                    ?? AvailableCollagePresetOptions[0];
            }

            if (SelectedNodes.Count == 1 && SelectedNodes[0] is TextNode txt)
            {
                SelectedTextColor = ToAvaloniaColor(txt.Color);
                SelectedTextFontSizePt = txt.FontSizePt;
                SelectedTextFontFamily = AvailableFontFamilies.FirstOrDefault(f =>
                    string.Equals(f, txt.FontFamily, StringComparison.OrdinalIgnoreCase))
                    ?? (string.IsNullOrWhiteSpace(txt.FontFamily) ? "Cairo" : txt.FontFamily);
            }
            else if (SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode shape)
            {
                if (shape.Fill is SolidShapeFill solid)
                {
                    SelectedShapeFillColor = ToAvaloniaColor(solid.Color);
                }

                SelectedShapeOpacityPercent = Math.Round(shape.Opacity * 100.0);
            }
            else if (SelectedNodes.Count == 1 && SelectedNodes[0] is SvgNode svg && svg.TintColor is { } tint)
            {
                SelectedSvgTintColor = ToAvaloniaColor(tint);
            }
        }
        finally
        {
            _isSyncingInspectorFields = false;
        }

        OnPropertyChanged(nameof(IsShapeSelected));
        OnPropertyChanged(nameof(IsCollageFixedPhysicalSizing));
        OnPropertyChanged(nameof(CanConvertOrShuffleCollage));
        OnPropertyChanged(nameof(CanShuffleCollage));
        OnPropertyChanged(nameof(IsSelectedSlotCoverMode));
        OnPropertyChanged(nameof(IsSelectedSlotContainMode));
        OnPropertyChanged(nameof(IsCollageAutoRepeatEnabled));
        OnPropertyChanged(nameof(AutoRepeatToggleText));
        OnPropertyChanged(nameof(CanFillSheetWithSelectedSlot));
        OnPropertyChanged(nameof(CollageSheetSummaryText));
        OnPropertyChanged(nameof(CollagePendingCount));
        OnPropertyChanged(nameof(HasPendingCollageAssets));
        OnPropertyChanged(nameof(CollagePendingBadgeText));
        OnPropertyChanged(nameof(CanSplitSelectedSlot));
        OnPropertyChanged(nameof(CanMergeSelectedSlotAny));
        OnPropertyChanged(nameof(CanResizeSelectedSlotAny));
        OnPropertyChanged(nameof(CanEditCollageStructure));
        OnPropertyChanged(nameof(CanCompactCollageSlots));
        OnPropertyChanged(nameof(SelectedCollageSlotHeaderText));
        OnPropertyChanged(nameof(IsCollageAlignTopLeft));
        OnPropertyChanged(nameof(IsCollageAlignTopCenter));
        OnPropertyChanged(nameof(IsCollageAlignTopRight));
        OnPropertyChanged(nameof(IsCollageAlignMiddleLeft));
        OnPropertyChanged(nameof(IsCollageAlignMiddleCenter));
        OnPropertyChanged(nameof(IsCollageAlignMiddleRight));
        OnPropertyChanged(nameof(IsCollageAlignBottomLeft));
        OnPropertyChanged(nameof(IsCollageAlignBottomCenter));
        OnPropertyChanged(nameof(IsCollageAlignBottomRight));
        SyncCollageProInspectorFields();
        SyncExtendedInspectorFields();
    }

    private void ResetSelectedSlotStructureState()
    {
        CanMergeSlotRight = false;
        CanMergeSlotLeft = false;
        CanMergeSlotDown = false;
        CanMergeSlotUp = false;
        CanDeleteSelectedSlot = false;
        CanResizeSelectedSlotWidth = false;
        CanResizeSelectedSlotHeight = false;
    }

    private static Color ToAvaloniaColor(ColorRgba c) => Color.FromArgb(c.A, c.R, c.G, c.B);
    private static ColorRgba ToColorRgba(Color c) => new(c.R, c.G, c.B, c.A);
}
