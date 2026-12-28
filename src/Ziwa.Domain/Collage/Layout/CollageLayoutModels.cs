using System.Collections.Immutable;

namespace Ziwa.Domain.Collage;

/// <summary>الإطار الفعلي بالملليمتر الذي تُسقَط داخله الخلايا المعيارية.</summary>
public readonly record struct CollageGridFrameMm(
    double OriginXMm,
    double OriginYMm,
    double SpanWidthMm,
    double SpanHeightMm,
    double GapXMm,
    double GapYMm);

/// <summary>نتيجة تحريك فاصل داخلي مع دعم الالتقاط المغناطيسي.</summary>
public readonly record struct DividerMoveResult(
    ImmutableArray<NormalizedCellSpec> Cells,
    double AppliedPositionNorm,
    double? SnapGuideNorm);

/// <summary>نطاق تحجيم خلية على محور واحد كنسبة من عرض أو ارتفاع إطار الشبكة.</summary>
public readonly record struct CellSizeRangeInfo(
    bool CanResize,
    double CurrentPercent,
    double MinPercent,
    double MaxPercent,
    CollageDividerSegment? ActiveDivider,
    bool MovesEndEdge);
