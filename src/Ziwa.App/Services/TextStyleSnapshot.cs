using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.App.Services;

// Shared by the local format clipboard and named favorites. No node, content, ranges or frame geometry.
public sealed record TextStyleSnapshot(
    string FontFamily, double FontSizePt, int FontWeight, ColorRgba Color,
    bool IsItalic, bool IsUnderline, bool IsStrikethrough, ColorRgba? HighlightColor,
    TextAlignmentKind Alignment, TextDirectionMode Direction, double LineHeight,
    double LetterSpacingEm, double ParagraphSpacingPt, TextEffectSpec? Effects, OpenTypeFeatures OpenTypeFeatures)
{
    private const double MaxMm = SchemaValidator.MaxPageDimensionMm;

    internal bool IsValid => !string.IsNullOrWhiteSpace(FontFamily) && FontFamily.Length <= 256 &&
        !FontFamily.Any(char.IsControl) && FontSizePt is >= 6 and <= 240 &&
        FontWeight is >= TextFontWeight.Minimum and <= TextFontWeight.Maximum &&
        OpenTypeFeatures.StylisticSets is >= 0 and < (1 << OpenTypeFeatures.StylisticSetCount) &&
        Enum.IsDefined(Alignment) && Enum.IsDefined(Direction) && LineHeight is >= 0.1 and <= 10 &&
        LetterSpacingEm is >= -0.1 and <= 0.5 && ParagraphSpacingPt is >= 0 and <= 120 &&
        (Effects is null or
        {
            PillPaddingMm: >= 0 and <= MaxMm,
            PillCornerRadiusMm: >= 0 and <= MaxMm,
            Outline: null or { WidthMm: > 0 and <= MaxMm },
            Shadow: null or { OffsetXMm: >= -MaxMm and <= MaxMm, OffsetYMm: >= -MaxMm and <= MaxMm, BlurRadiusMm: >= 0 and <= MaxMm },
        });

    internal static TextStyleSnapshot Capture(TextNode text, int? selectionStart)
    {
        // A mixed selection contributes the effective format of its first grapheme.
        var run = selectionStart is { } start ? TextRunEditing.ResolveAt(text, start) : null;

        return new TextStyleSnapshot(run?.FontFamily ?? text.FontFamily, run?.FontSizePt ?? text.FontSizePt,
            run?.FontWeight ?? text.FontWeight, run?.Color ?? text.Color, run?.IsItalic ?? text.IsItalic,
            run?.IsUnderline ?? text.IsUnderline, run?.IsStrikethrough ?? text.IsStrikethrough, run?.HighlightColor,
            text.Alignment, text.Direction, text.LineHeight, text.LetterSpacingEm, text.ParagraphSpacingPt, text.Effects,
            text.OpenTypeFeatures);
    }

    internal TextStyleRun ToRun(int start, int length) => new(start, length, FontFamily, FontSizePt, FontWeight,
        Color, IsItalic, IsUnderline, IsStrikethrough, HighlightColor ?? ColorRgba.Transparent);

    internal ZiwaDocument ApplyToNode(ZiwaDocument document, NodeId id) =>
        FreeformSceneOperations.UpdateTextNodeStyle(document, id, color: Color, fontSizePt: FontSizePt,
            fontFamily: FontFamily, alignment: Alignment, fontWeight: FontWeight, letterSpacingEm: LetterSpacingEm,
            direction: Direction, effects: Effects, updateEffects: true, lineHeight: LineHeight,
            isItalic: IsItalic, isUnderline: IsUnderline, isStrikethrough: IsStrikethrough,
            paragraphSpacingPt: ParagraphSpacingPt, openTypeFeatures: OpenTypeFeatures);
}
