using System.Collections.Immutable;
using SkiaSharp;
using Topten.RichTextKit;

namespace Ziwa.Rendering.Typography;

internal sealed partial class RichTextKitRenderer
{
    private static (float Width, ImmutableArray<SlantedRun> Slanted) LayoutInk(
        TextBlock block, float frameWidth, float maxTracking, int trailing, float trackingEm)
    {
        // RichTextKit charges a full tracking cell even at the visual line edge. Allow it
        // during breaking, then check the actual edge style and the sheared ink below.
        if (block.MaxWidth is not null) { block.MaxWidth = Math.Max(1, frameWidth + maxTracking); }
        var slanted = ImmutableArray.CreateBuilder<SlantedRun>();
        for (int pass = 0; ; pass++)
        {
            block.Layout();
            float width = 0;
            float extra = 0;
            foreach (TextLine line in block.Lines)
            {
                float lineWidth = AlignInk(line, slanted, trailing, trackingEm);
                width = Math.Max(width, lineWidth);
                if (lineWidth > frameWidth + 0.001f)
                {
                    extra = Math.Max(extra, maxTracking + lineWidth - line.Width);
                }
            }

            // Reflow only if a corrected line did not fit. Bound the retry: an indivisible
            // glyph can still be wider than the frame and must report overflow instead.
            if (pass != 0 || block.MaxWidth is not { } limit || extra <= 0.001f || limit <= 1)
            {
                return (width, slanted.ToImmutable());
            }
            slanted.Clear();
            block.MaxWidth = Math.Max(1, limit - extra);
        }
    }

    private static float AlignInk(TextLine line, ImmutableArray<SlantedRun>.Builder slanted, int trailing, float trackingEm)
    {
        float alignment = line.TextBlock.Alignment switch
        {
            TextAlignment.Right => 1,
            TextAlignment.Center => 0.5f,
            _ => 0,
        };
        float origin = float.PositiveInfinity;
        FontRun? edge = null;
        float left = float.PositiveInfinity;
        float right = float.NegativeInfinity;
        float trailingWidth = 0;
        float trailingLeft = 0;
        float boundaryShift = 0;
        IEnumerable<FontRun> runs = trackingEm == 0 ? line.Runs : line.Runs.OrderBy(r => r.XCoord);
        foreach (FontRun run in runs)
        {
            if (run.RunKind != FontRunKind.Normal || run.Glyphs.Length == 0) { continue; }
            if (run.Start >= trailing)
            {
                run.RunKind = FontRunKind.TrailingWhitespace;
                trailingWidth += run.Width;
                if (run.XCoord < origin) { trailingLeft += run.Width; }
                continue;
            }
            // Arabic spans have zero internal tracking. Restore one gap when the next
            // visual run is a space, digit or other script, never between two Arabic spans.
            if (edge is not null && edge.Style.LetterSpacing == 0 && run.Style.LetterSpacing != 0)
            {
                float gap = Math.Max(-0.99f * edge.Width, trackingEm * edge.Style.FontSize);
                AdjustRightEdge(edge, gap);
                boundaryShift += gap;
            }
            run.XCoord += boundaryShift;
            origin = Math.Min(origin, run.XCoord);
            if (edge is null || run.XCoord > edge.XCoord) { edge = run; }
            // Undo RTK's per-style alignment inside tracking cells; align the line as a
            // whole so a change of size or script cannot move a glyph into its neighbour.
            float offset = boundaryShift - alignment * run.Style.LetterSpacing;
            if (offset != 0) { run.MoveGlyphs(offset, 0); }
            if (run.Style is not Style { FontItalic: true } ink || run.Typeface.IsItalic) { continue; }

            var synthetic = new SlantedRun(run, ink);
            synthetic.IncludeInk(ref left, ref right);
            slanted.Add(synthetic);
            // Keep RTK's highlight and bidi/caret geometry, replacing only the visible ink.
            run.Style = ink.Modify(textColor: SKColors.Transparent, haloWidth: 0, haloColor: SKColors.Empty,
                underline: UnderlineStyle.None, strikeThrough: StrikeThroughStyle.None);
        }
        if (edge is null) { return 0; }

        float tracking = edge.Style.LetterSpacing;
        AdjustRightEdge(edge, -tracking);
        float leading = Math.Max(0, origin - left);
        float width = leading + Math.Max(line.Width + boundaryShift - tracking - trailingWidth, right - origin);
        float dx = leading + (line.Width - width) * alignment - trailingLeft;
        foreach (FontRun run in line.Runs)
        {
            float shift = dx;
            if (run.RunKind == FontRunKind.TrailingWhitespace && run.XCoord > origin) { shift += boundaryShift - tracking; }
            if (shift == 0) { continue; }
            run.XCoord += shift;
            run.MoveGlyphs(shift, 0);
        }
        return width;
    }

