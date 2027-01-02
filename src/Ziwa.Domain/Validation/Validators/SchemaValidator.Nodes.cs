using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Validation;

public static partial class SchemaValidator
{
    private static void ValidateNode(SceneNode? node, string prefix, ImmutableArray<string>.Builder errors, int depth)
    {
        if (depth > MaxGroupDepth)
        {
            errors.Add($"{prefix}: group nesting exceeds maximum depth ({MaxGroupDepth}).");
            return;
        }

        if (node is null)
        {
            errors.Add($"{prefix}: node cannot be null.");
            return;
        }

        if (node.Id.IsEmpty)
        {
            errors.Add($"{prefix}.Id cannot be empty.");
        }

        if (!double.IsFinite(node.BoundsMm.X) || !double.IsFinite(node.BoundsMm.Y))
        {
            errors.Add($"{prefix}.BoundsMm origin (X, Y) must be finite.");
        }

        if (!IsFinitePositive(node.BoundsMm.Width) || !IsFinitePositive(node.BoundsMm.Height))
        {
            errors.Add($"{prefix}.BoundsMm Width and Height must be finite and > 0.");
        }

        if (!double.IsFinite(node.RotationDeg))
        {
            errors.Add($"{prefix}.RotationDeg must be finite.");
        }

        if (!double.IsFinite(node.Opacity) || node.Opacity < 0.0 || node.Opacity > 1.0)
        {
            errors.Add($"{prefix}.Opacity must be finite within [0, 1].");
        }

        switch (node)
        {
            case ImageNode image:
                ValidateImageNode(image, prefix, errors);
                break;
            case ShapeNode shape:
                ValidateShapeNode(shape, prefix, errors);
                break;
            case TextNode text:
                ValidateTextNode(text, prefix, errors);
                break;
            case SvgNode svg:
                ValidateSvgNode(svg, prefix, errors);
                break;
            case StickerNode sticker:
                ValidateStickerNode(sticker, prefix, errors);
                break;
            case GroupNode group:
                ValidateGroupNode(group, prefix, errors, depth);
                break;
            default:
                errors.Add($"{prefix}: unsupported SceneNode subtype '{node.GetType().Name}'.");
                break;
        }
    }

    private static void ValidateImageNode(ImageNode image, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (image.CurrentAssetId.IsEmpty || image.CurrentAssetId.Value.StartsWith("svg-", StringComparison.Ordinal))
        {
            errors.Add($"{prefix}.CurrentAssetId must identify a non-empty raster asset.");
        }

        if (image.OriginalAssetId.IsEmpty || image.OriginalAssetId.Value.StartsWith("svg-", StringComparison.Ordinal))
        {
            errors.Add($"{prefix}.OriginalAssetId must identify a non-empty raster asset.");
        }

        if (!Enum.IsDefined(image.Mask)) { errors.Add($"{prefix}.Mask is unsupported."); }
        ValidateCrop(image.Crop, $"{prefix}.Crop", errors);

        if (!IsFiniteNonNegative(image.CornerRadiusMm))
        {
            errors.Add($"{prefix}.CornerRadiusMm must be finite and >= 0.");
        }

        ValidateFilters(image.Filters, $"{prefix}.Filters", errors);
        ValidateStroke(image.Border, $"{prefix}.Border", errors);
        ValidateShadow(image.Shadow, $"{prefix}.Shadow", errors);
    }

