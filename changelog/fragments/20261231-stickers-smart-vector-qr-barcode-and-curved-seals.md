---
type: feat
scope: rendering
related_files:
  - Directory.Packages.props:23
  - src/Ziwa.Domain/Stickers/StickerCodeMath.cs:1
  - src/Ziwa.Domain/Stickers/Catalog/ParametricStickerCatalog.Templates.cs:1
  - src/Ziwa.Domain/Stickers/Catalog/ParametricStickerCatalog.SmartCodes.cs:1
  - src/Ziwa.Rendering/Stickers/StickerVectorCodeExpander.cs:1
  - src/Ziwa.Rendering/Svg/SvgArabicTextOutliner.ArcText.cs:1
  - src/Ziwa.Rendering/Assets/AssetStore.cs:149
  - src/Ziwa.Application/Stickers/StickerOperations.cs:118
  - src/Ziwa.App/Views/Dialogs/StickerStudioView.axaml:245
---
ترقية استوديو الملصقات إلى استوديو ملصقات وأختام متجهية ذكية باستخدام `QRCoder` و`ZXing.Net` (`0.16.11`): توليد رموز QR متجهية حقيقية (`Wi-Fi`, `vCard`, `WhatsApp`, `URL`) وباركود `EAN-13 / Code-128` قابلة للمسح الضوئي مع تطبيع الأرقام العربية، وإضافة 6 قوالب تجارية جديدة (من بينها ختم دائري بنص عربي مقوّس عبر `SvgArabicTextOutliner.ArcText`) وتوسيع الكتالوج إلى 15 قالباً.
إضافة الترقيم التسلسلي التلقائي عند تعبئة الورقة بالملصقات (مع حساب رقم التحقق `GS1 EAN-13` تلقائياً) وإظهار شارة نوع الرمز وزر التبديل «تسلسلي» داخل استوديو الملصقات مع تطابق كامل عبر العرض والتصدير `300 DPI` و`Vector PDF`.
