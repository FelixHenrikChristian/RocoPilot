using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Services;
using RocoPilot.Settings;
using RocoPilot.Tests.TestDoubles;

using Windows.UI;

namespace RocoPilot.Tests;

[TestClass]
public sealed class AppAccentPaletteTests
{
    [TestMethod]
    public void ParseOrDefaultReturnsAmberWhenMissingOrUnknown()
    {
        Assert.AreEqual(AppAccentPalette.Amber, AppAccentPaletteManager.ParseOrDefault(null));
        Assert.AreEqual(AppAccentPalette.Amber, AppAccentPaletteManager.ParseOrDefault(""));
        Assert.AreEqual(AppAccentPalette.Amber, AppAccentPaletteManager.ParseOrDefault("UnknownPalette"));
    }

    [TestMethod]
    public void ParseOrDefaultRecognizesAllPalettesCaseInsensitively()
    {
        Assert.AreEqual(AppAccentPalette.Amber, AppAccentPaletteManager.ParseOrDefault("amber"));
        Assert.AreEqual(AppAccentPalette.Teal, AppAccentPaletteManager.ParseOrDefault("TEAL"));
        Assert.AreEqual(AppAccentPalette.System, AppAccentPaletteManager.ParseOrDefault("System"));
    }

    [TestMethod]
    public void ContrastingForegroundSelectsDarkOnBrightAndWhiteOnDark()
    {
        var onWarmGold = AppAccentPaletteManager.GetContrastingForeground(Color.FromArgb(0xFF, 0xEB, 0xB0, 0x5B));
        var onDeepTeal = AppAccentPaletteManager.GetContrastingForeground(Color.FromArgb(0xFF, 0x20, 0x6B, 0x88));

        Assert.IsTrue(onWarmGold.R < 40 && onWarmGold.G < 40 && onWarmGold.B < 40);
        Assert.AreEqual(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), onDeepTeal);
    }

    [TestMethod]
    public void ResolvePaletteColorsUsesProvidedSystemPaletteWithoutTouchingUi()
    {
        var customSystem = AppAccentPaletteManager.BuildSystemPaletteColors(
            accent: Color.FromArgb(0xFF, 0x33, 0x66, 0xCC),
            light1: Color.FromArgb(0xFF, 0x55, 0x88, 0xDD),
            light2: Color.FromArgb(0xFF, 0x77, 0xAA, 0xEE),
            light3: Color.FromArgb(0xFF, 0xAA, 0xCC, 0xFF),
            dark1: Color.FromArgb(0xFF, 0x22, 0x4C, 0xA6),
            dark2: Color.FromArgb(0xFF, 0x18, 0x3A, 0x82),
            dark3: Color.FromArgb(0xFF, 0x10, 0x28, 0x5C));

        var resolved = AppAccentPaletteManager.ResolvePaletteColors(
            AppAccentPalette.System,
            () => customSystem);

        Assert.AreEqual(Color.FromArgb(0xFF, 0x77, 0xAA, 0xEE), resolved.DarkFillDefault);
        Assert.AreEqual(Color.FromArgb(0xFF, 0x22, 0x4C, 0xA6), resolved.LightFillDefault);
    }

    [TestMethod]
    public async Task ThemeSelectorServiceDefaultsToAmberAndPersistsChanges()
    {
        var store = new ControlledSettingsStore();
        var service = new ThemeSelectorService(store);

        await service.InitializeAsync();
        Assert.AreEqual(AppAccentPalette.Amber, service.AccentPalette);

        await service.SetAccentPaletteAsync(AppAccentPalette.Teal);
        Assert.AreEqual(AppAccentPalette.Teal, service.AccentPalette);
        Assert.AreEqual("Teal", store.ReadSaved<string>(ThemeSelectorService.AccentPaletteSettingsKey));

        var reloaded = new ThemeSelectorService(store);
        await reloaded.InitializeAsync();
        Assert.AreEqual(AppAccentPalette.Teal, reloaded.AccentPalette);
    }

    [TestMethod]
    public void ApplyPaletteUpdatesCurrentPaletteColorsAndNotifiesSubscribers()
    {
        BrandPaletteColors? notified = null;
        void Handler(object? sender, BrandPaletteColors colors) => notified = colors;

        AppAccentPaletteManager.PaletteChanged += Handler;
        try
        {
            AppAccentPaletteManager.ApplyPalette(AppAccentPalette.Teal, Microsoft.UI.Xaml.ElementTheme.Default, refreshVisualTree: false);
            Assert.AreEqual(AppAccentPaletteManager.TealPalette, AppAccentPaletteManager.CurrentPaletteColors);
            Assert.AreEqual(AppAccentPaletteManager.TealPalette, notified);
            Assert.AreNotEqual(AppAccentPaletteManager.TealPalette.DarkProgressStart, AppAccentPaletteManager.TealPalette.DarkProgressEnd);
        }
        finally
        {
            AppAccentPaletteManager.PaletteChanged -= Handler;
            AppAccentPaletteManager.ApplyPalette(AppAccentPalette.Amber, Microsoft.UI.Xaml.ElementTheme.Default, refreshVisualTree: false);
        }
    }
}
