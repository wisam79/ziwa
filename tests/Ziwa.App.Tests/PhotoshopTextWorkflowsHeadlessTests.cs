using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Tests;

public sealed class PhotoshopTextWorkflowsHeadlessTests
{
    [AvaloniaFact]
    public void PointTextCornerDrag_ScalesFontSizeProportionally_WhileParagraphTextReflowsFrame()
    {
        using var s = new Studio();
        var pointText = new TextNode(NodeId.New(), "نص نقطي", new RectMm(30, 30, 40, 12), "نص تجريبي",
            "IBM Plex Sans Arabic", 14, 400, ColorRgba.Black, WrapToFrame: false);
        var paraText = new TextNode(NodeId.New(), "فقرة", new RectMm(20, 60, 60, 24), "نص طويل قابل للالتفاف داخل الإطار",
            "IBM Plex Sans Arabic", 14, 400, ColorRgba.Black, WrapToFrame: true);

        s.Vm.Session.ReplaceDocument(s.Vm.Document with
        {
            Pages = [s.Vm.ActivePage with { Nodes = [pointText, paraText] }],
            ActivePageIndex = 0,
        });

        // Point Text corner drag scales FontSizePt
        s.Vm.Session.SetSelection([pointText.Id]);
        InspectorUi.Layout(s.Window);
        Point brHandle = s.Paper(pointText.BoundsMm.Right, pointText.BoundsMm.Bottom);
        Point scaledEnd = s.Paper(pointText.BoundsMm.Right + 20, pointText.BoundsMm.Bottom + 12);
        s.Drag(brHandle, scaledEnd);

        TextNode resizedPoint = Assert.IsType<TextNode>(s.Vm.ActivePage.Nodes[0]);
        Assert.True(resizedPoint.FontSizePt > 14.0);
        Assert.True(resizedPoint.BoundsMm.Height > 12.0);

        // Paragraph Text corner drag resizes frame cleanly without altering FontSizePt
        s.Vm.Session.SetSelection([paraText.Id]);
        InspectorUi.Layout(s.Window);
        Point pBr = s.Paper(paraText.BoundsMm.Right, paraText.BoundsMm.Bottom);
        Point pEnd = s.Paper(paraText.BoundsMm.Right + 15, paraText.BoundsMm.Bottom + 10);
        s.Drag(pBr, pEnd);

        TextNode resizedPara = Assert.IsType<TextNode>(s.Vm.ActivePage.Nodes[1]);
        Assert.Equal(14.0, resizedPara.FontSizePt);
        Assert.True(resizedPara.BoundsMm.Width > 60.0);
        Assert.True(SchemaValidator.ValidateDocument(s.Vm.Document).IsValid);
    }

    [AvaloniaFact]
    public void ToggleTextFramingMode_ConvertsPointToParagraphAndBack_PreservingVisualLinesAndAnchor()
    {
        using var s = new Studio();
        var point = new TextNode(NodeId.New(), "عنوان", new RectMm(50, 20, 60, 14),
            "عنوان قصير", "IBM Plex Sans Arabic", 14, 400, ColorRgba.Black,
            Alignment: TextAlignmentKind.Right, WrapToFrame: false);
        s.Vm.Session.ApplyCommand("إدراج", doc => FreeformSceneOperations.AddNode(doc, point));
        s.Vm.Session.SetSelection([point.Id]);
        InspectorUi.Layout(s.Window);

        Assert.False(s.Vm.SelectedTextIsParagraphFrame);
        s.Vm.ToggleTextFramingModeCommand.Execute(null);

        TextNode paragraph = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.True(paragraph.WrapToFrame);
        Assert.InRange(paragraph.BoundsMm.Right, point.BoundsMm.Right - 0.1, point.BoundsMm.Right + 0.1);
        Assert.Equal(point.BoundsMm.Y, paragraph.BoundsMm.Y);

        // Shrink paragraph width so multiple wrapped lines are produced, then convert back to Point Text
        s.Vm.Session.ApplyCommand("تضييق", doc =>
            FreeformSceneOperations.UpdateTextNodeStyle(doc, paragraph.Id, letterSpacingEm: 0.0) is var d
                ? doc with
                {
                    Pages = doc.Pages.SetItem(doc.ActivePageIndex, doc.ActivePage with
                    {
                        Nodes = [paragraph with { Text = "الكلمة الأولى الكلمة الثانية الكلمة الثالثة", BoundsMm = new RectMm(40, 20, 24, 32) }],
                    }),
                }
                : d);
        InspectorUi.Layout(s.Window);

        s.Vm.ToggleTextFramingModeCommand.Execute(null);
        TextNode backToPoint = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.False(backToPoint.WrapToFrame);
        Assert.Contains('\n', backToPoint.Text);
        Assert.True(SchemaValidator.ValidateDocument(s.Vm.Document).IsValid);
    }

