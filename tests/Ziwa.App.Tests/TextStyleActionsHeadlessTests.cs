using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views.Inspector;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class TextStyleActionsHeadlessTests
{
    [AvaloniaFact]
    public void Paste_ChangesOnlyBaseStyleAndIsOneUndoEvenWithOpenTypeAndEffects()
    {
        using var services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var source = StyledText();
        var target = PlainText() with
        {
            Curve = new TextCurveSpec(TextCurveKind.ArcUp),
            RotationDeg = 33,
            Opacity = 0.4,
            StyleRuns = [new TextStyleRun(1, 2, FontWeight: 500)],
        };
        var vm = Start(services, source, target);
        vm.CopyTextStyleCommand.Execute(null);
        Assert.Equal(0, vm.Session.UndoCount);
        vm.Session.SetSelection([target.Id]);
        vm.PasteTextStyleCommand.Execute(null);
        var expected = source with
        {
            Id = target.Id,
            Name = target.Name,
            Text = target.Text,
            BoundsMm = target.BoundsMm,
            RotationDeg = target.RotationDeg,
            Opacity = target.Opacity,
            Curve = target.Curve,
            WrapToFrame = target.WrapToFrame,
            StyleRuns = target.StyleRuns,
        };
        Assert.Equal(expected, vm.ActivePage.Nodes[1]);
        vm.PasteTextStyleCommand.Execute(null);
        Assert.Equal(1, vm.Session.UndoCount);
        Assert.True(vm.Session.Undo());
        Assert.Equal(target, vm.ActivePage.Nodes[1]);
        Assert.True(vm.Session.Redo());
        Assert.Equal(expected, vm.ActivePage.Nodes[1]);
    }

    [AvaloniaFact]
    public void Inline_MixedSourceResolvesFirstGraphemeAndPastesOnlyIntoSelectedDraftRange()
    {
        using var services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var source = StyledText();
        var target = PlainText() with { StyleRuns = [new TextStyleRun(0, 2, FontWeight: 200)] };
        var vm = Start(services, source, target);
        vm.EnterSelectedTextEditCommand.Execute(null);
        vm.InlineTextSelectionStart = 1;
        vm.InlineTextSelectionLength = 4;
        vm.CopyTextStyleCommand.Execute(null);
        vm.TextStyleFavoriteName = "مقطع";
        vm.SaveTextStyleFavoriteCommand.Execute(null);
        var favorite = Assert.Single(vm.TextStyleFavorites);
        Assert.Equal(ColorRgba.Black, favorite.Style.HighlightColor);
        Assert.Equal(500, favorite.Style.FontWeight);
        Assert.False(vm.UndoInlineDraftCommand.CanExecute(null));
        vm.CancelInlineTextEditCommand.Execute(null);
        vm.Session.SetSelection([target.Id]);
        vm.EnterSelectedTextEditCommand.Execute(null);
        vm.InlineTextSelectionStart = 3;
        vm.InlineTextSelectionLength = 2;
        vm.PasteTextStyleCommand.Execute(null);
        Assert.Equal(0, vm.Session.UndoCount);
        Assert.Equal(target, vm.ActivePage.Nodes[1]);
        var draft = Assert.IsType<TextNode>(vm.InlinePreviewText);
        Assert.Equal(target, draft with { StyleRuns = target.StyleRuns });
        Assert.Equal(target.StyleRuns[0], draft.StyleRuns[0]);
        Assert.Equal(new TextStyleRun(3, 2, "Tajawal", 22, 500, ColorRgba.White, false, true, true, ColorRgba.Black),
            draft.StyleRuns[1]);
        vm.UndoInlineDraftCommand.Execute(null);
        Assert.Equal(target, vm.InlinePreviewText);
        Assert.False(vm.UndoInlineDraftCommand.CanExecute(null));
        vm.RedoInlineDraftCommand.Execute(null);
        vm.CommitInlineTextEditCommand.Execute(null);
        Assert.Equal(1, vm.Session.UndoCount);
        Assert.Equal(draft, vm.ActivePage.Nodes[1]);
        Assert.True(vm.Session.Undo());
        Assert.Equal(target, vm.ActivePage.Nodes[1]);
    }

    [AvaloniaFact]
    public void Commands_RejectInvalidTargetsWithoutFallingBackToSelectedLayer()
    {
        using var services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var source = StyledText();
        var locked = PlainText() with { IsLocked = true };
        var hidden = PlainText() with { IsVisible = false };
        var curved = PlainText() with { Curve = new TextCurveSpec(TextCurveKind.ArcDown) };
        var target = PlainText();
        var vm = Start(services, source, locked, hidden, curved, target);
        vm.CopyTextStyleCommand.Execute(null);
        vm.TextStyleFavoriteName = "عنوان";
        void Reject()
        {
            vm.PasteTextStyleCommand.Execute(null);
            vm.SaveTextStyleFavoriteCommand.Execute(null);
            Assert.Empty(vm.TextStyleFavorites);
            Assert.Equal(0, vm.Session.UndoCount);
            Assert.False(vm.UndoInlineDraftCommand.CanExecute(null));
        }
        vm.Session.SetSelection([locked.Id]);
        Reject();
        vm.Session.SetSelection([hidden.Id]);
        Reject();
        vm.Session.SetSelection([source.Id, target.Id]);
        Reject();
        vm.Session.SetSelection([]);
        Reject();
        vm.Session.SetSelection([curved.Id]);
        vm.EnterSelectedTextEditCommand.Execute(null);
        vm.InlineTextSelectionLength = 2;
        Reject();
        vm.CancelInlineTextEditCommand.Execute(null);
        vm.Session.SetSelection([target.Id]);
        vm.EnterSelectedTextEditCommand.Execute(null);
        Reject();
        vm.InlineTextSelectionLength = int.MaxValue;
        Reject();
        Assert.Equal(target, vm.InlinePreviewText);
    }

    [AvaloniaFact]
    public void Favorites_ReloadWithoutSourceContentOrClipboard_AndApplyToDraft()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var storage = new ProjectStorageOptions(root.FullName);
            using var first = Bootstrapper.BuildServiceProvider(storage, useShowcaseDocument: true);
            var source = StyledText();
            var vm = Start(first, source);
            vm.CopyTextStyleCommand.Execute(null);
            vm.TextStyleFavoriteName = "  Heading  ";
            vm.SaveTextStyleFavoriteCommand.Execute(null);
            vm.TextStyleFavoriteName = "heading";
            vm.SaveTextStyleFavoriteCommand.Execute(null);
            Assert.Equal(0, vm.Session.UndoCount);
            var saved = Assert.Single(vm.TextStyleFavorites);
            Assert.Equal("heading", saved.Name);
            var disk = new JsonUserPreferencesService(storage);
            Assert.Equal(saved, Assert.Single(disk.Current.TextStyleFavorites));
            var json = File.ReadAllText(disk.FilePath);
            Assert.DoesNotContain(source.Text, json);
            Assert.DoesNotContain(source.Id.Value.ToString(), json);
            Assert.DoesNotContain("StyleRuns", json);
            disk.Update(p => p with
            {
                TextStyleFavorites = [saved, saved with { Name = "Heading" },
                    saved with { Name = "invalid", Style = saved.Style with { FontSizePt = double.NaN } },
                    saved with { Name = "other", Style = saved.Style with { OpenTypeFeatures = new(StylisticSets: -1) } }],
            });
            using var second = Bootstrapper.BuildServiceProvider(storage, useShowcaseDocument: true);
            var target = PlainText() with { StyleRuns = [new TextStyleRun(0, 2, HighlightColor: ColorRgba.White)] };
            var next = Start(second, target);
            Assert.False(next.PasteTextStyleCommand.CanExecute(null));
            next.SelectedTextStyleFavorite = Assert.Single(next.TextStyleFavorites);
            next.EnterSelectedTextEditCommand.Execute(null);
            next.InlineTextSelectionLength = 2;
            next.ApplyTextStyleFavoriteCommand.Execute(null);
            var run = Assert.Single(next.InlinePreviewText!.StyleRuns);
            Assert.Equal(source.FontWeight, run.FontWeight);
            Assert.Null(run.HighlightColor);
            next.CancelInlineTextEditCommand.Execute(null);
            Assert.Equal(0, next.Session.UndoCount);
            next.ApplyTextStyleFavoriteCommand.Execute(null);
            Assert.Equal(source.OpenTypeFeatures, Assert.IsType<TextNode>(next.ActivePage.Nodes[0]).OpenTypeFeatures);
            next.DeleteTextStyleFavoriteCommand.Execute(null);
            Assert.Empty(new JsonUserPreferencesService(storage).Current.TextStyleFavorites);
            Assert.Equal(1, next.Session.UndoCount);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void Inspector_FlyoutBindsCommandsAndDisablesLockedText()
    {
        using var services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var locked = PlainText() with { IsLocked = true };
        var vm = Start(services, StyledText(), locked);
        var window = new Window { Content = new InspectorPropertiesView(), DataContext = vm, Width = 292, Height = 640 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var view = InspectorUi.Visible<TextStyleActionsView>(window);
            var opener = InspectorUi.Visible<Button>(window, "TextStyleActionsButton");
            var flyout = Assert.IsType<Flyout>(opener.Flyout);
            flyout.ShowAt(opener);
            InspectorUi.Layout(window);
            Assert.Same(vm.CopyTextStyleCommand, view.FindControl<Button>("CopyTextStyleButton")!.Command);
            var paste = view.FindControl<Button>("PasteTextStyleButton")!;
            Assert.False(paste.IsEffectivelyEnabled);
            vm.CopyTextStyleCommand.Execute(null);
            Assert.True(paste.IsEffectivelyEnabled);
            flyout.Hide();
            vm.Session.SetSelection([locked.Id]);
            InspectorUi.Layout(window);
            Assert.False(opener.IsEffectivelyEnabled);
        }
        finally { window.Close(); }
    }

    private static MainWindowViewModel Start(ServiceProvider services, params TextNode[] nodes)
    {
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var page = vm.ActivePage with { Nodes = [.. nodes], CollageLayout = null };
        vm.Session.ReplaceDocument(vm.Document with { Pages = [page], ActivePageIndex = 0 });
        vm.Session.SetSelection([nodes[0].Id]);
        return vm;
    }

    private static TextNode PlainText() => new(NodeId.New(), "هدف", new RectMm(35, 10, 60, 28), "abcdef",
        "IBM Plex Sans Arabic", 14, 400, ColorRgba.Black);

    private static TextNode StyledText() => new(NodeId.New(), "مصدر", new RectMm(5, 10, 75, 20), "PrivateContent",
        "Cairo", 19, 950, new ColorRgba(1, 2, 3, 180), TextAlignmentKind.Center, TextDirectionMode.Ltr, 1.6, 0.1,
        Effects: new TextEffectSpec(new StrokeSpec(ColorRgba.White, 0.5), ColorRgba.Black,
            Shadow: new ShadowSpec(ColorRgba.Black, -1, 2, 3)), WrapToFrame: true,
        IsItalic: true, IsUnderline: true, IsStrikethrough: true, ParagraphSpacingPt: 4,
        StyleRuns: [new TextStyleRun(0, 3, "Tajawal", 22, 500, HighlightColor: ColorRgba.Black),
            new TextStyleRun(1, 2, Color: ColorRgba.White, IsItalic: false)],
        OpenTypeFeatures: new OpenTypeFeatures(true, true, 5));
}
