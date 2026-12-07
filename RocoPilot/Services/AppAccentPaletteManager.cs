using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Helpers;
using RocoPilot.Settings;

using Windows.UI;
using Windows.UI.ViewManagement;

namespace RocoPilot.Services;

/// <summary>
/// 品牌色板颜色表（纯值对象，便于单元测试且不依赖 UI 线程）。
/// </summary>
public sealed record BrandPaletteColors(
    Color Accent,
    Color AccentLight1,
    Color AccentLight2,
    Color AccentLight3,
    Color AccentDark1,
    Color AccentDark2,
    Color AccentDark3,
    // Dark theme semantic colors
    Color DarkFillDefault,
    Color DarkFillSecondary,
    Color DarkFillTertiary,
    Color DarkTextPrimary,
    Color DarkTextSecondary,
    Color DarkTextTertiary,
    Color DarkTextOnAccentPrimary,
    Color DarkTextOnAccentSecondary,
    Color DarkGlowPrimary,
    Color DarkGlowSecondary,
    Color DarkIconTileBackground,
    Color DarkIconTileBorder,
    Color DarkBannerStart,
    Color DarkBannerEnd,
    Color DarkBannerBorder,
    Color DarkProgressStart,
    Color DarkProgressEnd,
    // Light theme semantic colors
    Color LightFillDefault,
    Color LightFillSecondary,
    Color LightFillTertiary,
    Color LightTextPrimary,
    Color LightTextSecondary,
    Color LightTextTertiary,
    Color LightTextOnAccentPrimary,
    Color LightTextOnAccentSecondary,
    Color LightGlowPrimary,
    Color LightGlowSecondary,
    Color LightIconTileBackground,
    Color LightIconTileBorder,
    Color LightBannerStart,
    Color LightBannerEnd,
    Color LightBannerBorder,
    Color LightProgressStart,
    Color LightProgressEnd);

/// <summary>
/// 管理 RocoPilot 品牌主题色（暖金 / 青岚 / 跟随系统）的计算、资源写入与运行期无重启热刷新。
/// </summary>
public static class AppAccentPaletteManager
{
    public const AppAccentPalette DefaultPalette = AppAccentPalette.Amber;

    private static readonly List<WeakReference<Window>> TrackedWindows = [];
    private static BrandPaletteColors? _currentPaletteColors;

    public static BrandPaletteColors CurrentPaletteColors => _currentPaletteColors ?? AmberPalette;

    public static event EventHandler<BrandPaletteColors>? PaletteChanged;

