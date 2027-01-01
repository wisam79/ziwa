using System.Globalization;
using System.Text;

namespace Ziwa.App.ViewModels;

internal static class ArabicSearch
{
    internal static string Key(string text)
    {
        StringBuilder? folded = null;
        for (int i = 0; i < text.Length; i++)
        {
            char? foldedChar = text[i] switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                var c when IsDecoration(c) => null,
                var c => c,
            };
            if (foldedChar != text[i])
            {
                folded ??= new StringBuilder(text.Length).Append(text, 0, i);
            }

            if (foldedChar is char value)
            {
                folded?.Append(value);
            }
        }

        return folded?.ToString() ?? text;
    }

    // Only removed marks shift the match; Alef substitutions retain their source positions.
    internal static int SourceIndexOf(string text, string queryKey)
    {
        string key = Key(text);
        int hit = key.IndexOf(queryKey, StringComparison.OrdinalIgnoreCase);
        if (hit < 0 || key.Length == text.Length)
        {
            return hit;
        }

        for (int source = 0; source < text.Length; source++)
        {
            if (!IsDecoration(text[source]) && hit-- == 0)
            {
                return source;
            }
        }

        return -1;
    }

    private static bool IsDecoration(char c) => c == '\u0640' ||
        (c is (>= '\u0600' and <= '\u06FF') or (>= '\u0890' and <= '\u08FF') &&
         char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark);
}
