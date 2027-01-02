using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.PrePress;

public sealed record ExportOutputDimensions(
    double BleedMm,
    double MarksMarginMm,
    double TotalWidthMm,
    double TotalHeightMm,
    int WidthPx,
    int HeightPx,
    double Dpi);

public static class PrePressMediaMath
{
    public const double DefaultMarksMarginMm = 8.0;

    public static ExportOutputDimensions ComputeOutputDimensions(
        PageModel page,
        double dpi,
        bool includeBleed = false,
        bool includeCropMarks = false,
        bool includeRegistrationMarks = false)
    {
        ArgumentNullException.ThrowIfNull(page);
        SchemaValidator.AssertFinitePositive(page.WidthMm, nameof(page.WidthMm));
        SchemaValidator.AssertFinitePositive(page.HeightMm, nameof(page.HeightMm));
        if (!SchemaValidator.IsFiniteNonNegative(page.BleedMm))
        {
            throw new ArgumentOutOfRangeException(nameof(page.BleedMm), page.BleedMm, "Bleed must be finite and >= 0.");
        }

        SchemaValidator.AssertFinitePositive(dpi, nameof(dpi));

        double bleedMm = includeBleed ? page.BleedMm : 0.0;
        double marksMm = (includeCropMarks || includeRegistrationMarks) ? DefaultMarksMarginMm : 0.0;
        double totalWidthMm = page.WidthMm + (2.0 * (bleedMm + marksMm));
        double totalHeightMm = page.HeightMm + (2.0 * (bleedMm + marksMm));
        int widthPx = DomainMath.MmToPixelsRounded(totalWidthMm, dpi);
        int heightPx = DomainMath.MmToPixelsRounded(totalHeightMm, dpi);

        return new ExportOutputDimensions(
            BleedMm: bleedMm,
            MarksMarginMm: marksMm,
            TotalWidthMm: totalWidthMm,
            TotalHeightMm: totalHeightMm,
            WidthPx: widthPx,
            HeightPx: heightPx,
            Dpi: dpi);
    }
}

public enum CmykProfileKind
{
    CoatedFogra39,
    USWebCoatedSwop,
    CustomIcc,
}

public enum ExportPageRangeKind
{
    ActivePageOnly,
    AllPages,
    SpecificPages,
}

public enum PreflightSeverity
{
    Info,
    Warning,
}

public enum PreflightIssueKind
{
    LowEffectiveImageDpi,
    TextNearTrimLine,
    TextFrameOverflow,
    CollagePendingNotDistributed,
    EmptyCollageSlots,
    MissingFont,
}

public readonly record struct AssetPixelDimensions(int WidthPx, int HeightPx);

public sealed record PreflightIssue(
    int PageIndex,
    NodeId? NodeId,
    SlotId? SlotId,
    PreflightSeverity Severity,
    PreflightIssueKind Kind,
    string MessageAr,
    double? EffectiveDpi = null,
    double? DistanceToTrimMm = null,
    string? FontFamily = null);
