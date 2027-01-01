using Ziwa.Application.Abstractions;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;

namespace Ziwa.Infrastructure.Assets;

public sealed class FileImageAssetImporter : IImageAssetImporter, IImageFileReader
{
    public const long MaxImageFileBytes = 128L * 1024L * 1024L;
    private readonly AssetStore _assetStore;

    public FileImageAssetImporter(AssetStore assetStore)
    {
        _assetStore = assetStore;
    }

    public async Task<AssetId> ImportImageFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var file = await ReadImageFileAsync(filePath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return _assetStore.RegisterAsset(file.Bytes.Span);
    }

    public async Task<(string Name, ReadOnlyMemory<byte> Bytes)> ReadImageFileAsync(
        string filePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));
        }

        string fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Selected image file was not found.", fullPath);
        }

        byte[] allBytes;
        await using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        {
            long size = fs.Length;
            if (size <= 0 || size > MaxImageFileBytes)
            {
                throw new InvalidDataException($"Image size ({size} bytes) exceeds allowed limits.");
            }

            allBytes = new byte[(int)size];
            await fs.ReadExactlyAsync(allBytes.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (fs.Length != size)
            {
                throw new InvalidDataException("Image size changed while reading.");
            }
        }

        if (!HasSupportedRasterMagicBytes(allBytes.AsSpan(0, Math.Min(16, allBytes.Length))))
        {
            throw new InvalidDataException("الملف المختار ليس صورة مدعومة (PNG / JPEG / WebP / BMP).");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (Path.GetFileNameWithoutExtension(fullPath), allBytes);
    }

    public static bool HasSupportedRasterMagicBytes(ReadOnlySpan<byte> header)
    {
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (header.Length >= 8 &&
            header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
            header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
        {
            return true;
        }

        // JPEG: FF D8 FF
        if (header.Length >= 3 &&
            header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return true;
        }

        // WebP: RIFF....WEBP
        if (header.Length >= 12 &&
            header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F' &&
            header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P')
        {
            return true;
        }

        // BMP: 42 4D
        if (header.Length >= 2 && header[0] == (byte)'B' && header[1] == (byte)'M')
        {
            return true;
        }

        return false;
    }
}
