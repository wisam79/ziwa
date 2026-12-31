using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Domain.Validation;

namespace Ziwa.App.Tests;

public sealed class Joint5StickerAndCurvedTextHeadlessTests
{
    [AvaloniaFact]
    public async Task StickerStudioLivePreviewTemplateSwitchCustomPrimaryAndOvalStamp_WorkEndToEnd()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // Open Sticker Studio -> renders live Skia preview bitmap
            await vm.OpenStickerStudioCommand.ExecuteAsync(null);
            Assert.True(vm.IsStickerStudioOpen);
            Assert.NotNull(vm.StickerPreviewBitmap);
            Assert.True(vm.StickerPreviewBitmap!.Width > 0);

            // Switch to new OvalOfficialStamp template and pick a custom brand primary color
            StickerTemplateDefinition ovalTemplate = vm.StickerTemplates.First(t => t.Id == "oval-official-stamp");
            vm.SelectedStickerTemplate = ovalTemplate;
            Assert.Equal("oval-official-stamp", vm.SelectedStickerTemplate.Id);
            Assert.Equal(3, vm.StickerFieldItems.Count);

            vm.StickerCustomPrimaryColor = Colors.DarkGreen;
            Assert.Equal(Colors.DarkGreen.G, vm.CurrentStickerPalette.Primary.G);
            double primaryContrast = OklchPaletteGenerator.ComputeContrastRatio(
                vm.CurrentStickerPalette.TextOnPrimary,
                vm.CurrentStickerPalette.Primary);
            Assert.True(primaryContrast >= 4.5);

            vm.StickerFieldItems[0].Value = "مختبر الدقة للوثائق";
            vm.ApplyStickerStudioCommand.Execute(null);
            Assert.False(vm.IsStickerStudioOpen);

            StickerNode created = Assert.IsType<StickerNode>(vm.ActivePage.Nodes.Last(n => n is StickerNode));
            Assert.Equal("oval-official-stamp", created.TemplateId);
            Assert.Equal("مختبر الدقة للوثائق", created.Fields["org"]);
            Assert.Equal("ختم رسمي بيضاوي", vm.SelectedStickerTemplateTitle);

            // Re-editing an existing sticker allows switching its template cleanly (bug fix)
            vm.EditSelectedStickerCommand.Execute(null);
            Assert.True(vm.IsStickerStudioOpen);
            vm.SelectedStickerTemplate = ParametricStickerCatalog.WarrantyBadge;
            Assert.Contains(vm.StickerFieldItems, f => f.Key == "warranty" || f.Key == "years");
            vm.ApplyStickerStudioCommand.Execute(null);

            StickerNode switched = Assert.IsType<StickerNode>(vm.ActivePage.Nodes.First(n => n.Id == created.Id));
            Assert.Equal("warranty-badge", switched.TemplateId);
            Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TextEffectEdits_PreserveOtherFieldsAndUndoByPropertyAndNode()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        ZiwaDocument seed = sp.GetRequiredService<DocumentSession>().CommittedDocument;
        var outline = new StrokeSpec(new ColorRgba(50, 60, 70, 80), 0.345);
        var effects = new TextEffectSpec(outline, new ColorRgba(12, 23, 34, 100), 4.7, 8.6,
            new ShadowSpec(new ColorRgba(42, 71, 94, 120), -1.25, 2.75, 3.25));
        var first = seed.ActivePage.Nodes.OfType<TextNode>().First() with { Id = NodeId.New(), Curve = null, Effects = effects };
        var second = first with { Id = NodeId.New() };
        var locked = first with { Id = NodeId.New(), IsLocked = true };
        var page = seed.ActivePage with { Nodes = [first, second, locked] };
        // A generous interval exercises the keys, not the machine's wall-clock speed.
        var session = new DocumentSession(seed with { Pages = seed.Pages.SetItem(seed.ActivePageIndex, page) }, TimeSpan.FromMinutes(5));
        var vm = ActivatorUtilities.CreateInstance<MainWindowViewModel>(sp, session);
        TextEffectSpec EffectsOf(NodeId id) => vm.ActivePage.Nodes.OfType<TextNode>().Single(t => t.Id == id).EffectiveEffects;

