---
type: refactor
scope: ui
related_files:
  - src/Ziwa.App/Controls/Viewport/SkiaViewportHost.ExternalDrop.cs:1
  - src/Ziwa.App/Controls/Viewport/SkiaViewportHost.HitTesting.cs:1
  - src/Ziwa.App/Controls/Viewport/SkiaViewportHost.OverlayDrawing.cs:1
---
تجميع تحديد هدف إفلات الصور ومعاينته في ملف جزئي واحد للمحرّر، مع الحفاظ على سلوك الإفلات والرسم والالتزام بحدّ 500 سطر لكل ملف.
