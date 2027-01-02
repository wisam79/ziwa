using System.Text.Json;
using Xunit;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Tests;

public sealed class OpenTypeFeaturesTests
{
    private static readonly TextNode Plain = new(NodeId.New(), "Title", new RectMm(1, 1, 100, 20),
        "نص", "Cairo", 12, 400, ColorRgba.Black);

    [Fact]
    public void OldJsonKeepsHarfBuzzDefaultsAndOverridesRoundTrip()
    {
        string legacy = JsonSerializer.Serialize(Plain);
        Assert.DoesNotContain("OpenTypeFeatures", legacy);
        var original = JsonSerializer.Deserialize<TextNode>(legacy)!;
        Assert.True(original.OpenTypeFeatures.IsEnabled("calt"));
        Assert.False(original.OpenTypeFeatures.IsEnabled("dlig"));
        var features = original.OpenTypeFeatures.WithEnabled("dlig", true).WithEnabled("calt", false)
            .WithEnabled("ss01", true).WithEnabled("ss20", true);
        Assert.Equal(new OpenTypeFeatures(true, true, (1 << 19) | 1), features);
        Assert.Equal(features, features.WithEnabled("rlig", false));
        var styled = original with { OpenTypeFeatures = features };
        Assert.True(SchemaValidator.ValidateNodes([styled]).IsValid);
        var restored = JsonSerializer.Deserialize<TextNode>(JsonSerializer.Serialize(styled))!;
        Assert.Equal(features, restored.EffectiveOpenTypeFeatures);
        var rich = restored with { StyleRuns = [new TextStyleRun(0, 1, FontWeight: 700)] };
        Assert.Equal(default, rich.EffectiveOpenTypeFeatures);
        Assert.Equal(features, rich.OpenTypeFeatures);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1 << 20)]
    public void RejectsOutOfRangeStylisticSets(int mask)
    {
        var node = Plain with { OpenTypeFeatures = new OpenTypeFeatures(StylisticSets: mask) };
        Assert.False(SchemaValidator.ValidateNodes([node]).IsValid);
    }
}
