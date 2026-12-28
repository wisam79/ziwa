namespace Ziwa.Rendering.Qr;

internal static class QrCodeMatrixEncoder
{
    public static QrVersionSpec SelectVersion(int byteCount)
    {
        foreach (QrVersionSpec spec in QrVersionTable.VersionsM)
        {
            int countBits = spec.Version <= 9 ? 8 : 16;
            int totalDataBits = spec.DataCodewords * 8;
            int neededBits = 4 + countBits + (byteCount * 8);
            if (neededBits <= totalDataBits)
            {
                return spec;
            }
        }

        throw new ArgumentException($"QR payload length ({byteCount} bytes) exceeds supported capacity (287 bytes).", nameof(byteCount));
    }

    public static byte[] BuildDataCodewords(byte[] payload, QrVersionSpec spec)
    {
        var bits = new List<bool>(spec.DataCodewords * 8);
        AppendBits(bits, 0b0100, 4); // Byte mode
        int countBits = spec.Version <= 9 ? 8 : 16;
        AppendBits(bits, payload.Length, countBits);

        foreach (byte b in payload)
        {
            AppendBits(bits, b, 8);
        }

        int capacityBits = spec.DataCodewords * 8;
        int terminatorLength = Math.Min(4, capacityBits - bits.Count);
        AppendBits(bits, 0, terminatorLength);

        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }

        var codewords = new byte[spec.DataCodewords];
        int cwIndex = 0;
        for (int i = 0; i < bits.Count; i += 8)
        {
            byte value = 0;
            for (int b = 0; b < 8; b++)
            {
                if (bits[i + b])
                {
                    value |= (byte)(1 << (7 - b));
                }
            }

            codewords[cwIndex++] = value;
        }

        byte[] padBytes = [0xEC, 0x11];
        int padIdx = 0;
        while (cwIndex < codewords.Length)
        {
            codewords[cwIndex++] = padBytes[padIdx];
            padIdx ^= 1;
        }

