---
type: fix
scope: infra
related_files:
  - src/Ziwa.App/App.axaml.cs:135
  - src/Ziwa.Application/Session/DocumentSession.PreviewAndHistory.cs:169
  - src/Ziwa.Application/PrePress/PreflightChecker.cs:15
  - src/Ziwa.Application/Collage/Operations/CollageOperations.Sheet.cs:211
  - src/Ziwa.Infrastructure/Bridge/Server/KestrelPhoneBridgeService.Server.cs:306
  - src/Ziwa.Rendering/Svg/SvgSanitizer.cs:24
  - src/Ziwa.Rendering/Typography/FontRegistry.cs:19
  - src/Ziwa.Rendering/Typography/HarfBuzzArabicShaper.cs:171
  - docs/DEVELOPMENT_PLAN.md:14
---
تعزيز أمان جسر الهاتف (ربط `loopback` افتراضياً وحصر التوكن في ترويسة `X-Bridge-Token` عبر واجهة `IPhoneBridgeService` دون خرق الطبقات)، وتنقية عناصر SMIL و`xml:base` فقط في SVG، وربط `Cairo-Bold.ttf` وفصل تشكيل النص العبري عن العربي.
تحسين استقرار الإغلاق المحدود المهلة، وحماية إعادة الدخول في الطباعة والتصدير والملصقات، وتخطي الخانات المقفلة والاحتفاظ بالصور المعلّقة في الكولاج، وتوحيد عتبة DPI بين المفتش والفحص المسبق، وجعل فحص `ExpectedRevision` اختيارياً في `OperationTicket` مع تفعيل `avalonia-audit --strict` في CI.