    public static BrandPaletteColors AmberPalette { get; } = new(
        Accent: Hex(0xFF, 0xD9, 0x9A, 0x3E),
        AccentLight1: Hex(0xFF, 0xE3, 0xA9, 0x52),
        AccentLight2: Hex(0xFF, 0xEB, 0xB0, 0x5B),
        AccentLight3: Hex(0xFF, 0xF4, 0xC6, 0x7D),
        AccentDark1: Hex(0xFF, 0xA3, 0x63, 0x0E),
        AccentDark2: Hex(0xFF, 0x8A, 0x52, 0x09),
        AccentDark3: Hex(0xFF, 0x6B, 0x3E, 0x06),
        // Dark
        DarkFillDefault: Hex(0xFF, 0xEB, 0xB0, 0x5B),
        DarkFillSecondary: Hex(0xFF, 0xE6, 0xB8, 0x6C),
        DarkFillTertiary: Hex(0xCC, 0xD9, 0x9E, 0x48),
        DarkTextPrimary: Hex(0xFF, 0xF4, 0xC6, 0x7D),
        DarkTextSecondary: Hex(0xFF, 0xEB, 0xB0, 0x5B),
        DarkTextTertiary: Hex(0xFF, 0xD4, 0x9A, 0x47),
        DarkTextOnAccentPrimary: Hex(0xFF, 0x1C, 0x14, 0x08),
        DarkTextOnAccentSecondary: Hex(0xB3, 0x1C, 0x14, 0x08),
        DarkGlowPrimary: Hex(0x14, 0xEB, 0xB0, 0x5B),
        DarkGlowSecondary: Hex(0x0C, 0x5B, 0xB0, 0xD2),
        DarkIconTileBackground: Hex(0x20, 0xEB, 0xB0, 0x5B),
        DarkIconTileBorder: Hex(0x3A, 0xEB, 0xB0, 0x5B),
        DarkBannerStart: Hex(0x26, 0xEB, 0xB0, 0x5B),
        DarkBannerEnd: Hex(0x0F, 0xC8, 0x7D, 0x28),
        DarkBannerBorder: Hex(0x28, 0xEB, 0xB0, 0x5B),
        DarkProgressStart: Hex(0xFF, 0xD4, 0x9A, 0x47),
        DarkProgressEnd: Hex(0xFF, 0xF4, 0xC6, 0x7D),
        // Light
        LightFillDefault: Hex(0xFF, 0xA3, 0x63, 0x0E),
        LightFillSecondary: Hex(0xFF, 0x92, 0x57, 0x0B),
        LightFillTertiary: Hex(0xFF, 0x80, 0x4B, 0x09),
        LightTextPrimary: Hex(0xFF, 0x8A, 0x52, 0x09),
        LightTextSecondary: Hex(0xFF, 0x73, 0x43, 0x07),
        LightTextTertiary: Hex(0xFF, 0xA3, 0x63, 0x0E),
        LightTextOnAccentPrimary: Hex(0xFF, 0xFF, 0xFF, 0xFF),
        LightTextOnAccentSecondary: Hex(0xD9, 0xFF, 0xFF, 0xFF),
        LightGlowPrimary: Hex(0x11, 0xE2, 0xA0, 0x40),
        LightGlowSecondary: Hex(0x0A, 0x4D, 0xA6, 0xC8),
        LightIconTileBackground: Hex(0x18, 0xB8, 0x73, 0x14),
        LightIconTileBorder: Hex(0x30, 0xB8, 0x73, 0x14),
        LightBannerStart: Hex(0x1F, 0xD9, 0x95, 0x30),
        LightBannerEnd: Hex(0x0C, 0xB8, 0x73, 0x14),
        LightBannerBorder: Hex(0x24, 0xB8, 0x73, 0x14),
        LightProgressStart: Hex(0xFF, 0xA3, 0x63, 0x0E),
        LightProgressEnd: Hex(0xFF, 0xD4, 0x94, 0x3A));

    public static BrandPaletteColors TealPalette { get; } = new(
        Accent: Hex(0xFF, 0x3A, 0x8E, 0xAE),
        AccentLight1: Hex(0xFF, 0x50, 0xA3, 0xC2),
        AccentLight2: Hex(0xFF, 0x68, 0xB8, 0xD6),
        AccentLight3: Hex(0xFF, 0x88, 0xCF, 0xE8),
        AccentDark1: Hex(0xFF, 0x20, 0x6B, 0x88),
        AccentDark2: Hex(0xFF, 0x17, 0x55, 0x6E),
        AccentDark3: Hex(0xFF, 0x10, 0x3F, 0x52),
        // Dark
        DarkFillDefault: Hex(0xFF, 0x68, 0xB8, 0xD6),
        DarkFillSecondary: Hex(0xFF, 0x7C, 0xC4, 0xDF),
        DarkFillTertiary: Hex(0xCC, 0x55, 0xA5, 0xC4),
        DarkTextPrimary: Hex(0xFF, 0x88, 0xCF, 0xE8),
        DarkTextSecondary: Hex(0xFF, 0x68, 0xB8, 0xD6),
        DarkTextTertiary: Hex(0xFF, 0x4E, 0x9F, 0xBE),
        DarkTextOnAccentPrimary: Hex(0xFF, 0x0B, 0x18, 0x1F),
        DarkTextOnAccentSecondary: Hex(0xB3, 0x0B, 0x18, 0x1F),
        DarkGlowPrimary: Hex(0x14, 0x5B, 0xB0, 0xD2),
        DarkGlowSecondary: Hex(0x0B, 0xEB, 0xB0, 0x5B),
        DarkIconTileBackground: Hex(0x20, 0x68, 0xB8, 0xD6),
        DarkIconTileBorder: Hex(0x3A, 0x68, 0xB8, 0xD6),
        DarkBannerStart: Hex(0x26, 0x5B, 0xB0, 0xD2),
        DarkBannerEnd: Hex(0x0F, 0x3A, 0x8E, 0xAE),
        DarkBannerBorder: Hex(0x28, 0x68, 0xB8, 0xD6),
        DarkProgressStart: Hex(0xFF, 0x4E, 0x9F, 0xBE),
        DarkProgressEnd: Hex(0xFF, 0x88, 0xCF, 0xE8),
        // Light
        LightFillDefault: Hex(0xFF, 0x20, 0x6B, 0x88),
        LightFillSecondary: Hex(0xFF, 0x1B, 0x5E, 0x78),
        LightFillTertiary: Hex(0xFF, 0x16, 0x50, 0x68),
        LightTextPrimary: Hex(0xFF, 0x17, 0x55, 0x6E),
        LightTextSecondary: Hex(0xFF, 0x12, 0x44, 0x58),
        LightTextTertiary: Hex(0xFF, 0x20, 0x6B, 0x88),
        LightTextOnAccentPrimary: Hex(0xFF, 0xFF, 0xFF, 0xFF),
        LightTextOnAccentSecondary: Hex(0xD9, 0xFF, 0xFF, 0xFF),
        LightGlowPrimary: Hex(0x10, 0x4D, 0xA6, 0xC8),
        LightGlowSecondary: Hex(0x09, 0xE2, 0xA0, 0x40),
        LightIconTileBackground: Hex(0x18, 0x29, 0x7B, 0x9B),
        LightIconTileBorder: Hex(0x2E, 0x29, 0x7B, 0x9B),
        LightBannerStart: Hex(0x1F, 0x3D, 0x91, 0xB2),
        LightBannerEnd: Hex(0x0C, 0x29, 0x7B, 0x9B),
        LightBannerBorder: Hex(0x24, 0x29, 0x7B, 0x9B),
        LightProgressStart: Hex(0xFF, 0x20, 0x6B, 0x88),
        LightProgressEnd: Hex(0xFF, 0x4F, 0xA3, 0xC2));

