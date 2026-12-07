using CommunityToolkit.Mvvm.ComponentModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using RocoPilot.Contracts.Services.Spirits;
using RocoPilot.Helpers;
using RocoPilot.Models.Spirits;

using Windows.UI;

namespace RocoPilot.Views.Windows;

public sealed partial class SpiritCatalogGridItem : ObservableObject
{
    private readonly ISpiritCatalogService _catalogService;
    private readonly string? _shinyAvatarPath;
    private bool _shinyLoadAttempted;

    public SpiritCatalogItem Representative { get; }

    public IReadOnlyList<SpiritCatalogItem> Variants { get; }

    public IReadOnlyList<SpiritCatalogItem> ShinyItems { get; }

    public IReadOnlyList<string> EvolutionChainIds { get; }

    public string Id => Representative.Id;

    public string IdDisplay => $"NO.{Representative.Id}";

    public string Name { get; }

    public BitmapImage? NormalAvatar { get; }

    public bool HasShiny => !string.IsNullOrWhiteSpace(_shinyAvatarPath);

    public bool HasAnyShiny => ShinyItems.Count > 0;

    public Visibility ShinyBadgeVisibility => HasAnyShiny ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty]
    public partial BitmapImage? ShinyAvatar { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingShiny))]
    [NotifyPropertyChangedFor(nameof(ShinyOverlayOpacity))]
    [NotifyPropertyChangedFor(nameof(NormalAvatarOpacity))]
    [NotifyPropertyChangedFor(nameof(ShinyBadgeBackgroundOpacity))]
    public partial bool IsHovering { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingShiny))]
    [NotifyPropertyChangedFor(nameof(ShinyOverlayOpacity))]
    [NotifyPropertyChangedFor(nameof(NormalAvatarOpacity))]
    [NotifyPropertyChangedFor(nameof(ShinyBadgeBackgroundOpacity))]
    public partial bool IsGlobalShiny { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedOverlayOpacity))]
    public partial bool IsSelected { get; set; }

    // 悬停普通卡片时切异色；开启全局异色后，悬停反向对照普通形态。
    public bool IsShowingShiny => HasShiny && (IsGlobalShiny ^ IsHovering);

    public double ShinyOverlayOpacity => IsShowingShiny ? 1.0 : 0.0;

    public double NormalAvatarOpacity => IsShowingShiny ? 0.0 : 1.0;

    public double ShinyBadgeBackgroundOpacity => IsShowingShiny ? 1.0 : 0.65;

    public double SelectedOverlayOpacity => IsSelected ? 1.0 : 0.0;

    public SpiritCatalogGridItem(
        SpiritCatalogItem representative,
        IReadOnlyList<SpiritCatalogItem> variants,
        IReadOnlyList<SpiritCatalogItem> shinyItems,
        IReadOnlyList<string> evolutionChainIds,
        ISpiritCatalogService catalogService)
    {
        Representative = representative;
        Variants = variants;
        ShinyItems = shinyItems;
        EvolutionChainIds = evolutionChainIds;
        _catalogService = catalogService;
        Name = TextMatchingHelper.NormalizeSpiritNameForDisplay(representative.Name);

        var normalPath = catalogService.ResolveAvatarPath(representative.AvatarPath);
        NormalAvatar = SpiritCatalogHelpers.CreateAvatar(normalPath);

        // 优先使用代表形态自身异色；若代表形态无异色而同编号有其他可展示异色，则回退展示首个异色立绘。
        var primaryShinyItem = SpiritCatalogWindow.CanShowShiny(representative)
            ? representative
            : shinyItems.FirstOrDefault();
        _shinyAvatarPath = primaryShinyItem is not null
            ? catalogService.ResolveAvatarPath(primaryShinyItem.ShinyAvatarPath)
            : null;
    }

    public void EnsureShinyAvatarLoaded()
    {
        if (_shinyLoadAttempted || !HasShiny)
        {
            return;
        }

        _shinyLoadAttempted = true;
        ShinyAvatar = SpiritCatalogHelpers.CreateAvatar(_shinyAvatarPath);
    }

    public void ApplyGlobalShiny(bool enabled)
    {
        if (enabled && HasShiny)
        {
            EnsureShinyAvatarLoaded();
        }

        IsGlobalShiny = enabled;
    }
}

public sealed partial class SpiritCatalogVariantTileItem : ObservableObject
{
    private readonly string? _shinyAvatarPath;
    private bool _shinyLoadAttempted;

    public SpiritCatalogItem Item { get; }

    public string ShortLabel { get; }

    public string FullName => Item.Name;

    public bool IsBossForm { get; }

    public bool HasShiny => !string.IsNullOrWhiteSpace(_shinyAvatarPath);

    public Visibility BossBadgeVisibility => IsBossForm ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ShinyDotVisibility => HasShiny ? Visibility.Visible : Visibility.Collapsed;

    public BitmapImage? NormalAvatar { get; }

