using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Models.Overlay;
using RocoPilot.Rendering;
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
        Assert.IsTrue(effect.Properties.ContainsKey("refractStrengthPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("dispersion"));
        Assert.IsTrue(effect.Properties.ContainsKey("tintRgb"));
        Assert.IsTrue(effect.Properties.ContainsKey("accentRgb"));
    }

    [TestMethod]
    public void LiquidGlassRendererDrawsAntialiasedRefractedCapsuleOffscreen()
    {
        using var device = new CanvasDevice();
        using var backdrop = new CanvasRenderTarget(device, 400, 200, 96f);
        using (var ds = backdrop.CreateDrawingSession())
        {
            ds.Clear(Color.FromArgb(255, 24, 60, 140));
            ds.FillRectangle(0, 0, 200, 200, Color.FromArgb(255, 220, 90, 40));
            ds.FillRectangle(180, 0, 40, 200, Color.FromArgb(255, 250, 230, 80));
        }

        using var output = new CanvasRenderTarget(device, 274, 40, 96f);
        using var renderer = new LiquidGlassOverlayRenderer();
        bool drawn;
        using (var ds = output.CreateDrawingSession())
        {
            ds.Clear(Color.FromArgb(0, 0, 0, 0));
            drawn = renderer.Draw(
                ds,
                backdrop,
                sourceOriginX: 60,
                sourceOriginY: 80,
                targetWidthPx: 274,
                targetHeightPx: 40,
                cornerRadiusPx: 19,
                rasterizationScale: 1f,
                opacityPercent: 56,
                accentColor: Color.FromArgb(255, 244, 198, 125),
                isIsland: true);
        }

        Assert.IsTrue(drawn, "GPU liquid glass renderer should succeed offscreen.");
        var pixels = output.GetPixelBytes();
        // (0, 0) 在胶囊圆角外，必须全透明
        Assert.AreEqual(0, pixels[3], "Top-left corner outside rounded pill must be transparent.");
        // 中心点 (137, 20) 必须不透明且保留背景色信息
        var centerOffset = (20 * 274 + 137) * 4;
        Assert.IsTrue(pixels[centerOffset + 3] >= 250, $"Center pixel alpha should be opaque, got {pixels[centerOffset + 3]}.");
        Assert.IsTrue(pixels[centerOffset] + pixels[centerOffset + 1] + pixels[centerOffset + 2] > 60, "Center pixel should transmit backdrop color.");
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
