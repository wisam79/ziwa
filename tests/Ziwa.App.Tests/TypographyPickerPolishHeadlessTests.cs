using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Converters;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed class TypographyPickerPolishHeadlessTests
{
    [AvaloniaFact]
    public void FontSpecimen_RendersTheBundledFaceAndFollowsTheSelection()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            window.Show();
            Layout(window);

            var text = new TextNode(NodeId.New(), "عنوان", new RectMm(30, 30, 50, 14), "عنوان تجريبي",
                "Cairo", 14, 400, ColorRgba.Black);
            vm.Session.ReplaceDocument(vm.Document with
            {
                Pages = [vm.ActivePage with { Nodes = [text] }],
                ActivePageIndex = 0,
            });
            vm.Session.SetSelection([text.Id]);
            Layout(window);

            var properties = Visible<InspectorPropertiesView>(window);
            SelectPropertiesTab(properties, "TextFontTab");
            Layout(window);
            var specimen = Visible<TextBlock>(properties, "TextFontPreview");
            Assert.Equal("Cairo", specimen.FontFamily.Name);

            var picker = Visible<ComboBox>(properties, "TextFontFamilyComboBox");
            Assert.NotNull(picker.ItemTemplate);
            Assert.Equal("Cairo", picker.SelectedItem);

            vm.SelectedTextFontFamily = "Tajawal";
            Layout(window);

            Assert.Equal("Tajawal", Visible<TextBlock>(properties, "TextFontPreview").FontFamily.Name);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void WeightOptions_PreviewTheirOwnStroke()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();

        Assert.NotEmpty(vm.AvailableFontWeights);
        Assert.All(vm.AvailableFontWeights, option =>
            Assert.Equal((FontWeight)option.Weight, option.PreviewFontWeight));
    }

    [Fact]
    public void Converter_ResolvesBundledArabicFaces()
    {
        Assert.Equal("Cairo", FontFamilyNameConverter.Resolve("Cairo").Name);
        Assert.Equal("Tajawal", FontFamilyNameConverter.Resolve("Tajawal").Name);
        Assert.Equal("IBM Plex Sans Arabic", FontFamilyNameConverter.Resolve("IBM Plex Sans Arabic").Name);
        Assert.NotEqual("Cairo", FontFamilyNameConverter.Resolve("Not A Bundled Face").Name);
        Assert.Same(FontFamily.Default, FontFamilyNameConverter.Resolve(null));
    }
}
