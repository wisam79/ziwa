---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:135
  - src/Ziwa.App/Converters/FontFamilyNameConverter.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Inspector.cs:21
---
صُقل منتقي الخطوط: أُضيف شريط عيّنة حي «أبجد هوز ١٢٣» داخل بطاقة الحروف يعرض الخط المختار بوجهه المضمّن الفعلي (Cairo/Tajawal/IBM Plex Sans Arabic) وبوزنه.
صارت قائمة أنواع الخطوط تعرض كل اسم بخطه، وقائمة الأوزان تعرض كل وزن بسماكته. المحوّل `FontFamilyNameConverter` يربط الاسم المخزّن بخط `avares://Ziwa.App/Assets/Fonts` بدل استبدال نظام عشوائي.
