using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Dialogs;
using Ziwa.Application.Printing;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class SmartPrintDialogHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(960, 640, true)]
    [InlineData(960, 640, false)]
    [InlineData(1360, 860, true)]
    [InlineData(1360, 860, false)]
    public async Task ArabicDialog_FitsWindowAndBindsSelectionAndRowEdits(int width, int height, bool dark)
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(sp);
        var window = new MainWindow
        {
            DataContext = vm,
            Width = width,
            Height = height,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            NodeId selected = vm.ActivePage.Nodes[0].Id;
            vm.Session.SetSelection([selected]);
            await OpenAsync(vm);
            InspectorUi.Layout(window);

            var dialog = InspectorUi.Visible<SmartPrintDialogView>(window);
            var shell = InspectorUi.Visible<StudioDialogShell>(dialog);
            var card = InspectorUi.Visible<Border>(shell, "PART_DialogCard");
            var preview = InspectorUi.Visible<SkiaBitmapPreviewControl>(dialog, "SmartSheetPreviewControl");
            var layouts = InspectorUi.Visible<ComboBox>(dialog, "SmartLayoutComboBox");
            var list = InspectorUi.Visible<ItemsControl>(dialog, "SmartPrintRowsList");
            var apply = InspectorUi.Visible<Button>(dialog, "ApplySmartPrintButton");
            var prepare = InspectorUi.Visible<Button>(dialog, "PrepareSmartPrintButton");
            var close = InspectorUi.Visible<Button>(shell, "PART_CloseButton");
            var selection = InspectorUi.Visible<Button>(dialog, "SmartSelectSelectionButton");
            var all = InspectorUi.Visible<Button>(dialog, "SmartSelectAllButton");

            Assert.Equal(FlowDirection.RightToLeft, dialog.FlowDirection);
            Assert.Equal("التوزيع الذكي", shell.Title);
            Assert.Equal("المحددة فقط", selection.Content);
            Assert.Equal("تطبيق التوزيع على صفحات جديدة", AutomationProperties.GetName(apply));
            Assert.Equal("تجهيز للطباعة", AutomationProperties.GetName(prepare));
            Assert.Same(vm.ApplySmartPrintCommand, apply.Command);
            Assert.Same(vm.PrepareSmartPrintCommand, prepare.Command);
            Assert.True(apply.IsEffectivelyEnabled && prepare.IsEffectivelyEnabled);
            Assert.Equal(FlowDirection.LeftToRight, preview.FlowDirection);
            Assert.Same(vm.SmartPreviewBitmap, preview.PreviewBitmap);
            Assert.Same(vm.SelectedSmartLayout, layouts.SelectedItem);
            Assert.Equal(3, list.ItemCount);
            var margin = InspectorUi.Visible<StudioNumberField>(dialog, "SmartMarginField");
            var gap = InspectorUi.Visible<StudioNumberField>(dialog, "SmartGapField");
            var previous = InspectorUi.Visible<Button>(dialog, "SmartPreviousSheetButton");
            var next = InspectorUi.Visible<Button>(dialog, "SmartNextSheetButton");
            Assert.Equal("الهامش", margin.Label);
            Assert.Equal("الفاصل", gap.Label);
            Assert.Equal("الورقة التالية", AutomationProperties.GetName(next));
            AssertInside(card, window);
            Control[] controls = [close, layouts, preview, selection, all, apply, prepare, margin, gap, previous, next];
            Assert.All(controls, control => AssertInside(control, card));
            Assert.False(InspectorUi.BoundsIn(apply, card).Intersects(InspectorUi.BoundsIn(prepare, card)));

            InspectorUi.Click(window, selection);
            await WaitForPlanAsync(vm);
            Assert.Equal(selected, Assert.Single(vm.SmartPrintRows, row => row.Included).Source.Id);
            InspectorUi.Click(window, all);
            await WaitForPlanAsync(vm);
            InspectorUi.Layout(window);
            Assert.All(vm.SmartPrintRows, row => Assert.True(row.Included));

            var first = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(0));
            var row = Assert.IsType<SmartPrintRow>(first.DataContext);
            var preset = InspectorUi.Visible<ComboBox>(first, "SmartPresetComboBox");
            var copies = InspectorUi.Visible<StudioNumberField>(first, "SmartCopiesField");
            AssertInside(preset, card);
            AssertInside(copies, card);
            Assert.Equal("النسخ", copies.Label);
            preset.SetCurrentValue(ComboBox.SelectedItemProperty, row.Presets.Single(p => p.WidthMm == 35));
            copies.SetCurrentValue(StudioNumberField.ValueProperty, 3.0);
            await WaitForPlanAsync(vm);
            InspectorUi.Layout(window);
            Assert.Equal((35.0, 45.0, 3.0), (row.WidthMm, row.HeightMm, row.Copies));
            Assert.Equal(3, Placements(vm).Count(p => p.SourceId == row.Source.Id));
            Assert.Same(vm.SmartPreviewBitmap, preview.PreviewBitmap);
            InspectorUi.Click(window, close);
            AssertClosed(vm);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MixedA4Order_BrowsingLayoutsAndSheetsLeavesDocumentAndHistoryUntouched()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(sp);
        ZiwaDocument before = vm.Document;
        long revision = vm.Session.Revision;
        await OpenAsync(vm);
        await SetMixedOrderAsync(vm);

        Assert.Equal(14, Placements(vm).Length);
        foreach (SmartPrintRow row in vm.SmartPrintRows)
        {
            var copies = Placements(vm).Where(p => p.SourceId == row.Source.Id).ToArray();
            Assert.Equal((int)row.Copies, copies.Length);
            Assert.All(copies, p => Assert.Equal((row.WidthMm, row.HeightMm), (p.BoundsMm.Width, p.BoundsMm.Height)));
        }

        SmartPrintLayout alternative = vm.SmartAlternatives.First(layout =>
            layout != vm.SelectedSmartLayout && layout.Sheets.Length > 1);
        vm.SelectedSmartLayout = alternative;
        Assert.Same(alternative, vm.SelectedSmartLayout);
        Assert.True(vm.CanNextSmartSheet);
        Assert.False(vm.CanPreviousSmartSheet);
        string firstPage = vm.SmartPageText;
        var firstPreview = vm.SmartPreviewBitmap;
        vm.SmartNextSheetCommand.Execute(null);
        Assert.True(vm.CanPreviousSmartSheet);
        Assert.NotEqual(firstPage, vm.SmartPageText);
        Assert.NotNull(vm.SmartPreviewBitmap);
        Assert.NotSame(firstPreview, vm.SmartPreviewBitmap);
        Assert.Same(before, vm.Document);
        vm.SmartPreviousSheetCommand.Execute(null);
        Assert.Equal(firstPage, vm.SmartPageText);
        vm.CloseSmartPrintCommand.Execute(null);
        AssertClosed(vm);
        Assert.Same(before, vm.Document);
        Assert.Equal(revision, vm.Session.Revision);
        Assert.Equal(0, vm.Session.UndoCount);
        Assert.Null(sp.GetRequiredService<IUserPreferencesService>().Current.SmartPrint);
    }

    [AvaloniaFact]
    public async Task CancelDuringReplan_DropsDraftAndDetachedRowsCannotAffectReopenedDialog()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var preferences = sp.GetRequiredService<IUserPreferencesService>();
        var saved = new SmartPrintSettings(8, 3, AllowRotation: false, TrimMarks: true);
        preferences.Update(p => p with { SmartPrint = saved });
        using MainWindowViewModel vm = CreateStudio(sp);
        ZiwaDocument before = vm.Document;
        await OpenAsync(vm);
        SmartPrintRow oldRow = vm.SmartPrintRows.First();
        vm.SmartGapMm = 7;
        oldRow.Copies = 12;
        Assert.False(vm.CanApplySmartPrint);
        vm.CloseSmartPrintCommand.Execute(null);
        AssertClosed(vm);
        Assert.Equal(saved, preferences.Current.SmartPrint);
        Assert.Same(before, vm.Document);

        await OpenAsync(vm);
        Assert.Equal(saved, new SmartPrintSettings(vm.SmartMarginMm, vm.SmartGapMm, vm.SmartAllowRotation, vm.SmartTrimMarks));
        oldRow.Copies = 5;
        Assert.False(vm.IsSmartPlanning);
        Assert.Equal(3, Placements(vm).Length);
        Assert.Same(before, vm.Document);
    }

    [AvaloniaFact]
    public async Task Apply_InsertsEntireBatchAsOneUndoStepAndPersistsOnlyCommittedSettings()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var preferences = sp.GetRequiredService<IUserPreferencesService>();
        using MainWindowViewModel vm = CreateStudio(sp);
        ZiwaDocument before = vm.Document;
        await OpenAsync(vm);
        vm.SmartMarginMm = 7.5;
        vm.SmartGapMm = 3.5;
        vm.SmartAllowRotation = false;
        vm.SmartTrimMarks = true;
        await SetMixedOrderAsync(vm);
        SmartPrintLayout layout = Assert.IsType<SmartPrintLayout>(vm.SelectedSmartLayout);
        Assert.True(layout.Sheets.Length > 1);
        Assert.Null(preferences.Current.SmartPrint);

        vm.ApplySmartPrintCommand.Execute(null);
        AssertClosed(vm);
        Assert.False(vm.IsPrintDialogOpen);
        Assert.Equal(new SmartPrintSettings(7.5, 3.5, false, true), preferences.Current.SmartPrint);
        ZiwaDocument applied = vm.Document;
        Assert.Equal(1, vm.Session.UndoCount);
        Assert.Same(before.ActivePage, applied.Pages[0]);
        Assert.Equal(1, applied.ActivePageIndex);
        Assert.Equal(layout.Sheets.Length + 1, applied.Pages.Length);
        for (int i = 0; i < layout.Sheets.Length; i++)
        {
            PageModel page = applied.Pages[i + 1];
            Assert.Equal(layout.Sheets[i].Select(p => p.BoundsMm), page.Nodes.OfType<ImageNode>().Select(p => p.BoundsMm));
            Assert.Contains(page.Nodes, n => n is ShapeNode { Kind: ShapeKind.Line });
        }
        Assert.True(vm.Session.Undo());
        Assert.Same(before, vm.Document);
        Assert.True(vm.Session.Redo());
        Assert.Same(applied, vm.Document);
    }

    [AvaloniaFact]
    public async Task Prepare_OpensPrintReviewWithNavigationRestrictedToInsertedSheets()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(sp);
        await OpenAsync(vm);
        vm.SmartAllowRotation = false;
        await SetMixedOrderAsync(vm);
        int sheets = Assert.IsType<SmartPrintLayout>(vm.SelectedSmartLayout).Sheets.Length;
        Assert.True(sheets > 1);
        vm.PrepareSmartPrintCommand.Execute(null);
        try
        {
            AssertClosed(vm);
            Assert.True(vm.IsPrintDialogOpen);
            Assert.True(vm.IsSmartPrintRangeActive);
            Assert.Equal(sheets + 1, vm.Document.Pages.Length);
            Assert.False(vm.CanPreviewPreviousPage);
            vm.PreviewPreviousPageCommand.Execute(null);
            Assert.Equal(1, vm.Document.ActivePageIndex);
            for (int index = 2; index <= sheets; index++)
            {
                Assert.True(vm.CanPreviewNextPage);
                vm.PreviewNextPageCommand.Execute(null);
                Assert.Equal(index, vm.Document.ActivePageIndex);
            }
            Assert.False(vm.CanPreviewNextPage);
        }
        finally
        {
            vm.ClosePrintDialogCommand.Execute(null);
        }
        Assert.False(vm.IsSmartPrintRangeActive);
        Assert.Null(vm.PrintSheetPreviewBitmap);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedSource_RejectsStalePlanEvenWhenDocumentAndNodeIdsMatch(bool replaceSession)
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(sp);
        await OpenAsync(vm);
        if (replaceSession)
        {
            vm.Session.ReplaceDocument(vm.Document);
        }
        else
        {
            PageModel page = vm.ActivePage;
            var photo = Assert.IsType<ImageNode>(page.Nodes[0]);
            var edited = page with { Nodes = page.Nodes.SetItem(0, photo with { RotationDeg = 90 }) };
            Assert.True(vm.Session.ApplyCommand("تدوير الصورة", doc => doc with { Pages = [edited] }));
        }
        await WaitForPlanAsync(vm);
        ZiwaDocument current = vm.Document;
        Assert.False(vm.CanApplySmartPrint);
        vm.ApplySmartPrintCommand.Execute(null);
        vm.PrepareSmartPrintCommand.Execute(null);
        Assert.Same(current, vm.Document);
        Assert.False(vm.IsPrintDialogOpen);
        Assert.Null(sp.GetRequiredService<IUserPreferencesService>().Current.SmartPrint);
    }

    [AvaloniaTheory]
    [InlineData(1.5, 35)]
    [InlineData(0, 35)]
    [InlineData(SmartPrintPlanner.MaxCopies, 35)]
    [InlineData(1, double.NaN)]
    [InlineData(1, 400)]
    public async Task InvalidOrOversizedOrder_CannotReuseLastValidPlan(double copies, double width)
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(sp);
        ZiwaDocument before = vm.Document;
        await OpenAsync(vm);
        SmartPrintRow row = vm.SmartPrintRows.First();
        row.WidthMm = width;
        row.Copies = copies;
        await WaitForPlanAsync(vm);
        Assert.False(vm.CanApplySmartPrint);
        Assert.Null(vm.SmartPreviewBitmap);
        Assert.Null(vm.SelectedSmartLayout);
        Assert.False(string.IsNullOrWhiteSpace(vm.SmartErrorText));
        vm.ApplySmartPrintCommand.Execute(null);
        Assert.Same(before, vm.Document);
        Assert.Equal(0, vm.Session.UndoCount);
        Assert.Null(sp.GetRequiredService<IUserPreferencesService>().Current.SmartPrint);
    }

    [AvaloniaFact]
    public async Task NoPhotos_OpensForDirectImportWithoutAllowingAnEmptyBatch()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(sp);
        vm.Session.ReplaceDocument(vm.Document with { Pages = [vm.ActivePage with { Nodes = [] }] });
        Assert.True(vm.CanOpenSmartPrint);
        await vm.OpenSmartPrintCommand.ExecuteAsync(null);
        Assert.True(vm.IsSmartPrintOpen);
        Assert.True(vm.CanImportSmartPhotos);
        Assert.False(vm.HasSmartPhotos);
        Assert.False(vm.IsSmartPlanning);
        Assert.False(vm.CanApplySmartPrint);
        Assert.Empty(vm.SmartErrorText);
        Assert.Null(vm.SmartPreviewBitmap);
        vm.CloseSmartPrintCommand.Execute(null);
        AssertClosed(vm);
    }

    private static MainWindowViewModel CreateStudio(ServiceProvider sp)
    {
        // Keep the registered showcase asset, without its decorative print footprint.
        var session = sp.GetRequiredService<DocumentSession>();
        ZiwaDocument doc = session.CommittedDocument;
        ImageNode source = Assert.Single(doc.ActivePage.Nodes.OfType<ImageNode>());
        ImageNode Photo(int index) => source with
        {
            Id = NodeId.New(),
            Name = $"صورة {index}",
            Border = null,
            Shadow = null,
            BoundsMm = new RectMm(15 + (index - 1) * 55, 20, 30, 40),
        };
        var page = new PageModel(PageId.New(), "A4", 210, 297, 0, 0, new SolidBackground(ColorRgba.White),
            [Photo(1), Photo(2), Photo(3)]);
        session.ReplaceDocument(doc with { Pages = [page], ActivePageIndex = 0 });
        var printer = new VirtualPrintSpoolerCore(sp.GetRequiredService<IPrintPageRasterizer>());
        return ActivatorUtilities.CreateInstance<MainWindowViewModel>(sp, printer);
    }

    private static async Task OpenAsync(MainWindowViewModel vm)
    {
        Assert.True(vm.CanOpenSmartPrint);
        await vm.OpenSmartPrintCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(vm.IsSmartPrintOpen);
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
        Assert.NotNull(vm.SmartPreviewBitmap);
        Assert.Equal(3, vm.SmartPrintRows.Select(row => row.Source.Id).Distinct().Count());
        Assert.All(vm.SmartPrintRows, row => Assert.True(row.Included));
    }

    private static async Task SetMixedOrderAsync(MainWindowViewModel vm)
    {
        SmartPrintRow[] rows = vm.SmartPrintRows.ToArray();
        SetOrder(rows[0], 35, 45, 8);
        SetOrder(rows[1], 40, 60, 4);
        SetOrder(rows[2], 100, 150, 2);
        await WaitForPlanAsync(vm);
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);

        static void SetOrder(SmartPrintRow row, int width, int height, int copies)
        {
            row.SelectedPreset = row.Presets.Single(p => p.WidthMm == width && p.HeightMm == height);
            row.Copies = copies;
            Assert.Equal(((double)width, (double)height), (row.WidthMm, row.HeightMm));
        }
    }

    private static SmartPrintPlacement[] Placements(MainWindowViewModel vm) =>
        Assert.IsType<SmartPrintLayout>(vm.SelectedSmartLayout).Sheets.SelectMany(sheet => sheet).ToArray();

    private static async Task WaitForPlanAsync(MainWindowViewModel vm)
    {
        var timer = Stopwatch.StartNew();
        while (vm.IsSmartPlanning)
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), "Smart print planning did not settle.");
            await Task.Delay(15);
        }
    }

    private static void AssertClosed(MainWindowViewModel vm)
    {
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.IsSmartPrintOpen);
        Assert.False(vm.IsSmartPlanning);
        Assert.False(vm.CanApplySmartPrint);
        Assert.Null(vm.SmartPreviewBitmap);
        Assert.Empty(vm.SmartPrintRows);
        Assert.Empty(vm.SmartAlternatives);
    }

    private static void AssertInside(Control control, Control owner)
    {
        Rect bounds = InspectorUi.BoundsIn(control, owner);
        Assert.True(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -1 && bounds.Top >= -1 &&
            bounds.Right <= owner.Bounds.Width + 1 && bounds.Bottom <= owner.Bounds.Height + 1,
            $"{control.Name}: {bounds} outside {owner.Name}: {owner.Bounds.Size}");
    }
}
