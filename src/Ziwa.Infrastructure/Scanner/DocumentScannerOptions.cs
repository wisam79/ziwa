namespace Ziwa.Infrastructure.Scanner;

public sealed record DocumentScannerOptions(
    int MaxDetectionEdgePx = 960,
    int MaxOutputEdgePx = 4096,
    Func<CancellationToken, Task>? AfterSourceDecodedAsync = null,
    string? ModelsDirectory = null,
    string ExternalModelFileName = "document-scanner.onnx",
    string BundledModelFileName = "docaligner-lcnet100.onnx",
    bool EnableNeuralDetector = true,
    bool VerifyBundledModelHash = true);
