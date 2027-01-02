using System.Collections.Immutable;
using Ziwa.App.Services;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Pages;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private void RegisterAppAndViewCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("brand.insertLogo"),
            "إدراج شعار الاستوديو (هويتي)",
            string.Empty,
            "أصولي",
            () => true,
            _ =>
            {
                _session.ApplyCommand("إدراج شعار الهوية", doc => QuickStartAndBrandService.InsertBrandLogo(doc, _brandKit));
                StatusMessage = "تم إدراج شعار الاستوديو";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("brand.insertPhrase"),
            "إدراج عبارة الاستوديو (هويتي)",
            string.Empty,
            "أصولي",
            () => true,
            _ =>
            {
                _session.ApplyCommand("إدراج عبارة الهوية", doc => QuickStartAndBrandService.InsertBrandPhrase(doc, _brandKit, 0));
                StatusMessage = "تم إدراج عبارة الاستوديو";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("app.commandPalette"),
            "لوحة الأوامر السريعة",
            "Ctrl+K",
            "تنقل",
            () => true,
            _ =>
            {
                ToggleCommandPalette();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.toggleZen"),
            "وضع التركيز الكامل (Zen Mode)",
            "Ctrl+.",
            "عرض",
            () => true,
            _ =>
            {
                IsZenMode = !IsZenMode;
                StatusMessage = IsZenMode ? "وضع التركيز مفعّل" : "تمت استعادة مساحة العمل";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.toggleInspector"),
            "إظهار / إخفاء لوح المفتش",
            "Ctrl+I",
            "عرض",
            () => true,
            _ =>
            {
                _autoOpenedInspector = false;
                IsInspectorOpen = !IsInspectorOpen;
                PersistInspectorOpenPreference();
                StatusMessage = IsInspectorOpen ? "تم فتح لوح المفتش" : "تم طي لوح المفتش";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.zoomIn"),
            "تكبير",
            "Ctrl+=",
            "عرض",
            () => true,
            _ =>
            {
                if (ViewportZoomStepRequested is not null)
                {
                    ViewportZoomStepRequested.Invoke(1.25);
                }
                else
                {
                    Viewport = Viewport with { Zoom = Math.Min(ViewportTransform.MaxZoom, Viewport.Zoom * 1.25) };
                }

                StatusMessage = $"مستوى التكبير: {ZoomPercentText}";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.zoomOut"),
            "تصغير",
            "Ctrl+-",
            "عرض",
            () => true,
            _ =>
            {
                if (ViewportZoomStepRequested is not null)
                {
                    ViewportZoomStepRequested.Invoke(1.0 / 1.25);
                }
                else
                {
                    Viewport = Viewport with { Zoom = Math.Max(ViewportTransform.MinZoom, Viewport.Zoom / 1.25) };
                }

                StatusMessage = $"مستوى التكبير: {ZoomPercentText}";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.resetZoom"),
            "إعادة التكبير 100%",
            "Ctrl+1",
            "عرض",
            () => true,
            _ =>
            {
                if (ViewportActualSizeRequested is not null)
                {
                    ViewportActualSizeRequested.Invoke();
                }
                else
                {
                    Viewport = new ViewportTransform(1.0, 32.0, 32.0, Viewport.DpiScale);
                }

                StatusMessage = "المعاينة: 100%";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.fitPage"),
            "ملاءمة الصفحة",
            "Ctrl+0",
            "عرض",
            () => true,
            _ =>
            {
                ViewportFitRequested?.Invoke();
                StatusMessage = $"ملاءمة الصفحة ({ZoomPercentText})";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.fitSelection"),
            "ملاءمة التحديد في العرض",
            "Ctrl+2",
            "عرض",
            () => HasAnySelection,
            _ =>
            {
                if (ViewportFitSelectionRequested is not null)
                {
                    ViewportFitSelectionRequested.Invoke();
                }
                else
                {
                    ViewportFitRequested?.Invoke();
                }

                StatusMessage = $"ملاءمة التحديد ({ZoomPercentText})";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.duplicate"),
            "تكرار التحديد",
            "Ctrl+D",
            "تحرير",
            () => HasSelection,
            _ =>
            {
                ImmutableArray<NodeId> ids = _session.SelectedNodeIds;
                ImmutableArray<NodeId> created = [];
                if (_session.ApplyCommand("تكرار التحديد", doc => FreeformSceneOperations.DuplicateSelection(doc, ids, out created)))
                {
                    _session.SetSelection(created);
                    StatusMessage = $"تم تكرار {created.Length} عنصر";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.selectAll"),
            "تحديد الكل",
            "Ctrl+A",
            "تحرير",
            () => ActivePage.Nodes.Any(n => n.IsVisible && !n.IsLocked),
            _ =>
            {
                ImmutableArray<NodeId> allIds = ActivePage.Nodes
                    .Where(n => n.IsVisible && !n.IsLocked)
                    .Select(n => n.Id)
                    .ToImmutableArray();
                _session.SetSelection(allIds);
                StatusMessage = $"تم تحديد {allIds.Length} عنصر";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.deselect"),
            "فك التحديد",
            string.Empty,
            "تحرير",
            () => HasAnySelection && !_session.IsInteracting && !IsInlineTextEditOpen,
            _ =>
            {
                _session.ClearSelection();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("arrange.bringForward"),
            "إحضار للأمام",
            "Ctrl+]",
            "ترتيب",
            () => HasSelection && CanEditLayers,
            _ =>
            {
                if (!TryPrepareLayerEdit()) { return Task.CompletedTask; }
                ImmutableArray<NodeId> ids = _session.SelectedNodeIds;
                if (_session.ApplyCommand("إحضار للأمام", doc => FreeformSceneOperations.BringForward(doc, ids)))
                {
                    StatusMessage = "تم تقديم التحديد للأمام";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("arrange.sendBackward"),
            "إرسال للخلف",
            "Ctrl+[",
            "ترتيب",
            () => HasSelection && CanEditLayers,
            _ =>
            {
                if (!TryPrepareLayerEdit()) { return Task.CompletedTask; }
                ImmutableArray<NodeId> ids = _session.SelectedNodeIds;
                if (_session.ApplyCommand("إرسال للخلف", doc => FreeformSceneOperations.SendBackward(doc, ids)))
                {
                    StatusMessage = "تم إرسال التحديد للخلف";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("view.toggleTheme"),
            "تبديل المظهر",
            string.Empty,
            "عرض",
            () => true,
            _ =>
            {
                ThemePreference next = IsDarkTheme ? ThemePreference.Light : ThemePreference.Dark;
                ApplyThemePreference(next);
                StatusMessage = next == ThemePreference.Dark
                    ? "المظهر الداكن"
                    : "المظهر الفاتح";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.export300Dpi"),
            "تصدير 300 DPI",
            "Ctrl+E",
            "ملف",
            () => CanExecutePrintOrExport,
            async ct =>
            {
                string? outputPath = await ResolveExportDestinationAsync(
                    "ziwa-vertical-slice-300dpi.png",
                    Document.Title,
                    "png",
                    "صورة PNG",
                    ct);
                if (outputPath is null)
                {
                    return;
                }

                double exportDpi = Document.PrintSettings.ExportDpi;
                await RunPrintExportOperationAsync(
                    $"جارٍ تصدير PNG بدقة {exportDpi:0} DPI...",
                    "تم إلغاء تصدير PNG",
                    async token =>
                    {
                        ExportArtifactResult result = await Task.Run(
                            () => _exportService.ExportActivePageAsync(
                                outputPath,
                                exportDpi,
                                asJpeg: false,
                                token),
                            token);

                        LastExportedFilePath = string.IsNullOrWhiteSpace(result.FilePath) ? outputPath : result.FilePath;
                        StatusMessage = $"تم التصدير: {result.PixelWidth}×{result.PixelHeight} px @ {result.Dpi:0} DPI";
                        ShowToast("التصدير السريع", StatusMessage, global::Avalonia.Controls.Notifications.NotificationType.Success);
                    },
                    ct);
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("page.add"),
            "إضافة صفحة",
            "Ctrl+Shift+N",
            "صفحات",
            () => true,
            _ =>
            {
                _session.ApplyCommand("إضافة صفحة جديدة", doc => MultiPageOperations.AddBlankPage(doc));
                StatusMessage = $"تمت إضافة {ActivePage.Name}";
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("page.duplicate"),
            "تكرار الصفحة",
            string.Empty,
            "صفحات",
            () => true,
            _ =>
            {
                DuplicatePage(ActivePage.Id);
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("page.frontBack"),
            "وجه / ظهر",
            string.Empty,
            "صفحات",
            () => true,
            _ =>
            {
                bool wasSingle = Document.Pages.Length == 1;
                _session.ApplyCommand(
                    wasSingle ? "إنشاء الوجه الخلفي" : "التبديل بين الوجه والظهر",
                    MultiPageOperations.EnsureFrontAndBackPages);
                StatusMessage = wasSingle ? "أُنشئ الوجهان" : $"الانتقال إلى {ActivePage.Name}";
                return Task.CompletedTask;
            }));
    }
}
