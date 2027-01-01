using System.Collections.Immutable;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Printing;

public sealed record SmartPrintItem(NodeId SourceId, double WidthMm, double HeightMm, int Copies, bool Pinned = false);

public sealed record SmartPrintSettings(double MarginMm = 5, double GapMm = 2, bool AllowRotation = true, bool TrimMarks = false);

// Bounds are the image frame before rotation. Use the rotated footprint for collision tests.
public sealed record SmartPrintPlacement(NodeId SourceId, RectMm BoundsMm, double RotationDeg, bool Pinned);

public sealed record SmartPrintPaper(double WidthMm, double HeightMm, RectMm PrintableArea, PrintOrientationKind Orientation);

public sealed record SmartPrintLayout(
    string NameAr,
    ImmutableArray<ImmutableArray<SmartPrintPlacement>> Sheets,
    double UtilizationPercent,
    double LargestFreeAreaMm2)
{
    public SmartPrintPaper? Paper { get; init; }
}

public sealed record SmartPrintSaving(double GapMm, int SheetCount);

public sealed record SmartPrintComparisonResult(ImmutableArray<SmartPrintLayout> Layouts, SmartPrintSaving? Saving);
