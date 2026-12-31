using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Seasonal;
using RocoPilot.Services;
using RocoPilot.Settings;
using RocoPilot.Tests.TestDoubles;

namespace RocoPilot.Tests;

[TestClass]
public sealed class SeasonalThemeTests
{
    [TestCleanup]
    public void Cleanup()
    {
        SeasonalThemeManager.UpdateState(SeasonalThemeState.Inactive);
    }

    [TestMethod]
    public void ResolveEventOnlyTriggersChristmasInsideConfiguredWindow()
    {
        Assert.AreEqual(SeasonalEvent.None, SeasonalThemeManager.ResolveEvent(new DateOnly(2026, 12, 21)));
        Assert.AreEqual(SeasonalEvent.Christmas, SeasonalThemeManager.ResolveEvent(new DateOnly(2026, 12, 22)));
        Assert.AreEqual(SeasonalEvent.Christmas, SeasonalThemeManager.ResolveEvent(new DateOnly(2026, 12, 25)));
        Assert.AreEqual(SeasonalEvent.Christmas, SeasonalThemeManager.ResolveEvent(new DateOnly(2026, 12, 31)));
        Assert.AreEqual(SeasonalEvent.Christmas, SeasonalThemeManager.ResolveEvent(new DateOnly(2027, 1, 1)));
        Assert.AreEqual(SeasonalEvent.Christmas, SeasonalThemeManager.ResolveEvent(new DateOnly(2027, 1, 3)));
        Assert.AreEqual(SeasonalEvent.None, SeasonalThemeManager.ResolveEvent(new DateOnly(2027, 1, 4)));
        Assert.AreEqual(SeasonalEvent.None, SeasonalThemeManager.ResolveEvent(new DateOnly(2026, 6, 15)));
    }

    [TestMethod]
    public void GetLaunchCoverAssetUriSwitchesOnlyWhenChristmasIsActive()
    {
        Assert.AreEqual(SeasonalThemeManager.DefaultLightCoverAssetUri, SeasonalThemeManager.GetLaunchCoverAssetUri(SeasonalEvent.None, isDark: false));
        Assert.AreEqual(SeasonalThemeManager.DefaultDarkCoverAssetUri, SeasonalThemeManager.GetLaunchCoverAssetUri(SeasonalEvent.None, isDark: true));
        Assert.AreEqual(SeasonalThemeManager.ChristmasLightCoverAssetUri, SeasonalThemeManager.GetLaunchCoverAssetUri(SeasonalEvent.Christmas, isDark: false));
        Assert.AreEqual(SeasonalThemeManager.ChristmasDarkCoverAssetUri, SeasonalThemeManager.GetLaunchCoverAssetUri(SeasonalEvent.Christmas, isDark: true));
    }

    [TestMethod]
    public async Task SeasonalThemeInitializePreservesUserPaletteAndHonorsDateWindow()
    {
        var store = new ControlledSettingsStore();
        var themeService = new ThemeSelectorService(store);
        await themeService.InitializeAsync();
        await themeService.SetAccentPaletteAsync(AppAccentPalette.Teal);

        var christmasState = SeasonalThemeManager.Initialize(clock: () => new DateOnly(2026, 12, 25));

        Assert.AreEqual(SeasonalEvent.Christmas, christmasState.ActiveEvent);
        Assert.AreEqual(2026, christmasState.EventYear);
        Assert.AreEqual(SeasonalEvent.Christmas, SeasonalThemeManager.CurrentState.ActiveEvent);
        Assert.AreEqual(AppAccentPalette.Teal, themeService.AccentPalette);

        var ordinaryState = SeasonalThemeManager.Initialize(clock: () => new DateOnly(2027, 1, 4));

        Assert.AreEqual(SeasonalThemeState.Inactive, ordinaryState);
        Assert.AreEqual(SeasonalThemeState.Inactive, SeasonalThemeManager.CurrentState);
        Assert.AreEqual(AppAccentPalette.Teal, themeService.AccentPalette);
    }

    [TestMethod]
    public void SnowfallLayoutEngineProducesPureSnowflakesAndSmoothEnvelope()
    {
        var subtleFirst = SnowfallLayoutEngine.GenerateFlakes(SnowfallDensity.Subtle);
        var subtleSecond = SnowfallLayoutEngine.GenerateFlakes(SnowfallDensity.Subtle);
        var cover = SnowfallLayoutEngine.GenerateFlakes(SnowfallDensity.Cover);

        CollectionAssert.AreEqual(subtleFirst.ToArray(), subtleSecond.ToArray());
        Assert.IsTrue(subtleFirst.Any(f => f.IsCrystal));
        Assert.IsTrue(subtleFirst.Any(f => !f.IsCrystal));
        Assert.IsTrue(cover.All(f => f.NormalizedX is > 0.0 and < 1.0));
        Assert.IsTrue(cover.All(f => f.InitialPhase is >= 0.05f and <= 0.95f));

        Assert.AreEqual(0f, SnowfallLayoutEngine.EvaluateOpacityEnvelope(0f), 0.0001f);
        Assert.AreEqual(0f, SnowfallLayoutEngine.EvaluateOpacityEnvelope(1f), 0.0001f);
        Assert.AreEqual(1f, SnowfallLayoutEngine.EvaluateOpacityEnvelope(0.5f), 0.0001f);
    }