    public static AppAccentPalette ParseOrDefault(string? value)
    {
        return Enum.TryParse(value, ignoreCase: true, out AppAccentPalette parsed)
            ? parsed
            : DefaultPalette;
    }

    public static BrandPaletteColors ResolvePaletteColors(
        AppAccentPalette palette,
        Func<BrandPaletteColors>? systemPaletteProvider = null)
    {
        return palette switch
        {
            AppAccentPalette.Amber => AmberPalette,
            AppAccentPalette.Teal => TealPalette,
            AppAccentPalette.System => (systemPaletteProvider ?? ReadSystemPaletteColors)(),
            _ => AmberPalette,
        };
    }

    public static BrandPaletteColors BuildSystemPaletteColors(
        Color accent,
        Color light1,
        Color light2,
        Color light3,
        Color dark1,
        Color dark2,
        Color dark3)
    {
        var darkOnAccent = GetContrastingForeground(light2);
        var lightOnAccent = GetContrastingForeground(dark1);

        return new BrandPaletteColors(
            Accent: accent,
            AccentLight1: light1,
            AccentLight2: light2,
            AccentLight3: light3,
            AccentDark1: dark1,
            AccentDark2: dark2,
            AccentDark3: dark3,
            // Dark
            DarkFillDefault: light2,
            DarkFillSecondary: WithAlpha(light2, 0xE6),
            DarkFillTertiary: WithAlpha(light2, 0xCC),
            DarkTextPrimary: light3,
            DarkTextSecondary: light3,
            DarkTextTertiary: light2,
            DarkTextOnAccentPrimary: darkOnAccent,
            DarkTextOnAccentSecondary: WithAlpha(darkOnAccent, 0xB3),
            DarkGlowPrimary: WithAlpha(light2, 0x14),
            DarkGlowSecondary: WithAlpha(accent, 0x0C),
            DarkIconTileBackground: WithAlpha(light2, 0x20),
            DarkIconTileBorder: WithAlpha(light2, 0x3A),
            DarkBannerStart: WithAlpha(accent, 0x24),
            DarkBannerEnd: WithAlpha(light1, 0x10),
            DarkBannerBorder: WithAlpha(light2, 0x28),
            DarkProgressStart: light1,
            DarkProgressEnd: light3,
            // Light
            LightFillDefault: dark1,
            LightFillSecondary: WithAlpha(dark1, 0xE6),
            LightFillTertiary: WithAlpha(dark1, 0xCC),
            LightTextPrimary: dark2,
            LightTextSecondary: dark3,
            LightTextTertiary: dark1,
            LightTextOnAccentPrimary: lightOnAccent,
            LightTextOnAccentSecondary: WithAlpha(lightOnAccent, 0xD9),
            LightGlowPrimary: WithAlpha(accent, 0x10),
            LightGlowSecondary: WithAlpha(light1, 0x0A),
            LightIconTileBackground: WithAlpha(accent, 0x18),
            LightIconTileBorder: WithAlpha(accent, 0x30),
            LightBannerStart: WithAlpha(accent, 0x1E),
            LightBannerEnd: WithAlpha(light1, 0x0C),
            LightBannerBorder: WithAlpha(accent, 0x24),
            LightProgressStart: dark1,
            LightProgressEnd: light1);
    }

