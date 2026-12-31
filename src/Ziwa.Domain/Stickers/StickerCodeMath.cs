using System.Text;

namespace Ziwa.Domain.Stickers;

/// <summary>
/// Pure shared math helpers for normalizing Arabic-Indic digits and validating GS1 EAN-13 check digits.
/// </summary>
public static class StickerCodeMath
{
    public static string NormalizeDigits(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (c is >= '\u0660' and <= '\u0669')
            {
                sb.Append((char)('0' + (c - '\u0660')));
            }
            else if (c is >= '\u06F0' and <= '\u06F9')
            {
                sb.Append((char)('0' + (c - '\u06F0')));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    public static bool IsAllAsciiDigits(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    public static int ComputeEan13CheckDigit(ReadOnlySpan<char> twelveDigits)
    {
        if (twelveDigits.Length != 12 || !IsAllAsciiDigits(twelveDigits))
        {
            throw new ArgumentException("EAN-13 check digit requires exactly 12 ASCII digits.", nameof(twelveDigits));
        }

        int sum = 0;
        for (int i = 0; i < 12; i++)
        {
            int digit = twelveDigits[i] - '0';
            sum += (i % 2 == 0) ? digit : digit * 3;
        }

        return (10 - (sum % 10)) % 10;
    }

    public static bool IsValidEan13(ReadOnlySpan<char> thirteenDigits) =>
        thirteenDigits.Length == 13 &&
        IsAllAsciiDigits(thirteenDigits) &&
        (thirteenDigits[12] - '0') == ComputeEan13CheckDigit(thirteenDigits[..12]);
}
