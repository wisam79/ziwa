using System.Collections.Immutable;
using System.Globalization;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static partial class FreeformSceneOperations
{
    public static ZiwaDocument SetSvgTint(ZiwaDocument doc, NodeId svgNodeId, ColorRgba? tintColor)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == svgNodeId);
        if (node is not SvgNode svg || svg.IsLocked)
        {
            return doc;
        }

        return ReplaceNode(doc, svg.Id, svg with { TintColor = tintColor });
    }

    public static ZiwaDocument UpdateTextNodeContent(ZiwaDocument doc, NodeId textNodeId, string newText)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId);
        if (node is not TextNode text || text.IsLocked)
        {
            return doc;
        }

        var runs = TextRunEditing.Rebase(text.Text, newText, text.StyleRuns);
        return ReplaceTextDraft(doc, text, newText, runs);
    }

    public static ZiwaDocument CommitTextDraft(
        ZiwaDocument doc, NodeId textNodeId, string content, ImmutableArray<TextStyleRun> runs)
    {
        return doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId) is TextNode { IsLocked: false } text
            ? ReplaceTextDraft(doc, text, content, runs)
            : doc;
    }

    private static ZiwaDocument ReplaceTextDraft(
        ZiwaDocument doc, TextNode text, string content, ImmutableArray<TextStyleRun> runs)
    {
        if (text.Text == content && text.StyleRuns.AsSpan().SequenceEqual(runs.AsSpan()))
        {
            return doc;
        }

        return ReplaceNode(doc, text.Id, text with { Text = content, StyleRuns = runs.IsDefaultOrEmpty ? default : runs });
    }

    public static ZiwaDocument UpdateTextNodeStyle(
        ZiwaDocument doc,
        NodeId textNodeId,
        ColorRgba? color = null,
        double? fontSizePt = null,
        string? fontFamily = null,
        TextAlignmentKind? alignment = null,
        int? fontWeight = null,
        double? letterSpacingEm = null,
        TextDirectionMode? direction = null,
        TextCurveKind? curveKind = null,
        double? curveBendFactor = null,
        TextEffectSpec? effects = null,
        bool updateEffects = false,
        double? lineHeight = null,
        bool? wrapToFrame = null,
        bool? isItalic = null,
        bool? isUnderline = null,
        bool? isStrikethrough = null,
        double? paragraphSpacingPt = null,
        OpenTypeFeatures? openTypeFeatures = null)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId);
        if (node is not TextNode text || text.IsLocked)
        {
            return doc;
        }

        double clampedSize = fontSizePt is { } fs && double.IsFinite(fs)
            ? Math.Clamp(fs, 6.0, 240.0)
            : text.FontSizePt;

        int clampedWeight = fontWeight is { } fw
            ? TextFontWeight.Clamp(fw)
            : text.FontWeight;

        double clampedSpacing = letterSpacingEm is { } ls && double.IsFinite(ls)
            ? Math.Clamp(ls, -0.1, 0.5)
            : text.LetterSpacingEm;

        double clampedParagraphSpacing = paragraphSpacingPt is { } ps && double.IsFinite(ps)
            ? Math.Clamp(ps, 0.0, 120.0)
            : text.ParagraphSpacingPt;

        TextCurveSpec? nextCurve = text.Curve;
        if (curveKind is { } kind)
        {
            nextCurve = kind == TextCurveKind.None
                ? null
                : new TextCurveSpec(
                    kind,
                    Math.Clamp(curveBendFactor ?? text.Curve?.BendFactor ?? 0.65, 0.2, 1.0));
        }
        else if (curveBendFactor is { } bend && double.IsFinite(bend) && text.Curve is { Kind: not TextCurveKind.None } existingCurve)
        {
            nextCurve = existingCurve with { BendFactor = Math.Clamp(bend, 0.2, 1.0) };
        }

        TextEffectSpec? nextEffects = updateEffects ? effects : text.Effects;

        TextNode updated = text with
        {
            Color = color ?? text.Color,
            FontSizePt = clampedSize,
            FontFamily = string.IsNullOrWhiteSpace(fontFamily) ? text.FontFamily : fontFamily.Trim(),
            Alignment = alignment ?? text.Alignment,
            FontWeight = clampedWeight,
            LetterSpacingEm = clampedSpacing,
            Direction = direction ?? text.Direction,
            LineHeight = lineHeight is { } leading && double.IsFinite(leading) && leading > 0 ? leading : text.LineHeight,
            WrapToFrame = wrapToFrame ?? text.WrapToFrame,
            Curve = nextCurve,
            Effects = nextEffects,
            IsItalic = isItalic ?? text.IsItalic,
            IsUnderline = isUnderline ?? text.IsUnderline,
            IsStrikethrough = isStrikethrough ?? text.IsStrikethrough,
            ParagraphSpacingPt = clampedParagraphSpacing,
            OpenTypeFeatures = openTypeFeatures ?? text.OpenTypeFeatures,
        };
        return updated == text ? doc : ReplaceNode(doc, text.Id, updated);
    }

    public static ZiwaDocument ConvertTextFramingMode(
        ZiwaDocument doc,
        NodeId textNodeId,
        bool toParagraphText,
        double measuredWidthMm,
        double measuredHeightMm,
        IReadOnlyList<string>? visualLines = null)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId);
        if (node is not TextNode text || text.IsLocked)
        {
            return doc;
        }

        double safeW = double.IsFinite(measuredWidthMm) && measuredWidthMm > 0.5 ? measuredWidthMm : text.BoundsMm.Width;
        double safeH = double.IsFinite(measuredHeightMm) && measuredHeightMm > 0.5 ? measuredHeightMm : text.BoundsMm.Height;

        if (toParagraphText)
        {
            double maxW = Math.Max(12.0, doc.ActivePage.WidthMm);
            double w = Math.Clamp(Math.Ceiling(safeW + 2.0), 12.0, maxW);
            double h = Math.Max(8.0, Math.Ceiling(safeH + 1.5));
            double nextX = ResolveAlignedX(text.BoundsMm, text.Alignment, w);
            TextNode updated = text with
            {
                WrapToFrame = true,
                Curve = null,
                BoundsMm = new RectMm(nextX, text.BoundsMm.Y, w, h),
            };
            return updated == text ? doc : ReplaceNode(doc, text.Id, updated);
        }

        string nextText = visualLines is { Count: > 0 }
            ? string.Join('\n', visualLines)
            : text.Text;
        double ptW = Math.Max(4.0, safeW + 1.0);
        double ptH = Math.Max(4.0, safeH + 1.0);
        double ptX = ResolveAlignedX(text.BoundsMm, text.Alignment, ptW);
        TextNode pointUpdated = text with
        {
            WrapToFrame = false,
            Text = nextText,
            StyleRuns = TextRunEditing.Rebase(text.Text, nextText, text.StyleRuns),
            BoundsMm = new RectMm(ptX, text.BoundsMm.Y, ptW, ptH),
        };
        return pointUpdated == text ? doc : ReplaceNode(doc, text.Id, pointUpdated);
    }

    public static ZiwaDocument FitTextFrameToContent(
        ZiwaDocument doc,
        NodeId textNodeId,
        double measuredWidthMm,
        double measuredHeightMm)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId);
        if (node is not TextNode text || text.IsLocked)
        {
            return doc;
        }

        double safeW = double.IsFinite(measuredWidthMm) && measuredWidthMm > 0.5 ? measuredWidthMm : text.BoundsMm.Width;
        double safeH = double.IsFinite(measuredHeightMm) && measuredHeightMm > 0.5 ? measuredHeightMm : text.BoundsMm.Height;

        RectMm fitted;
        if (text.WrapToFrame)
        {
            double h = Math.Max(4.0, Math.Ceiling(safeH + 1.0));
            double neededW = safeW > text.BoundsMm.Width
                ? Math.Ceiling(safeW + 1.0)
                : text.BoundsMm.Width;
            double nextX = Math.Abs(neededW - text.BoundsMm.Width) > 0.001
                ? ResolveAlignedX(text.BoundsMm, text.Alignment, neededW)
                : text.BoundsMm.X;
            fitted = text.BoundsMm with { X = nextX, Width = neededW, Height = h };
        }
        else
        {
            double w = Math.Max(4.0, safeW + 1.0);
            double h = Math.Max(4.0, safeH + 1.0);
            double nextX = ResolveAlignedX(text.BoundsMm, text.Alignment, w);
            fitted = new RectMm(nextX, text.BoundsMm.Y, w, h);
        }

        return fitted == text.BoundsMm ? doc : ReplaceNode(doc, text.Id, text with { BoundsMm = fitted });
    }

    public static ZiwaDocument StepTextFontSize(ZiwaDocument doc, NodeId textNodeId, double deltaPt)
    {
        if (!double.IsFinite(deltaPt) || Math.Abs(deltaPt) < 0.001)
        {
            return doc;
        }

        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId);
        if (node is not TextNode text || text.IsLocked)
        {
            return doc;
        }

        double nextSize = Math.Clamp(Math.Round(text.FontSizePt + deltaPt, 2), 6.0, 240.0);
        if (Math.Abs(nextSize - text.FontSizePt) < 0.001)
        {
            return doc;
        }

        RectMm nextBounds = text.BoundsMm;
        if (!text.WrapToFrame && (text.Curve is null || text.Curve.Kind == TextCurveKind.None) && text.FontSizePt > 0.1)
        {
            double ratio = nextSize / text.FontSizePt;
            double scaledW = Math.Max(4.0, text.BoundsMm.Width * ratio);
            double scaledH = Math.Max(4.0, text.BoundsMm.Height * ratio);
            nextBounds = new RectMm(ResolveAlignedX(text.BoundsMm, text.Alignment, scaledW), text.BoundsMm.Y, scaledW, scaledH);
        }

        return ReplaceNode(doc, text.Id, text with { FontSizePt = nextSize, BoundsMm = nextBounds });
    }

    public static ZiwaDocument TransformTextCase(ZiwaDocument doc, NodeId textNodeId, TextCaseTransformKind kind)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId);
        if (node is not TextNode text || text.IsLocked || string.IsNullOrEmpty(text.Text))
        {
            return doc;
        }

        string nextText = kind switch
        {
            TextCaseTransformKind.Upper => text.Text.ToUpperInvariant(),
            TextCaseTransformKind.Lower => text.Text.ToLowerInvariant(),
            TextCaseTransformKind.Title => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.Text.ToLowerInvariant()),
            _ => text.Text,
        };

        return string.Equals(nextText, text.Text, StringComparison.Ordinal)
            ? doc
            : ReplaceNode(doc, text.Id, text with { Text = nextText });
    }

    public static ZiwaDocument UpdateTextNodeEffects(
        ZiwaDocument doc, NodeId textNodeId, Func<TextEffectSpec, TextEffectSpec> change)
    {
        if (doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId) is not TextNode { IsLocked: false } text)
        {
            return doc;
        }

        TextEffectSpec effects = change(text.EffectiveEffects);
        return effects == text.EffectiveEffects ? doc : ReplaceNode(doc, text.Id, text with
        {
            Effects = effects == TextEffectSpec.None ? null : effects,
        });
    }

    public static ZiwaDocument UpdateShapeNodeStyle(
        ZiwaDocument doc,
        NodeId shapeNodeId,
        ColorRgba? fillColor = null,
        ColorRgba? strokeColor = null,
        double? opacity = null,
        double? strokeWidthMm = null,
        CornerRadiiMm? radii = null)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == shapeNodeId);
        if (node is not ShapeNode shape || shape.IsLocked)
        {
            return doc;
        }

        ShapeFill nextFill = fillColor is { } fc ? new SolidShapeFill(fc) : shape.Fill;
        StrokeSpec? nextStroke = shape.Stroke;
        if (strokeWidthMm is { } sw && double.IsFinite(sw))
        {
            double clampedW = Math.Clamp(sw, 0.0, 20.0);
            if (clampedW <= 0.001 && shape.Kind != ShapeKind.Line)
            {
                nextStroke = null;
            }
            else
            {
                ColorRgba col = strokeColor ?? shape.Stroke?.Color ?? ColorRgba.Black;
                nextStroke = new StrokeSpec(col, Math.Max(0.1, clampedW));
            }
        }
        else if (strokeColor is { } sc)
        {
            nextStroke = shape.Stroke is { } existing ? existing with { Color = sc } : new StrokeSpec(sc, 1.0);
        }

        CornerRadiiMm nextRadii = shape.Radii;
        if (radii is { } r)
        {
            static double ClampCorner(double v) => double.IsFinite(v) ? Math.Clamp(v, 0.0, 100.0) : 0.0;
            nextRadii = new CornerRadiiMm(
                ClampCorner(r.TopLeft),
                ClampCorner(r.TopRight),
                ClampCorner(r.BottomRight),
                ClampCorner(r.BottomLeft));
        }

        double nextOpacity = opacity is { } op && double.IsFinite(op) ? Math.Clamp(op, 0.05, 1.0) : shape.Opacity;
        return ReplaceNode(doc, shape.Id, shape with { Fill = nextFill, Stroke = nextStroke, Radii = nextRadii, Opacity = nextOpacity });
    }

    private static double ResolveAlignedX(RectMm oldBounds, TextAlignmentKind alignment, double newWidth) => alignment switch
    {
        TextAlignmentKind.Right => oldBounds.Right - newWidth,
        TextAlignmentKind.Center => oldBounds.CenterX - (newWidth * 0.5),
        _ => oldBounds.X,
    };
}
