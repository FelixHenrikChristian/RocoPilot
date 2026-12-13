using Windows.UI;

namespace RocoPilot.Models.Overlay;

/// <summary>
/// 信息遮罩窗口与灵动岛的外观材质。
/// </summary>
public enum InfoOverlayMaterial
{
    /// <summary>原版半透明黑曜石样式，无额外 GPU 渲染开销。</summary>
    ClassicObsidian = 0,

    /// <summary>基于官网 nuxt-vue-liquid-glass / Glisse 默认光学参数的实时 GPU 液态玻璃。</summary>
    LiquidGlass = 1
}

/// <summary>
/// 信息遮罩窗口与灵动岛的外观比例、透明度换算与弹簧动画曲线辅助工具。
/// </summary>
public static class InfoOverlayAppearance
{
    public const int DefaultOpacityPercent = 88;
    public const int MinOpacityPercent = 20;
    public const int MaxOpacityPercent = 98;
    public const int DefaultLiquidGlassTintPercent = 12;
    public const int MinLiquidGlassTintPercent = 0;
    public const int MaxLiquidGlassTintPercent = 80;
    public const double DefaultLiquidGlassBlurPx = 1.0;
    public const double MinLiquidGlassBlurPx = 0.0;
    public const double MaxLiquidGlassBlurPx = 6.0;
    public const InfoOverlayMaterial DefaultMaterial = InfoOverlayMaterial.LiquidGlass;
    public const bool DefaultLiquidGlassEnabled = true;

    public static bool IsLiquidGlass(InfoOverlayMaterial material) =>
        material == InfoOverlayMaterial.LiquidGlass;

    public static InfoOverlayMaterial ResolveMaterial(string? savedMaterialName, bool? legacyLiquidGlassEnabled)
    {
        if (!string.IsNullOrWhiteSpace(savedMaterialName))
        {
            if (Enum.TryParse<InfoOverlayMaterial>(savedMaterialName, ignoreCase: true, out var parsed)
                && Enum.IsDefined(parsed))
            {
                return parsed;
            }

            if (string.Equals(savedMaterialName, "LiquidGlassDefault", StringComparison.OrdinalIgnoreCase)
                || string.Equals(savedMaterialName, "LiquidGlassTuned", StringComparison.OrdinalIgnoreCase))
            {
                return InfoOverlayMaterial.LiquidGlass;
            }
        }

        if (legacyLiquidGlassEnabled.HasValue)
        {
            return legacyLiquidGlassEnabled.Value
                ? InfoOverlayMaterial.LiquidGlass
                : InfoOverlayMaterial.ClassicObsidian;
        }

        return DefaultMaterial;
    }

    public const double OuterRimThickness = 1;
    public const double CollapsedIslandWidth = 274;
    public const double CollapsedIslandHeight = 40;
    public const double PendingShinyBadgeWidthDelta = 58;
    public const double ExpandedIslandWidth = 358;
    public const double ExpandedIslandHeight = 120;
    public const double CollapsedCornerRadius = 19;
    public const double ExpandedCornerRadius = 25;

    public static readonly Color ObsidianTopRgb = Color.FromArgb(0xFF, 0x15, 0x17, 0x1F);
    public static readonly Color ObsidianBottomRgb = Color.FromArgb(0xFF, 0x0C, 0x0D, 0x12);
    public static readonly Color ContrastOuterRimColor = Color.FromArgb(0x5C, 0x00, 0x00, 0x00);

    public static int ClampOpacityPercent(int value) =>
        Math.Clamp(value, MinOpacityPercent, MaxOpacityPercent);

    public static int ClampLiquidGlassTintPercent(int value) =>
        Math.Clamp(value, MinLiquidGlassTintPercent, MaxLiquidGlassTintPercent);

    public static double ClampLiquidGlassBlurPx(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return DefaultLiquidGlassBlurPx;
        }

