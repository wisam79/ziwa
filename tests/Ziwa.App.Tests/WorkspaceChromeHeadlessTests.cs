using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentIcons.Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Workspace;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class WorkspaceChromeHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(960, 640, true)]
    [InlineData(960, 640, false)]
    [InlineData(1360, 860, true)]
    [InlineData(1360, 860, false)]
    public void Chrome_KeepsActionsReachableWithLongArabicTextAndManyPages(int width, int height, bool dark)
    {
        using ServiceProvider services = BuildServices();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            vm.IsDarkTheme = dark;
            const string title = "مشروع طباعة عربي طويل جدًا يحتوي على اسم عميل ووصف كامل للتصميم والورق والطلبات الخاصة والملاحظات النهائية للطباعة";
            vm.Session.ApplyCommand("مشروع اختباري", doc => doc with
            {
                Title = title,
                Pages = Enumerable.Range(0, 18).Select(i => doc.ActivePage with
                {
                    Id = i == 0 ? doc.ActivePage.Id : PageId.New(),
                    Name = $"عنوان طويل للصفحة رقم {i + 1} في مستند الطباعة",
                }).ToImmutableArray(),
            });
            vm.StatusMessage = title;
            window.Show();
            Layout(window);

            Assert.Equal(FlowDirection.RightToLeft, window.FlowDirection);
            Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, window.ActualThemeVariant);
            CommandBarView toolbar = Find<CommandBarView>(window, "CommandBarRegion");
            WorkspaceRailView rail = Find<WorkspaceRailView>(window, "WorkspaceRailRegion");
            PageStripView pages = Find<PageStripView>(window, "PageStripRegion");
            WorkspaceStatusBarView status = Find<WorkspaceStatusBarView>(window, "StatusBarRegion");
            Rect workspace = BoundsIn(Find<Grid>(window, "CanvasWorkspaceRegion"), window);
            Assert.True(BoundsIn(rail, window).Left >= workspace.Right);
            Assert.True(BoundsIn(Find<Border>(window, "InspectorRegion"), window).Right <= workspace.Left);
            AssertRulersSharePageCoordinates(window);
            Assert.Equal(FlowDirection.RightToLeft, Find<Border>(window, "ContextualQuickBar").FlowDirection);
            Assert.True(rail.GetVisualDescendants().OfType<FluentIcon>().First().FontSize >
                        toolbar.GetVisualDescendants().OfType<FluentIcon>().First().FontSize);
            Assert.True(status.Bounds.Height < pages.Bounds.Height && pages.Bounds.Height < toolbar.Bounds.Height + 12);
            foreach (Button button in toolbar.GetVisualDescendants().OfType<Button>())
            {
                AssertInside(button, toolbar);
            }

            var titleLabel = Find<TextBlock>(toolbar, "DocumentTitleLabel");
            var message = Find<TextBlock>(status, "StatusMessageLabel");
            Assert.Equal(title, ToolTip.GetTip(titleLabel));
            Assert.Equal(title, ToolTip.GetTip(message));
            Assert.Equal(TextTrimming.CharacterEllipsis, titleLabel.TextTrimming);
            Assert.True(titleLabel.Bounds.Width > 20);
            AssertInside(titleLabel, toolbar);
            AssertInside(message, status);
            Rect titleBounds = BoundsIn(titleLabel, window);
            Assert.True(BoundsIn(Find<Button>(toolbar, "ProjectFileMenuButton"), window).X >= titleBounds.Right);
            Assert.True(BoundsIn(Find<Button>(toolbar, "Export300DpiButton"), window).Right <= titleBounds.X);

            ScrollViewer scroller = Find<ScrollViewer>(pages, "PageTabsScroller");
            var counter = Find<TextBlock>(pages, "PageCounter");
            Assert.Equal("1 / 18", counter.Text);
            Assert.Equal(vm.ActivePageDisplayText, ToolTip.GetTip(counter));
            Assert.Equal(vm.ActivePageDisplayText, AutomationProperties.GetName(counter));
            var counterPill = Assert.IsType<Border>(counter.Parent);
            Assert.True(double.IsNaN(counterPill.Width));
            AssertInside(counterPill, pages);
            var actions = Find<StackPanel>(pages, "PageActions");
            Assert.True(scroller.Extent.Width > scroller.Viewport.Width);
            Rect actionBounds = BoundsIn(actions, pages);
            Assert.False(actionBounds.Intersects(BoundsIn(scroller, pages)));
            var tabs = scroller.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("pageTab")).ToArray();
            var first = Assert.Single(tabs, button => button.Classes.Contains("active"));
            Assert.Contains("الصفحة النشطة", AutomationProperties.GetName(first));
            var second = Assert.Single(tabs, button => button.CommandParameter is 1);
            Click(window, second);
            Assert.Equal(1, vm.Document.ActivePageIndex);

            scroller.Offset = new Vector(scroller.Extent.Width - scroller.Viewport.Width, 0);
            Layout(window);
            Assert.Equal(actionBounds, BoundsIn(actions, pages));
            Assert.All(actions.Children.OfType<Button>(), button => AssertInside(button, pages));
            var last = Assert.Single(tabs, button => button.CommandParameter is 17);
            double offset = scroller.Offset.X;
            Assert.True(offset > 0);
            Assert.True(last.Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(17, vm.Document.ActivePageIndex);
            Assert.Equal("18 / 18", counter.Text);
            Assert.Equal(vm.ActivePageDisplayText, ToolTip.GetTip(counter));
            Assert.Same(last, Assert.Single(tabs, button => button.Classes.Contains("active")));
            Assert.Contains("الصفحة النشطة", AutomationProperties.GetName(last));
            Assert.True(Math.Abs(scroller.Offset.X - offset) < 1);
            Assert.All(toolbar.GetVisualDescendants().OfType<FluentIcon>(), icon =>
            {
                Assert.True(icon.FontSize > 0);
                if (icon.IsEffectivelyVisible)
                {
                    Assert.True(icon.Bounds.Width > 0 && icon.Bounds.Height > 0);
                }
            });
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = previousTheme;
        }
    }

    [AvaloniaFact]
    public void HistoryAndSave_ExposeStateAndDisabledActions()
    {
        using ServiceProvider services = BuildServices();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            window.Show();
            Layout(window);
            var toolbar = Find<CommandBarView>(window, "CommandBarRegion");
            var status = Find<WorkspaceStatusBarView>(window, "StatusBarRegion");
            var undo = Find<Button>(toolbar, "UndoButton");
            var redo = Find<Button>(toolbar, "RedoButton");
            var quickSave = Find<Button>(toolbar, "QuickSaveButton");
            var statusSave = Find<Button>(status, "StatusSaveStateButton");
            var pill = Assert.IsType<Border>(statusSave.Content);
            var state = Assert.IsType<TextBlock>(pill.Child);
            Assert.Equal("جديد", state.Text);
            Assert.True(window.TryFindResource("ZiwaSecondaryTextBrush", window.ActualThemeVariant, out object? neutral));
            Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(neutral).Color, Assert.IsAssignableFrom<ISolidColorBrush>(state.Foreground).Color);
            foreach (Button save in new[] { quickSave, statusSave })
            {
                Assert.Same(vm.SaveProjectCommand, save.Command);
                Assert.Equal(vm.ProjectSaveToolTipText, ToolTip.GetTip(save));
                Assert.Equal(vm.ProjectSaveToolTipText, AutomationProperties.GetHelpText(save));
            }

            AssertAccessibleTarget(quickSave, toolbar);
            AssertAccessibleTarget(statusSave, status);
            foreach (Button button in new[] { undo, redo })
            {
                AssertAccessibleTarget(button, toolbar);
                Assert.False(button.IsEffectivelyEnabled);
                Assert.True(ToolTip.GetShowOnDisabled(button));
                Assert.Equal(ToolTip.GetTip(button), AutomationProperties.GetName(button));
                Assert.False(button.Focus());
            }

            vm.AddLineShapeCommand.Execute(null);
            Layout(window);
            Assert.Contains("unsaved", pill.Classes);
            Assert.Contains("غير محفوظ", AutomationProperties.GetName(statusSave));
            Assert.True(undo.IsEffectivelyEnabled);
            Assert.Contains("إدراج خط فاصل", AutomationProperties.GetName(undo));
            Assert.Equal(vm.UndoToolTipText, AutomationProperties.GetName(undo));
            Click(window, undo);
            Assert.False(undo.IsEffectivelyEnabled);
            Assert.True(redo.IsEffectivelyEnabled);
            Assert.Contains("إدراج خط فاصل", AutomationProperties.GetName(redo));
            Assert.Equal(vm.RedoToolTipText, AutomationProperties.GetName(redo));
            Assert.Equal("جديد", state.Text);
            Click(window, redo);
            Assert.False(redo.IsEffectivelyEnabled);
            Assert.True(undo.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(960, 640, true)]
    [InlineData(960, 640, false)]
    [InlineData(1360, 860, true)]
    [InlineData(1360, 860, false)]
    public async Task StatusBar_ProtectsLongMessagesAndCancelTargets(int width, int height, bool dark)
    {
        using ServiceProvider services = BuildServices(new PendingSaveDialogs());
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            vm.IsDarkTheme = dark;
            window.Show();
            vm.AddRectangleShapeCommand.Execute(null);
            Layout(window);
            Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, window.ActualThemeVariant);
            var status = Find<WorkspaceStatusBarView>(window, "StatusBarRegion");
            var toolbar = Find<CommandBarView>(window, "CommandBarRegion");
            var message = Find<TextBlock>(status, "StatusMessageLabel");
            var coords = Find<TextBlock>(status, "StatusPointerCoordsLabel");
            var projectCancel = Find<Button>(status, "CancelProjectStatusBarButton");
            var aiCancel = Find<Button>(status, "CancelAiStatusBarButton");
            Assert.False(projectCancel.IsEffectivelyVisible);
            Assert.False(aiCancel.IsEffectivelyVisible);
            Assert.Equal(FlowDirection.RightToLeft, status.FlowDirection);
            Assert.Equal(FlowDirection.LeftToRight, coords.FlowDirection);
            Assert.True(Find<TextBlock>(status, "StatusSelectionMetricsLabel").IsEffectivelyVisible);

            Task<bool> saving = vm.Projects.SaveAsync();
            // Exercise both cancel slots together without starting an AI job.
            aiCancel.IsVisible = true;
            vm.StatusMessage = string.Concat(Enumerable.Repeat("جارٍ حفظ المشروع وجميع الصور المرفقة في مجلد الطباعة المحدد… ", 8));
            Layout(window);
            Assert.False(Find<Button>(toolbar, "QuickSaveButton").IsEffectivelyEnabled);
            Assert.False(Find<Button>(status, "StatusSaveStateButton").IsEffectivelyEnabled);
            Assert.Equal(width == 1360, coords.IsEffectivelyVisible);
            Assert.Equal(vm.StatusMessage, ToolTip.GetTip(message));
            Assert.Equal(vm.StatusMessage, AutomationProperties.GetName(message));
            Assert.Equal(TextTrimming.CharacterEllipsis, message.TextTrimming);
            Rect mode = BoundsIn(Find<Button>(status, "StatusModeButton"), status);
            vm.CanvasPointerXMm = 1;
            vm.CanvasPointerYMm = 2;
            Layout(window);
            Assert.True(coords.IsEffectivelyVisible);
            Rect textBounds = BoundsIn(message, status);
            Assert.True(textBounds.Width >= 200, $"Status message width: {textBounds.Width}");
            vm.CanvasPointerXMm = -1234.5;
            vm.CanvasPointerYMm = 9876.5;
            Layout(window);
            Assert.Equal(textBounds, BoundsIn(message, status));
            Assert.Equal(mode, BoundsIn(Find<Button>(status, "StatusModeButton"), status));
            AssertInside(message, status);
            Assert.False(textBounds.Intersects(BoundsIn(coords, status)));
            Assert.True(projectCancel.IsEffectivelyVisible && aiCancel.IsEffectivelyVisible);
            Assert.NotEqual(AutomationProperties.GetName(projectCancel), AutomationProperties.GetName(aiCancel));
            var occupied = new List<Rect> { textBounds, BoundsIn(coords, status) };
            foreach (Button button in status.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
            {
                Rect bounds = AssertAccessibleTarget(button, status);
                Assert.DoesNotContain(occupied, other => other.Intersects(bounds));
                occupied.Add(bounds);
            }

            Assert.True(aiCancel.Focus());
            vm.CanvasPointerYMm = null;
            Layout(window);
            Assert.Equal(width == 1360, coords.IsEffectivelyVisible);
            Assert.Equal(mode, BoundsIn(Find<Button>(status, "StatusModeButton"), status));
            Click(window, projectCancel);
            Assert.False(await saving.WaitAsync(TimeSpan.FromSeconds(5)));
            Layout(window);
            Assert.False(projectCancel.IsEffectivelyVisible);
            Assert.True(Find<Button>(status, "StatusSaveStateButton").IsEffectivelyEnabled);
        }
        finally
        {
            vm.Projects.CancelOperation();
            window.Close();
            app.RequestedThemeVariant = previousTheme;
        }
    }

    [AvaloniaFact]
    public void Chrome_UsesRoutedClicksAndKeyboardForExistingCommands()
    {
        using ServiceProvider services = BuildServices();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Layout(window);
            CommandBarView toolbar = Find<CommandBarView>(window, "CommandBarRegion");
            var file = Find<Button>(toolbar, "ProjectFileMenuButton");
            Click(window, file);
            Assert.True(file.Flyout!.IsOpen);
            file.Flyout.Hide();
            Layout(window);

            Click(window, Find<Button>(toolbar, "AccountHeaderButton"));
            Assert.True(vm.IsAccountDialogOpen);
            vm.CloseAccountDialogCommand.Execute(null);
            Layout(window);

            Click(window, Find<Button>(toolbar, "PrintDialogButton"));
            Assert.True(vm.IsPrintDialogOpen);
            vm.ClosePrintDialogCommand.Execute(null);
            Layout(window);

            string beforeZoom = vm.ZoomPercentText;
            Click(window, Find<Button>(toolbar, "ZoomInButton"));
            Assert.NotEqual(beforeZoom, vm.ZoomPercentText);
            Click(window, Find<Button>(toolbar, "ResetZoomButton"));
            Assert.Equal("100%", vm.ZoomPercentText);

            var host = Find<SkiaViewportHost>(window, "ViewportHost");
            Point canvasPoint = BoundsIn(host, window).Center;
            double zoom = host.Viewport.Zoom;
            window.MouseWheel(canvasPoint, new Vector(0, 1));
            Assert.True(host.Viewport.Zoom > zoom);
            double pan = host.Viewport.PanXDip;
            window.MouseDown(canvasPoint, MouseButton.Middle);
            window.MouseMove(canvasPoint + new Vector(20, 10), RawInputModifiers.MiddleMouseButton);
            window.MouseUp(canvasPoint + new Vector(20, 10), MouseButton.Middle);
            Layout(window);
            Assert.True(host.Viewport.PanXDip > pan);
            AssertRulersSharePageCoordinates(window);

            Click(window, Find<Button>(toolbar, "ZenModeButton"));
            Assert.True(vm.IsZenMode);
            Assert.False(toolbar.IsVisible);
            Assert.False(Find<PageStripView>(window, "PageStripRegion").IsVisible);
            window.KeyPressQwerty(PhysicalKey.Period, RawInputModifiers.Control);
            Assert.False(vm.IsZenMode);
            Assert.True(toolbar.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertRulersSharePageCoordinates(Window window)
    {
        var host = Find<SkiaViewportHost>(window, "ViewportHost");
        var horizontal = Find<CanvasRulerControl>(window, "HorizontalRuler");
        var vertical = Find<CanvasRulerControl>(window, "VerticalRuler");
        Assert.Equal(host.Viewport, horizontal.Viewport);
        Assert.Equal(host.Viewport, vertical.Viewport);
        Rect canvas = BoundsIn(host, window);
        Rect top = BoundsIn(horizontal, window);
        Rect left = BoundsIn(vertical, window);
        Assert.InRange(canvas.Top - top.Bottom, 0, 1);
        Assert.InRange(canvas.Left - left.Right, 0, 1);
        Assert.Equal(canvas.Right, top.Right, 1);
        Assert.Equal(canvas.Bottom, left.Bottom, 1);

        foreach (Control surface in new Control[] { host, horizontal, vertical })
        {
            Point origin = surface.TranslatePoint(default, window)!.Value;
            Vector right = surface.TranslatePoint(new Point(8, 0), window)!.Value - origin;
            Vector down = surface.TranslatePoint(new Point(0, 8), window)!.Value - origin;
            Assert.Equal(new Vector(8, 0), right);
            Assert.Equal(new Vector(0, 8), down);
        }

        foreach ((double x, double y) in new[] { (0d, 0d), (horizontal.PageLengthMm, vertical.PageLengthMm) })
        {
            (double xDip, double yDip) = host.Viewport.PageMmToDip(x, y);
            Point page = host.TranslatePoint(new Point(xDip, yDip), window)!.Value;
            double rulerX = horizontal.Viewport.PanXDip + x * horizontal.Viewport.DipPerMm;
            double rulerY = vertical.Viewport.PanYDip + y * vertical.Viewport.DipPerMm;
            Assert.Equal(page.X, horizontal.TranslatePoint(new Point(rulerX, 0), window)!.Value.X, 1);
            Assert.Equal(page.Y, vertical.TranslatePoint(new Point(0, rulerY), window)!.Value.Y, 1);
        }
    }

    private sealed class PendingSaveDialogs : IProjectDialogs
    {
        public async Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        }

        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static ServiceProvider BuildServices(IProjectDialogs? dialogs = null) => Bootstrapper.BuildServiceProvider(
        storageOptions: new ProjectStorageOptions(Path.Combine(Path.GetTempPath(), "ziwa-ui-" + Guid.NewGuid().ToString("N"))),
        dialogs: dialogs);

    private static T Find<T>(Control owner, string name) where T : Control =>
        Assert.IsType<T>(owner.FindControl<T>(name));

    private static Rect AssertAccessibleTarget(Button button, Control owner)
    {
        AssertInside(button, owner);
        Rect bounds = BoundsIn(button, owner);
        Assert.True(bounds.Width >= 28 && bounds.Height >= 28, $"{button.Name}: {bounds}");
        Assert.InRange(bounds.Top, 0, owner.Bounds.Height - bounds.Height);
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)));
        Assert.NotNull(ToolTip.GetTip(button));
        return bounds;
    }

    private static void AssertInside(Control control, Control owner)
    {
        Rect bounds = BoundsIn(control, owner);
        Assert.True(bounds.Width > 0 && bounds.Right <= owner.Bounds.Width + 1 && bounds.X >= -1,
            $"{control.Name}: {bounds} outside {owner.Name}: {owner.Bounds.Size}");
    }

    private static Rect BoundsIn(Control element, Control owner)
    {
        Point start = element.TranslatePoint(default, owner)!.Value;
        Point end = element.TranslatePoint(new Point(element.Bounds.Width, element.Bounds.Height), owner)!.Value;
        return new Rect(start, end).Normalize();
    }

    private static void Click(Window window, Button button)
    {
        Point point = BoundsIn(button, window).Center;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Layout(window);
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
