using System.Numerics;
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
        Assert.IsTrue(effect.Properties.ContainsKey("glowAmount"));
        Assert.IsTrue(effect.Properties.ContainsKey("glowRadiusPx"));
        Assert.IsTrue(effect.Properties.ContainsKey("lightAxis"));
        Assert.IsTrue(effect.Properties.ContainsKey("tintRgb"));
        Assert.IsTrue(effect.Properties.ContainsKey("glowTintRgb"));
    }

    [TestMethod]
    public void LiquidGlassRendererDrawsAntialiasedRefractedCapsuleAndRespondsToGlowPulse()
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

        byte[] RenderWithDynamics(int tintPercent, double blurPx, LiquidGlassDynamicFrame dynamicFrame)
        {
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
                    tintPercent: tintPercent,
                    blurPx: blurPx,
                    dynamicFrame: dynamicFrame);
            }

            Assert.IsTrue(drawn, "GPU liquid glass renderer should succeed offscreen.");
            return output.GetPixelBytes();
        }

        var sharpClearPixels = RenderWithDynamics(tintPercent: 0, blurPx: 0.0, LiquidGlassDynamicFrame.Resting);
        Assert.AreEqual(0, sharpClearPixels[3], "Top-left corner outside rounded pill must be transparent.");
        var centerOffset = (20 * 274 + 137) * 4;
        Assert.IsTrue(sharpClearPixels[centerOffset + 3] >= 250, $"Center pixel alpha should be opaque, got {sharpClearPixels[centerOffset + 3]}.");

        var restingPixels = RenderWithDynamics(tintPercent: 32, blurPx: 2.0, LiquidGlassDynamicFrame.Resting);
        var restingLuma = restingPixels[centerOffset] + restingPixels[centerOffset + 1] + restingPixels[centerOffset + 2];
        var clearLuma = sharpClearPixels[centerOffset] + sharpClearPixels[centerOffset + 1] + sharpClearPixels[centerOffset + 2];
        Assert.IsTrue(clearLuma > restingLuma + 20, $"0% tint should be brighter than 32% dark tint ({clearLuma} vs {restingLuma}).");

        var pulsedPixels = RenderWithDynamics(
            tintPercent: 32,
            blurPx: 2.0,
            new LiquidGlassDynamicFrame(
                LightAxis: Vector2.Normalize(new Vector2(0.2f, 1.0f)),
                GlowAmount: 1.4f,
                GlowRadiusPx: 220f,
                GlowTintRgb: new Vector3(1.0f, 0.85f, 0.45f)));
        var pulsedLuma = pulsedPixels[centerOffset] + pulsedPixels[centerOffset + 1] + pulsedPixels[centerOffset + 2];
        Assert.IsTrue(pulsedLuma > restingLuma + 15, $"Internal glow pulse should brighten center pixel ({restingLuma} -> {pulsedLuma}).");
    }

    [TestMethod]
    public void LiquidGlassTintAndBlurClampAndSnapCleanly()
    {
        Assert.AreEqual(0, InfoOverlayAppearance.ClampLiquidGlassTintPercent(-10));
        Assert.AreEqual(80, InfoOverlayAppearance.ClampLiquidGlassTintPercent(120));
        Assert.AreEqual(24, InfoOverlayAppearance.ClampLiquidGlassTintPercent(24));

        Assert.AreEqual(0.0, InfoOverlayAppearance.ClampLiquidGlassBlurPx(-2.0), 1e-6);
        Assert.AreEqual(6.0, InfoOverlayAppearance.ClampLiquidGlassBlurPx(12.0), 1e-6);
        Assert.AreEqual(1.5, InfoOverlayAppearance.ClampLiquidGlassBlurPx(1.6), 1e-6);
        Assert.AreEqual(InfoOverlayAppearance.DefaultLiquidGlassBlurPx, InfoOverlayAppearance.ClampLiquidGlassBlurPx(double.NaN), 1e-6);
    }

    [TestMethod]
    public void IslandPhysicsMotionExpandsReversesSmoothlyAndExecutesCollapseWaistRebound()
    {
        var motion = new InfoOverlayIslandMotionController();
        _ = motion.SetTarget(isExpanded: true, hasPendingShinyBadge: false, contentChangedWhileExpanded: false, motionEnabled: true);
        Assert.IsTrue(motion.IsAnimating);

        double maxWidth = 0;
        var expandedFrame = motion.CurrentFrame;
        for (var i = 0; i < 120 && motion.IsAnimating; i++)
        {
            expandedFrame = motion.Step(1.0 / 60.0);
            maxWidth = Math.Max(maxWidth, expandedFrame.Width);
        }

        Assert.IsFalse(motion.IsAnimating, "Expand spring should settle cleanly.");
        Assert.IsTrue(maxWidth >= InfoOverlayAppearance.ExpandedIslandWidth, "Expand should reach or gently overshoot target width.");
        Assert.AreEqual(InfoOverlayAppearance.ExpandedIslandWidth, expandedFrame.Width, 0.25);
        Assert.AreEqual(InfoOverlayAppearance.ExpandedIslandHeight, expandedFrame.Height, 0.25);
        Assert.AreEqual(1.0, expandedFrame.DetailOpacity, 0.02);

        // 收起时应出现短暂束腰回弹（宽度一度低于紧凑宽度），最终稳稳收敛回紧凑尺寸。
        _ = motion.SetTarget(isExpanded: false, hasPendingShinyBadge: false, contentChangedWhileExpanded: false, motionEnabled: true);
        Assert.IsTrue(motion.IsAnimating);
        var minCollapseWidth = double.MaxValue;
        var collapsedFrame = motion.CurrentFrame;
        for (var i = 0; i < 150 && motion.IsAnimating; i++)
        {
            collapsedFrame = motion.Step(1.0 / 60.0);
            minCollapseWidth = Math.Min(minCollapseWidth, collapsedFrame.Width);
        }

        Assert.IsFalse(motion.IsAnimating, "Collapse spring should settle cleanly.");
        Assert.IsTrue(
            minCollapseWidth < InfoOverlayAppearance.CollapsedIslandWidth - 2.0,
            $"Collapse should include waist pinch below compact width, min={minCollapseWidth:F2}.");
        Assert.AreEqual(InfoOverlayAppearance.CollapsedIslandWidth, collapsedFrame.Width, 0.25);
        Assert.AreEqual(InfoOverlayAppearance.CollapsedIslandHeight, collapsedFrame.Height, 0.25);
        Assert.IsFalse(collapsedFrame.ShowDetails);

        // 减弱动态效果模式下必须直接到位且不启动动画。
        var snapped = motion.SetTarget(isExpanded: true, hasPendingShinyBadge: false, contentChangedWhileExpanded: false, motionEnabled: false);
        Assert.IsFalse(motion.IsAnimating);
        Assert.AreEqual(InfoOverlayAppearance.ExpandedIslandWidth, snapped.Width, 1e-6);
        Assert.AreEqual(InfoOverlayAppearance.ExpandedIslandHeight, snapped.Height, 1e-6);
    }

    [TestMethod]
    public void LiquidGlassDynamicsPulseDecaysToRestAndCursorLightGlidesSmoothly()
    {
        var dynamics = new LiquidGlassDynamicsController();
        dynamics.TriggerPulse(LiquidGlassPulseKind.Alert, Color.FromArgb(255, 251, 191, 36), motionEnabled: true);
        Assert.IsTrue(dynamics.IsAnimating);

        float peakGlow = 0f;
        for (var i = 0; i < 180 && dynamics.IsAnimating; i++)
        {
            dynamics.Step(1.0 / 60.0);
            peakGlow = MathF.Max(peakGlow, dynamics.GetFrameState(358f, 120f).GlowAmount);
        }

        Assert.IsTrue(peakGlow > 0.8f, $"Alert pulse should produce noticeable peak glow, got {peakGlow}.");
        Assert.IsFalse(dynamics.IsAnimating, "Glow pulse should settle cleanly with zero idle animation.");
        Assert.AreEqual(0f, dynamics.GetFrameState(358f, 120f).GlowAmount, 1e-4f);

        // 光标靠近正下方时，受光轴应向竖直方向柔和偏转且保持单位长度；光标远离后回正到默认 45°。
        Assert.IsTrue(dynamics.UpdateCursorTarget(500f, 100f, 500f, 240f, motionEnabled: true));
        for (var i = 0; i < 90 && dynamics.IsAnimating; i++)
        {
            dynamics.Step(1.0 / 60.0);
        }

        var tilted = dynamics.CurrentLightAxis;
        Assert.AreEqual(1.0f, tilted.Length(), 1e-3f);
        Assert.IsTrue(tilted.Y > LiquidGlassDynamicsController.RestLightAxis.Y + 0.05f, $"Expected light axis to lean vertically, got {tilted}.");

        Assert.IsTrue(dynamics.UpdateCursorTarget(500f, 100f, 1800f, 900f, motionEnabled: true));
        for (var i = 0; i < 90 && dynamics.IsAnimating; i++)
        {
            dynamics.Step(1.0 / 60.0);
        }

        Assert.IsTrue(
            Vector2.Distance(dynamics.CurrentLightAxis, LiquidGlassDynamicsController.RestLightAxis) < 0.01f,
            "Light axis should return smoothly to resting diagonal when cursor moves away.");

        // 连续触发微弱脉冲不应无限叠加成强闪白，峰值应保持柔和并平滑归零。
        dynamics.Reset();
        var subtlePeak = 0f;
        for (var burst = 0; burst < 4; burst++)
        {
            dynamics.TriggerPulse(LiquidGlassPulseKind.Subtle, Color.FromArgb(255, 244, 198, 125), motionEnabled: true);
            dynamics.Step(1.0 / 60.0);
            subtlePeak = MathF.Max(subtlePeak, dynamics.GetFrameState(358f, 120f).GlowAmount);
        }

        for (var i = 0; i < 120 && dynamics.IsAnimating; i++)
        {
            dynamics.Step(1.0 / 60.0);
            subtlePeak = MathF.Max(subtlePeak, dynamics.GetFrameState(358f, 120f).GlowAmount);
        }

        Assert.IsTrue(subtlePeak is > 0.05f and < 0.35f, $"Repeated subtle pulses should stay gentle without white-out stacking, got {subtlePeak}.");
        Assert.IsFalse(dynamics.IsAnimating);
    }

    [TestMethod]
    public void IslandTransitionFeedbackSkipsPulseAndShapeChurnOnRoutineTextUpdates()
    {
        var step1 = new InfoOverlayIslandPresentation("当前步骤", "第 1 块地，已种 0/15", "");
        var step2 = new InfoOverlayIslandPresentation("当前步骤", "第 1 块地，已种 1/15", "");
        var warning = new InfoOverlayIslandPresentation("异色保护", "自动操作已暂停", "吸泥鸥 · 退出战斗后恢复", "吸泥鸥", IsWarning: true);
        var warningUpdated = warning with { Description = "吸泥鸥 · 请在统计页面确认" };
        var error = new InfoOverlayIslandPresentation("操作失败", "按键未发送", "键盘设备不可用", IsError: true);

        // 首次从收起展开：柔和微光 + 展开形变
        var firstExpand = RocoPilot.Views.Windows.InfoOverlayWindow.ResolveIslandTransitionFeedback(
            previous: null, current: step1, badgeChanged: false, pendingCountIncreased: false);
        Assert.AreEqual(LiquidGlassPulseKind.Subtle, firstExpand.PulseKind);
        Assert.IsFalse(firstExpand.UseSemanticTint);
        Assert.IsTrue(firstExpand.ShouldAnimateShape);
        Assert.IsFalse(firstExpand.AnimateContentSwap);

        // 展开态内常规文案刷新：不闪光、不触发形变/透明度骤降
        var routineUpdate = RocoPilot.Views.Windows.InfoOverlayWindow.ResolveIslandTransitionFeedback(
            previous: step1, current: step2, badgeChanged: false, pendingCountIncreased: false);
        Assert.IsNull(routineUpdate.PulseKind);
        Assert.IsFalse(routineUpdate.ShouldAnimateShape);
        Assert.IsFalse(routineUpdate.AnimateContentSwap);

        // 展开态升级为警告/错误：触发语义色告警微光
        var toWarning = RocoPilot.Views.Windows.InfoOverlayWindow.ResolveIslandTransitionFeedback(
            previous: step2, current: warning, badgeChanged: false, pendingCountIncreased: false);
        Assert.AreEqual(LiquidGlassPulseKind.Alert, toWarning.PulseKind);
        Assert.IsTrue(toWarning.UseSemanticTint);
        Assert.IsTrue(toWarning.ShouldAnimateShape);
        Assert.IsTrue(toWarning.AnimateContentSwap);

        // 同属警告态的说明刷新：不再反复闪光
        var warningTextOnly = RocoPilot.Views.Windows.InfoOverlayWindow.ResolveIslandTransitionFeedback(
            previous: warning, current: warningUpdated, badgeChanged: false, pendingCountIncreased: false);
        Assert.IsNull(warningTextOnly.PulseKind);
        Assert.IsFalse(warningTextOnly.ShouldAnimateShape);

        // 警告态转错误态：仍视为新告警升级
        var toError = RocoPilot.Views.Windows.InfoOverlayWindow.ResolveIslandTransitionFeedback(
            previous: warningUpdated, current: error, badgeChanged: false, pendingCountIncreased: false);
        Assert.AreEqual(LiquidGlassPulseKind.Alert, toError.PulseKind);
        Assert.IsTrue(toError.UseSemanticTint);

        // 收起时仅做形变，无闪光
        var collapse = RocoPilot.Views.Windows.InfoOverlayWindow.ResolveIslandTransitionFeedback(
            previous: step2, current: null, badgeChanged: false, pendingCountIncreased: false);
        Assert.IsNull(collapse.PulseKind);
        Assert.IsTrue(collapse.ShouldAnimateShape);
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
            InfoOverlayMaterial.ClassicObsidian,
            InfoOverlayAppearance.DefaultMaterial);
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
}
