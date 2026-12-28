---
type: feat
scope: scanner
related_files:
  - src/Ziwa.Infrastructure/Scanner/Assets/docaligner-lcnet100.onnx:1
  - src/Ziwa.Infrastructure/Scanner/Assets/docaligner-NOTICE.txt:1
  - src/Ziwa.Infrastructure/Ziwa.Infrastructure.csproj:1
  - src/Ziwa.Infrastructure/Scanner/DocumentScannerOptions.cs:1
  - src/Ziwa.Infrastructure/Scanner/OnnxDocumentCornerDetector.cs:1
  - src/Ziwa.Infrastructure/Scanner/OpenCvDocumentScanner.cs:1
  - src/Ziwa.Infrastructure/DependencyInjection/InfrastructureServiceCollectionExtensions.cs:1
  - src/Ziwa.Domain/Scanner/DocumentScannerModels.cs:1
  - src/Ziwa.Application/Abstractions/IDocumentScannerService.cs:1
  - src/Ziwa.Application/Scanner/DocumentScannerCoordinator.cs:1
  - src/Ziwa.Rendering/Filters/DocumentScanFilterEngine.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Scanner.cs:1
  - src/Ziwa.App/Views/DocumentScannerView.axaml:1
  - tests/Ziwa.Domain.Tests/DocumentScannerDomainTests.cs:1
  - tests/Ziwa.Rendering.Tests/DocumentScanFiltersVisualTests.cs:1
  - tests/Ziwa.Infrastructure.Tests/Phase4OnnxDocumentDetectorTests.cs:1
  - tests/Ziwa.Infrastructure.Tests/Phase4OpenCvScannerTests.cs:1
  - tests/Ziwa.App.Tests/Phase4DocumentScannerHeadlessTests.cs:1
---
ترقية ماسح المستندات والبطاقات إلى منظومة هجينة احترافية تجمع نموذج `DocAligner LCNet100` المدرّب والخفيف (`4.55 MB`، رخصة `Apache-2.0` مع تثبيت `SHA-256` ودعم الاستبدال عبر `Models/document-scanner.onnx`) مع خط رؤية حاسوبية مطوّر متعدد الإشارات في `OpenCvSharp4` (قنوات `Lab`، `Canny` تكيّفي، `Delta-E` للخلفية، ومواءمة خطوط `Huber` للبطاقات ذات الزوايا الدائرية ودمج ذكي يفرّق بين البطاقات المتعددة والمستند الواحد ذي الإطارات الداخلية). كما طُوّرت فلاتر المستندات الخمسة في `DocumentScanFilterEngine` بتسوية الإضاءة المورفولوجية لإزالة الظلال وعتبة `Sauvola + Otsu` وإزالة الاصفرار الموضعية و`Unsharp Mask` الغاوسي، وأُضيف منتقي وضع الكشف وتدوير `90°` في نافذة الماسح مع تحديث الاختبارات عبر الطبقات.
