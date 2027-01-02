using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class MissingFontProjectHeadlessTests
{
    [AvaloniaFact]
    public async Task Open_WarnsOncePerMissingFamily_AndPreservesNamesThroughInspectorAndSave()
    {
        var root = Directory.CreateTempSubdirectory("ziwa-missing-font-");
        try
        {
            using var services = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root.FullName), useShowcaseDocument: true);
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var store = services.GetRequiredService<IProjectStore>();
            var assets = services.GetRequiredService<IProjectAssetStore>();
            var label = new TextNode(NodeId.New(), "Label", new RectMm(10, 10, 110, 40), "ABC", "Ziwa Absent Base 1089", 15, 950,
                ColorRgba.Black, StyleRuns: [new(0, 1, "Ziwa Absent Run 1089", FontWeight: 950), new(1, 1, "Cairo")]);
            var duplicate = label with { Id = NodeId.New(), FontFamily = label.FontFamily.ToLowerInvariant() };
            var page = vm.ActivePage with { Nodes = [label, duplicate] };
            var project = vm.Document with { Pages = [page], ActivePageIndex = 0 };
            string path = Path.Combine(root.FullName, "missing.ziwa");
            await store.SaveAsync(path, assets.Capture(project));
            Assert.True(await vm.Projects.OpenAsync(path));
            Assert.False(vm.HasUnsavedChanges);
            Assert.Contains(label.FontFamily, vm.StatusMessage);
            Assert.Contains(label.StyleRuns[0].FontFamily!, vm.StatusMessage);
            var missing = vm.PreflightIssues.Where(i => i.Kind == PreflightIssueKind.MissingFont).ToArray();
            Assert.Equal(2, missing.Length);
            vm.SelectPreflightIssueCommand.Execute(Assert.Single(missing, i => i.FontFamily == label.StyleRuns[0].FontFamily));
            Assert.Equal(label.Id, Assert.Single(vm.Session.SelectedNodeIds));
            Assert.Equal(label.FontFamily, vm.SelectedTextFontFamily);
            Assert.False(vm.HasUnsavedChanges);
            Assert.Equal(0, vm.Session.UndoCount);
            Assert.Contains(vm.AvailableFontWeights, w => w.Weight == 950);
            vm.SelectedTextFontWeightOption = vm.AvailableFontWeights.Single(w => w.Weight == 1000);
            Assert.True(await vm.Projects.SaveAsync());
            var saved = Assert.IsType<TextNode>((await store.LoadAsync(path)).Document.ActivePage.Nodes[0]);
            Assert.Equal(label.FontFamily, saved.FontFamily);
            Assert.Equal(1000, saved.FontWeight);
            Assert.Equal(label.StyleRuns.ToArray(), saved.StyleRuns.ToArray());

            var clean = label with { FontFamily = "Cairo", StyleRuns = [new(0, 1, "Tajawal")] };
            await store.SaveAsync(path, assets.Capture(project with { Pages = [page with { Nodes = [clean] }] }));
            Assert.True(await vm.Projects.OpenAsync(path));
            Assert.DoesNotContain(vm.PreflightIssues, i => i.Kind == PreflightIssueKind.MissingFont);
            Assert.DoesNotContain(label.FontFamily, vm.StatusMessage);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