        var clamped = Math.Clamp(value, MinLiquidGlassBlurPx, MaxLiquidGlassBlurPx);
        return Math.Round(clamped * 2.0, MidpointRounding.AwayFromZero) / 2.0;
    }

    public static byte ScaleAlpha(double ratio, int opacityPercent)
    {
        var clampedOpacity = ClampOpacityPercent(opacityPercent) / 100.0;
        var scaled = (int)Math.Round(Math.Clamp(ratio * clampedOpacity, 0, 1) * 255.0);
        return (byte)Math.Clamp(scaled, 0, 255);
    }

    public static (Color Top, Color Bottom) ResolveGlassBackgroundColors(int opacityPercent, bool isIsland)
    {
        var topRatio = isIsland ? 1.03 : 1.00;
        var bottomRatio = isIsland ? 0.99 : 0.96;
        return (
            WithAlpha(ObsidianTopRgb, ScaleAlpha(topRatio, opacityPercent)),
            WithAlpha(ObsidianBottomRgb, ScaleAlpha(bottomRatio, opacityPercent)));
    }

    public static Color WithAlpha(Color rgb, byte alpha) =>
        Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);

    /// <summary>
    /// 计算灵动岛展开/收起的苹果风弹簧进度。
    /// 展开采用轻微过冲后回落的阻尼弹簧（约 3.5% 弹跳）；收起采用紧凑高速的近临界阻尼，避免胶囊高度被压扁裁切。
    /// </summary>
    public static double EvaluateIslandSpring(double normalizedTime, bool isExpanding)
    {
        var t = Math.Clamp(normalizedTime, 0, 1);
        if (t <= 0)
        {
            return 0;
        }

        if (t >= 1)
        {
            return 1;
        }

        if (!isExpanding)
        {
            const double omega = 7.8;
            var raw = 1.0 - (1.0 + omega * t) * Math.Exp(-omega * t);
            var end = 1.0 - (1.0 + omega) * Math.Exp(-omega);
            return Math.Clamp(raw / end, 0, 1);
        }

        // zeta ≈ 0.70 的欠阻尼谐振子在 t ≈ 0.45 处有约 +4.5% 自然回弹并在 t = 1 平滑归 1。
        const double dampingRatio = 0.70;
        const double angularFrequency = 9.2;
        var dampedFreq = angularFrequency * Math.Sqrt(1.0 - dampingRatio * dampingRatio);
        var decay = Math.Exp(-dampingRatio * angularFrequency * t);
        var envelope = dampingRatio / Math.Sqrt(1.0 - dampingRatio * dampingRatio);

        static double Unnormalized(double time, double zeta, double freq, double dFreq, double env)
        {
            var e = Math.Exp(-zeta * freq * time);
            return 1.0 - e * (Math.Cos(dFreq * time) + env * Math.Sin(dFreq * time));
        }

        var rawExpand = Unnormalized(t, dampingRatio, angularFrequency, dampedFreq, envelope);
        var endExpand = Unnormalized(1.0, dampingRatio, angularFrequency, dampedFreq, envelope);
        return Math.Max(0, rawExpand / endExpand);
    }

    public static (double Width, double Height, double InnerCornerRadius) EvaluateIslandFrame(
        double fromWidth,
        double toWidth,
        double fromHeight,
        double toHeight,
        double fromCornerRadius,
        double toCornerRadius,
        double normalizedTime,
        bool isExpanding)
    {
        var spring = EvaluateIslandSpring(normalizedTime, isExpanding);
        var width = Math.Max(CollapsedIslandWidth, fromWidth + (toWidth - fromWidth) * spring);
        var height = Math.Max(CollapsedIslandHeight, fromHeight + (toHeight - fromHeight) * spring);
        var radius = Math.Clamp(fromCornerRadius + (toCornerRadius - fromCornerRadius) * spring,
            CollapsedCornerRadius, ExpandedCornerRadius);
        return (width, height, radius);
    }
}