    private static void ValidateShapeNode(ShapeNode shape, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (!Enum.IsDefined(shape.Kind)) { errors.Add($"{prefix}.Kind is unsupported."); }
        if (shape.Fill is null)
        {
            errors.Add($"{prefix}.Fill cannot be null.");
        }
        else
        {
            switch (shape.Fill)
            {
                case LinearGradientShapeFill linear when !double.IsFinite(linear.AngleDeg):
                    errors.Add($"{prefix}.Fill.AngleDeg must be finite.");
                    break;
                case ImageShapeFill imgFill:
                    if (imgFill.CurrentAssetId.IsEmpty || imgFill.CurrentAssetId.Value.StartsWith("svg-", StringComparison.Ordinal))
                    {
                        errors.Add($"{prefix}.Fill.CurrentAssetId must identify a non-empty raster asset.");
                    }

                    if (imgFill.OriginalAssetId.IsEmpty || imgFill.OriginalAssetId.Value.StartsWith("svg-", StringComparison.Ordinal))
                    {
                        errors.Add($"{prefix}.Fill.OriginalAssetId must identify a non-empty raster asset.");
                    }

                    ValidateCrop(imgFill.Crop, $"{prefix}.Fill.Crop", errors);
                    ValidateFilters(imgFill.Filters, $"{prefix}.Fill.Filters", errors);
                    break;
            }
        }

        if (!IsFiniteNonNegative(shape.Radii.TopLeft) ||
            !IsFiniteNonNegative(shape.Radii.TopRight) ||
            !IsFiniteNonNegative(shape.Radii.BottomRight) ||
            !IsFiniteNonNegative(shape.Radii.BottomLeft))
        {
            errors.Add($"{prefix}.Radii must contain finite values >= 0.");
        }

        if (shape.PolygonSides < 3 || shape.PolygonSides > 64)
        {
            errors.Add($"{prefix}.PolygonSides must be within [3, 64].");
        }

        if (!double.IsFinite(shape.InnerRadiusRatio) || shape.InnerRadiusRatio <= 0.05 || shape.InnerRadiusRatio >= 0.95)
        {
            errors.Add($"{prefix}.InnerRadiusRatio must be finite within (0.05, 0.95).");
        }

        if (!double.IsFinite(shape.StartAngleDeg) || !double.IsFinite(shape.SweepAngleDeg))
        {
            errors.Add($"{prefix} arc angles must be finite.");
        }

        if (shape.Kind == ShapeKind.CustomPath && string.IsNullOrWhiteSpace(shape.CustomPathData))
        {
            errors.Add($"{prefix}.CustomPathData cannot be empty for CustomPath shapes.");
        }

        if (shape.CustomPathData is not null)
        {
            if (shape.CustomPathData.Length > 256_000)
            {
                errors.Add($"{prefix}.CustomPathData exceeds maximum allowed length (256000).");
            }
            else if (!IsAllowedSvgPathData(shape.CustomPathData))
            {
                errors.Add($"{prefix}.CustomPathData contains disallowed characters.");
            }
        }

        ValidateStroke(shape.Stroke, $"{prefix}.Stroke", errors);
        ValidateShadow(shape.Shadow, $"{prefix}.Shadow", errors);
    }

