using Microsoft.UI.Xaml;

using RocoPilot.Settings;

namespace RocoPilot.Contracts.Services;

public interface IThemeSelectorService
{
    ElementTheme Theme
    {
        get;
    }

    AppAccentPalette AccentPalette
    {
        get;
    }

    Task InitializeAsync();

    Task SetThemeAsync(ElementTheme theme);

    Task SetAccentPaletteAsync(AppAccentPalette palette);

    Task SetRequestedThemeAsync();

    void RefreshSystemAccentIfNeeded();
}