    [AvaloniaFact]
    public void OversetTextBanner_ClearsViaFitCommandAndHandleDoubleClick()
    {
        using var s = new Studio();
        var frame = new TextNode(NodeId.New(), "فقرة مضغوطة", new RectMm(20, 20, 32, 5),
            "هذا نص عربي طويل يتجاوز ارتفاع الإطار الحالي بكثير",
            "IBM Plex Sans Arabic", 12, 400, ColorRgba.Black, WrapToFrame: true);
        s.Vm.Session.ApplyCommand("إدراج", doc => FreeformSceneOperations.AddNode(doc, frame));
        s.Vm.Session.SetSelection([frame.Id]);
        InspectorUi.Layout(s.Window);

        Assert.True(s.Vm.SelectedTextHasOverflow);
        InspectorUi.SelectPropertiesTab(s.Window, "TextContentTab");
        InspectorUi.Layout(s.Window);
        Assert.True(InspectorUi.Visible<Border>(s.Window, "TextOverflowWarningBanner").IsVisible);

        s.Vm.FitTextFrameToContentCommand.Execute(null);
        InspectorUi.Layout(s.Window);

        TextNode fitted = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.False(s.Vm.SelectedTextHasOverflow);
        Assert.True(fitted.BoundsMm.Height > 5.0);

        // Undo to restore overflow, then clear by double-clicking bottom resize handle on canvas
        s.Vm.UndoCommand.Execute(null);
        InspectorUi.Layout(s.Window);
        Assert.True(s.Vm.SelectedTextHasOverflow);

        Point bottomHandle = s.Paper(frame.BoundsMm.CenterX, frame.BoundsMm.Bottom);
        s.DoubleClickAt(bottomHandle);
        Assert.False(s.Vm.SelectedTextHasOverflow);
    }

    [AvaloniaFact]
    public void BackdropClickOutsideInlineEditor_CommitsNonEmptyAndDiscardsEmpty_ShiftClickCreatesNewLayer()
    {
        using var s = new Studio();

        // Click away with empty draft -> discards without adding undo history
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(40, 30));
        Assert.True(s.Vm.IsInlineTextEditOpen);
        var backdrop = InspectorUi.Visible<Border>(s.Window, "InlineTextCanvasBackdrop");
        s.ClickControl(backdrop, new Point(12, 12));
        Assert.False(s.Vm.IsInlineTextEditOpen);
        Assert.Empty(s.Vm.ActivePage.Nodes);
        Assert.Equal(0, s.Vm.Session.UndoCount);

