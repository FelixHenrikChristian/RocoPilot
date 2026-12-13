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
    public const InfoOverlayMaterial DefaultMaterial = InfoOverlayMaterial.ClassicObsidian;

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
}