        session.SetSelection([first.Id]);
        vm.SelectedTextOutlineWidthMm = 0.7;
        vm.SelectedTextOutlineWidthMm = 0.8;
        Assert.Equal(1, session.UndoCount);
        var wider = effects with { Outline = outline with { WidthMm = 0.8 } };
        Assert.Equal(wider, EffectsOf(first.Id));

        session.SetSelection([second.Id]);
        vm.SelectedTextOutlineWidthMm = 1.2;
        Assert.Equal(2, session.UndoCount);
        Assert.True(session.Undo());
        Assert.Equal(effects, EffectsOf(second.Id));
        Assert.Equal(wider, EffectsOf(first.Id));
        Assert.True(session.Undo());
        Assert.Equal(effects, EffectsOf(first.Id));
        Assert.True(session.Redo());

        session.SetSelection([first.Id]);
        vm.SelectedTextOutlineColor = Colors.Orchid;
        Assert.Equal(2, session.UndoCount);
        Assert.Equal(wider with { Outline = outline with { WidthMm = 0.8, Color = new ColorRgba(218, 112, 214) } }, EffectsOf(first.Id));
        vm.SelectedTextHasOutline = false;
        Assert.Equal(effects with { Outline = null }, EffectsOf(first.Id));
        vm.SelectedTextPillColor = Colors.Teal;
        Assert.Equal(effects with { Outline = null, PillBackgroundColor = new ColorRgba(0, 128, 128) }, EffectsOf(first.Id));
        vm.SelectedTextHasShadow = false;
        Assert.Null(EffectsOf(first.Id).Shadow);
        Assert.True(session.Undo());
        Assert.Equal(effects.Shadow, EffectsOf(first.Id).Shadow);

