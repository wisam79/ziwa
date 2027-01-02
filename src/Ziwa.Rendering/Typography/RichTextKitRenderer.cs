using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using SkiaSharp;
using Topten.RichTextKit;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Typography;

internal sealed partial class RichTextKitRenderer
{
    private readonly record struct Paragraph(TextBlock Block, float X, float Y, int SourceStart, ImmutableArray<SlantedRun> Slanted);

    private sealed record CachedRichLayout(
        ImmutableArray<Paragraph> Paragraphs,
        float WidthMm,
        float HeightMm,
        bool HasOverflow,
        ImmutableArray<string> VisualLines)
    {
        public void Paint(SKCanvas canvas, float offsetX = 0f, float offsetY = 0f)
        {
            foreach (Paragraph paragraph in Paragraphs)
            {
                float x = paragraph.X + offsetX;
                float y = paragraph.Y + offsetY;
                paragraph.Block.Paint(canvas, new SKPoint(x, y));
                foreach (var run in paragraph.Slanted) { run.Draw(canvas, x, y); }
            }
        }
    }

    private readonly ZiwaRichTextFontMapper _fontMapper;
    private readonly ConditionalWeakTable<TextNode, CachedRichLayout> _cache = new();

    public RichTextKitRenderer(FontRegistry fontRegistry)
    {
        _fontMapper = new ZiwaRichTextFontMapper(fontRegistry);
    }

    public MeasuredTextMetrics Measure(TextNode node)
    {
        if (string.IsNullOrEmpty(node.Text))
        {
            double fallbackH = Math.Max(1.0, DomainMath.PtToMm(node.FontSizePt) * node.LineHeight);
            return new MeasuredTextMetrics(0.0, fallbackH, false, []);
        }

        CachedRichLayout layout = GetOrBuildLayout(node);
        return new MeasuredTextMetrics(layout.WidthMm, layout.HeightMm, layout.HasOverflow, layout.VisualLines);
    }

    public bool HasOverflow(TextNode node) =>
        node.WrapToFrame && !string.IsNullOrEmpty(node.Text) && GetOrBuildLayout(node).HasOverflow;

