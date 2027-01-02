using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views.Inspector.Sections;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed class TextEffectsInspectorHeadlessTests
{
    [AvaloniaFact]
    public void EffectsFields_EditIndependentlyAndFollowSelectionUndoAndRedo()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var shadow = new ShadowSpec(new ColorRgba(11, 22, 33, 99), -0.75, 1.25, 2.4);
        var effects = new TextEffectSpec(new StrokeSpec(ColorRgba.White, 0.345), ColorRgba.Black, 1.75, 4.25, shadow);
        var first = Text(effects);
        var second = Text(effects with
        {
            PillPaddingMm = 6,
            PillCornerRadiusMm = 7,
            Shadow = new ShadowSpec(new ColorRgba(80, 90, 100, 110), 1, 2, 3),
        });
        var vm = CreateViewModel(services, first, second);
        var window = CreateWindow(vm);
        try
        {
            window.Show();
            Layout(window);
            Assert.Equal(FlowDirection.RightToLeft, Visible<InspectorTextEffectsSectionView>(window).FlowDirection);
            var padding = Visible<StudioNumberField>(window, "TextPillPaddingField");
            var radius = Visible<StudioNumberField>(window, "TextPillCornerRadiusField");
            var offsetX = Visible<StudioNumberField>(window, "TextShadowOffsetXField");
            var offsetY = Visible<StudioNumberField>(window, "TextShadowOffsetYField");
            var blur = Visible<StudioNumberField>(window, "TextShadowBlurRadiusField");
            var color = Visible<ColorPicker>(window, "TextShadowColorPicker");
            Assert.True(color.IsAlphaEnabled && color.IsAlphaVisible);
            Assert.False(BoundsIn(padding, window).Intersects(BoundsIn(radius, window)));
            Assert.False(BoundsIn(offsetX, window).Intersects(BoundsIn(offsetY, window)));
            Assert.Equal(1.75, padding.Value);
            Assert.Equal(4.25, radius.Value);
            Assert.Equal(-0.75, offsetX.Value);
            Assert.Equal(1.25, offsetY.Value);
            Assert.Equal(2.4, blur.Value);
            Assert.Equal(Color.FromArgb(99, 11, 22, 33), color.Color);
            Assert.Equal(0, vm.Session.UndoCount);

            padding.SetCurrentValue(StudioNumberField.ValueProperty, 3.5);
            padding.SetCurrentValue(StudioNumberField.ValueProperty, 4.5);
            Assert.Equal(1, vm.Session.UndoCount);
            Assert.Equal(effects with { PillPaddingMm = 4.5 }, Current(vm, first).EffectiveEffects);
            radius.SetCurrentValue(StudioNumberField.ValueProperty, 0.0);
            color.SetCurrentValue(ColorPicker.ColorProperty, Color.FromArgb(60, 10, 90, 120));
            offsetX.SetCurrentValue(StudioNumberField.ValueProperty, -2.5);
            offsetY.SetCurrentValue(StudioNumberField.ValueProperty, -3.75);
            blur.SetCurrentValue(StudioNumberField.ValueProperty, 0.0);
            var changed = effects with
            {
                PillPaddingMm = 4.5,
                PillCornerRadiusMm = 0,
                Shadow = new ShadowSpec(new ColorRgba(10, 90, 120, 60), -2.5, -3.75, 0),
            };
            Assert.Equal(changed, Current(vm, first).EffectiveEffects);
            Assert.Equal(6, vm.Session.UndoCount);
            Assert.True(vm.Session.Undo());
            Assert.Equal(shadow.BlurRadiusMm, blur.Value);
            Assert.Equal(-3.75, offsetY.Value);
            Assert.True(vm.Session.Redo());
            Assert.Equal(0, blur.Value);

            // Both nodes have the same enabled flags: a checkbox change cannot drive this refresh.
            vm.Session.SetSelection([second.Id]);
            Layout(window);
            Assert.Equal(6, padding.Value);
            Assert.Equal(7, radius.Value);
            Assert.Equal(1, offsetX.Value);
            Assert.Equal(2, offsetY.Value);
            Assert.Equal(3, blur.Value);
            Assert.Equal(Color.FromArgb(110, 80, 90, 100), color.Color);
            blur.SetCurrentValue(StudioNumberField.ValueProperty, 5.0);
            Assert.Equal(7, vm.Session.UndoCount);
            Assert.True(vm.Session.Undo());
            Assert.Equal(second, Current(vm, second));
            Assert.Equal(changed, Current(vm, first).EffectiveEffects);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Details_RequireAnEnabledEffectAndOneEditableTextNode()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var plain = Text(null);
        var locked = Text(new TextEffectSpec(PillBackgroundColor: ColorRgba.White,
            Shadow: new ShadowSpec(ColorRgba.Black, 1, 2, 3))) with
        { IsLocked = true };
        var other = Text(null);
        var vm = CreateViewModel(services, plain, locked, other);
        var window = CreateWindow(vm);
        try
        {
            window.Show();
            Layout(window);
            var pill = Visible<CheckBox>(window, "TextPillCheckBox");
            var shadow = Visible<CheckBox>(window, "TextShadowCheckBox");
            Control[] details =
            [
                Visible<StudioNumberField>(window, "TextPillPaddingField"),
                Visible<StudioNumberField>(window, "TextPillCornerRadiusField"),
                Visible<ColorPicker>(window, "TextShadowColorPicker"),
                Visible<StudioNumberField>(window, "TextShadowOffsetXField"),
                Visible<StudioNumberField>(window, "TextShadowOffsetYField"),
                Visible<StudioNumberField>(window, "TextShadowBlurRadiusField"),
            ];
            Assert.All(details, field => Assert.False(field.IsEffectivelyEnabled));
            vm.SelectedTextPillPaddingMm = 9;
            vm.SelectedTextShadowOffsetXMm = 1;
            vm.SelectedTextShadowColor = Colors.Orange;
            Assert.Equal(0, vm.Session.UndoCount);
            Assert.Null(Current(vm, plain).Effects);

            pill.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            shadow.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            Layout(window);
            Assert.All(details, field => Assert.True(field.IsEffectivelyEnabled));
            var enabled = Current(vm, plain).EffectiveEffects;
            Assert.NotNull(enabled.Shadow);
            Assert.Equal(enabled.Shadow.BlurRadiusMm, vm.SelectedTextShadowBlurRadiusMm);
            Assert.NotNull(enabled.PillBackgroundColor);
            vm.SelectedTextPillPaddingMm = -1;
            vm.SelectedTextPillCornerRadiusMm = double.NaN;
            vm.SelectedTextShadowOffsetXMm = double.PositiveInfinity;
            vm.SelectedTextShadowOffsetYMm = double.NaN;
            vm.SelectedTextShadowBlurRadiusMm = -1;
            Assert.Equal(enabled, Current(vm, plain).EffectiveEffects);

            vm.Session.SetSelection([plain.Id, other.Id]);
            Layout(window);
            Assert.False(pill.IsEffectivelyEnabled);
            Assert.False(shadow.IsEffectivelyEnabled);
            vm.SelectedTextShadowOffsetXMm = 7;
            Assert.Equal(enabled, Current(vm, plain).EffectiveEffects);
            vm.Session.SetSelection([locked.Id]);
            Layout(window);
            Assert.False(pill.IsEffectivelyEnabled);
            Assert.False(shadow.IsEffectivelyEnabled);
            Assert.All(details, field => Assert.False(field.IsEffectivelyEnabled));
            vm.SelectedTextShadowBlurRadiusMm = 9;
            vm.SelectedTextPillCornerRadiusMm = 8;
            Assert.Equal(locked, Current(vm, locked));
            vm.Session.SetSelection([]);
            Layout(window);
            Assert.False(pill.IsEffectivelyEnabled);
            Assert.False(shadow.IsEffectivelyEnabled);
            Assert.Equal(2, vm.Session.UndoCount);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Curve_HidesPhraseAndPillWithoutRemovingRunsOrDisablingShadow()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var effects = new TextEffectSpec(PillBackgroundColor: ColorRgba.White,
            Shadow: new ShadowSpec(ColorRgba.Black, 1, 2, 3));
        var text = Text(effects) with { StyleRuns = [new TextStyleRun(0, 3, FontWeight: 700)] };
        var vm = CreateViewModel(services, text);
        var window = CreateWindow(vm);
        try
        {
            window.Show();
            Layout(window);
            var path = Visible<ComboBox>(window, "TextCurveKindComboBox");
            var phrase = Visible<Expander>(window, "RichTextSpanExpander");
            var pill = Visible<Grid>(window, "TextPillPanel");
            var blur = Visible<StudioNumberField>(window, "TextShadowBlurRadiusField");
            phrase.IsExpanded = true;
            Layout(window);
            Assert.Same(vm.ApplyRichTextStyleRunCommand, Visible<Button>(window, "ApplyRichRunButton").Command);
            Assert.Same(vm.ClearRichTextStyleRunsCommand, Visible<Button>(window, "ClearRichRunsButton").Command);
            foreach (var kind in new[] { TextCurveKind.ArcUp, TextCurveKind.FullCircle })
            {
                path.SetCurrentValue(ComboBox.SelectedItemProperty, vm.AvailableTextCurveOptions.Single(o => o.Kind == kind));
                Layout(window);
                Assert.Equal(kind, Current(vm, text).Curve?.Kind);
                Assert.False(phrase.IsEffectivelyVisible);
                Assert.False(pill.IsEffectivelyVisible);
                Assert.True(blur.IsEffectivelyEnabled);
                vm.SelectedTextPillPaddingMm = 9;
                Assert.Equal(effects, Current(vm, text).EffectiveEffects);
            }

            blur.SetCurrentValue(StudioNumberField.ValueProperty, 4.0);
            Assert.Equal(4, Current(vm, text).EffectiveEffects.Shadow!.BlurRadiusMm);
            path.SetCurrentValue(ComboBox.SelectedItemProperty, vm.AvailableTextCurveOptions.Single(o => o.Kind == TextCurveKind.None));
            Layout(window);
            Assert.True(phrase.IsEffectivelyVisible);
            Assert.True(pill.IsEffectivelyVisible);
            Assert.Equal(text.StyleRuns, Current(vm, text).StyleRuns);
            Assert.True(Visible<Button>(window, "ClearRichRunsButton").IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    private static TextNode Text(TextEffectSpec? effects) => new(NodeId.New(), "عنوان", new RectMm(10, 10, 80, 25),
        "نص عربي", "Cairo", 18, 400, ColorRgba.Black, Effects: effects);

    private static MainWindowViewModel CreateViewModel(ServiceProvider services, params TextNode[] nodes)
    {
        var seed = services.GetRequiredService<DocumentSession>().CommittedDocument;
        var page = seed.ActivePage with { Nodes = [.. nodes] };
        var session = new DocumentSession(seed with { Pages = seed.Pages.SetItem(seed.ActivePageIndex, page) }, TimeSpan.FromMinutes(5));
        var vm = ActivatorUtilities.CreateInstance<MainWindowViewModel>(services, session);
        session.SetSelection([nodes[0].Id]);
        return vm;
    }

    private static Window CreateWindow(MainWindowViewModel vm) => new()
    {
        DataContext = vm,
        Content = new InspectorTextEffectsSectionView(),
        Width = 244,
        Height = 720,
    };

    private static TextNode Current(MainWindowViewModel vm, TextNode text) =>
        Assert.IsType<TextNode>(vm.ActivePage.Nodes.Single(node => node.Id == text.Id));
}
