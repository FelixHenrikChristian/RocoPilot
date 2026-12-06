using Microsoft.UI.Xaml;

using RocoPilot.Contracts.Services;
using RocoPilot.Helpers;
using RocoPilot.Settings;

namespace RocoPilot.Services;

public class ThemeSelectorService : IThemeSelectorService
{
    internal const string SettingsKey = "AppBackgroundRequestedTheme";
    internal const string AccentPaletteSettingsKey = "AppAccentPalette";

    public ElementTheme Theme { get; set; } = ElementTheme.Default;

    public AppAccentPalette AccentPalette { get; set; } = AppAccentPaletteManager.DefaultPalette;

    private readonly ILocalSettingsService _localSettingsService;

    public ThemeSelectorService(ILocalSettingsService localSettingsService)
    {
        _localSettingsService = localSettingsService;
    }

    public async Task InitializeAsync()
    {
        Theme = await LoadThemeFromSettingsAsync();
        AccentPalette = await LoadAccentPaletteFromSettingsAsync();

        // 在创建 ShellPage 之前先写入品牌调色盘，避免首屏闪烁系统旧颜色。
        AppAccentPaletteManager.ApplyPalette(AccentPalette, Theme, refreshVisualTree: false);
    }

    public async Task SetThemeAsync(ElementTheme theme)
    {
        Theme = theme;

        await SetRequestedThemeAsync();
        await SaveThemeInSettingsAsync(Theme);
    }

    public async Task SetAccentPaletteAsync(AppAccentPalette palette)
    {
        AccentPalette = palette;

        AppAccentPaletteManager.ApplyPalette(AccentPalette, Theme, refreshVisualTree: true);
        await SaveAccentPaletteInSettingsAsync(AccentPalette);
    }

    public async Task SetRequestedThemeAsync()
    {
        if (AppAccentPaletteManager.TryGetCurrentApplication() is not null
            && App.MainWindow.Content is FrameworkElement rootElement)
        {
            rootElement.RequestedTheme = Theme;

            TitleBarHelper.UpdateTitleBar(Theme);
            AppAccentPaletteManager.RefreshTrackedChildWindows(Theme);
        }

        await Task.CompletedTask;
    }

    public void RefreshSystemAccentIfNeeded()
    {
        if (AccentPalette == AppAccentPalette.System)
        {
            AppAccentPaletteManager.ApplyPalette(AccentPalette, Theme, refreshVisualTree: true);
        }
    }

    private async Task<ElementTheme> LoadThemeFromSettingsAsync()
    {
        var themeName = await _localSettingsService.ReadSettingAsync<string>(SettingsKey);

        if (Enum.TryParse(themeName, out ElementTheme cacheTheme))
        {
            return cacheTheme;
        }

        return ElementTheme.Default;
    }

    private async Task<AppAccentPalette> LoadAccentPaletteFromSettingsAsync()
    {
        var paletteName = await _localSettingsService.ReadSettingAsync<string>(AccentPaletteSettingsKey);
        return AppAccentPaletteManager.ParseOrDefault(paletteName);
    }

    private async Task SaveThemeInSettingsAsync(ElementTheme theme)
    {
        await _localSettingsService.SaveSettingAsync(SettingsKey, theme.ToString());
    }

    private async Task SaveAccentPaletteInSettingsAsync(AppAccentPalette palette)
    {
        await _localSettingsService.SaveSettingAsync(AccentPaletteSettingsKey, palette.ToString());
    }
}