        // Click away with typed text -> commits automatically like Photoshop
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(50, 35));
        s.Window.KeyTextInput("اعتماد بالنقر خارج الصندوق");
        s.ClickControl(InspectorUi.Visible<Border>(s.Window, "InlineTextCanvasBackdrop"), new Point(12, 12));
        Assert.False(s.Vm.IsInlineTextEditOpen);
        TextNode first = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.Equal("اعتماد بالنقر خارج الصندوق", first.Text);

        // Shift+Click with Type Tool over existing text starts a brand new TextNode instead of editing existing
        s.ArmFromKeyboard();
        Point overExisting = s.Paper(first.BoundsMm.CenterX, first.BoundsMm.CenterY);
        s.ClickAt(overExisting, RawInputModifiers.Shift);
        Assert.True(s.Vm.IsInlineTextEditOpen);
        Assert.Null(s.Vm.Session.ActiveTextEditNodeId);
        s.Window.KeyTextInput("طبقة جديدة فوق النص");
        s.Key(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.Equal(2, s.Vm.ActivePage.Nodes.Length);
    }

    [AvaloniaFact]
    public void RichCharacterAttributesShortcutsAndCaseTransform_WorkWithUndoAndInspector()
    {
        using var s = new Studio();
        var text = new TextNode(NodeId.New(), "متعدد", new RectMm(20, 20, 80, 24),
            "ziwa studio", "IBM Plex Sans Arabic", 16, 400, ColorRgba.Black, Alignment: TextAlignmentKind.Right);
        s.Vm.Session.ApplyCommand("إدراج", doc => FreeformSceneOperations.AddNode(doc, text));
        s.Vm.Session.SetSelection([text.Id]);
        InspectorUi.Layout(s.Window);

        // Inspector toggle buttons (Italic, Underline, Strikethrough), FontWeight & ParagraphSpacing
        InspectorUi.SelectPropertiesTab(s.Window, "TextFontTab");
        InspectorUi.Layout(s.Window);
        var italicBtn = InspectorUi.Visible<ToggleButton>(s.Window, "TextItalicToggleButton");
        InspectorUi.Click(s.Window, italicBtn);
        var underlineBtn = InspectorUi.Visible<ToggleButton>(s.Window, "TextUnderlineToggleButton");
        InspectorUi.Click(s.Window, underlineBtn);
        var strikeBtn = InspectorUi.Visible<ToggleButton>(s.Window, "TextStrikethroughToggleButton");
        InspectorUi.Click(s.Window, strikeBtn);

        s.Vm.SelectedTextFontWeightOption = s.Vm.AvailableFontWeights.First(w => w.Weight == 900);
        s.Vm.SelectedTextParagraphSpacingPt = 10.0;

        TextNode styled = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.True(styled.IsItalic);
        Assert.True(styled.IsUnderline);
        Assert.True(styled.IsStrikethrough);
        Assert.Equal(900, styled.FontWeight);
        Assert.Equal(10.0, styled.ParagraphSpacingPt);

        // Photoshop keyboard shortcuts: Ctrl+Shift+. / Ctrl+Shift+, / Ctrl+Shift+C
        Assert.True(s.Host.Focus());
        s.Key(PhysicalKey.Period, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(18.0, Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes)).FontSizePt);
        s.Key(PhysicalKey.Comma, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(16.0, Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes)).FontSizePt);
        s.Key(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(TextAlignmentKind.Center, Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes)).Alignment);

        // Case transform on Latin text
        s.Vm.TransformTextUpperCaseCommand.Execute(null);
        Assert.Equal("ZIWA STUDIO", Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes)).Text);
        s.Vm.TransformTextTitleCaseCommand.Execute(null);
        Assert.Equal("Ziwa Studio", Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes)).Text);

        Assert.True(SchemaValidator.ValidateDocument(s.Vm.Document).IsValid);
    }

    private sealed class Studio : IDisposable
    {
        private readonly ServiceProvider _services = Bootstrapper.BuildServiceProvider();
        public MainWindowViewModel Vm { get; }
        public MainWindow Window { get; }
        public SkiaViewportHost Host { get; }

        public Studio()
        {
            Vm = _services.GetRequiredService<MainWindowViewModel>();
            var blank = Vm.ActivePage with { WidthMm = 160, HeightMm = 100, CollageLayout = null, Nodes = [] };
            Vm.Session.ReplaceDocument(Vm.Document with { ActivePageIndex = 0, Pages = [blank] });
            Window = new MainWindow { DataContext = Vm, Width = 1360, Height = 860 };
            Window.Show();
            InspectorUi.Layout(Window);
            Host = InspectorUi.Visible<SkiaViewportHost>(Window);
            Vm.Viewport = new ViewportTransform(0.85, 40, 35);
        }

        public Point Paper(double x, double y)
        {
            (double dx, double dy) = Host.Viewport.PageMmToDip(x, y);
            return Host.TranslatePoint(new Point(dx, dy), Window)!.Value;
        }

        public void ArmFromKeyboard()
        {
            Assert.True(Host.Focus());
            Key(PhysicalKey.T);
            Assert.True(Vm.IsTypeToolActive);
        }

        public void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Window.KeyReleaseQwerty(key, modifiers);
            InspectorUi.Layout(Window);
        }

        public void ClickAt(Point p, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.MouseDown(p, MouseButton.Left, modifiers);
            Window.MouseUp(p, MouseButton.Left, modifiers);
            InspectorUi.Layout(Window);
        }

        public void ClickControl(Control control, Point localPoint)
        {
            Point windowPoint = control.TranslatePoint(localPoint, Window)!.Value;
            ClickAt(windowPoint);
        }

        public void DoubleClickAt(Point p)
        {
            FieldInfo? field = typeof(SkiaViewportHost).GetField("_dragMode", BindingFlags.Instance | BindingFlags.NonPublic);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            Assert.NotNull(field);
            InspectorUi.Layout(Window);
        }

        public void Drag(Point from, Point to)
        {
            Window.MouseDown(from, MouseButton.Left);
            Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Window.MouseUp(to, MouseButton.Left);
            InspectorUi.Layout(Window);
        }

        public void Dispose()
        {
            Window.Close();
            _services.Dispose();
        }
    }
}
