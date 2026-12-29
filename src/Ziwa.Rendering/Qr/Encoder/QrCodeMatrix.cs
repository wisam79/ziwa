namespace Ziwa.Rendering.Qr;

public readonly record struct QrCodeMatrix(int Size, bool[] Modules)
{
    public bool this[int x, int y] => Modules[(y * Size) + x];
}
