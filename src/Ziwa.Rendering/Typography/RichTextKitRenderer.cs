using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using SkiaSharp;
using Topten.RichTextKit;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Typography;

internal sealed class RichTextKitRenderer
{
    private sealed record CachedRichLayout(
        TextBlock Block,
        float WidthMm,
        float HeightMm,
        bool HasOverflow,
        ImmutableArray<string> VisualLines);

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
        double frameWidthPt = DomainMath.MmToPt(node.BoundsMm.Width);
        float originOffsetXPt = 0f;
        if (!node.WrapToFrame)
        {
            float blockW = layout.Block.MeasuredWidth;
            originOffsetXPt = node.Alignment switch
            {
                TextAlignmentKind.Right => (float)frameWidthPt - blockW,
                TextAlignmentKind.Center => ((float)frameWidthPt - blockW) * 0.5f,
                _ => 0f,
            };
        }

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
                    layout.Block.Paint(
                        canvas,
                        new SKPoint(
                            originOffsetXPt + (float)DomainMath.MmToPt(shadow.OffsetXMm),
                            (float)DomainMath.MmToPt(shadow.OffsetYMm)));
                }
                finally
                {
                    canvas.RestoreToCount(sSave);
                }
            }

            layout.Block.Paint(canvas, new SKPoint(originOffsetXPt, 0f));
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
        string normalizedText = node.Text.ReplaceLineEndings("\n");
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
            block.MaxWidth = Math.Max(1f, (float)DomainMath.MmToPt(node.BoundsMm.Width));
        }

        List<(int Start, int End, Style Style)> segments = ProjectSegments(node, normalizedText);
        foreach ((int start, int end, Style style) in segments)
        {
            if (end > start)
            {
                block.AddText(normalizedText[start..end], style);
            }
        }

        block.Layout();

        float widthMm = (float)DomainMath.PtToMm(block.MeasuredWidth);
        float heightMm = (float)DomainMath.PtToMm(block.MeasuredHeight);
        bool overflow = node.WrapToFrame && (widthMm > node.BoundsMm.Width + 0.05 || heightMm > node.BoundsMm.Height + 0.05);

        var linesBuilder = ImmutableArray.CreateBuilder<string>(block.Lines.Count);
        foreach (TextLine line in block.Lines)
        {
            int s = Math.Clamp(line.Start, 0, normalizedText.Length);
            int l = Math.Clamp(line.Length, 0, normalizedText.Length - s);
            linesBuilder.Add(l > 0 ? normalizedText.Substring(s, l).TrimEnd('\n') : string.Empty);
        }

        return new CachedRichLayout(block, widthMm, heightMm, overflow, linesBuilder.ToImmutable());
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
                FontWeight = Math.Clamp(fontWeight, 100, 900),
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

            result.Add((start, end, style));
        }

        return result;
    }

    private static SKColor ToSkColor(ColorRgba c) => new(c.R, c.G, c.B, c.A);
}
