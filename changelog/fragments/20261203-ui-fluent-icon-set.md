---
type: refactor
scope: ui
related_files:
  - src/Ziwa.App/Themes/Icons.axaml:1
  - docs/DESIGN_SYSTEM.md:45
---
استُبدلت مسارات الأيقونات المرسومة يدوياً بمسارات Fluent UI System Icons الرسمية (24px، النمط Regular، رخصة MIT) داخل `Themes/Icons.axaml` مع الحفاظ على مفاتيح `Icon*` نفسها، فلم يتغيّر أي عرض أو نمط أو اختبار.
بقيت علامتان محليتان بلا مقابل في Fluent: `IconZiwaMark` و`IconCollage`. لا حزمة جديدة ولا خط أيقوني: الرسومات بيانات مسارات فقط.
