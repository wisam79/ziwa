---
type: refactor
scope: core
related_files:
  - Directory.Packages.props:1
  - src/Ziwa.Rendering/Qr/QrCodeBitmapRenderer.cs:1
  - src/Ziwa.Rendering/Export/RasterDpiMetadataInjector.cs:1
  - src/Ziwa.Rendering/Assets/ProceduralEmblemRenderer.cs:1
  - src/Ziwa.Rendering/Assets/SkImageLruCache.cs:1
  - src/Ziwa.Infrastructure/Auth/LoopbackOAuthReceiver.cs:1
  - src/Ziwa.Infrastructure/Auth/AtomicLocalAuthSessionStore.cs:1
  - src/Ziwa.Infrastructure/Ai/HairDetailAlphaMatting.cs:1
  - src/Ziwa.Infrastructure/Ai/OnnxSessionHost.cs:1
  - src/Ziwa.Domain/Platform/AppUpdateAndLogModels.cs:45
---
إزالة أبرز مواضع «اختراع العجلة» واستبدالها بمكتبات قياسية موثوقة:
- استبدال مُرمّز QR اليدوي (`QrCodeMatrixEncoder.cs` — 430 سطراً) بمكتبة `QRCoder` 1.10.0.
- استبدال خادم TCP/HTTP اليدوي و`Base64UrlEncode` في `LoopbackOAuthReceiver` بـ `ASP.NET Core Kestrel` و`System.Buffers.Text.Base64Url`.
- استبدال استدعاءات `P/Invoke` اليدوية لـ `crypt32.dll` DPAPI في `AtomicLocalAuthSessionStore` بحزمة `System.Security.Cryptography.ProtectedData`.
- استبدال مُرمّز PNG اليدوي (`ProceduralEmblemPngBuilder`) بـ `SkiaSharp` (`ProceduralEmblemRenderer`)، واستبدال جدولَي `CRC32` اليدويَّين وفاحصَي ترويسات `pHYs`/`JFIF` في `RasterDpiMetadataInjector` بـ `System.IO.Hashing.Crc32` و`MagickImageInfo`.
- استبدال حلقات التحجيم الثنائي وتحويل Luma و`BoxFilter`/Integral Image اليدوية في `HairDetailAlphaMatting` بـ `OpenCvSharp4`.
- توحيد `DisplayProxyCache` و`FilteredPreviewCache` فوق `SkImageLruCache<TKey>`، وتوحيد دورة حياة جلسات ONNX وإلغائها في `OnnxSessionHost`، واستبدال حلقة فحص Hex في `AppUpdatePolicy` بـ `SearchValues<char>`.
