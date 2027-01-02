using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Session;

public sealed record OperationTicket(
    Guid OperationId,
    DocumentId DocumentId,
    NodeId? TargetNodeId,
    CancellationToken Token,
    SlotId? TargetSlotId = null,
    PageId? TargetPageId = null,
    long? ExpectedGeneration = null,
    AssetId? ExpectedSourceAssetId = null,
    long? ExpectedRevision = null,
    AssetId? ExpectedOriginalAssetId = null)
{
    public bool MatchesImage(AssetId current, AssetId original) =>
        (ExpectedSourceAssetId is not { IsEmpty: false } source || current == source) &&
        (ExpectedOriginalAssetId is not { IsEmpty: false } expected || original == expected);
}
