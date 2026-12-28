using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;
using Ziwa.Domain.Scanner;
using Ziwa.Rendering.Ai;

namespace Ziwa.Infrastructure.Scanner;

public sealed partial class OnnxDocumentCornerDetector
{
    private NeuralDocumentDetection? RunSinglePass(
        InferenceSession session,
        bool usedExternal,
        SKBitmap inputBitmap,
        int padX,
        int padY,
        int originalW,
        int originalH,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string inputName = session.InputMetadata.Keys.First();
        NodeMetadata inputMeta = session.InputMetadata[inputName];
        int[] dims = inputMeta.Dimensions;

        int inH = dims.Length >= 4 && dims[2] > 0 ? dims[2] : 256;
        int inW = dims.Length >= 4 && dims[3] > 0 ? dims[3] : 256;
        int channels = dims.Length >= 2 && dims[1] > 0 ? dims[1] : 3;
        if (channels != 3) { return null; }

        using SKBitmap resized = inputBitmap.Resize(
            new SKImageInfo(inW, inH, SKColorType.Rgba8888, SKAlphaType.Unpremul),
            SKFilterQuality.Medium)
            ?? throw new InvalidOperationException("Failed to resize image for document corner model.");

        byte[] rgba = new byte[checked(inW * inH * 4)];
        AlphaMaskCompositor.ReadRgbaPixels(resized, rgba);

        var inputTensor = new DenseTensor<float>([1, 3, inH, inW]);
        for (int y = 0; y < inH; y++)
        {
            int row = y * inW;
            for (int x = 0; x < inW; x++)
            {
                int px = (row + x) * 4;
                inputTensor[0, 0, y, x] = rgba[px + 2] * (1f / 255f);
                inputTensor[0, 1, y, x] = rgba[px + 1] * (1f / 255f);
                inputTensor[0, 2, y, x] = rgba[px] * (1f / 255f);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        using var runOptions = new RunOptions();
        using CancellationTokenRegistration cancelReg = cancellationToken.Register(() =>
        {
            try { runOptions.Terminate = true; }
            catch (ObjectDisposedException) { }
        });

        try
        {
            using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = session.Run(
                [NamedOnnxValue.CreateFromTensor(inputName, inputTensor)],
                session.OutputMetadata.Keys.ToArray(),
                runOptions);

            cancellationToken.ThrowIfCancellationRequested();

            DisposableNamedOnnxValue? chosen = outputs.FirstOrDefault(o =>
                o.Name.Contains("heatmap", StringComparison.OrdinalIgnoreCase))
                ?? outputs.FirstOrDefault();

            if (chosen is null) { return null; }

            return DecodeOutputTensor(chosen.AsTensor<float>(), inputBitmap.Width, inputBitmap.Height, padX, padY, originalW, originalH, usedExternal);
        }
        catch (OnnxRuntimeException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static NeuralDocumentDetection? DecodeOutputTensor(
        Tensor<float> tensor,
        int workW,
        int workH,
        int padX,
        int padY,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        int rank = tensor.Dimensions.Length;
        if (rank == 4 && tensor.Dimensions[1] >= 4)
        {
            return DecodeHeatmapTensor(tensor, workW, workH, padX, padY, originalW, originalH, usedExternal);
        }

        if ((rank == 2 && tensor.Dimensions[1] >= 8) || (rank == 3 && tensor.Dimensions[1] >= 4 && tensor.Dimensions[2] >= 2))
        {
            return DecodePointRegressionTensor(tensor, workW, workH, padX, padY, originalW, originalH, usedExternal);
        }

        return null;
    }

    private static NeuralDocumentDetection? DecodeHeatmapTensor(
        Tensor<float> tensor,
        int workW,
        int workH,
        int padX,
        int padY,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        int outH = tensor.Dimensions[2];
        int outW = tensor.Dimensions[3];
        if (outW < 4 || outH < 4) { return null; }

        int total = outW * outH;
        float[] channel = new float[total];
        int[] visited = new int[total];
        int[] queue = new int[total];
        PointPx[] corners = new PointPx[4];
        double minPeak = double.MaxValue;
        double sumPeak = 0.0;

        for (int c = 0; c < 4; c++)
        {
            float peak = 0f;
            for (int y = 0; y < outH; y++)
            {
                int row = y * outW;
                for (int x = 0; x < outW; x++)
                {
                    float v = tensor[0, c, y, x];
                    if (!float.IsFinite(v)) { v = 0f; }
                    channel[row + x] = v;
                    if (v > peak) { peak = v; }
                }
            }

            if (peak < 0.22f) { return null; }

            float threshold = MathF.Max(0.28f, peak * 0.45f);
            int stamp = c + 1;
            double bestMass = -1.0;
            int bestCount = -1;
            double bestSumX = 0.0;
            double bestSumY = 0.0;

            for (int i = 0; i < total; i++)
            {
                if (channel[i] < threshold || visited[i] == stamp) { continue; }
                int head = 0;
                int tail = 0;
                queue[tail++] = i;
                visited[i] = stamp;

                double mass = 0.0;
                double sumX = 0.0;
                double sumY = 0.0;

                while (head < tail)
                {
                    int idx = queue[head++];
                    int py = idx / outW;
                    int px = idx - (py * outW);
                    float w = channel[idx];
                    mass += w;
                    sumX += (px + 0.5) * w;
                    sumY += (py + 0.5) * w;

                    TryEnqueueNeighbor(px - 1, py, outW, outH, channel, visited, queue, threshold, stamp, ref tail);
                    TryEnqueueNeighbor(px + 1, py, outW, outH, channel, visited, queue, threshold, stamp, ref tail);
                    TryEnqueueNeighbor(px, py - 1, outW, outH, channel, visited, queue, threshold, stamp, ref tail);
                    TryEnqueueNeighbor(px, py + 1, outW, outH, channel, visited, queue, threshold, stamp, ref tail);
                }

                if (mass > bestMass || (Math.Abs(mass - bestMass) < 1e-6 && tail > bestCount))
                {
                    bestMass = mass;
                    bestCount = tail;
                    bestSumX = sumX;
                    bestSumY = sumY;
                }
            }

            if (bestMass <= 1e-6) { return null; }
            double cx = ((bestSumX / bestMass) / outW) * workW;
            double cy = ((bestSumY / bestMass) / outH) * workH;
            corners[c] = new PointPx(Math.Clamp(cx - padX, 0.0, originalW), Math.Clamp(cy - padY, 0.0, originalH));
            minPeak = Math.Min(minPeak, peak);
            sumPeak += peak;
        }

        return FinalizeNeuralDetection(corners, minPeak, sumPeak * 0.25, originalW, originalH, usedExternal);
    }

    private static void TryEnqueueNeighbor(
        int x,
        int y,
        int w,
        int h,
        float[] channel,
        int[] visited,
        int[] queue,
        float threshold,
        int stamp,
        ref int tail)
    {
        if (x < 0 || x >= w || y < 0 || y >= h) { return; }
        int n = (y * w) + x;
        if (channel[n] >= threshold && visited[n] != stamp)
        {
            visited[n] = stamp;
            queue[tail++] = n;
        }
    }

    private static NeuralDocumentDetection? DecodePointRegressionTensor(
        Tensor<float> tensor,
        int workW,
        int workH,
        int padX,
        int padY,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        PointPx[] corners = new PointPx[4];
        bool is3D = tensor.Dimensions.Length == 3;
        for (int c = 0; c < 4; c++)
        {
            float nx = is3D ? tensor[0, c, 0] : tensor[0, c * 2];
            float ny = is3D ? tensor[0, c, 1] : tensor[0, (c * 2) + 1];
            if (!float.IsFinite(nx) || !float.IsFinite(ny)) { return null; }
            corners[c] = new PointPx(Math.Clamp((nx * workW) - padX, 0.0, originalW), Math.Clamp((ny * workH) - padY, 0.0, originalH));
        }

        return FinalizeNeuralDetection(corners, minPeak: 0.72, meanPeak: 0.78, originalW, originalH, usedExternal);
    }

    private static NeuralDocumentDetection? FinalizeNeuralDetection(
        PointPx[] corners,
        double minPeak,
        double meanPeak,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        DocumentQuadPx ordered = DocumentQuadPx.OrderClockwise(corners);
        double imgArea = originalW * (double)originalH;
        if (ordered.ComputeAreaPx() < imgArea * 0.02 || !ordered.IsValidConvexQuad(minCornerAngleDeg: 24.0, maxCornerAngleDeg: 156.0))
        {
            return null;
        }

        double confidence = Math.Clamp((0.55 * meanPeak) + (0.45 * minPeak), 0.20, 0.99);
        return new NeuralDocumentDetection(ordered, confidence, minPeak, meanPeak, usedExternal);
    }
}
