using SkiaSharp;
using Topten.RichTextKit;

namespace Ziwa.Rendering.Typography;

internal sealed class ZiwaRichTextFontMapper : FontMapper
{
    private readonly FontRegistry _fontRegistry;

    public ZiwaRichTextFontMapper(FontRegistry fontRegistry)
    {
        ArgumentNullException.ThrowIfNull(fontRegistry);
        _fontRegistry = fontRegistry;
    }

    public override SKTypeface TypefaceFromStyle(IStyle style, bool ignoreFontVariants)
    {
        string requested = style.FontFamily ?? FontRegistry.DefaultFontFamily;
        if (!style.FontItalic || _fontRegistry.IsBundledFamily(requested) || !_fontRegistry.IsFontFamilyAvailable(requested))
        {
            return _fontRegistry.ResolveTypeface(requested, style.FontWeight);
        }

        return base.TypefaceFromStyle(style, ignoreFontVariants);
    }
}
