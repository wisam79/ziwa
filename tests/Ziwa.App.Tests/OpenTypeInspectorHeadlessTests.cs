using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.App.Views.Inspector.Sections;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed class OpenTypeInspectorHeadlessTests
{
    [AvaloniaFact]
    public void TogglesFollowTheFaceAndUndoAndPreservePreferencesOnRichText()
    {
        using var services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var plain = new TextNode(NodeId.New(), "Title", new RectMm(10, 10, 80, 25),
            "نص abc", "IBM Plex Sans Arabic", 18, 400, ColorRgba.Black);
        var curved = plain with { Id = NodeId.New(), Curve = new TextCurveSpec(TextCurveKind.ArcUp), FontFamily = "Cairo" };
        var rich = plain with
        {
            Id = NodeId.New(),
            StyleRuns = [new TextStyleRun(0, 2, FontWeight: 700)],
            OpenTypeFeatures = new OpenTypeFeatures(StylisticSets: 1),
        };
        var seed = services.GetRequiredService<DocumentSession>().CommittedDocument;
        var page = seed.ActivePage with { Nodes = [plain, curved, rich] };
        var session = new DocumentSession(seed with { Pages = seed.Pages.SetItem(seed.ActivePageIndex, page) });
        var vm = ActivatorUtilities.CreateInstance<MainWindowViewModel>(services, session);
        session.SetSelection([plain.Id]);
        var window = new Window { Width = 244, Height = 440, DataContext = vm, Content = new InspectorTextOpenTypeSectionView() };
        TextNode Current() => (TextNode)session.CommittedDocument.ActivePage.Nodes.Single(n => n.Id == session.SelectedNodeIds.Single());
        ToggleButton Button(string tag) => Assert.Single(window.GetVisualDescendants().OfType<ToggleButton>(),
            b => b.DataContext is OpenTypeFeatureOption option && option.Tag == tag);
        try
        {
            window.Show();
            Layout(window);
            Visible<Expander>(window, "TextOpenTypeExpander").IsExpanded = true;
            Layout(window);
            Assert.True(Button("calt").IsChecked);
            Assert.False(Button("dlig").IsChecked);
            Assert.Equal(0, session.UndoCount);
            var stylistic = Button("ss01");
            Click(window, stylistic);
            Click(window, Button("calt"));
            Assert.Equal(new OpenTypeFeatures(DisableContextualAlternates: true, StylisticSets: 1), Current().OpenTypeFeatures);
            Assert.True(session.Undo());
            Assert.True(Button("calt").IsChecked);
            Assert.True(stylistic.IsChecked);
            Assert.True(session.Redo());
            Assert.False(Button("calt").IsChecked);

            vm.SelectedTextFontFamily = "Cairo";
            Layout(window);
            Assert.Equal("dlig", Assert.Single(vm.SelectedOpenTypeOptions).Tag);
            Assert.Equal(1, Current().OpenTypeFeatures.StylisticSets);
            Assert.True(session.Undo());
            Layout(window);
            Assert.True(Button("ss01").IsChecked);

            session.SetSelection([curved.Id]);
            Layout(window);
            Click(window, Button("dlig"));
            Assert.True(Current().OpenTypeFeatures.DiscretionaryLigatures);
            session.SetSelection([rich.Id]);
            Layout(window);
            Assert.False(Button("ss01").IsEffectivelyEnabled);
            Assert.True(Button("ss01").IsChecked);
            var option = Assert.Single(vm.SelectedOpenTypeOptions, o => o.Tag == "ss01");
            option.IsChecked = false;
            Assert.Equal(rich, Current());
            vm.ClearRichTextStyleRunsCommand.Execute(null);
            Layout(window);
            Assert.True(Button("ss01").IsEffectivelyEnabled);
            Assert.True(Button("ss01").IsChecked);
            Assert.Equal(rich.OpenTypeFeatures, Current().EffectiveOpenTypeFeatures);
        }
        finally
        {
            window.Close();
        }
    }
}