    [TestMethod]
    public void SnowHeightfieldEngineAccumulatesPatchByPatchCoversEndsAndClearsOnShakeOff()
    {
        var engine = new SnowHeightfieldEngine(680, seed: 1225);

        Assert.IsTrue(engine.BucketCount >= 120);
        Assert.AreEqual(0f, engine.AverageFillRatio, 0.0001f);

        // 验证目标/显示双缓冲平滑追赶：落雪后显示高度先为 0，随后随 AdvanceDisplay 平滑递增至目标值
        Assert.IsTrue(engine.StepAccumulation(flakeLandings: 1));
        Assert.IsTrue(engine.StepAccumulation(flakeLandings: 1));
        Assert.AreEqual(0f, engine.MaxCurrentHeight, 0.0001f);
        Assert.IsTrue(engine.AdvanceDisplay(lerpFactor: 0.25f));
        var midMax = engine.MaxCurrentHeight;
        Assert.IsTrue(midMax > 0.05f);
        for (var step = 0; step < 30; step++)
        {
            engine.AdvanceDisplay(lerpFactor: 0.25f);
        }

        var patchHeights = engine.Heights.ToArray();
        Assert.IsTrue(patchHeights.Max() >= 0.30f && patchHeights.Max() > midMax);
        Assert.IsTrue(patchHeights.Any(h => h < 0.05f));

        engine.PrepopulateToRatio(0.35f);
        var earlyFill = engine.AverageFillRatio;
        Assert.IsTrue(earlyFill >= 0.34f && earlyFill < 0.58f);

        engine.PrepopulateToRatio(0.86f);
        var matureFill = engine.AverageFillRatio;
        Assert.IsTrue(matureFill > earlyFill && matureFill >= 0.85f);

        var heights = engine.Heights.ToArray();
        Assert.IsTrue(heights.All(h => float.IsFinite(h) && h >= 0f && h <= SnowHeightfieldEngine.MaxSnowHeight + 0.01f));

        var leftShoulder = AverageHeightInBand(engine, heights, 4f, 18f);
        var rightShoulder = AverageHeightInBand(engine, heights, 662f, 676f);
        Assert.IsTrue(leftShoulder > 1.3f, $"LeftShoulder={leftShoulder:F2}");
        Assert.IsTrue(rightShoulder > 1.3f, $"RightShoulder={rightShoulder:F2}");

        Assert.AreEqual(0f, SnowHeightfieldEngine.GetBorderBaselineOffset(100f, 680f, 10f), 0.0001f);
        Assert.IsTrue(SnowHeightfieldEngine.GetBorderBaselineOffset(2f, 680f, 10f) > 3.5f);
        Assert.IsTrue(SnowHeightfieldEngine.GetBorderBaselineOffset(678f, 680f, 10f) > 3.5f);

        var leftAvg = AverageHeightInBand(engine, heights, 20f, 180f);
        var centerAvg = AverageHeightInBand(engine, heights, 260f, 420f);
        var rightAvg = AverageHeightInBand(engine, heights, 500f, 660f);
        Assert.IsTrue(leftAvg > 2.2f && centerAvg > 2.2f && rightAvg > 2.2f);
        Assert.IsTrue(MathF.Abs(leftAvg - centerAvg) < 0.8f, $"Left={leftAvg:F2}, Center={centerAvg:F2}");
        Assert.IsTrue(MathF.Abs(rightAvg - centerAvg) < 0.8f, $"Right={rightAvg:F2}, Center={centerAvg:F2}");

        var snapshot = engine.SnapshotAndClear();
        Assert.IsTrue(snapshot.Max() > 2.8f);
        Assert.AreEqual(0f, engine.MaxCurrentHeight, 0.0001f);
        Assert.AreEqual(0f, engine.AverageFillRatio, 0.0001f);
    }

    [TestMethod]
    public void StringLightsLayoutEngineProducesFourSwagsAndWellSpacedBulbs()
    {
        var (swags, bulbs) = StringLightsLayoutEngine.GenerateLayout(700);

        Assert.AreEqual(4, swags.Count);
        Assert.IsTrue(bulbs.Count >= 16);
        Assert.IsTrue(bulbs.All(b => b.X is > 0 and < 700));
        Assert.IsTrue(bulbs.All(b => b.Y is >= 0 and <= 15.0));
        Assert.IsTrue(bulbs.Select(b => b.ColorIndex).Distinct().Count() >= 4);
        Assert.IsTrue(bulbs.Select(b => b.TwinkleGroup).Distinct().Count() == 3);
    }

    private static float AverageHeightInBand(SnowHeightfieldEngine engine, float[] heights, float minX, float maxX)
    {
        var samples = new List<float>();
        for (var i = 0; i < heights.Length; i++)
        {
            var x = engine.GetBucketX(i);
            if (x >= minX && x <= maxX)
            {
                samples.Add(heights[i]);
            }
        }

        Assert.IsTrue(samples.Count > 0);
        return samples.Average();
    }
}