    private static void ValidateTextNode(TextNode text, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (text.Text is null || !Enum.IsDefined(text.Alignment) || !Enum.IsDefined(text.Direction) ||
            (text.Curve is not null && !Enum.IsDefined(text.Curve.Kind)))
        {
            errors.Add($"{prefix}: invalid text content, alignment, direction or curve kind.");
        }

        if (string.IsNullOrWhiteSpace(text.FontFamily))
        {
            errors.Add($"{prefix}.FontFamily cannot be empty.");
        }

        if (!IsFinitePositive(text.FontSizePt))
        {
            errors.Add($"{prefix}.FontSizePt must be finite and > 0.");
        }

        if (text.FontWeight is < TextFontWeight.Minimum or > TextFontWeight.Maximum)
        {
            errors.Add($"{prefix}.FontWeight must be within [100, 1000].");
        }

        if (!IsFinitePositive(text.LineHeight))
        {
            errors.Add($"{prefix}.LineHeight must be finite and > 0.");
        }

        if (!double.IsFinite(text.LetterSpacingEm) || text.LetterSpacingEm < -0.2 || text.LetterSpacingEm > 2.0)
        {
            errors.Add($"{prefix}.LetterSpacingEm must be finite within [-0.2, 2.0].");
        }

        if (text.OpenTypeFeatures.StylisticSets is < 0 or >= (1 << OpenTypeFeatures.StylisticSetCount))
        {
            errors.Add($"{prefix}.OpenTypeFeatures.StylisticSets may only select ss01 through ss20.");
        }

        if (!IsFiniteNonNegative(text.ParagraphSpacingPt) || text.ParagraphSpacingPt > 240.0)
        {
            errors.Add($"{prefix}.ParagraphSpacingPt must be finite within [0, 240].");
        }

        if (text.Curve is not null &&
            (!IsFinitePositive(text.Curve.BendFactor) || text.Curve.BendFactor < 0.05 || text.Curve.BendFactor > 2.0))
        {
            errors.Add($"{prefix}.Curve.BendFactor must be finite within [0.05, 2.0].");
        }

        if (text.Effects is not null)
        {
            ValidateStroke(text.Effects.Outline, $"{prefix}.Effects.Outline", errors);
            if (!IsFiniteNonNegative(text.Effects.PillPaddingMm))
            {
                errors.Add($"{prefix}.Effects.PillPaddingMm must be finite and >= 0.");
            }

            if (!IsFiniteNonNegative(text.Effects.PillCornerRadiusMm))
            {
                errors.Add($"{prefix}.Effects.PillCornerRadiusMm must be finite and >= 0.");
            }

            ValidateShadow(text.Effects.Shadow, $"{prefix}.Effects.Shadow", errors);
        }

        if (text.HasRichStyleRuns && text.Text is not null)
        {
            for (int i = 0; i < text.StyleRuns.Length; i++)
            {
                TextStyleRun? run = text.StyleRuns[i];
                string runPrefix = $"{prefix}.StyleRuns[{i}]";
                if (run is null)
                {
                    errors.Add($"{runPrefix} cannot be null.");
                    continue;
                }

                if (run.StartIndex < 0 || run.Length <= 0 || run.StartIndex + run.Length > text.Text.Length)
                {
                    errors.Add($"{runPrefix} range [{run.StartIndex}, +{run.Length}] is out of text bounds ({text.Text.Length}).");
                }

                if (run.FontSizePt is { } rSize && !IsFinitePositive(rSize))
                {
                    errors.Add($"{runPrefix}.FontSizePt must be finite and > 0.");
                }

                if (run.FontWeight is < TextFontWeight.Minimum or > TextFontWeight.Maximum)
                {
                    errors.Add($"{runPrefix}.FontWeight must be within [100, 1000].");
                }

                if (run.FontFamily is not null && string.IsNullOrWhiteSpace(run.FontFamily))
                {
                    errors.Add($"{runPrefix}.FontFamily cannot be whitespace.");
                }
            }
        }
    }

    private static void ValidateSvgNode(SvgNode svg, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (svg.SvgAssetId.IsEmpty || !svg.SvgAssetId.Value.StartsWith("svg-", StringComparison.Ordinal))
        {
            errors.Add($"{prefix}.SvgAssetId must identify a valid vector asset.");
        }

        ValidateShadow(svg.Shadow, $"{prefix}.Shadow", errors);
    }

    private static void ValidateStickerNode(StickerNode sticker, string prefix, ImmutableArray<string>.Builder errors)
    {
        if (string.IsNullOrWhiteSpace(sticker.TemplateId))
        {
            errors.Add($"{prefix}.TemplateId cannot be empty.");
        }

        if (sticker.Fields is null || sticker.Fields.Any(pair => pair.Value is null))
        {
            errors.Add($"{prefix}.Fields cannot be null.");
        }

        if (sticker.Palette is null)
        {
            errors.Add($"{prefix}.Palette cannot be null.");
        }

        if (sticker.FontFamily is not null && string.IsNullOrWhiteSpace(sticker.FontFamily))
        {
            errors.Add($"{prefix}.FontFamily cannot be whitespace.");
        }

        ValidateShadow(sticker.Shadow, $"{prefix}.Shadow", errors);
    }

    private static void ValidateGroupNode(GroupNode group, string prefix, ImmutableArray<string>.Builder errors, int depth)
    {
        if (group.Children.IsDefaultOrEmpty)
        {
            errors.Add($"{prefix}.Children cannot be empty.");
            return;
        }

        for (int i = 0; i < group.Children.Length; i++)
        {
            ValidateNode(group.Children[i], $"{prefix}.Children[{i}]", errors, depth + 1);
        }
    }

    private static bool IsAllowedSvgPathData(string pathData)
    {
        foreach (char c in pathData)
        {
            if (char.IsAsciiDigit(c) || char.IsWhiteSpace(c))
            {
                continue;
            }

            if ("MmLlHhVvCcSsQqTtAaZz.,-+eE".IndexOf(c) < 0)
            {
                return false;
            }
        }

        return true;
    }
}
