using Xunit;
using Ziwa.Domain.Math;

namespace Ziwa.Domain.Tests;

public sealed class NumericExpressionParserTests
{
    [Theory]
    [InlineData("210/2", 105.0)]
    [InlineData("40+5*2", 50.0)]
    [InlineData("(100-10)/3", 30.0)]
    [InlineData("-12.5+20", 7.5)]
    [InlineData("297 - 15", 282.0)]
    [InlineData("60×1.5", 90.0)]
    [InlineData("٥٠+١٠", 60.0)]
    [InlineData("٢١٠÷٢", 105.0)]
    [InlineData("١٢٫٥*٢", 25.0)]
    public void TryEvaluate_ValidExpressions_ReturnsExpectedValue(string input, double expected)
    {
        Assert.True(NumericExpressionParser.TryEvaluate(input, out double result));
        Assert.Equal(expected, result, precision: 6);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("10/0")]
    [InlineData("10/(5-5)")]
    [InlineData("2++")]
    [InlineData("(10+5")]
    [InlineData("10+5)")]
    [InlineData("abc")]
    [InlineData("12 34x")]
    public void TryEvaluate_InvalidExpressions_ReturnsFalse(string? input)
    {
        Assert.False(NumericExpressionParser.TryEvaluate(input, out _));
    }

    [Fact]
    public void TryEvaluate_TooLongOrTooDeep_ReturnsFalse()
    {
        string tooLong = string.Join("+", Enumerable.Repeat("1", 100));
        string tooDeep = new string('(', 20) + "5" + new string(')', 20);
        Assert.False(NumericExpressionParser.TryEvaluate(tooLong, out _));
        Assert.False(NumericExpressionParser.TryEvaluate(tooDeep, out _));
    }
}