    public static BrandPaletteColors ReadSystemPaletteColors()
    {
        var uiSettings = new UISettings();
        return BuildSystemPaletteColors(
            accent: uiSettings.GetColorValue(UIColorType.Accent),
            light1: uiSettings.GetColorValue(UIColorType.AccentLight1),
            light2: uiSettings.GetColorValue(UIColorType.AccentLight2),
            light3: uiSettings.GetColorValue(UIColorType.AccentLight3),
            dark1: uiSettings.GetColorValue(UIColorType.AccentDark1),
            dark2: uiSettings.GetColorValue(UIColorType.AccentDark2),
            dark3: uiSettings.GetColorValue(UIColorType.AccentDark3));
    }

    public static void RegisterWindow(Window window)
    {
        PruneTrackedWindows();
        if (!TrackedWindows.Any(w => w.TryGetTarget(out var existing) && ReferenceEquals(existing, window)))
        {
            TrackedWindows.Add(new WeakReference<Window>(window));
        }
    }

    public static Application? TryGetCurrentApplication()
    {
        try
        {
            return Application.Current;
        }
        catch
        {
            return null;
        }
    }

    public static void ApplyPalette(AppAccentPalette palette, ElementTheme requestedTheme, bool refreshVisualTree = true)
    {
        var colors = ResolvePaletteColors(palette);
        _currentPaletteColors = colors;

        var app = TryGetCurrentApplication();
        if (app is null)
        {
            PaletteChanged?.Invoke(null, colors);
            return;
        }

        var resources = app.Resources;
        var brandDict = FindBrandThemeDictionary(resources) ?? resources;

        // SystemAccentColor* 必须写入无 Source 的根字典（带 Source 的 MergedDictionary 不允许直接设键值）。
        ApplyAccentColorKeys(resources, colors);

        if (brandDict.ThemeDictionaries.TryGetValue("Default", out var darkObj) && darkObj is ResourceDictionary darkDict)
        {
            ApplyDarkDictionary(darkDict, colors);
        }

        if (brandDict.ThemeDictionaries.TryGetValue("Light", out var lightObj) && lightObj is ResourceDictionary lightDict)
        {
            ApplyLightDictionary(lightDict, colors);
        }

        if (refreshVisualTree)
        {
            RefreshWindowTheme(App.MainWindow, requestedTheme);

            PruneTrackedWindows();
            foreach (var weak in TrackedWindows.ToArray())
            {
                if (weak.TryGetTarget(out var window) && !ReferenceEquals(window, App.MainWindow))
                {
                    RefreshWindowTheme(window, requestedTheme);
                }
            }
        }

        PaletteChanged?.Invoke(null, colors);
    }

    public static void RefreshTrackedChildWindows(ElementTheme requestedTheme)
    {
        PruneTrackedWindows();
        foreach (var weak in TrackedWindows.ToArray())
        {
            if (weak.TryGetTarget(out var window) && !ReferenceEquals(window, App.MainWindow))
            {
                if (window.Content is FrameworkElement root)
                {
                    root.RequestedTheme = requestedTheme;
                }

                if (window is WinUIEx.WindowEx windowEx)
                {
                    TitleBarHelper.UpdateTitleBar(windowEx, requestedTheme);
                }
            }
        }
    }

