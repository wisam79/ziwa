---
type: feat
scope: release
related_files:
  - Directory.Build.props:1
  - src/Ziwa.App/Ziwa.App.csproj:1
  - src/Ziwa.App/app.manifest:1
  - src/Ziwa.App/Program.cs:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
  - src/Ziwa.App/Assets/Icons/ziwa-app.ico:1
  - src/Ziwa.App/Assets/Icons/ziwa-app-256.png:1
  - src/Ziwa.App/Assets/Icons/ziwa-app.svg:1
  - src/Ziwa.App/Assets/Icons/ziwa-project.ico:1
  - src/Ziwa.App/Assets/Icons/ziwa-project-256.png:1
  - src/Ziwa.App/Assets/Icons/ziwa-project.svg:1
  - src/Ziwa.Platform.Windows/Shell/WindowsShellIntegration.cs:1
  - src/Ziwa.Platform.Windows/Shell/WindowsFileAssociationService.cs:1
  - installer/ZiwaStudio.iss:1
  - installer/assets/ziwa-setup.ico:1
  - installer/assets/wizard-sidebar.bmp:1
  - installer/assets/wizard-small.bmp:1
  - .github/workflows/release.yml:1
  - tests/Ziwa.App.Tests/Phase5WindowChromeDropAndSingleInstanceHeadlessTests.cs:1
---
تصميم جميع أصول الهوية وأيقونات التطبيق الرسمية (أيقونة التطبيق `ziwa-app.ico`، أيقونة مستندات `.ziwa` المستقلة `ziwa-project.ico` بـ `9` مقاسات لكل منها من `16×16` إلى `256×256`، والأصول المصدرية `SVG/PNG` وصور معالج المثبّت `wizard-sidebar.bmp` و`wizard-small.bmp` بصيغة `24-bit RGB BMP`)، وربطها بالملف التنفيذي ونافذة `MainWindow` ومثبّت `InnoSetup`. كما عُزّز تكامل التطبيق مع نظام ويندوز (`PerMonitorV2 DPI`، `longPathAware`، `AppUserModelID` موحّد لشريط المهام، `OpenWithProgids` و`Applications\Ziwa.App.exe\SupportedTypes` وإشعار `SHChangeNotify`) مع ترقية الإصدار إلى `v1.1.0` وتحديث بوابات ورفع مخرجات الإصدار في `release.yml`.
