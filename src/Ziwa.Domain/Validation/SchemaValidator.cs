using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Validation;

public static partial class SchemaValidator
{
    public const double MaxPageDimensionMm = 5000.0;
    public const double MaxBleedMm = 25.0;
    public const double MinDpi = 72.0;
    public const double MaxDpi = 2400.0;
    public const int MaxGroupDepth = 16;
    public const int MaxPages = 256;
    public const int MaxNodes = 100000;

    public static bool IsFinitePositive(double value) => double.IsFinite(value) && value > 0.0;

    public static bool IsFiniteNonNegative(double value) => double.IsFinite(value) && value >= 0.0;

    public static void AssertFinitePositive(double value, string paramName)
    {
        if (!IsFinitePositive(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a finite number greater than zero.");
        }
    }

    public static ValidationResult ValidateDocument(ZiwaDocument? document)
    {
        if (document is null)
        {
            return new ValidationResult(false, ["Document cannot be null."]);
        }

        var errors = ImmutableArray.CreateBuilder<string>();

        if (document.Id.IsEmpty)
        {
            errors.Add("Document.Id cannot be empty.");
        }

        if (document.SchemaVersion < 1)
        {
            errors.Add("Document.SchemaVersion must be >= 1.");
        }

        if (string.IsNullOrWhiteSpace(document.Title))
        {
            errors.Add("Document.Title cannot be empty.");
        }

        if (document.Pages.IsDefaultOrEmpty)
        {
            errors.Add("Document must contain at least one page.");
        }
        else if (document.ActivePageIndex < 0 || document.ActivePageIndex >= document.Pages.Length)
        {
            errors.Add("Document.ActivePageIndex is out of range.");
        }

        ValidatePrintSettings(document.PrintSettings, errors);
        if (!Enum.IsDefined(document.Mode)) { errors.Add("Document.Mode is unsupported."); }
        if (!document.Pages.IsDefault && document.Pages.Length > MaxPages) { errors.Add("Document contains too many pages."); }

        if (!document.Pages.IsDefault)
        {
            for (int i = 0; i < document.Pages.Length; i++)
            {
                ValidatePage(document.Pages[i], $"Pages[{i}]", errors);
            }
        }

        return new ValidationResult(errors.Count == 0, errors.ToImmutable());
    }

    /// <summary>
    /// Fast active-page validation for high-frequency interactive transient previews,
    /// avoiding re-validating untouched inactive pages on every mouse drag frame.
    /// </summary>
    public static ValidationResult ValidateActivePage(ZiwaDocument? document)
    {
        if (document is null)
        {
            return new ValidationResult(false, ["Document cannot be null."]);
        }

        if (document.Pages.IsDefaultOrEmpty ||
            document.ActivePageIndex < 0 ||
            document.ActivePageIndex >= document.Pages.Length)
        {
            return new ValidationResult(false, ["Document.ActivePageIndex is out of range."]);
        }

        var errors = ImmutableArray.CreateBuilder<string>();
        ValidatePage(document.Pages[document.ActivePageIndex], $"Pages[{document.ActivePageIndex}]", errors);
        return new ValidationResult(errors.Count == 0, errors.ToImmutable());
    }

    public static ValidationResult ValidateNodes(ImmutableArray<SceneNode> nodes)
    {
        if (nodes.IsDefaultOrEmpty)
        {
            return new ValidationResult(false, ["Node collection cannot be empty."]);
        }

        int totalCount = CountNodesRecursive(nodes);
        if (totalCount > MaxNodes)
        {
            return new ValidationResult(false, [$"Node collection exceeds maximum allowed count ({MaxNodes})."]);
        }

        var errors = ImmutableArray.CreateBuilder<string>();
        for (int i = 0; i < nodes.Length; i++)
        {
            ValidateNode(nodes[i], $"Nodes[{i}]", errors, depth: 0);
        }

        return new ValidationResult(errors.Count == 0, errors.ToImmutable());
    }

    private static int CountNodesRecursive(ImmutableArray<SceneNode> nodes)
    {
        if (nodes.IsDefaultOrEmpty)
        {
            return 0;
        }

        int count = 0;
        foreach (SceneNode? node in nodes)
        {
            count++;
            if (node is GroupNode group)
            {
                count += CountNodesRecursive(group.Children);
            }
        }

        return count;
    }

    private static void ValidatePrintSettings(PrintTicketSpec? settings, ImmutableArray<string>.Builder errors)
    {
        if (settings is null)
        {
            errors.Add("PrintSettings cannot be null.");
            return;
        }

        if (!Enum.IsDefined(settings.CmykProfile)) { errors.Add("PrintSettings.CmykProfile is unsupported."); }
        if (!IsFinitePositive(settings.ExportDpi) || settings.ExportDpi < MinDpi || settings.ExportDpi > MaxDpi)
        {
            errors.Add($"PrintSettings.ExportDpi must be finite within [{MinDpi}, {MaxDpi}].");
        }

        if (!IsFiniteNonNegative(settings.CutContourOffsetMm) || settings.CutContourOffsetMm > 15.0)
        {
            errors.Add("PrintSettings.CutContourOffsetMm must be finite within [0, 15].");
        }
    }

    private static void ValidateFilters(ImageFilterSpec? filters, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (filters is null)
        {
            return;
        }

        if (!Enum.IsDefined(filters.Preset)) { errors.Add($"{prefix}.Preset is unsupported."); }
        if (!Enum.IsDefined(filters.ScanFilter)) { errors.Add($"{prefix}.ScanFilter is unsupported."); }
        if (!double.IsFinite(filters.Brightness) || !double.IsFinite(filters.Contrast) ||
            !double.IsFinite(filters.Saturation) || !IsFiniteNonNegative(filters.BlurPx) ||
            !double.IsFinite(filters.Temperature) || filters.Temperature < -1.0 || filters.Temperature > 1.0 ||
            !IsFiniteNonNegative(filters.Sharpen) || filters.Sharpen > 1.0)
        {
            errors.Add($"{prefix} adjustment values must be finite and within supported ranges.");
        }

        if (filters.LuminanceThreshold is double thr &&
            (!double.IsFinite(thr) || thr < 0.0 || thr > 1.0))
        {
            errors.Add($"{prefix}.LuminanceThreshold must be finite within [0, 1].");
        }

        if (filters.PixelateBlockSize < 1 || filters.PixelateBlockSize > 128)
        {
            errors.Add($"{prefix}.PixelateBlockSize must be within [1, 128].");
        }
    }

    private static void ValidateCrop(CropSpec? crop, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (crop is null)
        {
            errors.Add($"{prefix} cannot be null.");
            return;
        }

        if (!IsFinitePositive(crop.Zoom) || crop.Zoom < 1.0)
        {
            errors.Add($"{prefix}.Zoom must be finite and >= 1.0.");
        }

        if (!double.IsFinite(crop.PanX) || !double.IsFinite(crop.PanY))
        {
            errors.Add($"{prefix} pan offsets must be finite.");
        }
    }

    private static void ValidateStroke(StrokeSpec? stroke, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (stroke is not null && !IsFiniteNonNegative(stroke.WidthMm))
        {
            errors.Add($"{prefix}.WidthMm must be finite and >= 0.");
        }
    }

    private static void ValidateShadow(ShadowSpec? shadow, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (shadow is null)
        {
            return;
        }

        if (!double.IsFinite(shadow.OffsetXMm) || !double.IsFinite(shadow.OffsetYMm))
        {
            errors.Add($"{prefix} offsets must be finite.");
        }

        if (!IsFiniteNonNegative(shadow.BlurRadiusMm))
        {
            errors.Add($"{prefix}.BlurRadiusMm must be finite and >= 0.");
        }
    }
}
