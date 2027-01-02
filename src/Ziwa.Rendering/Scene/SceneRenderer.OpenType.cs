using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering;

public sealed partial class SceneRenderer
{
    public IReadOnlyList<string> GetSupportedOpenTypeFeatures(string family, int weight) =>
        OpenTypeFeatureCatalog.GetTags(_shaper.FontRegistry.ResolveFont(family, weight));
}
