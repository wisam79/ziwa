using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static partial class FreeformSceneOperations
{
    public static ZiwaDocument SetTextOpenTypeFeature(ZiwaDocument doc, NodeId id, string tag, bool enabled)
    {
        if (doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == id) is not TextNode
            { IsLocked: false, IsVisible: true, HasRichStyleRuns: false } text)
        {
            return doc;
        }

        OpenTypeFeatures features = text.OpenTypeFeatures.WithEnabled(tag, enabled);
        return features == text.OpenTypeFeatures ? doc : ReplaceNode(doc, id, text with { OpenTypeFeatures = features });
    }
}
