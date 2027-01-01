using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Domain.Models;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed class EditorSurfacePolishHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(960, 640, false)]
    [InlineData(1360, 860, true)]
    public void KeyboardFocus_PreservesEditorGeometryAndCurrentMarkers(int width, int height, bool dark)
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow
        {
            DataContext = vm,
            Width = width,
            Height = height,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
        };

        try
        {
            vm.Session.SetSelection([vm.ActivePage.Nodes.OfType<TextNode>().First().Id]);
            window.Show();
            Layout(window);
            Assert.True(window.TryFindResource("ZiwaKeyboardFocusRing", window.ActualThemeVariant, out var resource));
            var ring = Assert.IsType<BoxShadows>(resource);

            var select = Visible<Button>(window, "SelectToolButton");
            Assert.True(select.Bounds.Width >= 44 && select.Bounds.Height >= 44);
            Assert.Equal(IconVariant.Filled, Visible<FluentIcon>(select).IconVariant);
            var page = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                b => b.Classes.Contains("pageTab") && b.Classes.Contains("active"));
            foreach (Button button in new[] { select, Visible<Button>(window, "Export300DpiButton"), page,
                                             Visible<Button>(window, "QuickDuplicateButton") })
            {
                var presenter = Visible<ContentPresenter>(button, "PART_ContentPresenter");
                var content = Assert.IsAssignableFrom<Control>(button.Content);
                var before = (button.Bounds, BoundsIn(content, button), presenter.BorderThickness);
                Assert.True(button.Focus(NavigationMethod.Tab));
                Layout(window);
                Assert.Equal(before, (button.Bounds, BoundsIn(content, button), presenter.BorderThickness));
                Assert.Equal(ring, presenter.BoxShadow);
            }

            Assert.Equal(1d, Marker(select, "railActiveIndicator").Opacity);
            Assert.Equal(0d, Marker(Visible<Button>(window, "TextToolButton"), "railActiveIndicator").Opacity);
            Assert.Equal(1d, Marker(page, "pageTabMarker").Opacity);

            var layers = Visible<TabItem>(window, "LayersTab");
            layers.IsSelected = true;
            Layout(window);
            var tabRoot = Visible<Border>(layers, "PART_LayoutRoot");
            var thickness = tabRoot.BorderThickness;
            Assert.True(layers.Focus(NavigationMethod.Tab));
            Layout(window);
            Assert.Equal(thickness, tabRoot.BorderThickness);
            Assert.Equal(ring, tabRoot.BoxShadow);
            Assert.Equal(1d, Visible<Border>(layers, "PART_SelectedAccentBar").Opacity);
            var list = Visible<ItemsControl>(window, "LayersListControl");
            var current = Assert.Single(list.GetVisualDescendants().OfType<Border>(),
                b => b.Classes.Contains("layerCurrentMarker") && b.Opacity == 1);
            Assert.True(Assert.IsType<SceneLayerItemViewModel>(current.DataContext).IsSelected);
            Assert.False(current.IsHitTestVisible);
        }
        finally
        {
            window.Close();
        }
    }

    private static Border Marker(Button button, string markerClass) =>
        Assert.Single(button.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains(markerClass));
}