        return codewords;
    }

    public static byte[] BuildInterleavedCodewords(byte[] dataCodewords, QrVersionSpec spec)
    {
        int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
        var dataBlocks = new byte[totalBlocks][];
        var eccBlocks = new byte[totalBlocks][];
        byte[] generator = BuildReedSolomonGenerator(spec.EccPerBlock);

        int offset = 0;
        int blockIdx = 0;
        for (int i = 0; i < spec.Group1Blocks; i++)
        {
            dataBlocks[blockIdx] = dataCodewords.AsSpan(offset, spec.Group1Data).ToArray();
            eccBlocks[blockIdx] = ComputeReedSolomonRemainder(dataBlocks[blockIdx], generator, spec.EccPerBlock);
            offset += spec.Group1Data;
            blockIdx++;
        }

        for (int i = 0; i < spec.Group2Blocks; i++)
        {
            dataBlocks[blockIdx] = dataCodewords.AsSpan(offset, spec.Group2Data).ToArray();
            eccBlocks[blockIdx] = ComputeReedSolomonRemainder(dataBlocks[blockIdx], generator, spec.EccPerBlock);
            offset += spec.Group2Data;
            blockIdx++;
        }

        var result = new List<byte>(dataCodewords.Length + (totalBlocks * spec.EccPerBlock));
        int maxDataLen = Math.Max(spec.Group1Data, spec.Group2Data);
        for (int i = 0; i < maxDataLen; i++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                if (i < dataBlocks[b].Length)
                {
                    result.Add(dataBlocks[b][i]);
                }
            }
        }

        for (int i = 0; i < spec.EccPerBlock; i++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                result.Add(eccBlocks[b][i]);
            }
        }

        return [.. result];
    }

    public static void DrawFunctionPatterns(QrVersionSpec spec, int size, bool[] modules, bool[] isFunction)
    {
        for (int i = 0; i < size; i++)
        {
            SetFunctionModule(size, modules, isFunction, 6, i, i % 2 == 0);
            SetFunctionModule(size, modules, isFunction, i, 6, i % 2 == 0);
        }

        DrawFinderPattern(size, modules, isFunction, 3, 3);
        DrawFinderPattern(size, modules, isFunction, size - 4, 3);
        DrawFinderPattern(size, modules, isFunction, 3, size - 4);

        int[] centers = spec.AlignmentCenters;
        for (int i = 0; i < centers.Length; i++)
        {
            for (int j = 0; j < centers.Length; j++)
            {
                bool overlapsFinder =
                    (i == 0 && j == 0) ||
                    (i == 0 && j == centers.Length - 1) ||
                    (i == centers.Length - 1 && j == 0);
                if (!overlapsFinder)
                {
                    DrawAlignmentPattern(size, modules, isFunction, centers[i], centers[j]);
                }
            }
        }

        DrawFormatInfo(size, modules, 0, isFunction);
        if (spec.Version >= 7)
        {
            DrawVersionInfo(size, modules, spec.Version, isFunction);
        }
    }

    public static void PlaceDataBits(int size, bool[] modules, bool[] isFunction, byte[] data)
    {
        int bitIndex = 0;
        int totalBits = data.Length * 8;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;
                    int idx = (y * size) + x;
                    if (isFunction[idx] || bitIndex >= totalBits)
                    {
                        continue;
                    }

                    bool bit = ((data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                    modules[idx] = bit;
                    bitIndex++;
                }
            }
        }
    }

    public static void ApplyMask(int size, bool[] modules, bool[] isFunction, int mask)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int idx = (y * size) + x;
                if (isFunction[idx])
                {
                    continue;
                }

                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3) + (y / 2)) % 2 == 0,
                    5 => ((x * y) % 2) + ((x * y) % 3) == 0,
                    6 => (((x * y) % 2) + ((x * y) % 3)) % 2 == 0,
                    7 => (((x + y) % 2) + ((x * y) % 3)) % 2 == 0,
                    _ => false,
                };

                if (invert)
                {
                    modules[idx] = !modules[idx];
                }
            }
        }
    }

    public static void DrawFormatInfo(int size, bool[] modules, int mask, bool[]? isFunction = null)
    {
        int data = mask;
        int rem = data;
        for (int i = 0; i < 10; i++)
        {
            rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        }

        int bits = ((data << 10) | rem) ^ 0x5412;

        for (int i = 0; i <= 5; i++)
        {
            SetFunctionModule(size, modules, isFunction, 8, i, ((bits >> i) & 1) != 0);
        }

        SetFunctionModule(size, modules, isFunction, 8, 7, ((bits >> 6) & 1) != 0);
        SetFunctionModule(size, modules, isFunction, 8, 8, ((bits >> 7) & 1) != 0);
        SetFunctionModule(size, modules, isFunction, 7, 8, ((bits >> 8) & 1) != 0);
        for (int i = 9; i < 15; i++)
        {
            SetFunctionModule(size, modules, isFunction, 14 - i, 8, ((bits >> i) & 1) != 0);
        }

        for (int i = 0; i < 8; i++)
        {
            SetFunctionModule(size, modules, isFunction, size - 1 - i, 8, ((bits >> i) & 1) != 0);
        }

        for (int i = 8; i < 15; i++)
        {
            SetFunctionModule(size, modules, isFunction, 8, size - 15 + i, ((bits >> i) & 1) != 0);
        }

        SetFunctionModule(size, modules, isFunction, 8, size - 8, true);
    }

    public static void DrawVersionInfo(int size, bool[] modules, int version, bool[]? isFunction = null)
    {
        int rem = version;
        for (int i = 0; i < 12; i++)
        {
            rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        }

        int bits = (version << 12) | rem;
        for (int i = 0; i < 18; i++)
        {
            bool bit = ((bits >> i) & 1) != 0;
            int a = size - 11 + (i % 3);
            int b = i / 3;
            SetFunctionModule(size, modules, isFunction, a, b, bit);
            SetFunctionModule(size, modules, isFunction, b, a, bit);
        }
    }

    public static int ComputePenalty(int size, bool[] modules)
    {
        int penalty = ScoreRunsAndFinders(size, modules, horizontal: true)
            + ScoreRunsAndFinders(size, modules, horizontal: false);

        int darkCount = 0;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool c = modules[(y * size) + x];
                if (c)
                {
                    darkCount++;
                }

                if (x < size - 1 && y < size - 1 &&
                    c == modules[(y * size) + x + 1] &&
                    c == modules[((y + 1) * size) + x] &&
                    c == modules[((y + 1) * size) + x + 1])
                {
                    penalty += 3;
                }
            }
        }

        int total = size * size;
        int k = Math.Abs((darkCount * 20) - (total * 10)) / total;
        return penalty + (k * 10);
    }

    private static int ScoreRunsAndFinders(int size, bool[] modules, bool horizontal)
    {
        int penalty = 0;
        for (int a = 0; a < size; a++)
        {
            int runLength = 0;
            bool runColor = false;
            int finderHistory = 0;
            for (int b = 0; b < size; b++)
            {
                bool color = horizontal ? modules[(a * size) + b] : modules[(b * size) + a];
                if (b == 0 || color != runColor)
                {
                    if (runLength >= 5) { penalty += 3 + (runLength - 5); }
                    runColor = color;
                    runLength = 1;
                }
                else
                {
                    runLength++;
                }

                finderHistory = ((finderHistory << 1) & 0x7FF) | (color ? 1 : 0);
                if (b >= 10 && (finderHistory == 0x5D0 || finderHistory == 0x05D))
                {
                    penalty += 40;
                }
            }

            if (runLength >= 5) { penalty += 3 + (runLength - 5); }
        }

        return penalty;
    }

    private static byte[] BuildReedSolomonGenerator(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                result[j] = GfMultiply(result[j], root);
                if (j + 1 < degree) { result[j] ^= result[j + 1]; }
            }

            root = GfMultiply(root, 0x02);
        }

        return result;
    }

    private static byte[] ComputeReedSolomonRemainder(byte[] data, byte[] generator, int degree)
    {
        var remainder = new byte[degree];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ remainder[0]);
            Array.Copy(remainder, 1, remainder, 0, degree - 1);
            remainder[degree - 1] = 0;
            for (int i = 0; i < degree; i++)
            {
                remainder[i] ^= GfMultiply(generator[i], factor);
            }
        }

        return remainder;
    }

    private static byte GfMultiply(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private static void DrawFinderPattern(int size, bool[] modules, bool[] isFunction, int centerX, int centerY)
    {
        for (int dy = -4; dy <= 4; dy++)
        {
            for (int dx = -4; dx <= 4; dx++)
            {
                int x = centerX + dx;
                int y = centerY + dy;
                if (x < 0 || x >= size || y < 0 || y >= size) { continue; }
                int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunctionModule(size, modules, isFunction, x, y, dist is 0 or 1 or 3);
            }
        }
    }

    private static void DrawAlignmentPattern(int size, bool[] modules, bool[] isFunction, int centerX, int centerY)
    {
        for (int dy = -2; dy <= 2; dy++)
        {
            for (int dx = -2; dx <= 2; dx++)
            {
                int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunctionModule(size, modules, isFunction, centerX + dx, centerY + dy, dist != 1);
            }
        }
    }

    private static void SetFunctionModule(int size, bool[] modules, bool[]? isFunction, int x, int y, bool value)
    {
        int idx = (y * size) + x;
        modules[idx] = value;
        if (isFunction is not null) { isFunction[idx] = true; }
    }

    private static void AppendBits(List<bool> bits, int value, int bitCount)
    {
        for (int i = bitCount - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }
}
