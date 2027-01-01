using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class SmartPrintOptionsHeadlessTests
{
    [AvaloniaFact]
    public async Task BulkAndRecipeLoad_PublishOneCompleteBatch_AndRespectExcludedPinnedAndLockedRows()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(services, lockLast: true);
        ZiwaDocument before = vm.Document;
        await OpenAsync(vm);
        SmartPrintRow[] rows = vm.SmartPrintRows.ToArray();
        rows[2].Included = false;
        rows[3].Pinned = true;
        Assert.True(rows[4].Source.IsLocked);
        await WaitForPlanAsync(vm);
        Assert.Equal(new[] { (35d, 45d), (40d, 60d), (100d, 150d) }, vm.SmartBulkPresets.Select(p => (p.WidthMm, p.HeightMm)));
        vm.SelectedSmartBulkPreset = vm.SmartBulkPresets[1];
        vm.SmartBulkCopies = 2;
        Assert.False(vm.IsSmartPlanning);

        var starts = new List<(double Width, double Height, double Copies, double Gap)>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsSmartPlanning) && vm.IsSmartPlanning)
            {
                starts.Add((rows[1].WidthMm, rows[1].HeightMm, rows[1].Copies, vm.SmartGapMm));
            }
        };
        vm.SmartBulkApplyCommand.Execute(null);
        await WaitForPlanAsync(vm);
        Assert.Equal((40d, 60d, 2d, vm.SmartGapMm), Assert.Single(starts));
        Assert.All(rows.Take(2), r => Assert.Equal((40d, 60d, 2d), Order(r)));
        Assert.All(rows.Skip(2), r => Assert.Equal((25d, 35d, 1d), Order(r)));

        vm.SmartMarginMm = 7;
        vm.SmartGapMm = 3;
        vm.SmartAllowRotation = false;
        vm.SmartTrimMarks = true;
        vm.SmartBulkWidthMm = 36.5;
        vm.SmartBulkHeightMm = 47;
        vm.SmartBulkCopies = 3;
        Assert.Null(vm.SelectedSmartBulkPreset);
        vm.SmartRecipeName = "صور خاصة";
        vm.SaveSmartRecipeCommand.Execute(null);
        vm.SmartMarginMm = 5;
        vm.SmartGapMm = 1;
        vm.SmartAllowRotation = true;
        vm.SmartTrimMarks = false;
        vm.SelectedSmartBulkPreset = vm.SmartBulkPresets[0];
        vm.SmartBulkCopies = 1;
        await WaitForPlanAsync(vm);
        starts.Clear();
        vm.SelectedSmartRecipe = Assert.Single(vm.SmartRecipes);
        Assert.False(vm.IsSmartPlanning);
        vm.LoadSmartRecipeCommand.Execute(null);
        await WaitForPlanAsync(vm);
        Assert.Equal((36.5, 47d, 3d, 3d), Assert.Single(starts));
        Assert.Equal((7d, 3d, false, true), (vm.SmartMarginMm, vm.SmartGapMm, vm.SmartAllowRotation, vm.SmartTrimMarks));
        Assert.Equal((36.5, 47d, 3d), (vm.SmartBulkWidthMm, vm.SmartBulkHeightMm, vm.SmartBulkCopies));
        Assert.All(rows.Take(2), r => Assert.Equal((36.5, 47d, 3d), Order(r)));
        Assert.All(rows.Skip(2), r => Assert.Equal((25d, 35d, 1d), Order(r)));
        Assert.False(rows[2].Included);
        Assert.True(rows[3].Pinned && rows[4].Pinned);
        Assert.Same(before, vm.Document);
        Assert.Equal(0, vm.Session.UndoCount);
    }

    [AvaloniaFact]
    public async Task InvalidBulkOrExcessiveRecipeTotal_LeavesAllDraftValuesAndPlanUntouched()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var tooMany = new SmartPrintRecipe("دفعة", new SmartPrintSettings(8, 4, false, true), 35, 45, 64);
        services.GetRequiredService<IUserPreferencesService>().Update(p => p with { SmartRecipes = [tooMany] });
        using MainWindowViewModel vm = CreateStudio(services, lockLast: true);
        await OpenAsync(vm);
        SmartPrintLayout? layout = vm.SelectedSmartLayout;
        var settings = (vm.SmartMarginMm, vm.SmartGapMm, vm.SmartAllowRotation, vm.SmartTrimMarks);
        vm.SmartRecipeName = "غير صالح";
        foreach ((double width, double copies) in new[] { (double.NaN, 1d), (double.PositiveInfinity, 2d), (0d, 1d), (35d, 1.5), (35d, 0d) })
        {
            vm.SmartBulkWidthMm = width;
            vm.SmartBulkCopies = copies;
            vm.SmartBulkApplyCommand.Execute(null);
            Assert.False(string.IsNullOrWhiteSpace(vm.SmartOptionsMessage));
            vm.SaveSmartRecipeCommand.Execute(null);
            Assert.Equal(tooMany, Assert.Single(vm.SmartRecipes));
        }
        vm.SelectedSmartBulkPreset = vm.SmartBulkPresets[1];
        vm.SmartBulkCopies = 2;
        vm.SelectedSmartRecipe = tooMany;
        vm.LoadSmartRecipeCommand.Execute(null); // 4 × 64 editable copies plus the locked image.
        Assert.Equal(settings, (vm.SmartMarginMm, vm.SmartGapMm, vm.SmartAllowRotation, vm.SmartTrimMarks));
        Assert.Equal((40d, 60d, 2d), (vm.SmartBulkWidthMm, vm.SmartBulkHeightMm, vm.SmartBulkCopies));
        Assert.All(vm.SmartPrintRows, r => Assert.Equal((25d, 35d, 1d), Order(r)));
        Assert.False(vm.IsSmartPlanning);
        Assert.Same(layout, vm.SelectedSmartLayout);
    }

    [AvaloniaFact]
    public async Task RecipeCrud_RoundTripsOnlyExplicitChanges_AndCancelDiscardsDraftAndPricing()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory();
        try
        {
            var storage = new ProjectStorageOptions(root.FullName);
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(storage, useShowcaseDocument: true);
            using MainWindowViewModel vm = CreateStudio(services);
            ZiwaDocument before = vm.Document;
            await OpenAsync(vm);
            vm.SmartRecipeName = "  Studio  ";
            vm.SmartMarginMm = 8;
            vm.SmartGapMm = 3;
            vm.SmartAllowRotation = false;
            vm.SmartTrimMarks = true;
            vm.SelectedSmartBulkPreset = vm.SmartBulkPresets[1];
            vm.SmartBulkCopies = 4;
            vm.SmartCostEnabled = true;
            vm.SmartPaperCost = 5.25;
            vm.SaveSmartRecipeCommand.Execute(null);
            var saved = new SmartPrintRecipe("Studio", new SmartPrintSettings(8, 3, false, true), 40, 60, 4);
            Assert.Equal(saved, Assert.Single(vm.SmartRecipes));
            vm.CloseSmartPrintCommand.Execute(null);
            var disk = new JsonUserPreferencesService(storage);
            Assert.Equal(saved, Assert.Single(disk.Current.SmartRecipes));
            Assert.Null(disk.Current.SmartPricing);
            Assert.Null(disk.Current.SmartPrint);
            Assert.DoesNotContain("PrivatePhoto.png", File.ReadAllText(disk.FilePath));
            Assert.Same(before, vm.Document);
            Assert.Equal(0, vm.Session.UndoCount);

            await OpenAsync(vm);
            Assert.False(vm.SmartCostEnabled);
            Assert.Equal(0, vm.SmartPaperCost);
            Assert.Equal(1, vm.SmartBulkCopies);
            Assert.Null(vm.SelectedSmartRecipe);
            Assert.Empty(vm.SmartRecipeName);
            vm.SmartRecipeName = "studio";
            vm.SaveSmartRecipeCommand.Execute(null);
            vm.DeleteSmartRecipeCommand.Execute(null);
            Assert.Equal(saved, Assert.Single(vm.SmartRecipes));
            vm.SelectedSmartRecipe = vm.SmartRecipes[0];
            vm.SmartBulkCopies = 2;
            vm.SaveSmartRecipeCommand.Execute(null);
            var updated = Assert.Single(new JsonUserPreferencesService(storage).Current.SmartRecipes);
            Assert.Equal(2, updated.Copies);
            Assert.Equal("Studio", updated.Name);
            vm.SelectedSmartRecipe = Assert.Single(vm.SmartRecipes);
            vm.DeleteSmartRecipeCommand.Execute(null);
            Assert.Empty(vm.SmartRecipes);
            Assert.Empty(new JsonUserPreferencesService(storage).Current.SmartRecipes);
            Assert.Same(before, vm.Document);
            Assert.Equal(0, vm.Session.UndoCount);
        }
        finally { root.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task Cost_UsesSelectedSheetCountAndDecimalRates_WithoutReplanning_AndPersistsOnlyOnCommit()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var preferences = services.GetRequiredService<IUserPreferencesService>();
        using MainWindowViewModel vm = CreateStudio(services);
        await OpenAsync(vm);
        Assert.Empty(vm.SmartCostText);
        vm.SmartCostEnabled = true;
        vm.SmartCostUnit = "د.ع";
        vm.SmartPaperCost = 0.1;
        vm.SmartPrintCost = 0.2;
        Assert.False(vm.IsSmartPlanning);
        var costChanges = new List<string>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.SmartCostText)) { costChanges.Add(vm.SmartCostText); }
        };
        vm.SelectedSmartBulkPreset = vm.SmartBulkPresets[2];
        vm.SmartBulkCopies = 2;
        vm.SmartBulkApplyCommand.Execute(null);
        Assert.Empty(vm.SmartCostText);
        await WaitForPlanAsync(vm);
        var layout = Assert.IsType<SmartPrintLayout>(vm.SelectedSmartLayout);
        Assert.True(layout.Sheets.Length > 1);
        Assert.Contains($"{layout.Sheets.Length * 0.30m:0.00} د.ع", vm.SmartCostText);
        Assert.Contains(string.Empty, costChanges);
        Assert.Contains(vm.SmartCostText, costChanges);
        var preview = vm.SmartPreviewBitmap;
        foreach (double badCost in new[] { -1, double.NaN, double.PositiveInfinity, double.MaxValue })
        {
            vm.SmartPrintCost = badCost;
            Assert.DoesNotContain("د.ع", vm.SmartCostText);
            Assert.False(string.IsNullOrWhiteSpace(vm.SmartCostText));
        }
        vm.SmartPaperCost = 2.15;
        vm.SmartPrintCost = 1.25;
        vm.SmartCostUnit = "invalid/unit";
        Assert.DoesNotContain("invalid/unit", vm.SmartCostText);
        vm.SmartCostUnit = " USD ";
        Assert.Contains($"{layout.Sheets.Length * 3.40m:0.00} USD", vm.SmartCostText);
        Assert.False(vm.IsSmartPlanning);
        Assert.Same(layout, vm.SelectedSmartLayout);
        Assert.Same(preview, vm.SmartPreviewBitmap);
        Assert.Null(preferences.Current.SmartPricing);
        vm.ApplySmartPrintCommand.Execute(null);
        Assert.Equal(new SmartPrintPricing(true, 2.15, 1.25, "USD"), preferences.Current.SmartPricing);
        Assert.Equal(1, vm.Session.UndoCount);
    }

    [Fact]
    public void Preferences_DropInvalidAndDuplicateRecipes_AndBoundTheStoredCollection()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory();
        try
        {
            var storage = new ProjectStorageOptions(root.FullName);
            var preferences = new JsonUserPreferencesService(storage);
            var valid = new SmartPrintRecipe("Sample", new SmartPrintSettings(), 35, 45, 1);
            preferences.Update(p => p with
            {
                SmartRecipes =
                [
                    valid, valid with { Name = " sample " }, valid with { Name = "C:\\Private\\Photo" },
                    valid with { Name = "Invalid\nLabel" }, valid with { Name = new string('a', 100) },
                    valid with { Name = "Invalid", Copies = 1.5 }, valid with { Name = "NaN", HeightMm = double.NaN },
                    valid with { Name = "Gap", Settings = new SmartPrintSettings(GapMm: -1) },
                    .. Enumerable.Range(1, 40).Select(i => valid with { Name = $"Item {i}" }),
                ],
                SmartPricing = new SmartPrintPricing(true, double.PositiveInfinity, 0, "USD"),
            });
            UserPreferences loaded = new JsonUserPreferencesService(storage).Current;
            Assert.Null(loaded.SmartPricing);
            Assert.Equal(32, loaded.SmartRecipes.Count);
            Assert.Equal(valid, loaded.SmartRecipes[0]);
            Assert.Equal("Item 1", loaded.SmartRecipes[1].Name);
            Assert.Equal("Item 31", loaded.SmartRecipes[^1].Name);
        }
        finally { root.Delete(recursive: true); }
    }

    private static MainWindowViewModel CreateStudio(ServiceProvider services, bool lockLast = false)
    {
        var session = services.GetRequiredService<DocumentSession>();
        ZiwaDocument doc = session.CommittedDocument;
        ImageNode source = Assert.Single(doc.ActivePage.Nodes.OfType<ImageNode>());
        ImageNode Photo(int i) => source with
        {
            Id = NodeId.New(),
            Name = "PrivatePhoto.png",
            Border = null,
            Shadow = null,
            RotationDeg = 0,
            BoundsMm = new RectMm(15 + i * 35, 20, 25, 35),
            IsLocked = lockLast && i == 4,
        };
        var page = new PageModel(PageId.New(), "A4", 210, 297, 0, 0, new SolidBackground(ColorRgba.White),
            [Photo(0), Photo(1), Photo(2), Photo(3), Photo(4)]);
        session.ReplaceDocument(doc with { Pages = [page], ActivePageIndex = 0 });
        var printer = new VirtualPrintSpoolerCore(services.GetRequiredService<IPrintPageRasterizer>());
        return ActivatorUtilities.CreateInstance<MainWindowViewModel>(services, printer);
    }

    private static (double Width, double Height, double Copies) Order(SmartPrintRow row) => (row.WidthMm, row.HeightMm, row.Copies);

    private static async Task OpenAsync(MainWindowViewModel vm)
    {
        await vm.OpenSmartPrintCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
    }

    private static async Task WaitForPlanAsync(MainWindowViewModel vm)
    {
        var timer = Stopwatch.StartNew();
        while (vm.IsSmartPlanning)
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), "Smart print planning did not settle.");
            await Task.Delay(15);
        }
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
    }
}
