using Ziwa.Application.Abstractions;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Geometry;

namespace Ziwa.Infrastructure.Vector;

public sealed class ClipperVectorPathService : IVectorPathOperationsService
{
    private readonly ClipperVectorPathEngine _engine;

    public ClipperVectorPathService(IRenderAssetProvider assetProvider)
    {
        _engine = new ClipperVectorPathEngine(assetProvider);
    }

    public VectorCustomPathResult? ComputeBooleanOperation(
        IReadOnlyList<ShapeNode> shapes,
        VectorBooleanOpKind operation)
    {
        var result = _engine.ComputeBooleanOperation(shapes, operation);
        return result is { } r ? new VectorCustomPathResult(r.BoundsMm, r.NormalizedSvgPathData) : null;
    }

    public VectorCustomPathResult? ComputeDieCutContour(
        SceneNode node,
        double offsetMm)
    {
        var result = _engine.ComputeDieCutContour(node, offsetMm);
        return result is { } r ? new VectorCustomPathResult(r.BoundsMm, r.NormalizedSvgPathData) : null;
    }
}
