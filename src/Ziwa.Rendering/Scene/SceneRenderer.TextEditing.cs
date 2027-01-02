using System.Runtime.CompilerServices;
using Ziwa.Domain.Models;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering;

public sealed partial class SceneRenderer
{
    private readonly ConditionalWeakTable<TextNode, TextEditLayout> _editLayouts = new();

    /// <summary>Editing geometry for straight text, in absolute page millimeters before rotation.</summary>
    public TextEditLayout GetTextEditLayout(TextNode node) => _editLayouts.GetValue(node, CreateTextEditLayout);

    private TextEditLayout CreateTextEditLayout(TextNode node)
    {
        var builder = new TextEditLayout.Builder(node);
        if (node.HasRichStyleRuns && node.Text.Length > 0 && !HasActiveCurve(node))
        {
            _richTextRenderer.AddEditLines(node, builder);
        }
        else
        {
            foreach (StraightTextLayout.Line line in GetStraightLayout(node).Lines)
            {
                // Follow the same pen advances as the shaper, not the offset ink of marks or swashes.
                float pen = 0;
                foreach (ShapedGlyph glyph in line.Shape.Glyphs)
                {
                    float left = line.OriginXMm + pen;
                    pen += glyph.AdvanceMm;
                    float right = line.OriginXMm + pen;
                    builder.AddCluster(line.TextStart + glyph.SourceIndex,
                        glyph.IsRightToLeft ? right : left, glyph.IsRightToLeft ? left : right);
                }

                builder.FinishLine(line.SourceStart, line.TextStart + line.Text.Length, line.OriginXMm,
                    line.BaselineYMm - line.Shape.AscentMm, line.Shape.AscentMm + line.Shape.DescentMm);
            }
        }

        return builder.Build();
    }
}
