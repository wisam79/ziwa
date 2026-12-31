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
        if (_fontRegistry.IsBundledFamily(requested))
        {
            return _fontRegistry.ResolveFont(requested, style.FontWeight).Typeface;
        }

        return base.TypefaceFromStyle(style, ignoreFontVariants);
    }
}