    public static void RefreshWindowTheme(Window window, ElementTheme requestedTheme)
    {
        if (window.Content is not FrameworkElement root)
        {
            return;
        }

        var toggleTheme = root.ActualTheme == ElementTheme.Dark
            ? ElementTheme.Light
            : ElementTheme.Dark;

        root.RequestedTheme = toggleTheme;
        root.RequestedTheme = requestedTheme;

        if (window is WinUIEx.WindowEx windowEx)
        {
            TitleBarHelper.UpdateTitleBar(windowEx, requestedTheme);
        }
    }

    internal static Color GetContrastingForeground(Color background)
    {
        // WCAG 相对亮度估算：亮色强调底配深墨字，暗色强调底配纯白字
        var luminance = (0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B) / 255.0;
        return luminance > 0.48
            ? Hex(0xFF, 0x16, 0x16, 0x18)
            : Hex(0xFF, 0xFF, 0xFF, 0xFF);
    }

    private static ResourceDictionary? FindBrandThemeDictionary(ResourceDictionary root)
    {
        foreach (var dict in root.MergedDictionaries)
        {
            if (dict.Source?.OriginalString.EndsWith("BrandTheme.xaml", StringComparison.OrdinalIgnoreCase) == true)
            {
                return dict;
            }
        }

        return null;
    }

    private static void ApplyAccentColorKeys(ResourceDictionary dict, BrandPaletteColors c)
    {
        dict["SystemAccentColor"] = c.Accent;
        dict["SystemAccentColorLight1"] = c.AccentLight1;
        dict["SystemAccentColorLight2"] = c.AccentLight2;
        dict["SystemAccentColorLight3"] = c.AccentLight3;
        dict["SystemAccentColorDark1"] = c.AccentDark1;
        dict["SystemAccentColorDark2"] = c.AccentDark2;
        dict["SystemAccentColorDark3"] = c.AccentDark3;
    }

    private static void ApplyDarkDictionary(ResourceDictionary dict, BrandPaletteColors c)
    {
        SetBrushColor(dict, "AccentFillColorDefaultBrush", c.DarkFillDefault);
        SetBrushColor(dict, "AccentFillColorSecondaryBrush", c.DarkFillSecondary);
        SetBrushColor(dict, "AccentFillColorTertiaryBrush", c.DarkFillTertiary);
        SetBrushColor(dict, "AccentTextFillColorPrimaryBrush", c.DarkTextPrimary);
        SetBrushColor(dict, "AccentTextFillColorSecondaryBrush", c.DarkTextSecondary);
        SetBrushColor(dict, "AccentTextFillColorTertiaryBrush", c.DarkTextTertiary);
        SetBrushColor(dict, "TextOnAccentFillColorPrimaryBrush", c.DarkTextOnAccentPrimary);
        SetBrushColor(dict, "TextOnAccentFillColorSecondaryBrush", c.DarkTextOnAccentSecondary);
        SetBrushColor(dict, "SystemControlHighlightAccentBrush", c.DarkFillDefault);
        SetBrushColor(dict, "SystemControlForegroundAccentBrush", c.DarkTextPrimary);
        SetBrushColor(dict, "SystemControlBackgroundAccentBrush", c.DarkFillDefault);

        SetBrushColor(dict, "BrandIconTileBackgroundBrush", c.DarkIconTileBackground);
        SetBrushColor(dict, "BrandIconTileBorderBrush", c.DarkIconTileBorder);
        SetBrushColor(dict, "BrandBannerBorderBrush", c.DarkBannerBorder);

        SetRadialGlow(dict, "BrandAmbientGlowPrimaryBrush", c.DarkGlowPrimary, midAlpha: 0x06);
        SetRadialGlow(dict, "BrandAmbientGlowSecondaryBrush", c.DarkGlowSecondary, midAlpha: 0x03);
        SetLinearGradient(dict, "BrandBannerGradientBrush", c.DarkBannerStart, c.DarkBannerEnd);
        SetLinearGradient(dict, "BrandProgressBarGradientBrush", c.DarkProgressStart, c.DarkProgressEnd);
        SetCoverTitleGradient(dict, "BrandCoverTitleBrush", c.DarkTextPrimary);
        SetBrushColor(dict, "BrandCoverAccentBarBrush", c.DarkFillDefault);
    }

