using System.Collections.Immutable;
using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering;

public sealed partial class SceneRenderer
{
    /// <summary>Whether the shaped text (not its decorations) exceeds an active straight text frame.</summary>
    public bool HasTextOverflow(TextNode node)
    {
        if (!node.WrapToFrame || HasActiveCurve(node) || string.IsNullOrEmpty(node.Text))
        {
            return false;
        }

        return node.HasRichStyleRuns
            ? _richTextRenderer.HasOverflow(node)
            : GetStraightLayout(node).HasOverflow;
    }

    /// <summary>Measures shaped bounds, overflow status, and wrapped visual lines for straight text nodes.</summary>
    public MeasuredTextMetrics MeasureTextMetrics(TextNode node)
    {
        double fallbackLineHeight = Math.Max(1.0, DomainMath.PtToMm(node.FontSizePt) * node.LineHeight);
        if (string.IsNullOrEmpty(node.Text))
        {
            return new MeasuredTextMetrics(0.0, fallbackLineHeight, false, []);
        }

        if (node.HasRichStyleRuns && !HasActiveCurve(node))
        {
            return _richTextRenderer.Measure(node);
        }

        StraightTextLayout layout = GetStraightLayout(node);
        ImmutableArray<string> visualLines = layout.Lines.Select(static l => l.Text).ToImmutableArray();
        return new MeasuredTextMetrics(
            layout.WidthMm,
            layout.HeightMm,
            node.WrapToFrame && !HasActiveCurve(node) && layout.HasOverflow,
            visualLines);
    }

    private static bool HasActiveCurve(TextNode node) => node.Curve is { Kind: not TextCurveKind.None };

    private StraightTextLayout GetStraightLayout(TextNode node) =>
        _textLayouts.GetValue(node, CreateStraightLayout);

    private StraightTextLayout CreateStraightLayout(TextNode node) => StraightTextLayout.Create(node, _shaper);

    private void DrawTextNode(SKCanvas canvas, TextNode textNode)
    {
        if (string.IsNullOrWhiteSpace(textNode.Text))
        {
            return;
        }

        using var textPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = ToSkColor(textNode.Color),
            IsAntialias = true,
        };

        if (HasActiveCurve(textNode))
        {
            _curveRenderer.DrawCurvedText(canvas, textNode, textPaint);
            return;
        }

        if (textNode.HasRichStyleRuns)
        {
            _richTextRenderer.Draw(canvas, textNode);
            return;
        }

        StraightTextLayout layout = GetStraightLayout(textNode);
        if (textNode.WrapToFrame)
        {
            // RenderNode saves/restores the already rotated canvas. Clip *before* all effects.
            canvas.ClipRect(ToSkRect(textNode.BoundsMm), SKClipOperation.Intersect, antialias: true);
        }

        var lineBlobs = new List<SKTextBlob>(layout.Lines.Length);
        var decorationRects = (textNode.IsUnderline || textNode.IsStrikethrough) ? new List<SKRect>(layout.Lines.Length * 2) : null;
        try
        {
            float decThickness = Math.Max(0.18f, (float)layout.FontSizeMm * 0.065f);
            float underlineOffset = (float)layout.FontSizeMm * 0.14f;
            float strikeOffset = -(float)layout.FontSizeMm * 0.28f;

            foreach (StraightTextLayout.Line line in layout.Lines)
            {
                SKTextBlob? blob = _shaper.BuildTextBlob(line.Shape, textNode.FontFamily, textNode.FontWeight,
                    layout.FontSizeMm, line.OriginXMm, line.BaselineYMm, textNode.IsItalic);
                if (blob is not null)
                {
                    lineBlobs.Add(blob);
                }

                if (decorationRects is not null && line.Shape.TotalAdvanceMm > 0.01f)
                {
                    if (textNode.IsUnderline)
                    {
                        decorationRects.Add(SKRect.Create(
                            line.OriginXMm,
                            line.BaselineYMm + underlineOffset - (decThickness * 0.5f),
                            line.Shape.TotalAdvanceMm,
                            decThickness));
                    }

                    if (textNode.IsStrikethrough)
                    {
                        decorationRects.Add(SKRect.Create(
                            line.OriginXMm,
                            line.BaselineYMm + strikeOffset - (decThickness * 0.5f),
                            line.Shape.TotalAdvanceMm,
                            decThickness));
                    }
                }
            }

            TextEffectSpec effects = textNode.EffectiveEffects;

            if (effects.PillBackgroundColor is { A: > 0 } pillBg && lineBlobs.Count > 0)
            {
                float pad = (float)effects.PillPaddingMm;
                float pillWidth = layout.WidthMm + (pad * 2f);
                float pillX = StraightTextLayout.AlignedX(textNode, layout.WidthMm) - pad;
                var pillRect = SKRect.Create(pillX, (float)textNode.BoundsMm.Y - pad, pillWidth, layout.HeightMm + (pad * 2f));
                float radius = (float)effects.PillCornerRadiusMm;
                using var pillPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(pillBg),
                    IsAntialias = true,
                };
                canvas.DrawRoundRect(pillRect, radius, radius, pillPaint);
            }

            if (effects.Shadow is { Color.A: > 0 } shadow)
            {
                float sigma = (float)Math.Max(0.0, shadow.BlurRadiusMm * 0.5);
                using SKImageFilter? blur = sigma > 0.001f ? SKImageFilter.CreateBlur(sigma, sigma) : null;
                using var shadowPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = ToSkColor(shadow.Color),
                    IsAntialias = true,
                    ImageFilter = blur,
                };
                foreach (SKTextBlob blob in lineBlobs)
                {
                    canvas.DrawText(blob, (float)shadow.OffsetXMm, (float)shadow.OffsetYMm, shadowPaint);
                }

                if (decorationRects is not null)
                {
                    foreach (SKRect dr in decorationRects)
                    {
                        SKRect shifted = dr;
                        shifted.Offset((float)shadow.OffsetXMm, (float)shadow.OffsetYMm);
                        canvas.DrawRect(shifted, shadowPaint);
                    }
                }
            }

            if (VisibleStroke(effects.Outline) is { } outline)
            {
                using var outlinePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = ToSkColor(outline.Color),
                    StrokeWidth = (float)(outline.WidthMm * 2.0),
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true,
                };
                foreach (SKTextBlob blob in lineBlobs)
                {
                    canvas.DrawText(blob, 0f, 0f, outlinePaint);
                }

                if (decorationRects is not null)
                {
                    foreach (SKRect dr in decorationRects)
                    {
                        canvas.DrawRect(dr, outlinePaint);
                    }
                }
            }

            foreach (SKTextBlob blob in lineBlobs)
            {
                canvas.DrawText(blob, 0f, 0f, textPaint);
            }

            if (decorationRects is not null)
            {
                foreach (SKRect dr in decorationRects)
                {
                    canvas.DrawRect(dr, textPaint);
                }
            }
        }
        finally
        {
            foreach (SKTextBlob blob in lineBlobs)
            {
                blob.Dispose();
            }
        }
    }
}
