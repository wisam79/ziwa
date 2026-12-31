using System.Collections.Immutable;
using System.Xml.Linq;
using Xunit;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Tests;

public sealed class PhysicalGridAndStickerDomainTests
{
    [Fact]
    public void PhysicalGridBuilder_PropertyFuzz280Cases_NeverExitsPaperOrProducesBelow1Mm()
    {
        var rng = new Random(20261125);
        GridAlignment9[] alignments = Enum.GetValues<GridAlignment9>();

        for (int i = 0; i < 280; i++)
        {
            double pageW = i switch
            {
                0 => 40.0,
                1 => 10.0,
                2 => 2.0,
                _ => 20.0 + (rng.NextDouble() * 400.0),
            };
            double pageH = i switch
            {
                0 => 40.0,
                1 => 10.0,
                2 => 2.0,
                _ => 20.0 + (rng.NextDouble() * 400.0),
            };

            int rows = i == 0 ? 200 : rng.Next(1, 35);
            int cols = i == 0 ? 200 : rng.Next(1, 35);
            double cellW = i == 3 ? double.NaN : (rng.NextDouble() * 120.0) - 10.0;
            double cellH = i == 4 ? double.PositiveInfinity : (rng.NextDouble() * 120.0) - 10.0;
            double gapX = i == 5 ? -5.0 : rng.NextDouble() * 30.0;
            double gapY = i == 6 ? double.NaN : rng.NextDouble() * 30.0;
            double margin = i == 7 ? 500.0 : (rng.NextDouble() * 80.0) - 5.0;
            CollageSizingMode sizing = (i % 2 == 0) ? CollageSizingMode.FixedPhysicalCellMm : CollageSizingMode.FitGridToPaper;
            GridAlignment9 align = alignments[i % alignments.Length];

            ImmutableArray<MixedRowBandSpec> mixed = (i % 10 == 0)
                ? [new MixedRowBandSpec(rng.Next(1, 8), 40.0, 60.0, rng.Next(1, 3)), new MixedRowBandSpec(rng.Next(1, 10), 30.0, 40.0, rng.Next(1, 4))]
                : (i % 10 == 5)
                    ? [new MixedRowBandSpec(rng.Next(1, 4), 40.0, 60.0, rng.Next(1, 8)), new MixedRowBandSpec(rng.Next(1, 4), 30.0, 40.0, rng.Next(1, 10))]
                    : default;
            MixedBandsOrientation mixedOrientation = i % 10 == 5
                ? MixedBandsOrientation.VerticalColumns
                : MixedBandsOrientation.HorizontalRows;

            var spec = new CollageGridSpec($"fuzz-{i}", sizing, rows, cols, cellW, cellH, gapX, gapY, margin, align, mixed, MixedOrientation: mixedOrientation);
            ImmutableArray<RectMm> rects = PhysicalGridBuilder.BuildSlotRects(pageW, pageH, spec);

            Assert.NotEmpty(rects);
            foreach (RectMm r in rects)
            {
                Assert.True(double.IsFinite(r.X) && double.IsFinite(r.Y) && double.IsFinite(r.Width) && double.IsFinite(r.Height));
                Assert.True(r.Width >= PhysicalGridBuilder.MinCellSizeMm - 1e-6, $"Case {i}: Width {r.Width} < 1mm on page {pageW}x{pageH}");
                Assert.True(r.Height >= PhysicalGridBuilder.MinCellSizeMm - 1e-6, $"Case {i}: Height {r.Height} < 1mm on page {pageW}x{pageH}");
                Assert.True(r.X >= -1e-6 && r.Y >= -1e-6, $"Case {i}: Negative origin ({r.X}, {r.Y})");
                Assert.True(r.Right <= pageW + 1e-6, $"Case {i}: Right {r.Right} > PageW {pageW}");
                Assert.True(r.Bottom <= pageH + 1e-6, $"Case {i}: Bottom {r.Bottom} > PageH {pageH}");
            }
        }
    }

    [Fact]
    public void CollagePresets_BuildExactPhysicalSizesOnStandardSheets()
    {
        ImmutableArray<RectMm> official = PhysicalGridBuilder.BuildSlotRects(101.6, 152.4, CollagePresets.IdOfficial40x60);
        Assert.Equal(4, official.Length);
        Assert.All(official, r =>
        {
            Assert.Equal(40.0, r.Width, precision: 6);
            Assert.Equal(60.0, r.Height, precision: 6);
        });

        ImmutableArray<RectMm> mixed = PhysicalGridBuilder.BuildSlotRects(148.0, 210.0, CollagePresets.MixedIdentitySheet);
        Assert.Equal(11, mixed.Length); // 3 top (40x60) + 8 bottom (30x40)

        CollageLayoutModel reflowed = PhysicalGridBuilder.BuildOrReflowLayout(101.6, 152.4, CollagePresets.IdOfficial40x60);
        var page = new PageModel(PageId.New(), "شيت", 101.6, 152.4, 0, 3, new SolidBackground(ColorRgba.White), [], reflowed);
        var doc = new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [page], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);
        Assert.True(SchemaValidator.ValidateDocument(doc).IsValid);

