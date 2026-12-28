using Ziwa.Domain.Primitives;

namespace Ziwa.Infrastructure.Ai;

public sealed partial class ModalAiUpscaler
{
    private sealed record PreparedUploadPayload(
        int WidthPx,
        int HeightPx,
        int EncodedByteLength,
        string DataUrl,
        byte[]? OriginalAlphaChannel);

    private sealed record ParsedModalSuccessResponse(
        byte[] DecodedImageBytes,
        double? ExecutionSeconds,
        string? RequestId,
        int? UsedToday,
        int? DailyLimit);

    private sealed record FinalizedOutputAsset(
        AssetId AssetId,
        int WidthPx,
        int HeightPx);
}
