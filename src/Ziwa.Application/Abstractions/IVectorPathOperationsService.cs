using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Abstractions;

public sealed record VectorCustomPathResult(RectMm BoundsMm, string NormalizedSvgPathData);

public interface IVectorPathOperationsService
{
    VectorCustomPathResult? ComputeBooleanOperation(
        IReadOnlyList<ShapeNode> shapes,
        VectorBooleanOpKind operation);

    VectorCustomPathResult? ComputeDieCutContour(
        SceneNode node,
        double offsetMm);
}