    [ObservableProperty]
    public partial BitmapImage? ShinyAvatar { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingShiny))]
    [NotifyPropertyChangedFor(nameof(ShinyOverlayOpacity))]
    [NotifyPropertyChangedFor(nameof(NormalAvatarOpacity))]
    public partial bool IsHovering { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingShiny))]
    [NotifyPropertyChangedFor(nameof(ShinyOverlayOpacity))]
    [NotifyPropertyChangedFor(nameof(NormalAvatarOpacity))]
    public partial bool IsGlobalShiny { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedOverlayOpacity))]
    public partial bool IsSelected { get; set; }

    public bool IsShowingShiny => HasShiny && (IsGlobalShiny ^ IsHovering);

    public double ShinyOverlayOpacity => IsShowingShiny ? 1.0 : 0.0;

    public double NormalAvatarOpacity => IsShowingShiny ? 0.0 : 1.0;

    public double SelectedOverlayOpacity => IsSelected ? 1.0 : 0.0;

    public SpiritCatalogVariantTileItem(
        SpiritCatalogItem item,
        string baseDisplayName,
        ISpiritCatalogService catalogService,
        bool isGlobalShiny)
    {
        Item = item;
        ShortLabel = SpiritCatalogHelpers.FormatVariantShortLabel(item, baseDisplayName);
        IsBossForm = SpiritCatalogHelpers.IsBossForm(item);
        NormalAvatar = SpiritCatalogHelpers.CreateAvatar(catalogService.ResolveAvatarPath(item.AvatarPath));
        _shinyAvatarPath = SpiritCatalogWindow.CanShowShiny(item)
            ? catalogService.ResolveAvatarPath(item.ShinyAvatarPath)
            : null;

        if (isGlobalShiny && HasShiny)
        {
            EnsureShinyAvatarLoaded();
            IsGlobalShiny = true;
        }
    }

    public void EnsureShinyAvatarLoaded()
    {
        if (_shinyLoadAttempted || !HasShiny)
        {
            return;
        }

        _shinyLoadAttempted = true;
        ShinyAvatar = SpiritCatalogHelpers.CreateAvatar(_shinyAvatarPath);
    }

    public void ApplyGlobalShiny(bool enabled)
    {
        if (enabled && HasShiny)
        {
            EnsureShinyAvatarLoaded();
        }

        IsGlobalShiny = enabled;
    }
}

public sealed class SpiritCatalogEvolutionNodeItem(
    string id,
    string name,
    string stage,
    BitmapImage? avatar,
    bool isCurrent,
    bool showArrowBefore)
{
    public string Id { get; } = id;

    public string IdDisplay => $"NO.{Id}";

    public string Name { get; } = name;

    public string Stage { get; } = stage;

    public BitmapImage? Avatar { get; } = avatar;

    public bool IsCurrent { get; } = isCurrent;

    public bool ShowArrowBefore { get; } = showArrowBefore;

    public Visibility ArrowVisibility => ShowArrowBefore ? Visibility.Visible : Visibility.Collapsed;

    public Visibility StageVisibility => !string.IsNullOrWhiteSpace(Stage) ? Visibility.Visible : Visibility.Collapsed;

    public double CurrentHighlightOpacity => IsCurrent ? 1.0 : 0.0;
}

public sealed class SpiritAttributeBadgeItem
{
    public string Name { get; }

    public SolidColorBrush DotBrush { get; }

    public SolidColorBrush BackgroundBrush { get; }

    public SolidColorBrush BorderBrush { get; }

    private SpiritAttributeBadgeItem(
        string name,
        SolidColorBrush dotBrush,
        SolidColorBrush backgroundBrush,
        SolidColorBrush borderBrush)
    {
        Name = name;
        DotBrush = dotBrush;
        BackgroundBrush = backgroundBrush;
        BorderBrush = borderBrush;
    }

    public static SpiritAttributeBadgeItem Create(string attributeName)
    {
        var color = SpiritCatalogHelpers.GetAttributeAccentColor(attributeName);
        return new SpiritAttributeBadgeItem(
            attributeName,
            new SolidColorBrush(color),
            new SolidColorBrush(Color.FromArgb(0x22, color.R, color.G, color.B)),
            new SolidColorBrush(Color.FromArgb(0x4D, color.R, color.G, color.B)));
    }
}

public static class SpiritCatalogHelpers
{
    public static bool IsBossForm(SpiritCatalogItem item)
    {
        return string.Equals(item.Stage, "首领形态", StringComparison.Ordinal)
            || string.Equals(item.Form, "首领形态", StringComparison.Ordinal);
    }

    public static string FormatVariantShortLabel(SpiritCatalogItem variant, string baseDisplayName)
    {
        var regional = variant.RegionalForm?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(regional)
            && !string.Equals(regional, "本来的样子", StringComparison.Ordinal))
        {
            return TrimVariantSuffix(regional);
        }

        var parenthesized = ExtractParenthesizedContent(variant.Name);
        if (!string.IsNullOrWhiteSpace(parenthesized))
        {
            return TrimVariantSuffix(parenthesized);
        }