        session.SetSelection([locked.Id]);
        int before = session.UndoCount;
        vm.SelectedTextHasShadow = false;
        vm.SelectedTextDirectionOption = vm.AvailableTextDirections.Single(o => o.Mode == TextDirectionMode.Ltr);
        Assert.False(session.ApplyCommand("locked style", doc => FreeformSceneOperations.UpdateTextNodeStyle(doc, locked.Id,
            direction: TextDirectionMode.Ltr, lineHeight: 2.2, wrapToFrame: true)));
        Assert.False(session.ApplyCommand("locked effect", doc => FreeformSceneOperations.UpdateTextNodeEffects(doc, locked.Id, _ => TextEffectSpec.None)));
        Assert.Equal(locked, vm.ActivePage.Nodes.Single(t => t.Id == locked.Id));
        Assert.Equal(before, session.UndoCount);
    }

    [AvaloniaFact]
    public async Task CurvedTextControlsTypographyPresetsBoldSpacingAndEffects_WorkWithUndo()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // Insert Capsule Badge & Watermark presets via commands
            await vm.AddCapsuleBadgeCommand.ExecuteAsync(null);
            TextNode capsule = Assert.IsType<TextNode>(vm.ActivePage.Nodes.Last(n => n is TextNode));
            Assert.NotNull(capsule.EffectiveEffects.PillBackgroundColor);

            await vm.AddWatermarkTextCommand.ExecuteAsync(null);
            TextNode watermark = Assert.IsType<TextNode>(vm.ActivePage.Nodes.Last(n => n is TextNode));
            Assert.True(watermark.Opacity < 0.5);

            // Select heading and convert to ArcUp curve + Bend + Bold + LetterSpacing + Outline/Pill/Shadow
            await vm.AddHeadingTextCommand.ExecuteAsync(null);
            TextNode heading = Assert.IsType<TextNode>(vm.ActivePage.Nodes.Last(n => n is TextNode));
            vm.Session.SetSelection([heading.Id]);

            vm.SelectedTextCurveOption = vm.AvailableTextCurveOptions.First(o => o.Kind == TextCurveKind.ArcUp);
            vm.SelectedTextCurveBend = 0.85;
            vm.SelectedTextBold = true;
            vm.SelectedTextLetterSpacingEm = 0.12;
            vm.SelectedTextHasOutline = true;
            vm.SelectedTextOutlineWidthMm = 0.6;
            vm.SelectedTextOutlineColor = Colors.Yellow;
            vm.SelectedTextHasShadow = true;

            TextNode styled = Assert.IsType<TextNode>(vm.ActivePage.Nodes.First(n => n.Id == heading.Id));
            Assert.NotNull(styled.Curve);
            Assert.Equal(TextCurveKind.ArcUp, styled.Curve!.Kind);
            Assert.Equal(0.85, styled.Curve.BendFactor, 2);
            Assert.Equal(700, styled.FontWeight);
            Assert.Equal(0.12, styled.LetterSpacingEm, 2);
            Assert.NotNull(styled.EffectiveEffects.Outline);
            Assert.Equal(0.6, styled.EffectiveEffects.Outline!.WidthMm, 2);
            Assert.Equal(new ColorRgba(255, 255, 0), styled.EffectiveEffects.Outline.Color);
            Assert.NotNull(styled.EffectiveEffects.Shadow);
            Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);

            // Flatten curve back to None
            vm.SelectedTextCurveOption = vm.AvailableTextCurveOptions.First(o => o.Kind == TextCurveKind.None);
            TextNode flattened = Assert.IsType<TextNode>(vm.ActivePage.Nodes.First(n => n.Id == heading.Id));
            Assert.Null(flattened.Curve);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task StickerStudioUpgradedWorkflow_CategoriesHarmonyPresetsBrandKitFontSizeAndSheetFill_WorkEndToEnd()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            await vm.OpenStickerStudioCommand.ExecuteAsync(null);
            Assert.True(vm.IsStickerStudioOpen);
            Assert.Equal(15, vm.StickerTemplates.Count);

            // Filter by category "أختام" then "منتجات" then back to "الكل"
            StickerCategoryItemViewModel stampsCategory = vm.StickerCategoryItems.First(c => c.NameAr == "أختام");
            vm.SelectStickerCategoryCommand.Execute(stampsCategory);
            Assert.All(vm.FilteredStickerTemplates, t => Assert.Equal("أختام", t.CategoryAr));
            Assert.Contains(vm.FilteredStickerTemplates, t => t.Id == "scalloped-notary-seal");

            StickerCategoryItemViewModel productsCategory = vm.StickerCategoryItems.First(c => c.NameAr == "منتجات");
            vm.SelectStickerCategoryCommand.Execute(productsCategory);
            Assert.Equal(2, vm.FilteredStickerTemplates.Count);
            Assert.Contains(vm.FilteredStickerTemplates, t => t.Id == "product-label");
            Assert.Contains(vm.FilteredStickerTemplates, t => t.Id == "barcode-price-tag");
            Assert.Equal("product-label", vm.SelectedStickerTemplate.Id);

            // Switch to DarkLuxury harmony and apply a curated preset, then invert
            vm.SelectedStickerHarmonyOption = vm.AvailableStickerHarmonyOptions.First(o => o.Mode == StickerHarmonyMode.DarkLuxury);
            StickerPresetSwatchViewModel goldPreset = vm.CuratedStickerPalettePresets.First(p => p.Preset.Id == "royal-gold");
            vm.ApplyStickerPalettePresetCommand.Execute(goldPreset);
            Assert.Equal(goldPreset.Preset.Palette.Primary, vm.CurrentStickerPalette.Primary);

            StickerPalette beforeInvert = vm.CurrentStickerPalette;
            vm.InvertStickerPaletteCommand.Execute(null);
            Assert.Equal(beforeInvert.SurfaceBackground, vm.CurrentStickerPalette.Primary);
            Assert.True(OklchPaletteGenerator.ComputeContrastRatio(vm.CurrentStickerPalette.TextOnPrimary, vm.CurrentStickerPalette.Primary) >= 4.5);

            // Apply Brand Kit in 1 click
            vm.ApplyBrandKitToStickerStudioCommand.Execute(null);
            Assert.Contains("زِيوا", vm.StickerFieldItems.First(f => f.Key == "brand").Value);

            // Select Tajawal font and resize with locked aspect ratio
            vm.SelectedStickerFontFamily = "Tajawal";
            double initialRatio = vm.StickerWidthMm / vm.StickerHeightMm;
            vm.StickerWidthMm = 64.0;
            Assert.Equal(64.0 / initialRatio, vm.StickerHeightMm, precision: 1);

            // Fill active page with tiled stickers in 1 Undo step
            int expectedCount = vm.StickerSheetTileCount;
            Assert.True(expectedCount >= 4);
            vm.FillPageWithStudioStickerCommand.Execute(null);
            Assert.False(vm.IsStickerStudioOpen);
            Assert.Equal(expectedCount, vm.ActivePage.Nodes.OfType<StickerNode>().Count());
            Assert.All(vm.ActivePage.Nodes.OfType<StickerNode>(), s => Assert.Equal("Tajawal", s.FontFamily));

            vm.UndoCommand.Execute(null);
            Assert.Empty(vm.ActivePage.Nodes.OfType<StickerNode>());
            Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SmartQrAndBarcodeStickers_CategoryFilterBadgesAndSerialSheetFill_WorkEndToEnd()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: false);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            await vm.OpenStickerStudioCommand.ExecuteAsync(null);
            Assert.True(vm.IsStickerStudioOpen);
            Assert.False(vm.HasSelectedStickerCode);

            // Filter by "رموز وQR" category
            StickerCategoryItemViewModel qrCategory = vm.StickerCategoryItems.First(c => c.NameAr == "رموز وQR");
            vm.SelectStickerCategoryCommand.Execute(qrCategory);
            Assert.Contains(vm.FilteredStickerTemplates, t => t.Id == "wifi-qr-card");
            Assert.Contains(vm.FilteredStickerTemplates, t => t.Id == "whatsapp-qr-sticker");
            Assert.Contains(vm.FilteredStickerTemplates, t => t.Id == "shipping-qr-label");
            Assert.True(vm.HasSelectedStickerCode);
            Assert.NotNull(vm.StickerPreviewBitmap);

            // Switch to barcode price tag and fill sheet with sequential valid EAN-13 SKUs
            vm.SelectedStickerTemplate = ParametricStickerCatalog.BarcodePriceTag;
            Assert.Equal("EAN-13 / Code-128", vm.StickerCodeBadgeText);
            Assert.True(vm.SelectedStickerHasSerialField);

            vm.ToggleStickerSerialNumberingCommand.Execute(null);
            Assert.True(vm.IsStickerSerialNumberingEnabled);
            Assert.Contains("تسلسلي", vm.StickerSheetFillToolTip);

            int expectedCount = vm.StickerSheetTileCount;
            Assert.True(expectedCount >= 2);
            vm.FillPageWithStudioStickerCommand.Execute(null);

            List<StickerNode> created = vm.ActivePage.Nodes.OfType<StickerNode>().ToList();
            Assert.Equal(expectedCount, created.Count);
            List<string> skus = created.Select(s => s.Fields["sku"]).ToList();
            Assert.Equal(skus.Count, skus.Distinct(StringComparer.Ordinal).Count());
            Assert.All(skus, sku => Assert.True(StickerCodeMath.IsValidEan13(sku), $"Invalid EAN-13: {sku}"));
            Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);
        }
        finally
        {
            window.Close();
        }
    }
}