    public void Draw(SKCanvas canvas, TextNode node)
    {
        if (string.IsNullOrEmpty(node.Text))
        {
            return;
        }

        CachedRichLayout layout = GetOrBuildLayout(node);
        float ptToMm = (float)DomainMath.PtToMm(1.0);
        int clipSave = canvas.Save();
        try
        {
            if (node.WrapToFrame)
            {
                canvas.ClipRect(
                    SKRect.Create(
                        (float)node.BoundsMm.X,
                        (float)node.BoundsMm.Y,
                        (float)node.BoundsMm.Width,
                        (float)node.BoundsMm.Height),
                    SKClipOperation.Intersect,
                    antialias: true);
            }

            TextEffectSpec effects = node.EffectiveEffects;
            if (effects.PillBackgroundColor is { A: > 0 } pillBg)
            {
                float pad = (float)effects.PillPaddingMm;
                float pillX = node.Alignment switch
                {
                    TextAlignmentKind.Right => (float)node.BoundsMm.Right - layout.WidthMm - pad,
                    TextAlignmentKind.Center => (float)node.BoundsMm.X + (((float)node.BoundsMm.Width - layout.WidthMm) * 0.5f) - pad,
                    _ => (float)node.BoundsMm.X - pad,
                };
                var pillRect = SKRect.Create(
                    pillX,
                    (float)node.BoundsMm.Y - pad,
                    layout.WidthMm + (pad * 2f),
                    layout.HeightMm + (pad * 2f));
                float r = (float)effects.PillCornerRadiusMm;
                using var pillPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(pillBg),
                    IsAntialias = true,
                };
                canvas.DrawRoundRect(pillRect, r, r, pillPaint);
            }

            canvas.Translate((float)node.BoundsMm.X, (float)node.BoundsMm.Y);
            canvas.Scale(ptToMm, ptToMm);

            if (effects.Shadow is { Color.A: > 0 } shadow)
            {
                float sigmaPt = (float)DomainMath.MmToPt(Math.Max(0.0, shadow.BlurRadiusMm * 0.5));
                using SKImageFilter? blur = sigmaPt > 0.001f ? SKImageFilter.CreateBlur(sigmaPt, sigmaPt) : null;
                using SKColorFilter tint = SKColorFilter.CreateBlendMode(ToSkColor(shadow.Color), SKBlendMode.SrcIn);
                using var layerPaint = new SKPaint { ColorFilter = tint, ImageFilter = blur };
                int sSave = canvas.SaveLayer(layerPaint);
                try
                {
                    layout.Paint(canvas, (float)DomainMath.MmToPt(shadow.OffsetXMm), (float)DomainMath.MmToPt(shadow.OffsetYMm));
                }
                finally
                {
                    canvas.RestoreToCount(sSave);
                }
            }

            layout.Paint(canvas);
        }
        finally
        {
            canvas.RestoreToCount(clipSave);
        }
    }

    private CachedRichLayout GetOrBuildLayout(TextNode node) =>
        _cache.GetValue(node, BuildLayout);

    private CachedRichLayout BuildLayout(TextNode node)
    {
        var paragraphs = ImmutableArray.CreateBuilder<Paragraph>();
        var visualLines = ImmutableArray.CreateBuilder<string>();
        float frameWidth = (float)DomainMath.MmToPt(node.BoundsMm.Width);
        float width = 0f;
        float height = 0f;

        // Style ranges address the original UTF-16 string. Don't normalize CRLF before slicing runs.
        var segments = ProjectSegments(node, node.Text);
        int segment = 0;
        int start = 0;
        foreach (ReadOnlySpan<char> text in node.Text.AsSpan().EnumerateLines())
        {
            if (paragraphs.Count > 0)
            {
                height += (float)Math.Max(0, node.ParagraphSpacingPt);
            }

            int end = start + text.Length;
            int contentEnd = start + text.TrimEnd().Length;
            var block = CreateBlock(node, frameWidth);
            while (segment + 1 < segments.Count && segments[segment].End <= start)
            {
                segment++;
            }

            float maxTracking = 0;
            if (text.IsEmpty)
            {
                // Give empty (including trailing) paragraphs one styled baseline without visible ink.
                block.AddText("\n", segments[segment].Style);
            }
            else
            {
                for (int i = segment; i < segments.Count && segments[i].Start < end; i++)
                {
                    var (from, to, style) = segments[i];
                    from = Math.Max(start, from);
                    to = Math.Min(end, to);
                    if (from < contentEnd)
                    {
                        maxTracking = Math.Max(maxTracking, style.LetterSpacing);
                        block.AddText(node.Text[from..Math.Min(contentEnd, to)], style);
                    }
                    // RTK marks soft-break spaces, but not spaces at the end of a hard paragraph.
                    // Isolate them without deleting any UTF-16 positions from the caret map.
                    if (to > contentEnd)
                    {
                        block.AddText(node.Text[Math.Max(contentEnd, from)..to], style.Modify(letterSpacing: 0));
                    }
                }
            }

            int trailing = contentEnd == end ? int.MaxValue : block.CharacterToCodePointIndex(contentEnd - start);
            var (inkWidth, slanted) = LayoutInk(block, frameWidth, maxTracking, trailing, (float)node.LetterSpacingEm);
            float freeWidth = frameWidth - (block.MaxWidth ?? block.MeasuredWidth);
            float x = node.Alignment switch
            {
                TextAlignmentKind.Right => freeWidth,
                TextAlignmentKind.Center => freeWidth * 0.5f,
                _ => 0f,
            };
            paragraphs.Add(new Paragraph(block, x, height, start, slanted));
            width = Math.Max(width, inkWidth);
            height += block.MeasuredHeight;

            foreach (TextLine line in block.Lines)
            {
                int from = block.CodePointToCharacterIndex(line.Start);
                int to = block.CodePointToCharacterIndex(line.End);
                visualLines.Add(text.IsEmpty ? string.Empty : text[from..to].ToString());
            }

            start = end + (node.Text.AsSpan(end).StartsWith("\r\n", StringComparison.Ordinal) ? 2 : 1);
        }

        float widthMm = (float)DomainMath.PtToMm(width);
        float heightMm = (float)DomainMath.PtToMm(height);
        bool overflow = node.WrapToFrame && (widthMm > node.BoundsMm.Width + 0.05 || heightMm > node.BoundsMm.Height + 0.05);
        return new CachedRichLayout(paragraphs.ToImmutable(), widthMm, heightMm, overflow, visualLines.ToImmutable());
    }

    private TextBlock CreateBlock(TextNode node, float frameWidth)
    {
        var block = new TextBlock
        {
            FontMapper = _fontMapper,
            BaseDirection = node.Direction switch
            {
                TextDirectionMode.Rtl => TextDirection.RTL,
                TextDirectionMode.Ltr => TextDirection.LTR,
                _ => TextDirection.Auto,
            },
            Alignment = node.Alignment switch
            {
                TextAlignmentKind.Right => TextAlignment.Right,
                TextAlignmentKind.Center => TextAlignment.Center,
                _ => TextAlignment.Left,
            },
        };

        if (node.WrapToFrame)
        {
            block.MaxWidth = Math.Max(1f, frameWidth);
        }

        return block;
    }

    private static List<(int Start, int End, Style Style)> ProjectSegments(TextNode node, string text)
    {
        int len = text.Length;
        if (len == 0)
        {
            return [];
        }

        var boundaries = new SortedSet<int> { 0, len };
        if (!node.StyleRuns.IsDefaultOrEmpty)
        {
            foreach (TextStyleRun run in node.StyleRuns)
            {
                int s = Math.Clamp(run.StartIndex, 0, len);
                int e = Math.Clamp(run.StartIndex + run.Length, s, len);
                boundaries.Add(s);
                boundaries.Add(e);
            }
        }

        int[] pts = [.. boundaries];
        var result = new List<(int, int, Style)>(pts.Length - 1);
        StrokeSpec? nodeOutline = node.EffectiveEffects.Outline is { WidthMm: > 0.0, Color.A: > 0 } o ? o : null;

        // Keep paint ranges independent of shaping. Adjacent Arabic ranges can still be
        // shaped together by RichTextKit, even across colour or highlight changes.
        bool arabic = false;
        for (int i = 0; i < pts.Length - 1; i++)
        {
            int start = pts[i];
            int end = pts[i + 1];
            if (end <= start)
            {
                continue;
            }

            string fontFamily = node.FontFamily;
            double fontSizePt = node.FontSizePt;
            int fontWeight = node.FontWeight;
            ColorRgba color = node.Color;
            bool italic = node.IsItalic;
            bool underline = node.IsUnderline;
            bool strike = node.IsStrikethrough;
            ColorRgba? bg = null;

            if (!node.StyleRuns.IsDefaultOrEmpty)
            {
                foreach (TextStyleRun run in node.StyleRuns)
                {
                    int rs = run.StartIndex;
                    int re = run.StartIndex + run.Length;
                    if (start >= rs && end <= re)
                    {
                        if (!string.IsNullOrWhiteSpace(run.FontFamily)) { fontFamily = run.FontFamily; }
                        if (run.FontSizePt is { } fs) { fontSizePt = fs; }
                        if (run.FontWeight is { } fw) { fontWeight = fw; }
                        if (run.Color is { } col) { color = col; }
                        if (run.IsItalic is { } it) { italic = it; }
                        if (run.IsUnderline is { } ul) { underline = ul; }
                        if (run.IsStrikethrough is { } st) { strike = st; }
                        if (run.HighlightColor is { } hl) { bg = hl; }
                    }
                }
            }

            var style = new Style
            {
                FontFamily = fontFamily,
                FontSize = (float)Math.Clamp(fontSizePt, 1.0, 400.0),
                FontWeight = Math.Clamp(fontWeight, 100, 1000),
                FontItalic = italic,
                Underline = underline ? UnderlineStyle.Gapped : UnderlineStyle.None,
                StrikeThrough = strike ? StrikeThroughStyle.Solid : StrikeThroughStyle.None,
                LineHeight = (float)Math.Max(0.5, node.LineHeight),
                LetterSpacing = (float)(node.LetterSpacingEm * fontSizePt),
                TextColor = ToSkColor(color),
                BackgroundColor = bg is { A: > 0 } h ? ToSkColor(h) : SKColors.Empty,
                HaloColor = nodeOutline is not null ? ToSkColor(nodeOutline.Color) : SKColors.Empty,
                HaloWidth = nodeOutline is not null ? (float)DomainMath.MmToPt(nodeOutline.WidthMm * 2.0) : 0f,
                TextDirection = node.Direction switch
                {
                    TextDirectionMode.Rtl => TextDirection.RTL,
                    TextDirectionMode.Ltr => TextDirection.LTR,
                    _ => TextDirection.Auto,
                },
            };

            if (style.LetterSpacing == 0)
            {
                result.Add((start, end, style));
                continue;
            }

            Style? joined = null;
            for (int j = start; j < end; j++)
            {
                char c = text[j];
                // Marks and join controls inherit their base, including on Latin graphemes.
                bool next = HarfBuzzArabicShaper.IsArabicLetter(c) || (arabic && HarfBuzzArabicShaper.IsArabicLetterOrMark(c));
                if (next != arabic)
                {
                    if (j > start) { result.Add((start, j, TrackedStyle())); }
                    start = j;
                    arabic = next;
                }
            }
            result.Add((start, end, TrackedStyle()));

            Style TrackedStyle() => arabic ? joined ??= style.Modify(letterSpacing: 0) : style;
        }

        return result;
    }

    private static SKColor ToSkColor(ColorRgba c) => new(c.R, c.G, c.B, c.A);
}
