namespace RocoPilot.Settings;

public enum AppAccentPalette
{
    Amber = 0,
    Teal = 1,
    System = 2,
}

public sealed class AccentPaletteOption
{
    public AppAccentPalette Palette { get; init; }

    public string Key { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;
}
