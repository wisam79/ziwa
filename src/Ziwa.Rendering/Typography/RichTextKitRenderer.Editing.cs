using Topten.RichTextKit;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;

namespace Ziwa.Rendering.Typography;

internal sealed partial class RichTextKitRenderer
{
    internal void AddEditLines(TextNode node, TextEditLayout.Builder builder)
    {
        CachedRichLayout layout = GetOrBuildLayout(node);
        int visualLine = 0;
        foreach (Paragraph paragraph in layout.Paragraphs)
        {
            int Source(int codePoint) => paragraph.SourceStart + paragraph.Block.CodePointToCharacterIndex(codePoint);
            double PageX(float x) => node.BoundsMm.X + DomainMath.PtToMm(paragraph.X + x);

            foreach (TextLine line in paragraph.Block.Lines)
            {
                int start = Source(line.Start);
                int length = layout.VisualLines[visualLine++].Length;
                // A blank paragraph has a synthetic newline for metrics. It has no editable advance.
                if (length > 0)
                {
                    foreach (FontRun run in line.Runs)
                    {
                        // Glyph clusters and run coordinates use block-relative code points. Walk
                        // clusters in logical order so a shared ligature gets its entire advance.
                        int from = run.Start;
                        for (int i = 0; i < run.Clusters.Length; i++)
                        {
                            int cluster = run.Clusters[run.Direction == TextDirection.RTL ? run.Clusters.Length - 1 - i : i];
                            if (cluster > from)
                            {
                                AddThrough(cluster);
                            }
                        }
                        if (from < run.End)
                        {
                            AddThrough(run.End);
                        }

                        void AddThrough(int to)
                        {
                            builder.AddCluster(Source(from), PageX(run.GetXCoordOfCodePointIndex(from)),
                                PageX(run.GetXCoordOfCodePointIndex(to)));
                            from = to;
                        }
                    }
                }

                builder.FinishLine(start, start + length, StraightTextLayout.AlignedX(node, 0),
                    node.BoundsMm.Y + DomainMath.PtToMm(paragraph.Y + line.YCoord), DomainMath.PtToMm(line.Height));
            }
        }
    }
}