    private static void AdjustRightEdge(FontRun run, float amount)
    {
        if (amount == 0) { return; }
        run.Width += amount;
        if (run.Direction == TextDirection.RTL)
        {
            // The logical start of the rightmost RTL cluster is its right edge.
            var coords = run.RelativeCodePointXCoords.AsSpan();
            float first = coords[0];
            for (int i = 0; i < coords.Length && coords[i] == first; i++) { coords[i] += amount; }
        }
    }

    // RichTextKit chooses an italic face but does not synthesize one for upright-only families.
    private readonly record struct SlantedRun(FontRun Run, Style Ink)
    {
        private SKFont CreateFont() => new(Run.Typeface, Ink.FontSize)
        {
            SkewX = -0.20f,
            Subpixel = true,
            Hinting = SKFontHinting.None,
        };

        public void IncludeInk(ref float left, ref float right)
        {
            using var font = CreateFont();
            var bounds = new SKRect[Run.Glyphs.Length];
            font.GetGlyphWidths(Run.Glyphs.AsSpan(), default, bounds);
            for (int i = 0; i < bounds.Length; i++)
            {
                if (bounds[i].IsEmpty) { continue; }
                float x = Run.GlyphPositions[i].X;
                left = Math.Min(left, x + bounds[i].Left);
                right = Math.Max(right, x + bounds[i].Right);
            }
        }

        public void Draw(SKCanvas canvas, float x, float y)
        {
            using var font = CreateFont();
            using var builder = new SKTextBlobBuilder();
            builder.AddPositionedRun(Run.Glyphs.AsSpan(), font, Run.GlyphPositions.AsSpan());
            using var blob = builder.Build();
            using var paint = new SKPaint { IsAntialias = true, Color = Ink.TextColor };
            using var outline = Ink.HaloWidth > 0 && Ink.HaloColor.Alpha > 0 ? new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeJoin = SKStrokeJoin.Round,
                Color = Ink.HaloColor,
            } : null;
            float baseline = Run.Line.YCoord + Run.Line.BaseLine;
            float left = Run.XCoord;
            float right = left + Run.Width;
            float halo = Ink.HaloWidth;
            SKFontMetrics metrics = font.Metrics;
            if (Ink.Underline != UnderlineStyle.None)
            {
                float at = baseline + Math.Max(1, metrics.UnderlinePosition ?? 0);
                float thickness = Math.Max(1, metrics.UnderlineThickness ?? 1);
                float cursor = left;
                if (Ink.Underline == UnderlineStyle.Gapped)
                {
                    // Intercepts are in blob (paragraph) coordinates, not canvas coordinates.
                    float[] gaps = blob.GetIntercepts(at - thickness / 2, at + thickness);
                    for (int i = 0; i + 1 < gaps.Length; i += 2)
                    {
                        Underline(cursor, Math.Min(right, gaps[i] - thickness));
                        cursor = Math.Max(cursor, gaps[i + 1] + thickness);
                    }
                }
                Underline(cursor, right);

                void Underline(float from, float to)
                {
                    if (to <= from) { return; }
                    if (outline is not null) { Rule(from, to, at, thickness + halo, outline); }
                    Rule(from, to, at, thickness, paint);
                }
            }

            float strike = baseline + (metrics.StrikeoutPosition ?? 0);
            float stroke = Math.Max(1, metrics.StrikeoutThickness ?? 1);
            if (outline is not null)
            {
                if (Ink.StrikeThrough != StrikeThroughStyle.None) { Rule(left, right, strike, stroke + halo, outline); }
                outline.StrokeWidth = halo;
                canvas.DrawText(blob, x, y, outline);
            }
            canvas.DrawText(blob, x, y, paint);
            if (Ink.StrikeThrough != StrikeThroughStyle.None) { Rule(left, right, strike, stroke, paint); }

            void Rule(float from, float to, float at, float thickness, SKPaint brush)
            {
                brush.StrokeWidth = thickness;
                canvas.DrawLine(x + from, y + at, x + to, y + at, brush);
            }
        }
    }
}
