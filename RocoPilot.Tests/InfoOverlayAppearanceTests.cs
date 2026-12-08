using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Models.Overlay;

namespace RocoPilot.Tests;

[TestClass]
public sealed class InfoOverlayAppearanceTests
{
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