        var fullName = variant.Name?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(fullName)
            && !string.Equals(fullName, baseDisplayName, StringComparison.Ordinal))
        {
            return fullName;
        }

        if (!string.IsNullOrWhiteSpace(variant.Form))
        {
            return variant.Form.Trim();
        }

        return fullName;
    }

    public static bool MatchesFilter(
        SpiritCatalogItem representative,
        IReadOnlyList<SpiritCatalogItem> variants,
        bool hasAnyShiny,
        string? searchKeyword,
        bool onlyShiny)
    {
        if (onlyShiny && !hasAnyShiny)
        {
            return false;
        }

        var keyword = searchKeyword?.Trim();
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return true;
        }

        if (representative.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || $"NO.{representative.Id}".Contains(keyword, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var variant in variants)
        {
            if (variant.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || variant.BaseName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || variant.WikiName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || variant.RegionalForm.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || variant.Form.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (variant.Aliases.Any(alias => alias.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    public static SpiritCatalogItem FindBestMatchingVariant(
        SpiritCatalogItem representative,
        IReadOnlyList<SpiritCatalogItem> variants,
        string? searchKeyword)
    {
        var keyword = searchKeyword?.Trim();
        if (string.IsNullOrWhiteSpace(keyword) || variants.Count <= 1)
        {
            return representative;
        }

        // 若搜索词直接命中代表形态名称或编号，仍以代表形态为默认选中。
        if (representative.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || $"NO.{representative.Id}".Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || representative.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
        {
            return representative;
        }

        var matched = variants.FirstOrDefault(v =>
            v.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || v.RegionalForm.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || v.Aliases.Any(alias => alias.Contains(keyword, StringComparison.OrdinalIgnoreCase)));

        return matched ?? representative;
    }

    public static BitmapImage? CreateAvatar(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        return new BitmapImage(new Uri(path, UriKind.Absolute));
    }

    public static Color GetAttributeAccentColor(string attributeName)
    {
        return attributeName.Trim() switch
        {
            "光" => Color.FromArgb(0xFF, 0xF5, 0xC4, 0x51),
            "火" => Color.FromArgb(0xFF, 0xF0, 0x6C, 0x4E),
            "水" => Color.FromArgb(0xFF, 0x4E, 0xA8, 0xE8),
            "草" => Color.FromArgb(0xFF, 0x52, 0xC4, 0x7A),
            "电" => Color.FromArgb(0xFF, 0xF2, 0xCE, 0x3C),
            "冰" => Color.FromArgb(0xFF, 0x63, 0xD2, 0xE6),
            "翼" => Color.FromArgb(0xFF, 0x86, 0xB8, 0xF5),
            "地" => Color.FromArgb(0xFF, 0xCC, 0x99, 0x5C),
            "虫" => Color.FromArgb(0xFF, 0x9C, 0xC8, 0x4E),
            "毒" => Color.FromArgb(0xFF, 0xB3, 0x72, 0xE0),
            "幽" => Color.FromArgb(0xFF, 0x8D, 0x7C, 0xE6),
            "恶" => Color.FromArgb(0xFF, 0x8A, 0x7E, 0x9A),
            "萌" => Color.FromArgb(0xFF, 0xF0, 0x8C, 0xB6),
            "武" => Color.FromArgb(0xFF, 0xDE, 0x7A, 0x56),
            "幻" => Color.FromArgb(0xFF, 0xD8, 0x7A, 0xD5),
            "机械" => Color.FromArgb(0xFF, 0x8E, 0xA2, 0xB5),
            "龙" => Color.FromArgb(0xFF, 0x6D, 0x85, 0xF2),
            "普通" => Color.FromArgb(0xFF, 0xA5, 0xAB, 0xB6),
            _ => Color.FromArgb(0xFF, 0xA0, 0xA8, 0xB8)
        };
    }

    private static string ExtractParenthesizedContent(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var open = text.IndexOf('（');
        var close = open >= 0 ? text.IndexOf('）', open + 1) : -1;
        if (open >= 0 && close > open + 1)
        {
            return text[(open + 1)..close].Trim();
        }

        open = text.IndexOf('(');
        close = open >= 0 ? text.IndexOf(')', open + 1) : -1;
        if (open >= 0 && close > open + 1)
        {
            return text[(open + 1)..close].Trim();
        }

        return string.Empty;
    }

    private static string TrimVariantSuffix(string text)
    {
        var result = text.Trim();
        if (result.EndsWith("的样子", StringComparison.Ordinal) && result.Length > 4)
        {
            result = result[..^3];
        }
        else if (result.EndsWith("形态", StringComparison.Ordinal) && result.Length > 3)
        {
            result = result[..^2];
        }
        else if (result.EndsWith("分支", StringComparison.Ordinal) && result.Length > 4)
        {
            result = result[..^2];
        }

        return result;
    }
}
