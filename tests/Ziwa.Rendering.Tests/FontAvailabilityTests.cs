using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class FontAvailabilityTests
{
    [Fact]
    public void Availability_UsesActualNamesNotTheFallbackFace()
    {
        using var registry = new FontRegistry();
        const string missing = "Nonexistent Ziwa Test Font 314159";
        Assert.True(registry.IsFontFamilyAvailable(" cAiRo "));
        Assert.All(registry.GetAvailableFontFamilies(), name => Assert.True(registry.IsFontFamilyAvailable(name)));
        Assert.False(registry.IsFontFamilyAvailable(null));
        Assert.False(registry.IsFontFamilyAvailable("  "));
        Assert.Equal("Cairo", registry.ResolveFont(missing, 950).Family);
        Assert.False(registry.IsFontFamilyAvailable(missing));
    }

    [Fact]
    public void RichRun_UsesInstalledCollectionLargerThanTheHarfBuzzCopyLimit_WhenPresent()
    {
        using var registry = new FontRegistry();
        // MingLiU-ExtB is part of a 37 MB Windows collection. It is optional on headless hosts.
        const string family = "MingLiU-ExtB";
        using var installed = SKFontManager.Default.MatchFamily(family);
        if (installed is null || !installed.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase)) { return; }
        using var stream = installed.OpenStream();
        if (stream is null || stream.Length <= 32 * 1024 * 1024) { return; }

        var shaper = new HarfBuzzArabicShaper(registry);
        using var store = new AssetStore(registry, shaper);
        using var renderer = new SceneRenderer(store, shaper);
        const string sample = "WiWi Test";
        var node = new TextNode(NodeId.New(), "Label", new RectMm(10, 10, 120, 30), sample, "Cairo", 20, 400,
            ColorRgba.Black, StyleRuns: [new TextStyleRun(0, sample.Length, FontFamily: family)]);
        var fallback = node with { StyleRuns = [new TextStyleRun(0, sample.Length, FontFamily: "Cairo")] };
        Assert.Equal("Cairo", registry.ResolveFont(family, 400).Family);
        Assert.NotEqual(renderer.MeasureTextMetrics(fallback).TightWidthMm, renderer.MeasureTextMetrics(node).TightWidthMm);
    }
}
