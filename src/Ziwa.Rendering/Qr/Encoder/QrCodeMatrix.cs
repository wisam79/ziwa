namespace Ziwa.Rendering.Qr;

public readonly record struct QrCodeMatrix(int Size, bool[] Modules)
{
    public bool this[int x, int y] => Modules[(y * Size) + x];
}

internal readonly record struct QrVersionSpec(
    int Version,
    int DataCodewords,
    int EccPerBlock,
    int Group1Blocks,
    int Group1Data,
    int Group2Blocks,
    int Group2Data,
    int[] AlignmentCenters);

internal static class QrVersionTable
{
    public static readonly QrVersionSpec[] VersionsM =
    [
        new(1, 16, 10, 1, 16, 0, 0, []),
        new(2, 28, 16, 1, 28, 0, 0, [6, 18]),
        new(3, 44, 26, 1, 44, 0, 0, [6, 22]),
        new(4, 64, 18, 2, 32, 0, 0, [6, 26]),
        new(5, 86, 24, 2, 43, 0, 0, [6, 30]),
        new(6, 108, 16, 4, 27, 0, 0, [6, 34]),
        new(7, 124, 18, 4, 31, 0, 0, [6, 22, 38]),
        new(8, 154, 22, 2, 38, 2, 39, [6, 24, 42]),
        new(9, 182, 22, 3, 36, 2, 37, [6, 26, 46]),
        new(10, 216, 26, 4, 43, 1, 44, [6, 28, 50]),
        new(11, 254, 30, 1, 50, 4, 51, [6, 30, 54]),
        new(12, 290, 22, 6, 36, 2, 37, [6, 32, 58]),
    ];
}
