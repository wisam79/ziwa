using System.Collections.Immutable;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Typography;

// Only managed glyph positions/metrics in page millimeters. No DPI, canvas, or native text blobs.
internal sealed record StraightTextLayout(
    ImmutableArray<StraightTextLayout.Line> Lines,
    double FontSizeMm,
    float WidthMm,
    float HeightMm,
    bool HasOverflow)
{
    internal readonly record struct Line(ShapedLineResult Shape, float OriginXMm, float BaselineYMm, string Text);

    internal static StraightTextLayout Create(TextNode node, HarfBuzzArabicShaper shaper)
    {
        double size = DomainMath.PtToMm(node.FontSizePt);
        float step = (float)(size * node.LineHeight);
        float paragraphGapMm = node.ParagraphSpacingPt > 0.0 ? (float)DomainMath.PtToMm(node.ParagraphSpacingPt) : 0f;
        float top = (float)node.BoundsMm.Y;
        float width = 0f;
        var lines = ImmutableArray.CreateBuilder<Line>();
        string text = node.WrapToFrame ? node.Text.ReplaceLineEndings("\n") : node.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        string[] paragraphs = text.Split('\n');
        int paragraphBreaks = 0;

        for (int pIdx = 0; pIdx < paragraphs.Length; pIdx++)
        {
            string paragraph = paragraphs[pIdx];
            if (pIdx > 0 && paragraphGapMm > 0f)
            {
                top += paragraphGapMm;
                paragraphBreaks++;
            }

            if (!node.WrapToFrame)
            {
                AddLine(shaper.ShapeLine(paragraph, node.FontFamily, node.FontWeight, size, node.Direction, node.LetterSpacingEm), paragraph);
                continue;
            }

            // Resolve Auto once, before any line breaks. A continuation can start in a different script.
            var direction = HarfBuzzArabicShaper.ResolveBaseDirectionIsRtl(paragraph, node.Direction, areaText: true)
                ? TextDirectionMode.Rtl : TextDirectionMode.Ltr;
            foreach ((ShapedLineResult shape, string lineText) in WrapParagraph(paragraph, node.BoundsMm.Width, Shape))
            {
                AddLine(shape, lineText);
            }

            ShapedLineResult Shape(string value) =>
                shaper.ShapeLine(value, node.FontFamily, node.FontWeight, size, direction, node.LetterSpacingEm, areaText: true);
        }

        float height = ((lines.Count - 1) * step) + lines[0].Shape.AscentMm + lines[^1].Shape.DescentMm + (paragraphBreaks * paragraphGapMm);
        return new StraightTextLayout(lines.ToImmutable(), size, width, height,
            width > node.BoundsMm.Width || height > node.BoundsMm.Height);

        void AddLine(ShapedLineResult shape, string lineText)
        {
            width = Math.Max(width, shape.TotalAdvanceMm);
            lines.Add(new Line(shape, AlignedX(node, shape.TotalAdvanceMm), top + shape.AscentMm, lineText));
            top += step;
        }
    }

    internal static float AlignedX(TextNode node, float width) => node.Alignment switch
    {
        TextAlignmentKind.Right => (float)node.BoundsMm.Right - width,
        TextAlignmentKind.Center => (float)node.BoundsMm.X + (((float)node.BoundsMm.Width - width) * 0.5f),
        _ => (float)node.BoundsMm.X,
    };

    private static IEnumerable<(ShapedLineResult Shape, string Text)> WrapParagraph(string paragraph, double width, Func<string, ShapedLineResult> shape)
    {
        // Preserve whitespace within a line; discard breakable whitespace at its edges. Non-breaking
        // spaces, combining marks, joining controls and surrogate pairs remain inside their token.
        var words = new List<(int Start, int End)>();
        for (int i = 0; i < paragraph.Length;)
        {
            if (IsBreakableSpace(paragraph[i]))
            {
                i++;
                continue;
            }

            int start = i++;
            while (i < paragraph.Length && !IsBreakableSpace(paragraph[i]))
            {
                i++;
            }

            words.Add((start, i));
        }

        if (words.Count == 0)
        {
            yield return (shape(string.Empty), string.Empty); // An explicit paragraph always consumes a baseline.
        }

        for (int first = 0; first < words.Count;)
        {
            int start = words[first].Start;
            int fit = first;
            ShapedLineResult best = ShapeThrough(fit); // Never split an over-wide token to force a fit.
            while (best.TotalAdvanceMm <= width && fit + 1 < words.Count)
            {
                // Grow geometrically in UTF-16 length, not word count (the next word may be huge).
                // Bisect only the first failing interval. Unlike retrying each successive word,
                // this shapes O(n log n) characters in the worst case, including mixed-length tokens.
                long limit = start + 2L * (words[fit].End - start);
                int probe = fit + 1;
                while (probe + 1 < words.Count && words[probe + 1].End <= limit)
                {
                    probe++;
                }

                ShapedLineResult candidate = ShapeThrough(probe);
                if (candidate.TotalAdvanceMm <= width)
                {
                    best = candidate;
                    fit = probe;
                    continue;
                }

                while (probe - fit > 1)
                {
                    int mid = fit + ((probe - fit) / 2);
                    candidate = ShapeThrough(mid);
                    if (candidate.TotalAdvanceMm <= width)
                    {
                        best = candidate;
                        fit = mid;
                    }
                    else
                    {
                        probe = mid;
                    }
                }

                break;
            }

            yield return (best, paragraph[start..words[fit].End]);
            first = fit + 1;

            ShapedLineResult ShapeThrough(int last) => shape(paragraph[start..words[last].End]);
        }
    }

    private static bool IsBreakableSpace(char c) => char.IsWhiteSpace(c) && c is not ('\u00A0' or '\u2007' or '\u202F');
}
