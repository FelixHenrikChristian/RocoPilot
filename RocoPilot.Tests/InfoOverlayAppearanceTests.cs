using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Models.Overlay;
using RocoPilot.Rendering;
using RocoPilot.Services.Overlay;
using Windows.UI;

namespace RocoPilot.Tests;

[TestClass]
public sealed class InfoOverlayAppearanceTests
{
    [TestMethod]
    public void LiquidGlassHlslShaderCompilesAndBindsToWin2DPixelShaderEffect()
    {
        var bytecode = LiquidGlassShaderBytecode.GetBytecode();
        Assert.IsTrue(bytecode.Length > 100, "Compiled HLSL bytecode should be non-empty.");

        using var effect = new PixelShaderEffect(bytecode);
        Assert.IsTrue(effect.Properties.ContainsKey("widthPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("heightPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("cornerRadiusPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("bevelWidthPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("refractStrengthPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("dispersion"));
        Assert.IsTrue(effect.Properties.ContainsKey("tintOpacity"));
        Assert.IsTrue(effect.Properties.ContainsKey("bezelShine"));
        Assert.IsTrue(effect.Properties.ContainsKey("rimWidthPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("causticStrength"));
        Assert.IsTrue(effect.Properties.ContainsKey("tintRgb"));
    }

    [TestMethod]
    public void LiquidGlassRendererDrawsAntialiasedRefractedCapsuleFromRoiSnapshotOffscreen()
    {
        using var device = new CanvasDevice();
        // 模拟局部 ROI 纹理（尺寸按 64px 分桶，实际有效像素为 360x136，起点在捕获画面 (20, 40)）。
        using var roiTexture = new CanvasRenderTarget(device, 384, 192, 96f);
        using (var ds = roiTexture.CreateDrawingSession())
        {
            ds.Clear(Color.FromArgb(255, 24, 60, 140));
            ds.FillRectangle(0, 0, 180, 136, Color.FromArgb(255, 220, 90, 40));
            ds.FillRectangle(165, 0, 40, 136, Color.FromArgb(255, 250, 230, 80));
        }

        var snapshot = new OverlayBackdropSnapshot(
            roiTexture,
            CopiedOriginX: 20,
            CopiedOriginY: 40,
            CopiedWidth: 360,
            CopiedHeight: 136);

        using var output = new CanvasRenderTarget(device, 274, 40, 96f);
        using var renderer = new LiquidGlassOverlayRenderer();
        bool drawn;
        using (var ds = output.CreateDrawingSession())
        {
            ds.Clear(Color.FromArgb(0, 0, 0, 0));
            drawn = renderer.Draw(
                ds,
                snapshot,
                sourceOriginX: 60,
                sourceOriginY: 80,
                targetWidthPx: 274,
                targetHeightPx: 40,
                cornerRadiusPx: 19,
                rasterizationScale: 1f,
                opacityPercent: 56);
        }

        Assert.IsTrue(drawn, "GPU liquid glass renderer should succeed offscreen.");
        var pixels = output.GetPixelBytes();
        Assert.AreEqual(0, pixels[3], "Top-left corner outside rounded pill must be transparent.");
        var centerOffset = (20 * 274 + 137) * 4;
        Assert.IsTrue(pixels[centerOffset + 3] >= 250, $"Center pixel alpha should be opaque, got {pixels[centerOffset + 3]}.");
        Assert.IsTrue(pixels[centerOffset] + pixels[centerOffset + 1] + pixels[centerOffset + 2] > 40, "Center pixel should transmit backdrop color.");
    }

    [TestMethod]
    public void OverlayBackdropRoiClampingAndBucketingKeepSmallBoundedTextures()
    {
        var nearOrigin = OverlayBackdropGpuStore.ClampCopyRegion(
            new OverlayBackdropRegion(SourceOriginX: 10, SourceOriginY: 8, Width: 274, Height: 40, PaddingPx: 48),
            frameWidth: 1920,
            frameHeight: 1080);
        Assert.AreEqual(0, nearOrigin.X);
        Assert.AreEqual(0, nearOrigin.Y);
        Assert.AreEqual(332, nearOrigin.Width);
        Assert.AreEqual(96, nearOrigin.Height);

        var nearBottomRight = OverlayBackdropGpuStore.ClampCopyRegion(
            new OverlayBackdropRegion(SourceOriginX: 1700, SourceOriginY: 1000, Width: 300, Height: 120, PaddingPx: 40),
            frameWidth: 1920,
            frameHeight: 1080);
        Assert.AreEqual(1660, nearBottomRight.X);
        Assert.AreEqual(960, nearBottomRight.Y);
        Assert.AreEqual(260, nearBottomRight.Width);
        Assert.AreEqual(120, nearBottomRight.Height);

        Assert.AreEqual(64, OverlayBackdropGpuStore.ComputeBucketSize(1));
        Assert.AreEqual(64, OverlayBackdropGpuStore.ComputeBucketSize(64));
        Assert.AreEqual(128, OverlayBackdropGpuStore.ComputeBucketSize(65));
        Assert.AreEqual(384, OverlayBackdropGpuStore.ComputeBucketSize(332));
    }

    [TestMethod]
    public void OverlayMaterialResolutionSupportsNewEnumAndLegacyFallbacks()
    {
        Assert.AreEqual(
            InfoOverlayMaterial.LiquidGlass,
            InfoOverlayAppearance.ResolveMaterial(nameof(InfoOverlayMaterial.LiquidGlass), legacyLiquidGlassEnabled: false));
        Assert.AreEqual(
            InfoOverlayMaterial.LiquidGlass,
            InfoOverlayAppearance.ResolveMaterial("LiquidGlassDefault", legacyLiquidGlassEnabled: false));
        Assert.AreEqual(
            InfoOverlayMaterial.LiquidGlass,
            InfoOverlayAppearance.ResolveMaterial("LiquidGlassTuned", legacyLiquidGlassEnabled: false));
        Assert.AreEqual(
            InfoOverlayMaterial.ClassicObsidian,
            InfoOverlayAppearance.ResolveMaterial(null, legacyLiquidGlassEnabled: false));
        Assert.AreEqual(
            InfoOverlayMaterial.LiquidGlass,
            InfoOverlayAppearance.ResolveMaterial("UnknownValue", legacyLiquidGlassEnabled: true));
        Assert.AreEqual(
            InfoOverlayAppearance.DefaultMaterial,
            InfoOverlayAppearance.ResolveMaterial(null, legacyLiquidGlassEnabled: null));
        Assert.IsFalse(InfoOverlayAppearance.IsLiquidGlass(InfoOverlayMaterial.ClassicObsidian));
        Assert.IsTrue(InfoOverlayAppearance.IsLiquidGlass(InfoOverlayMaterial.LiquidGlass));
    }

    [TestMethod]
    public void OpacityClampsToAllowedRangeAndScalesGlassAlphaMonotonically()
    {
        Assert.AreEqual(InfoOverlayAppearance.MinOpacityPercent, InfoOverlayAppearance.ClampOpacityPercent(10));
        Assert.AreEqual(InfoOverlayAppearance.MaxOpacityPercent, InfoOverlayAppearance.ClampOpacityPercent(100));
        Assert.AreEqual(72, InfoOverlayAppearance.ClampOpacityPercent(72));

        var low = InfoOverlayAppearance.ResolveGlassBackgroundColors(InfoOverlayAppearance.MinOpacityPercent, isIsland: false);
        var defaultPanel = InfoOverlayAppearance.ResolveGlassBackgroundColors(InfoOverlayAppearance.DefaultOpacityPercent, isIsland: false);
        var high = InfoOverlayAppearance.ResolveGlassBackgroundColors(InfoOverlayAppearance.MaxOpacityPercent, isIsland: false);
        var defaultIsland = InfoOverlayAppearance.ResolveGlassBackgroundColors(InfoOverlayAppearance.DefaultOpacityPercent, isIsland: true);

        Assert.IsTrue(low.Top.A < defaultPanel.Top.A);
        Assert.IsTrue(defaultPanel.Top.A < high.Top.A);
        Assert.IsTrue(defaultIsland.Top.A >= defaultPanel.Top.A);
        Assert.IsTrue(defaultIsland.Bottom.A <= defaultIsland.Top.A);
    }

    [TestMethod]
    public void IslandExpandSpringOvershootsGentlyAndSettlesExactlyAtTarget()
    {
        Assert.AreEqual(0.0, InfoOverlayAppearance.EvaluateIslandSpring(0, isExpanding: true), 1e-6);
        Assert.AreEqual(1.0, InfoOverlayAppearance.EvaluateIslandSpring(1, isExpanding: true), 1e-6);

        var peakExpand = Enumerable.Range(1, 99)
            .Select(step => InfoOverlayAppearance.EvaluateIslandSpring(step / 100.0, isExpanding: true))
            .Max();
        Assert.IsTrue(peakExpand > 1.01 && peakExpand < 1.12, $"Unexpected expand overshoot peak: {peakExpand}");

        var mid = InfoOverlayAppearance.EvaluateIslandFrame(
            InfoOverlayAppearance.CollapsedIslandWidth, InfoOverlayAppearance.ExpandedIslandWidth,
            InfoOverlayAppearance.CollapsedIslandHeight, InfoOverlayAppearance.ExpandedIslandHeight,
            InfoOverlayAppearance.CollapsedCornerRadius, InfoOverlayAppearance.ExpandedCornerRadius,
            normalizedTime: 0.45, isExpanding: true);
        Assert.IsTrue(mid.Width > InfoOverlayAppearance.ExpandedIslandWidth);
        Assert.IsTrue(mid.Height > InfoOverlayAppearance.ExpandedIslandHeight);
        Assert.AreEqual(InfoOverlayAppearance.ExpandedCornerRadius, mid.InnerCornerRadius, 0.5);

        var settled = InfoOverlayAppearance.EvaluateIslandFrame(
            InfoOverlayAppearance.CollapsedIslandWidth, InfoOverlayAppearance.ExpandedIslandWidth,
            InfoOverlayAppearance.CollapsedIslandHeight, InfoOverlayAppearance.ExpandedIslandHeight,
            InfoOverlayAppearance.CollapsedCornerRadius, InfoOverlayAppearance.ExpandedCornerRadius,
            normalizedTime: 1.0, isExpanding: true);
        Assert.AreEqual(InfoOverlayAppearance.ExpandedIslandWidth, settled.Width, 1e-6);
        Assert.AreEqual(InfoOverlayAppearance.ExpandedIslandHeight, settled.Height, 1e-6);
        Assert.AreEqual(InfoOverlayAppearance.ExpandedCornerRadius, settled.InnerCornerRadius, 1e-6);
    }

    [TestMethod]
    public void IslandCollapseSpringNeverShrinksBelowMinimumCapsuleBounds()
    {
        for (var step = 0; step <= 100; step++)
        {
            var frame = InfoOverlayAppearance.EvaluateIslandFrame(
                InfoOverlayAppearance.ExpandedIslandWidth, InfoOverlayAppearance.CollapsedIslandWidth,
                InfoOverlayAppearance.ExpandedIslandHeight, InfoOverlayAppearance.CollapsedIslandHeight,
                InfoOverlayAppearance.ExpandedCornerRadius, InfoOverlayAppearance.CollapsedCornerRadius,
                normalizedTime: step / 100.0, isExpanding: false);

            Assert.IsTrue(frame.Width >= InfoOverlayAppearance.CollapsedIslandWidth);
            Assert.IsTrue(frame.Height >= InfoOverlayAppearance.CollapsedIslandHeight);
            Assert.IsTrue(frame.InnerCornerRadius >= InfoOverlayAppearance.CollapsedCornerRadius);
            Assert.IsTrue(frame.InnerCornerRadius <= InfoOverlayAppearance.ExpandedCornerRadius);
        }
    }
}