        // Creative hero mixed preset in FitGridToPaper expands proportionally to fill the page
        ImmutableArray<RectMm> heroRects = PhysicalGridBuilder.BuildSlotRects(148.0, 210.0, CollagePresets.CreativeHeroTop1x2);
        Assert.Equal(3, heroRects.Length);
        Assert.True(heroRects[0].Width > heroRects[1].Width);
        Assert.True(heroRects[2].Bottom > 180.0);

        // ComputeMaxFittingSpec maximizes sheet yield with physical size preserved
        CollageGridSpec packedA4 = PhysicalGridBuilder.ComputeMaxFittingSpec(210.0, 297.0, CollagePresets.IdOfficial40x60, allowCellTranspose: true);
        Assert.Equal(18, packedA4.Rows * packedA4.Columns);
        ImmutableArray<RectMm> packedRects = PhysicalGridBuilder.BuildSlotRects(210.0, 297.0, packedA4);
        Assert.Equal(18, packedRects.Length);
        Assert.All(packedRects, r =>
        {
            Assert.Equal(60.0, r.Width, precision: 6);
            Assert.Equal(40.0, r.Height, precision: 6);
        });
    }

    [Fact]
    public void VerticalMixedBands_HeroSidePreset_BuildsTallLeftCellPlusStackedRightCells()
    {
        ImmutableArray<RectMm> rects = PhysicalGridBuilder.BuildSlotRects(210.0, 297.0, CollagePresets.CreativeHeroSide1x2);

        Assert.Equal(3, rects.Length);
        Assert.All(rects, r =>
        {
            Assert.True(r.X >= -1e-6 && r.Y >= -1e-6);
            Assert.True(r.Right <= 210.0 + 1e-6);
            Assert.True(r.Bottom <= 297.0 + 1e-6);
        });

        RectMm hero = rects[0];
        RectMm rightTop = rects[1];
        RectMm rightBottom = rects[2];
        Assert.True(hero.Height > rightTop.Height * 1.5);
        Assert.True(hero.X < rightTop.X);
        Assert.True(rightTop.X == rightBottom.X);
        Assert.True(rightBottom.Y > rightTop.Y);
        Assert.True(hero.Height > 250.0);

        CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(210.0, 297.0, CollagePresets.CreativeHeroSide1x2);
        var page = new PageModel(PageId.New(), "Hero جانبي", 210.0, 297.0, 0, 3, new SolidBackground(ColorRgba.White), [], layout);
        var doc = new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [page], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);
        Assert.True(SchemaValidator.ValidateDocument(doc).IsValid);
    }

    [Fact]
    public void CollageSlot_FineRotationAndOpacity_ValidatorEnforcesRanges()
    {
        CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(101.6, 152.4, CollagePresets.IdOfficial40x60);

        ZiwaDocument WithSlot(CollageSlot slot)
        {
            var page = new PageModel(PageId.New(), "شيت", 101.6, 152.4, 0, 3, new SolidBackground(ColorRgba.White), [], layout with { Slots = [slot, .. layout.Slots.Skip(1)] });
            return new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [page], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);
        }

        CollageSlot valid = layout.Slots[0] with { RotationDeg = -12.5, Opacity = 0.55 };
        Assert.True(SchemaValidator.ValidateDocument(WithSlot(valid)).IsValid);
        Assert.Equal(0.55, valid.EffectiveOpacity, precision: 6);
        Assert.Equal(-12.5, valid.TotalRotationDeg, precision: 6);

        CollageSlot badRotation = layout.Slots[0] with { RotationDeg = 270.0 };
        Assert.False(SchemaValidator.ValidateDocument(WithSlot(badRotation)).IsValid);

        CollageSlot badOpacity = layout.Slots[0] with { Opacity = 1.4 };
        Assert.False(SchemaValidator.ValidateDocument(WithSlot(badOpacity)).IsValid);

        var badOrientationSpec = CollagePresets.CreativeHeroSide1x2 with { MixedOrientation = (MixedBandsOrientation)99 };
        CollageLayoutModel badLayout = PhysicalGridBuilder.BuildOrReflowLayout(210.0, 297.0, badOrientationSpec);
        var badPage = new PageModel(PageId.New(), "سيئ", 210.0, 297.0, 0, 3, new SolidBackground(ColorRgba.White), [], badLayout);
        var badDoc = new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [badPage], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);
        Assert.False(SchemaValidator.ValidateDocument(badDoc).IsValid);
    }

    [Fact]
    public void CollageCellLayoutEngine_SplitMergeDeleteDividerMoveEqualizeMirrorAndFuzz_StayInsidePaperAndValid()
    {
        // Start from 2x2 FitGridToPaper
        CollageGridSpec baseSpec = CollagePresets.Custom2x2Fit;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(210.0, 297.0, baseSpec);
        Assert.Equal(4, materialized.CustomCells.Length);

        // Split slot 0 vertically -> 5 cells
        Assert.True(CollageCellLayoutEngine.TrySplitCell(materialized.CustomCells, 0, CollageSplitAxis.Vertical, 0.5, out ImmutableArray<NormalizedCellSpec> afterSplit, out int insertedIdx));
        Assert.Equal(5, afterSplit.Length);
        Assert.Equal(1, insertedIdx);

        // Merge cell 0 with right neighbor (cell 1) -> back to 4 cells
        Assert.True(CollageCellLayoutEngine.TryMergeCells(afterSplit, 0, CollageMergeDirection.Right, out ImmutableArray<NormalizedCellSpec> afterMerge, out ImmutableArray<int> removed));
        Assert.Equal(4, afterMerge.Length);
        Assert.Single(removed);
        Assert.Equal(0.5, afterMerge[0].Right, precision: 5);

        // Merge top-left (0) with bottom-left (2) -> 3 cells (tall hero on left + 2 stacked on right)
        Assert.True(CollageCellLayoutEngine.TryMergeCells(afterMerge, 0, CollageMergeDirection.Down, out ImmutableArray<NormalizedCellSpec> heroCells, out _));
        Assert.Equal(3, heroCells.Length);
        Assert.Equal(1.0, heroCells[0].Bottom, precision: 5);

        // Find vertical divider between hero (left) and stacked cells (right), move with magnetic snap near 1/3
        CollageGridSpec heroSpec = materialized with { CustomCells = heroCells };
        ImmutableArray<CollageDividerSegment> dividers = CollageCellLayoutEngine.FindDividers(210.0, 297.0, heroSpec);
        CollageDividerSegment vDiv = Assert.Single(dividers, d => d.Axis == CollageSplitAxis.Vertical);
        DividerMoveResult snapped = CollageCellLayoutEngine.MoveDivider(heroCells, vDiv, 0.34, snapToGuides: true, dividers);
        Assert.NotNull(snapped.SnapGuideNorm);
        Assert.Equal(1.0 / 3.0, snapped.AppliedPositionNorm, precision: 4);

        // Center divider restores 50/50
        DividerMoveResult centered = CollageCellLayoutEngine.CenterDivider(snapped.Cells, vDiv with { PositionNorm = snapped.AppliedPositionNorm });
        Assert.Equal(0.5, centered.AppliedPositionNorm, precision: 4);

        // Mirror horizontal moves hero from left [0..0.5] to right [0.5..1.0]
        ImmutableArray<NormalizedCellSpec> mirrored = CollageCellLayoutEngine.MirrorHorizontal(centered.Cells);
        Assert.Equal(0.5, mirrored[0].Left, precision: 4);
        Assert.Equal(1.0, mirrored[0].Right, precision: 4);

        // Delete top-left cell in mirrored layout expands its neighbor cleanly
        Assert.True(CollageCellLayoutEngine.TryDeleteCell(mirrored, 1, out ImmutableArray<NormalizedCellSpec> afterDelete));
        Assert.Equal(2, afterDelete.Length);

        // Equalize restores uniform track positions
        ImmutableArray<NormalizedCellSpec> uneven =
        [
            new NormalizedCellSpec(0.0, 0.0, 0.2, 1.0),
            new NormalizedCellSpec(0.2, 0.0, 1.0, 1.0),
        ];
        ImmutableArray<NormalizedCellSpec> equalized = CollageCellLayoutEngine.EqualizeCells(uneven);
        Assert.Equal(0.5, equalized[0].Right, precision: 6);
        Assert.Equal(0.5, equalized[1].Left, precision: 6);

        // Validate all new custom-cell presets on A4 and 4x6
        foreach (CollageGridSpec preset in CollagePresets.All)
        {
            CollageLayoutModel built = PhysicalGridBuilder.BuildOrReflowLayout(210.0, 297.0, preset);
            var page = new PageModel(PageId.New(), preset.PresetId, 210.0, 297.0, 0, 3, new SolidBackground(ColorRgba.White), [], built);
            var doc = new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [page], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);
            Assert.True(SchemaValidator.ValidateDocument(doc).IsValid, $"Preset {preset.PresetId} failed validation.");
        }

        // Reject invalid CustomCells in SchemaValidator
        CollageGridSpec invalidCustom = baseSpec with { CustomCells = [new NormalizedCellSpec(0.6, 0.0, 0.4, 1.0)] };
        CollageLayoutModel invalidLayout = new(invalidCustom, [new CollageSlot(SlotId.New(), 0, new RectMm(5, 5, 50, 50))], []);
        var invalidPage = new PageModel(PageId.New(), "سيئ", 210.0, 297.0, 0, 3, new SolidBackground(ColorRgba.White), [], invalidLayout);
        var invalidDoc = new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [invalidPage], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);
        Assert.False(SchemaValidator.ValidateDocument(invalidDoc).IsValid);

        // Fuzz 120 random split/move/gap/margin/page scenarios
        var rng = new Random(20261221);
        for (int i = 0; i < 120; i++)
        {
            double pageW = 30.0 + (rng.NextDouble() * 260.0);
            double pageH = 30.0 + (rng.NextDouble() * 320.0);
            ImmutableArray<NormalizedCellSpec> cells = [new NormalizedCellSpec(0.0, 0.0, 1.0, 1.0)];
            int splits = rng.Next(1, 7);
            for (int s = 0; s < splits; s++)
            {
                int pick = rng.Next(cells.Length);
                CollageSplitAxis axis = rng.Next(2) == 0 ? CollageSplitAxis.Vertical : CollageSplitAxis.Horizontal;
                double ratio = 0.25 + (rng.NextDouble() * 0.5);
                if (CollageCellLayoutEngine.TrySplitCell(cells, pick, axis, ratio, out ImmutableArray<NormalizedCellSpec> next, out _))
                {
                    cells = next;
                }
            }

            CollageGridSpec fuzzSpec = baseSpec with
            {
                SizingMode = i % 2 == 0 ? CollageSizingMode.FitGridToPaper : CollageSizingMode.FixedPhysicalCellMm,
                GapXMm = rng.NextDouble() * 18.0,
                GapYMm = rng.NextDouble() * 18.0,
                MarginMm = rng.NextDouble() * 25.0,
                CustomCells = cells,
            };

            ImmutableArray<RectMm> rects = PhysicalGridBuilder.BuildSlotRects(pageW, pageH, fuzzSpec);
            Assert.Equal(cells.Length, rects.Length);
            foreach (RectMm r in rects)
            {
                Assert.True(r.Width >= PhysicalGridBuilder.MinCellSizeMm - 1e-6);
                Assert.True(r.Height >= PhysicalGridBuilder.MinCellSizeMm - 1e-6);
                Assert.True(r.X >= -1e-6 && r.Y >= -1e-6);
                Assert.True(r.Right <= pageW + 1e-6);
                Assert.True(r.Bottom <= pageH + 1e-6);
            }
        }
    }

    [Fact]
    public void OklchPaletteGenerator_AlwaysAchievesWcagContrast()
    {
        for (int seed = 1; seed <= 100; seed++)
        {
            StickerPalette palette = OklchPaletteGenerator.GenerateSmartRandomPalette(seed);
            double primaryContrast = OklchPaletteGenerator.ComputeContrastRatio(palette.TextOnPrimary, palette.Primary);
            double surfaceContrast = OklchPaletteGenerator.ComputeContrastRatio(palette.TextOnSurface, palette.SurfaceBackground);

            Assert.True(primaryContrast >= 4.5, $"Seed {seed} primary contrast {primaryContrast:0.00} < 4.5");
            Assert.True(surfaceContrast >= 4.5, $"Seed {seed} surface contrast {surfaceContrast:0.00} < 4.5");
        }
    }

    [Fact]
    public void ParametricStickerCatalog_GeneratesValidXmlAcrossAllTemplatesEvenWithSpecialCharacters()
    {
        foreach (StickerTemplateDefinition def in ParametricStickerCatalog.All)
        {
            ImmutableDictionary<string, string> trickyFields = def.Fields
                .ToImmutableDictionary(f => f.Key, f => $"{f.DefaultValue} <tag>&\"'");

            var node = new StickerNode(
                NodeId.New(),
                def.TitleAr,
                new RectMm(10, 10, def.DefaultWidthMm, def.DefaultHeightMm),
                def.Id,
                trickyFields,
                def.DefaultPalette);

            string svgXml = ParametricStickerCatalog.BuildSvgXml(node);
            XDocument parsed = XDocument.Parse(svgXml);
            Assert.Equal("svg", parsed.Root?.Name.LocalName);
            Assert.Contains("&lt;tag&gt;&amp;", svgXml, StringComparison.Ordinal);
            Assert.Contains(parsed.Descendants(), el => el.Value.Contains("<tag>&\"'", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void OklchHarmonyModesCuratedPresetsAndInvert_AlwaysAchieveWcagContrast()
    {
        foreach (StickerHarmonyMode mode in Enum.GetValues<StickerHarmonyMode>())
        {
            for (int seed = 1; seed <= 25; seed++)
            {
                StickerPalette palette = OklchPaletteGenerator.GenerateSmartRandomPalette(seed, mode);
                Assert.True(OklchPaletteGenerator.ComputeContrastRatio(palette.TextOnPrimary, palette.Primary) >= 4.5);
                Assert.True(OklchPaletteGenerator.ComputeContrastRatio(palette.TextOnSurface, palette.SurfaceBackground) >= 4.5);

                StickerPalette inverted = OklchPaletteGenerator.InvertSurfaceAndPrimary(palette);
                Assert.Equal(palette.SurfaceBackground, inverted.Primary);
                Assert.Equal(palette.Primary, inverted.SurfaceBackground);
                Assert.True(OklchPaletteGenerator.ComputeContrastRatio(inverted.TextOnPrimary, inverted.Primary) >= 4.5);
                Assert.True(OklchPaletteGenerator.ComputeContrastRatio(inverted.TextOnSurface, inverted.SurfaceBackground) >= 4.5);
            }
        }

        Assert.Equal(6, OklchPaletteGenerator.CuratedPresets.Length);
        foreach (StickerPalettePreset preset in OklchPaletteGenerator.CuratedPresets)
        {
            Assert.True(OklchPaletteGenerator.ComputeContrastRatio(preset.Palette.TextOnPrimary, preset.Palette.Primary) >= 4.5);
            Assert.True(OklchPaletteGenerator.ComputeContrastRatio(preset.Palette.TextOnSurface, preset.Palette.SurfaceBackground) >= 4.5);
        }
    }

    [Fact]
    public void ParametricStickerCatalog_ExtendedAllTemplatesEmitAutoFitAndCustomFont()
    {
        Assert.Equal(4, ParametricStickerCatalog.All.Length);
        Assert.Equal(15, ParametricStickerCatalog.ExtendedAll.Length);

        foreach (StickerTemplateDefinition def in ParametricStickerCatalog.ExtendedAll)
        {
            var node = new StickerNode(
                NodeId.New(),
                def.TitleAr,
                new RectMm(10, 10, def.DefaultWidthMm, def.DefaultHeightMm),
                def.Id,
                def.Fields.ToImmutableDictionary(f => f.Key, f => f.DefaultValue),
                def.DefaultPalette,
                FontFamily: "Tajawal");

            string svgXml = ParametricStickerCatalog.BuildSvgXml(node);
            XDocument parsed = XDocument.Parse(svgXml);
            Assert.Equal("svg", parsed.Root?.Name.LocalName);

            List<XElement> textEls = parsed.Descendants()
                .Where(e => e.Name.LocalName == "text")
                .ToList();
            Assert.NotEmpty(textEls);
            Assert.All(textEls, el =>
            {
                Assert.Contains("Tajawal", el.Attribute("font-family")?.Value ?? string.Empty, StringComparison.Ordinal);
                Assert.False(string.IsNullOrWhiteSpace(el.Attribute("data-max-width")?.Value));
            });
        }
    }

    [Fact]
    public void StickerCodeMath_ValidatesAndNormalizesEan13WithArabicIndicDigits()
    {
        string ascii = StickerCodeMath.NormalizeDigits("٦٢٨١٠٠٠١٢٣٤٥");
        Assert.Equal("628100012345", ascii);
        int check = StickerCodeMath.ComputeEan13CheckDigit(ascii);
        string ean13 = ascii + check;
        Assert.Equal(13, ean13.Length);
        Assert.True(StickerCodeMath.IsValidEan13(ean13));
        Assert.False(StickerCodeMath.IsValidEan13(ascii + ((check + 1) % 10)));
    }
}
