using System.Globalization;

namespace Ziwa.Domain.Math;

/// <summary>
/// محلل آمن ومحدود العمق للتعبيرات الحسابية داخل حقول الأرقام المليمترية
/// (مثل <c>210/2</c>، <c>40+5</c>، <c>(100-10)/3</c>، والأرقام العربية الهندية).
/// </summary>
public static class NumericExpressionParser
{
    public const int MaxLength = 128;
    public const int MaxDepth = 16;
    private const double ZeroDivisorEpsilon = 1e-12;

    public static bool TryEvaluate(string? expression, out double result)
    {
        result = 0.0;
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }

        string normalized = NormalizeInput(expression);
        if (normalized.Length == 0 || normalized.Length > MaxLength)
        {
            return false;
        }

        var parser = new Parser(normalized);
        if (!parser.TryParseExpression(out double value, depth: 0) ||
            !parser.IsAtEnd ||
            !double.IsFinite(value))
        {
            return false;
        }

        result = value;
        return true;
    }

    private static string NormalizeInput(string input)
    {
        Span<char> buffer = input.Length <= 256 ? stackalloc char[input.Length] : new char[input.Length];
        int count = 0;

        foreach (char ch in input)
        {
            if (char.IsWhiteSpace(ch) || ch is '\u200E' or '\u200F' or '\u061C')
            {
                continue;
            }

            char mapped = ch switch
            {
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')),
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')),
                '\u066B' => '.',
                '×' or '✕' => '*',
                '÷' => '/',
                '−' => '-',
                _ => ch,
            };

            buffer[count++] = mapped;
        }

        return new string(buffer[..count]);
    }

    private struct Parser(string text)
    {
        private readonly string _text = text;
        private int _pos;

        public readonly bool IsAtEnd => _pos >= _text.Length;

        public bool TryParseExpression(out double value, int depth)
        {
            value = 0.0;
            if (depth > MaxDepth || !TryParseTerm(out value, depth))
            {
                return false;
            }

            while (!IsAtEnd)
            {
                char op = _text[_pos];
                if (op is not ('+' or '-'))
                {
                    break;
                }

                _pos++;
                if (!TryParseTerm(out double right, depth))
                {
                    return false;
                }

                value = op == '+' ? value + right : value - right;
                if (!double.IsFinite(value))
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryParseTerm(out double value, int depth)
        {
            value = 0.0;
            if (!TryParseFactor(out value, depth))
            {
                return false;
            }

            while (!IsAtEnd)
            {
                char op = _text[_pos];
                if (op is not ('*' or '/'))
                {
                    break;
                }

                _pos++;
                if (!TryParseFactor(out double right, depth))
                {
                    return false;
                }

                if (op == '/')
                {
                    if (System.Math.Abs(right) < ZeroDivisorEpsilon)
                    {
                        return false;
                    }

                    value /= right;
                }
                else
                {
                    value *= right;
                }

                if (!double.IsFinite(value))
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryParseFactor(out double value, int depth)
        {
            value = 0.0;
            if (IsAtEnd || depth > MaxDepth)
            {
                return false;
            }

            char ch = _text[_pos];
            if (ch == '+')
            {
                _pos++;
                return TryParseFactor(out value, depth + 1);
            }

            if (ch == '-')
            {
                _pos++;
                if (!TryParseFactor(out double inner, depth + 1))
                {
                    return false;
                }

                value = -inner;
                return double.IsFinite(value);
            }

            if (ch == '(')
            {
                _pos++;
                if (!TryParseExpression(out value, depth + 1) || IsAtEnd || _text[_pos] != ')')
                {
                    return false;
                }

                _pos++;
                return true;
            }

            return TryParseNumber(out value);
        }

        private bool TryParseNumber(out double value)
        {
            value = 0.0;
            int start = _pos;
            bool hasDigits = false;
            bool hasDot = false;

            while (!IsAtEnd)
            {
                char ch = _text[_pos];
                if (ch is >= '0' and <= '9')
                {
                    hasDigits = true;
                    _pos++;
                }
                else if (ch == '.' && !hasDot)
                {
                    hasDot = true;
                    _pos++;
                }
                else
                {
                    break;
                }
            }

            if (!hasDigits)
            {
                return false;
            }

            ReadOnlySpan<char> slice = _text.AsSpan(start, _pos - start);
            return double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                   double.IsFinite(value);
        }
    }
}