    private static void ApplyLightDictionary(ResourceDictionary dict, BrandPaletteColors c)
    {
        SetBrushColor(dict, "AccentFillColorDefaultBrush", c.LightFillDefault);
        SetBrushColor(dict, "AccentFillColorSecondaryBrush", c.LightFillSecondary);
        SetBrushColor(dict, "AccentFillColorTertiaryBrush", c.LightFillTertiary);
        SetBrushColor(dict, "AccentTextFillColorPrimaryBrush", c.LightTextPrimary);
        SetBrushColor(dict, "AccentTextFillColorSecondaryBrush", c.LightTextSecondary);
        SetBrushColor(dict, "AccentTextFillColorTertiaryBrush", c.LightTextTertiary);
        SetBrushColor(dict, "TextOnAccentFillColorPrimaryBrush", c.LightTextOnAccentPrimary);
        SetBrushColor(dict, "TextOnAccentFillColorSecondaryBrush", c.LightTextOnAccentSecondary);
        SetBrushColor(dict, "SystemControlHighlightAccentBrush", c.LightFillDefault);
        SetBrushColor(dict, "SystemControlForegroundAccentBrush", c.LightTextPrimary);
        SetBrushColor(dict, "SystemControlBackgroundAccentBrush", c.LightFillDefault);

        SetBrushColor(dict, "BrandIconTileBackgroundBrush", c.LightIconTileBackground);
        SetBrushColor(dict, "BrandIconTileBorderBrush", c.LightIconTileBorder);
        SetBrushColor(dict, "BrandBannerBorderBrush", c.LightBannerBorder);

        SetRadialGlow(dict, "BrandAmbientGlowPrimaryBrush", c.LightGlowPrimary, midAlpha: 0x05);
        SetRadialGlow(dict, "BrandAmbientGlowSecondaryBrush", c.LightGlowSecondary, midAlpha: 0x03);
        SetLinearGradient(dict, "BrandBannerGradientBrush", c.LightBannerStart, c.LightBannerEnd);
        SetLinearGradient(dict, "BrandProgressBarGradientBrush", c.LightProgressStart, c.LightProgressEnd);
        SetCoverTitleGradient(dict, "BrandCoverTitleBrush", c.DarkTextPrimary);
        SetBrushColor(dict, "BrandCoverAccentBarBrush", c.DarkFillDefault);
    }

    private static void SetBrushColor(ResourceDictionary dict, string key, Color color)
    {
        if (dict.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else if (dict.Source is null)
        {
            dict[key] = new SolidColorBrush(color);
        }
    }

    private static void SetLinearGradient(ResourceDictionary dict, string key, Color start, Color end)
    {
        if (dict.TryGetValue(key, out var existing) && existing is LinearGradientBrush brush && brush.GradientStops.Count >= 2)
        {
            brush.GradientStops[0].Color = start;
            brush.GradientStops[1].Color = end;
        }
    }

    private static void SetCoverTitleGradient(ResourceDictionary dict, string key, Color endTint)
    {
        if (dict.TryGetValue(key, out var existing) && existing is LinearGradientBrush brush && brush.GradientStops.Count >= 3)
        {
            var white = Hex(0xFF, 0xFF, 0xFF, 0xFF);
            var mid = Hex(
                0xFF,
                (byte)((255 * 2 + endTint.R) / 3),
                (byte)((255 * 2 + endTint.G) / 3),
                (byte)((255 * 2 + endTint.B) / 3));
            brush.GradientStops[0].Color = white;
            brush.GradientStops[1].Color = mid;
            brush.GradientStops[2].Color = endTint;
        }
    }

    private static void SetRadialGlow(ResourceDictionary dict, string key, Color centerColor, byte midAlpha)
    {
        if (dict.TryGetValue(key, out var existing) && existing is RadialGradientBrush brush && brush.GradientStops.Count >= 3)
        {
            brush.GradientStops[0].Color = centerColor;
            brush.GradientStops[1].Color = WithAlpha(centerColor, midAlpha);
            brush.GradientStops[2].Color = WithAlpha(centerColor, 0x00);
        }
    }

    private static void PruneTrackedWindows()
    {
        TrackedWindows.RemoveAll(w => !w.TryGetTarget(out _));
    }

    private static Color Hex(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
}
