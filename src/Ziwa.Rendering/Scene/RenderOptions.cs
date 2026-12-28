using System.Collections.Immutable;

namespace Ziwa.Rendering;

public enum RenderQualityMode
{
    InteractivePreview,
    PrintFullResolution,
}

public readonly record struct MeasuredTextMetrics(
    double TightWidthMm,
    double TightHeightMm,
    bool HasOverflow,
    ImmutableArray<string> VisualLines);

public sealed record RenderOptions(
    double Dpi = 96.0,
    RenderQualityMode QualityMode = RenderQualityMode.InteractivePreview,
    bool IsPreScaledToMillimeters = false,
    bool IncludeBleed = false);
