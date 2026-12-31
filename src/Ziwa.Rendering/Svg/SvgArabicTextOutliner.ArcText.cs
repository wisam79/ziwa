using System.Xml.Linq;
using SkiaSharp;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Svg;

public static partial class SvgArabicTextOutliner
{
    private static bool TryBuildArcTextPath(
        XElement textEl,
        string line,
        string fontFamily,
        int fontWeight,
        double fontSize,
        double maxWidth,
        TextDirectionMode directionMode,
        FontRegistry fontRegistry,
        HarfBuzzArabicShaper shaper,
        out string? pathData)
    {
        pathData = null;
        string? radiusAttr = GetProperty(textEl, "data-arc-r");
        if (string.IsNullOrWhiteSpace(radiusAttr))
        {
            return false;
        }

        double radius = ParseNumber(radiusAttr, 0.0);
        if (radius <= 1.0)
        {
            return false;
        }

        double cx = ParseNumber(GetProperty(textEl, "data-arc-cx"), ParseNumber(textEl.Attribute("x")?.Value, 0.0));
        double cy = ParseNumber(GetProperty(textEl, "data-arc-cy"), ParseNumber(textEl.Attribute("y")?.Value, 0.0));
        bool isBottom = string.Equals(GetProperty(textEl, "data-arc-side")?.Trim(), "bottom", StringComparison.OrdinalIgnoreCase);

        const double maxSpanDeg = 162.0;
        double maxArcLen = radius * (maxSpanDeg * Math.PI / 180.0);
        double effectiveMax = maxWidth > 0.0 ? Math.Min(maxWidth, maxArcLen) : maxArcLen;

        ShapedLineResult shaped = shaper.ShapeLine(line, fontFamily, fontWeight, fontSize, directionMode);
        if (!shaped.Glyphs.IsDefaultOrEmpty &&
            effectiveMax > 0.0 &&
            shaped.TotalAdvanceMm > effectiveMax &&
            shaped.TotalAdvanceMm > 0.001f)
        {
            fontSize = Math.Max(4.0, fontSize * (effectiveMax / shaped.TotalAdvanceMm));
            shaped = shaper.ShapeLine(line, fontFamily, fontWeight, fontSize, directionMode);
        }

        if (shaped.Glyphs.IsDefaultOrEmpty)
        {
            return true;
        }

        // Bottom arc runs counter-clockwise so glyphs read upright; shift radius outward by ~cap height so it matches top ring.
        double effectiveRadius = isBottom ? radius + (shaped.AscentMm * 0.62) : radius;
        var rect = SKRect.Create(
            (float)(cx - effectiveRadius),
            (float)(cy - effectiveRadius),
            (float)(effectiveRadius * 2.0),
            (float)(effectiveRadius * 2.0));

        using var guidePath = new SKPath();
        if (isBottom)
        {
            guidePath.AddArc(rect, 90f + ((float)maxSpanDeg * 0.5f), -(float)maxSpanDeg);
        }
        else
        {
            guidePath.AddArc(rect, 270f - ((float)maxSpanDeg * 0.5f), (float)maxSpanDeg);
        }

        using var measure = new SKPathMeasure(guidePath, forceClosed: false);
        float pathLength = measure.Length;
        if (pathLength <= 0.1f)
        {
            return true;
        }

        FontRegistry.FontEntry fontEntry = fontRegistry.ResolveFont(fontFamily, fontWeight);
        using var skFont = new SKFont(fontEntry.Typeface, (float)fontSize)
        {
            LinearMetrics = true,
            Subpixel = true,
            Hinting = SKFontHinting.None,
            Edging = SKFontEdging.Antialias,
        };

        float startDistance = (pathLength - shaped.TotalAdvanceMm) * 0.5f;
        using var combinedPath = new SKPath();
        foreach (ArcGlyphCluster cluster in GroupArcClusters(shaped.Glyphs))
        {
            float dist = Math.Clamp(startDistance + cluster.AnchorXMm, 0f, pathLength);
            if (!measure.GetPositionAndTangent(dist, out SKPoint pos, out SKPoint tangent))
            {
                continue;
            }

            var matrix = new SKMatrix(
                tangent.X, -tangent.Y, pos.X,
                tangent.Y, tangent.X, pos.Y,
                0f, 0f, 1f);

            foreach (ShapedGlyph glyph in cluster.Glyphs)
            {
                using SKPath? glyphPath = skFont.GetGlyphPath(glyph.GlyphId);
                if (glyphPath is null || glyphPath.IsEmpty)
                {
                    continue;
                }

                float localX = glyph.XMm - cluster.AnchorXMm;
                float localY = -glyph.YOffsetMm;
                SKMatrix finalMatrix = matrix.PreConcat(SKMatrix.CreateTranslation(localX, localY));
                using var transformed = new SKPath();
                glyphPath.Transform(finalMatrix, transformed);
                combinedPath.AddPath(transformed);
            }
        }

        pathData = combinedPath.IsEmpty ? null : combinedPath.ToSvgPathData();
        return true;
    }

    private static List<ArcGlyphCluster> GroupArcClusters(IReadOnlyList<ShapedGlyph> glyphs)
    {
        var result = new List<ArcGlyphCluster>();
        if (glyphs.Count == 0)
        {
            return result;
        }

        var current = new List<ShapedGlyph> { glyphs[0] };
        uint currentCluster = glyphs[0].Cluster;

        for (int i = 1; i < glyphs.Count; i++)
        {
            if (glyphs[i].Cluster == currentCluster)
            {
                current.Add(glyphs[i]);
            }
            else
            {
                result.Add(CreateArcCluster(current));
                current = [glyphs[i]];
                currentCluster = glyphs[i].Cluster;
            }
        }

        result.Add(CreateArcCluster(current));
        return result;
    }

    private static ArcGlyphCluster CreateArcCluster(List<ShapedGlyph> glyphs)
    {
        float anchorX = glyphs[0].XMm;
        foreach (ShapedGlyph g in glyphs)
        {
            if (g.AdvanceMm > 0f)
            {
                anchorX = g.XMm + (g.AdvanceMm * 0.5f);
                break;
            }
        }

        return new ArcGlyphCluster(anchorX, glyphs);
    }

    private sealed record ArcGlyphCluster(float AnchorXMm, List<ShapedGlyph> Glyphs);
}
