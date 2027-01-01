using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Dialogs;
using Ziwa.Application.Persistence;

namespace Ziwa.App.Tests;

public sealed class LaunchSurfacePolishHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(false, 960, 640)]
    [InlineData(true, 960, 640)]
    [InlineData(false, 1360, 860)]
    [InlineData(true, 1360, 860)]
    public void LaunchTemplates_KeepPrintPreviewsAndLongProjectMetadataInsideRtlRows(bool dark, int width, int height)
    {
        WithWindow((window, vm) =>
        {
            window.Width = width;
            window.Height = height;
            vm.ApplyThemePreferenceWithoutSaving(dark ? ThemePreference.Dark : ThemePreference.Light);
            var saved = new DateTimeOffset(2026, 11, 23, 14, 35, 0, TimeSpan.Zero);
            string title = string.Concat(Enumerable.Repeat("هوية بصرية لمعرض التصوير الفوتوغرافي — ", 10));
            string path = @"C:\Projects\" + string.Concat(Enumerable.Repeat(@"مجلد طويل\", 20)) + "album.ziwa";
            var entry = new ProjectLibraryEntry(path, vm.Document.Id, title, saved, saved);
            vm.RecentProjects.Add(entry);
            vm.FilteredProjectEntries.Add(entry);

            window.Content = new WelcomeView();
            InspectorUi.Layout(window);
            AssertPreviews(window, 5);
            AssertProjectRow(InspectorUi.Visible<ListBox>(window, "WelcomeRecentList"), entry);

            vm.IsProjectLibraryOpen = true;
            window.Content = new ProjectLibraryView();
            InspectorUi.Layout(window);
            AssertPreviews(window, 4);
            AssertProjectRow(InspectorUi.Visible<ListBox>(window, "ProjectLibraryList"), entry);
            var presets = window.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Command == vm.StartQuickStartFromLibraryCommand).ToArray();
            Assert.Equal(4, presets.Length);
            foreach (Button preset in presets)
            {
                Assert.NotNull(preset.HotKey);
                AssertKeycap(preset, AutomationProperties.GetAcceleratorKey(preset));
            }
            vm.CloseProjectLibraryCommand.Execute(null);
            InspectorUi.Layout(window);
            Assert.All(presets, preset => Assert.Null(preset.HotKey));
        });
    }

    [AvaloniaFact]
    public void RecoveryConfirmation_StaysWithItsSnapshotAndCancelRestoresActions()
    {
        WithWindow((window, vm) =>
        {
            string title = string.Concat(Enumerable.Repeat("لقطة مشروع الطباعة — ", 15));
            var recovery = new RecoveryEntry("sample", title, DateTimeOffset.UtcNow, null);
            vm.RecoveryEntries.Add(recovery);
            vm.SelectedRecovery = recovery;
            vm.IsProjectLibraryOpen = true;
            window.Content = new ProjectLibraryView();
            InspectorUi.Layout(window);
            var list = InspectorUi.Visible<ListBox>(window, "RecoveryList");
            var card = Assert.IsType<StudioCard>(list.FindAncestorOfType<StudioCard>());
            vm.AskDiscardRecoveryCommand.Execute(null);
            InspectorUi.Layout(window);
            var prompt = InspectorUi.Visible<Border>(card, "RecoveryDiscardConfirmation");
            var label = Assert.Single(prompt.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == title);
            Assert.Equal(title, ToolTip.GetTip(label));
            Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
            Assert.True(InspectorUi.BoundsIn(prompt, card).Top >= InspectorUi.BoundsIn(list, card).Bottom);
            vm.CancelDiscardRecoveryCommand.Execute(null);
            InspectorUi.Layout(window);
            Assert.False(prompt.IsEffectivelyVisible);
            Assert.Same(recovery, Assert.Single(vm.RecoveryEntries));
            Assert.Contains(card.GetVisualDescendants().OfType<Button>(),
                b => b.IsEffectivelyVisible && b.Command == vm.AskDiscardRecoveryCommand);
        });
    }

    [AvaloniaFact]
    public void SettingsSwatch_TracksTheSelectedPreference_AndPaletteKeepsLtrKeycaps()
    {
        WithWindow((window, vm) =>
        {
            window.Content = new SettingsView();
            InspectorUi.Layout(window);
            var combo = InspectorUi.Visible<ComboBox>(window, "ThemePreferenceComboBox");
            foreach (ThemePreferenceOption option in vm.AvailableThemeOptions)
            {
                combo.SelectedItem = option;
                InspectorUi.Layout(window);
                var swatch = Assert.Single(combo.GetVisualDescendants().OfType<Border>(),
                    b => b.IsEffectivelyVisible && b.Classes.Contains("themeSwatch"));
                var dark = Assert.Single(swatch.GetVisualDescendants().OfType<ThemeVariantScope>(),
                    scope => scope.RequestedThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
                Assert.Equal(option.Value != ThemePreference.Light, dark.IsVisible);
                Assert.Equal(option.Value == ThemePreference.System, dark.Classes.Contains("splitSwatch"));
            }

            vm.ToggleCommandPaletteCommand.Execute(null);
            vm.CommandSearchQuery = "Delete";
            window.Content = new CommandPaletteView();
            InspectorUi.Layout(window);
            var results = InspectorUi.Visible<ListBox>(window, "CommandResults");
            AssertKeycap(Assert.IsType<ListBoxItem>(results.ContainerFromIndex(0)), "Delete");
        });
    }

    private static void AssertPreviews(Window window, int count)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var shell = InspectorUi.Visible<StudioDialogShell>(window);
        var card = InspectorUi.Visible<Border>(shell, "PART_DialogCard");
        var header = InspectorUi.Visible<Border>(shell, "PART_Header");
        var body = InspectorUi.Visible<Border>(shell, "PART_BodyInset");
        bool compact = window.Bounds.Height <= 700;
        Assert.Equal(compact ? 12 : 24, card.Margin.Top);
        Assert.Equal(compact ? 8 : 12, header.Padding.Top);
        Assert.Equal(header.Padding.Left, body.Padding.Left);
        Assert.True(new Rect(window.Bounds.Size).Contains(InspectorUi.BoundsIn(card, window)));
        var previews = window.GetVisualDescendants().OfType<Canvas>()
            .Where(c => c.IsEffectivelyVisible && c.Classes.Contains("paperPreview")).ToArray();
        Assert.Equal(count, previews.Length);
        foreach (Canvas preview in previews)
        {
            var button = Assert.IsType<Button>(preview.FindAncestorOfType<Button>());
            Assert.Equal(FlowDirection.LeftToRight, preview.FlowDirection);
            Assert.False(Assert.IsType<ContentControl>(preview.TemplatedParent).IsHitTestVisible);
            Assert.True(preview.Bounds.Height > 0);
            Assert.True(new Rect(button.Bounds.Size).Contains(InspectorUi.BoundsIn(preview, button)));
        }
    }

    private static void AssertProjectRow(ListBox list, ProjectLibraryEntry entry)
    {
        var item = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
        var labels = item.GetVisualDescendants().OfType<TextBlock>().ToArray();
        var title = Assert.Single(labels, t => t.Text == entry.Title);
        var path = Assert.Single(labels, t => t.Text == entry.Path);
        var date = Assert.Single(labels, t => t != title && t != path);
        Assert.Equal(FlowDirection.RightToLeft, title.FlowDirection);
        Assert.Equal(FlowDirection.LeftToRight, path.FlowDirection);
        Assert.Equal(FlowDirection.LeftToRight, date.FlowDirection);
        Assert.Equal(entry.Title, ToolTip.GetTip(title));
        Assert.Equal(entry.Path, ToolTip.GetTip(path));
        Assert.Equal(TextTrimming.CharacterEllipsis, title.TextTrimming);
        Assert.Equal(TextTrimming.CharacterEllipsis, path.TextTrimming);
        // ListBoxItem uses logical RTL coordinates. Compare physical edges in the LTR test window.
        var window = Assert.IsType<Window>(TopLevel.GetTopLevel(list));
        Rect dateBounds = InspectorUi.BoundsIn(date, window);
        Rect titleBounds = InspectorUi.BoundsIn(title, window);
        Rect pathBounds = InspectorUi.BoundsIn(path, window);
        Rect rowBounds = InspectorUi.BoundsIn(item, window);
        Assert.True(dateBounds.Right <= titleBounds.Left, $"Date {dateBounds}, title {titleBounds}");
        Assert.True(pathBounds.Top >= titleBounds.Bottom);
        Assert.True(rowBounds.Contains(dateBounds) && rowBounds.Contains(titleBounds) && rowBounds.Contains(pathBounds));
    }

    private static void AssertKeycap(Control root, string? gesture)
    {
        var keycap = Assert.Single(root.GetVisualDescendants().OfType<Border>(),
            b => b.IsEffectivelyVisible && b.Classes.Contains("keycap"));
        var label = Assert.IsType<TextBlock>(keycap.Child);
        Assert.Contains("keycapText", label.Classes);
        Assert.Equal(gesture, label.Text);
        Assert.Equal(FlowDirection.LeftToRight, label.FlowDirection);
    }

    private static void WithWindow(Action<Window, MainWindowViewModel> verify)
    {
        string root = Directory.CreateTempSubdirectory("ziwa-launch-").FullName;
        var app = global::Avalonia.Application.Current!;
        var previousTheme = app.RequestedThemeVariant;
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root));
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var window = new Window { DataContext = vm, Width = 960, Height = 640 };
            try
            {
                window.Show();
                verify(window, vm);
            }
            finally { window.Close(); }
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
            Directory.Delete(root, recursive: true);
        }
    }
}
