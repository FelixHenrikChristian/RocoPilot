using System.Collections.ObjectModel;
using System.Numerics;

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Spirits;
using RocoPilot.Helpers;
using RocoPilot.Models.Spirits;
using RocoPilot.Services;

using Windows.System;

namespace RocoPilot.Views.Windows;

public sealed partial class SpiritCatalogWindow : WindowEx
{
    private readonly ISpiritCatalogService _spiritCatalogService;
    private readonly IThemeSelectorService _themeSelectorService;

    private readonly List<SpiritCatalogGridItem> _allEntries = [];
    private readonly Dictionary<string, SpiritCatalogGridItem> _entriesById = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SpiritCatalogVariantTileItem> _allDetailVariants = [];

    private string? _sourceId;
    private bool _isLoaded;
    private bool _isGlobalShiny;
    private bool _isUpdatingFilters;
    private string _variantGroupFilter = "all";

    private SpiritCatalogGridItem? _selectedEntry;
    private SpiritCatalogVariantTileItem? _selectedVariantTile;

    public ObservableCollection<SpiritCatalogGridItem> FilteredItems { get; } = [];

    public ObservableCollection<SpiritAttributeBadgeItem> DetailAttributes { get; } = [];

    public ObservableCollection<SpiritCatalogVariantTileItem> VisibleVariants { get; } = [];

    public ObservableCollection<SpiritCatalogEvolutionNodeItem> EvolutionNodes { get; } = [];

    public SpiritCatalogWindow(string? sourceId = null)
    {
        _spiritCatalogService = App.GetService<ISpiritCatalogService>();
        _themeSelectorService = App.GetService<IThemeSelectorService>();
        _sourceId = string.IsNullOrWhiteSpace(sourceId) ? null : sourceId;

        InitializeComponent();

        ContentRoot.RequestedTheme = _themeSelectorService.Theme;
        AppAccentPaletteManager.RegisterWindow(this);

        Title = "精灵图鉴";
        AppWindow.Title = Title;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico"));
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        WindowPlacementHelper.ResizeToDipSize(this, App.MainWindow, 960, 640);
    }

    private async void ContentRoot_Loaded(object sender, RoutedEventArgs e)
    {
        if (_isLoaded)
        {
            return;
        }

        _isLoaded = true;
        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var previousSelectedId = _selectedEntry?.Id;

        try
        {
            var document = string.IsNullOrWhiteSpace(_sourceId)
                ? await _spiritCatalogService.LoadAsync()
                : await _spiritCatalogService.LoadAsync(_sourceId);

            var variantsById = document.Spirits
                .GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => SortVariants(group).ToList(), StringComparer.OrdinalIgnoreCase);

            _allEntries.Clear();
            _entriesById.Clear();

            foreach (var variants in variantsById.Values.OrderBy(group => ParseId(group[0].Id)))
            {
                var representative = ChooseRepresentative(variants);
                if (representative is null)
                {
                    continue;
                }

                var shinyItems = GetShinyVariants(representative, variants);
                var chainIds = BuildEvolutionChainIds(representative, variantsById);
                var entry = new SpiritCatalogGridItem(
                    representative,
                    variants,
                    shinyItems,
                    chainIds,
                    _spiritCatalogService);
                entry.ApplyGlobalShiny(_isGlobalShiny);

                _allEntries.Add(entry);
                _entriesById[entry.Id] = entry;
            }

            UpdateSourceFooter(document);
            ApplyFilters();

            if (!string.IsNullOrWhiteSpace(previousSelectedId)
                && _entriesById.TryGetValue(previousSelectedId, out var restored))
            {
                OpenDetail(restored, preferredVariant: null, animateOpen: false);
            }
            else
            {
                CloseDetail();
            }
        }
        catch (Exception ex)
        {
            _allEntries.Clear();
            _entriesById.Clear();
            FilteredItems.Clear();
            CloseDetail();
            SummaryText.Text = $"图鉴数据加载失败：{ex.Message}";
            UpdatedAtText.Text = string.Empty;
            SourceLink.Content = string.Empty;
            SourceLink.NavigateUri = null;
            EmptyStateText.Text = "图鉴数据加载失败";
            ResetFiltersButton.Visibility = Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Visible;
        }
    }

    public async Task SetSourceAsync(string? sourceId)
    {
        var normalizedSourceId = string.IsNullOrWhiteSpace(sourceId) ? null : sourceId;
        if (string.Equals(_sourceId, normalizedSourceId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _sourceId = normalizedSourceId;
        if (_isLoaded)
        {
            await ReloadAsync();
        }
    }

    private void UpdateSourceFooter(SpiritCatalogDocument document)
    {
        SourceLink.Content = document.Source.Name;
        SourceLink.NavigateUri = Uri.TryCreate(document.Source.ListUrl, UriKind.Absolute, out var sourceUri)
            ? sourceUri
            : null;
        UpdatedAtText.Text = document.Source.ScrapedAt == default
            ? "更新时间：未同步"
            : $"更新时间：{document.Source.ScrapedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
    }

    private void ApplyFilters()
    {
        var keyword = SearchBox.Text?.Trim() ?? string.Empty;
        var onlyShiny = _isGlobalShiny;
        var hasActiveFilter = !string.IsNullOrWhiteSpace(keyword) || onlyShiny;

        FilteredItems.Clear();
        foreach (var entry in _allEntries)
        {
            if (SpiritCatalogHelpers.MatchesFilter(
                entry.Representative,
                entry.Variants,
                entry.HasAnyShiny,
                keyword,
                onlyShiny))
            {
                FilteredItems.Add(entry);
            }
        }

        SummaryText.Text = hasActiveFilter
            ? $"显示 {FilteredItems.Count} / {_allEntries.Count} 个编号"
            : $"{_allEntries.Count} 个图鉴编号";

        if (FilteredItems.Count == 0)
        {
            EmptyStateText.Text = _allEntries.Count == 0 ? "暂无图鉴数据" : "没有符合筛选条件的精灵";
            ResetFiltersButton.Visibility = hasActiveFilter ? Visibility.Visible : Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyState.Visibility = Visibility.Collapsed;
        }
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_isUpdatingFilters)
        {
            return;
        }

        ApplyFilters();
    }

    private void ResetFiltersButton_Click(object sender, RoutedEventArgs e)
    {
        _isUpdatingFilters = true;
        try
        {
            SearchBox.Text = string.Empty;
            ShinyModeToggle.IsChecked = false;
            SetShinyMode(false);
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    private void ShinyModeToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingFilters)
        {
            return;
        }

        SetShinyMode(ShinyModeToggle.IsChecked == true);
        ApplyFilters();
    }

    private void SetShinyMode(bool enabled)
    {
        _isGlobalShiny = enabled;
        foreach (var entry in _allEntries)
        {
            entry.ApplyGlobalShiny(_isGlobalShiny);
        }

        foreach (var tile in _allDetailVariants)
        {
            tile.ApplyGlobalShiny(_isGlobalShiny);
        }

        if (_selectedVariantTile is not null)
        {
            DetailShinyToggle.IsChecked = _isGlobalShiny && _selectedVariantTile.HasShiny;
            UpdateDetailHeroShinyState();
        }
    }

    private void CatalogGridView_ContainerContentChanging(
        ListViewBase sender,
        ContainerContentChangingEventArgs args)
    {
        if (args.Item is SpiritCatalogGridItem item)
        {
            item.IsHovering = false;
        }

        if (args.ItemContainer?.ContentTemplateRoot is FrameworkElement root)
        {
            SetCardHoverOpacity(root, 0);
        }
    }

    private void CatalogCard_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        SetCardHoverOpacity(element, 1);
        if (element.DataContext is SpiritCatalogGridItem item)
        {
            if (item.HasShiny)
            {
                item.EnsureShinyAvatarLoaded();
            }

            item.IsHovering = true;
        }
    }

    private void CatalogCard_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        SetCardHoverOpacity(element, 0);
        if (element.DataContext is SpiritCatalogGridItem item)
        {
            item.IsHovering = false;
        }
    }

    private void CatalogGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not SpiritCatalogGridItem entry)
        {
            return;
        }

        var preferredVariant = SpiritCatalogHelpers.FindBestMatchingVariant(
            entry.Representative,
            entry.Variants,
            SearchBox.Text);
        OpenDetail(entry, preferredVariant, animateOpen: DetailPanelHost.Visibility == Visibility.Collapsed);
    }

    private void CloseDetailButton_Click(object sender, RoutedEventArgs e)
    {
        CloseDetail();
    }

    private void ContentRoot_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && DetailPanelHost.Visibility == Visibility.Visible)
        {
            CloseDetail();
            e.Handled = true;
        }
    }

    private void OpenDetail(
        SpiritCatalogGridItem entry,
        SpiritCatalogItem? preferredVariant,
        bool animateOpen)
    {
        if (_selectedEntry is not null && !ReferenceEquals(_selectedEntry, entry))
        {
            _selectedEntry.IsSelected = false;
        }

        _selectedEntry = entry;
        entry.IsSelected = true;

        // 准备全部形态与变种缩略图
        _allDetailVariants.Clear();
        foreach (var variant in entry.Variants)
        {
            _allDetailVariants.Add(new SpiritCatalogVariantTileItem(
                variant,
                entry.Name,
                _spiritCatalogService,
                _isGlobalShiny));
        }

        var hasRegular = _allDetailVariants.Any(static t => !t.IsBossForm);
        var hasBoss = _allDetailVariants.Any(static t => t.IsBossForm);
        VariantGroupFilterPanel.Visibility = _allDetailVariants.Count > 1 && hasRegular && hasBoss
            ? Visibility.Visible
            : Visibility.Collapsed;
        SetVariantGroupFilter("all");

        VariantsSection.Visibility = _allDetailVariants.Count > 1
            ? Visibility.Visible
            : Visibility.Collapsed;
        VariantsCountText.Text = $"{_allDetailVariants.Count} 种";

        // 选中目标变种（支持搜索特定变种名时自动定位）
        var targetTile = preferredVariant is not null
            ? _allDetailVariants.FirstOrDefault(t => ReferenceEquals(t.Item, preferredVariant))
                ?? _allDetailVariants.FirstOrDefault()
            : _allDetailVariants.FirstOrDefault();
        SelectDetailVariant(targetTile);

        // 进化链节点流（仅当存在 >= 2 个不同编号时展示）
        PopulateEvolutionChain(entry);

        // 别名（过滤掉与当前名称完全相同的项）
        PopulateAliases(entry);

        DetailScrollViewer.ChangeView(null, 0, null, disableAnimation: true);

        var wasCollapsed = DetailPanelHost.Visibility == Visibility.Collapsed;
        DetailPanelHost.Visibility = Visibility.Visible;
        if (animateOpen && wasCollapsed)
        {
            AnimateDrawerEntrance(DetailPanelHost);
        }
    }

    private void CloseDetail()
    {
        if (_selectedEntry is not null)
        {
            _selectedEntry.IsSelected = false;
            _selectedEntry = null;
        }

        _selectedVariantTile = null;
        _allDetailVariants.Clear();
        VisibleVariants.Clear();
        EvolutionNodes.Clear();
        DetailAttributes.Clear();
        DetailPanelHost.Visibility = Visibility.Collapsed;
    }

    private void SelectDetailVariant(SpiritCatalogVariantTileItem? tile)
    {
        if (_selectedVariantTile is not null && !ReferenceEquals(_selectedVariantTile, tile))
        {
            _selectedVariantTile.IsSelected = false;
        }

        _selectedVariantTile = tile;
        if (tile is null)
        {
            return;
        }

        tile.IsSelected = true;
        var item = tile.Item;

        DetailIdText.Text = $"NO.{item.Id}";
        DetailTitleText.Text = item.Name;

        // 阶段 / 形态小标签
        var stageLabel = !string.IsNullOrWhiteSpace(item.Stage)
            ? item.Stage.Trim()
            : item.Form.Trim();
        DetailStageText.Text = stageLabel;
        DetailStageBadge.Visibility = !string.IsNullOrWhiteSpace(stageLabel)
            ? Visibility.Visible
            : Visibility.Collapsed;

        // 主/副属性彩色徽章
        DetailAttributes.Clear();
        if (!string.IsNullOrWhiteSpace(item.PrimaryAttribute))
        {
            DetailAttributes.Add(SpiritAttributeBadgeItem.Create(item.PrimaryAttribute.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(item.SecondaryAttribute)
            && !string.Equals(item.SecondaryAttribute, item.PrimaryAttribute, StringComparison.Ordinal))
        {
            DetailAttributes.Add(SpiritAttributeBadgeItem.Create(item.SecondaryAttribute.Trim()));
        }

        // 大图普通与异色资源
        DetailNormalImage.Source = tile.NormalAvatar;
        if (tile.HasShiny)
        {
            tile.EnsureShinyAvatarLoaded();
            DetailShinyImage.Source = tile.ShinyAvatar;
            DetailShinyToggle.Visibility = Visibility.Visible;
            DetailShinyToggle.IsChecked = _isGlobalShiny;
        }
        else
        {
            DetailShinyImage.Source = null;
            DetailShinyToggle.Visibility = Visibility.Collapsed;
            DetailShinyToggle.IsChecked = false;
        }

        UpdateDetailHeroShinyState();

        // Wiki 直达链接
        if (Uri.TryCreate(item.PageUrl, UriKind.Absolute, out var pageUri))
        {
            DetailWikiLink.NavigateUri = pageUri;
            DetailWikiLink.Visibility = Visibility.Visible;
        }
        else
        {
            DetailWikiLink.NavigateUri = null;
            DetailWikiLink.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateDetailHeroShinyState()
    {
        var showShiny = _selectedVariantTile is { HasShiny: true } && DetailShinyToggle.IsChecked == true;
        DetailNormalImage.Opacity = showShiny ? 0.0 : 1.0;
        DetailShinyImage.Opacity = showShiny ? 1.0 : 0.0;

        if (_selectedVariantTile is null)
        {
            DetailHeroHintText.Text = string.Empty;
            return;
        }

        if (showShiny)
        {
            DetailHeroHintText.Text = "正在预览异色形态";
            return;
        }

        var item = _selectedVariantTile.Item;
        var formParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.Form))
        {
            formParts.Add(item.Form.Trim());
        }

        if (!string.IsNullOrWhiteSpace(item.RegionalForm)
            && !string.Equals(item.RegionalForm.Trim(), "本来的样子", StringComparison.Ordinal))
        {
            formParts.Add(item.RegionalForm.Trim());
        }

        DetailHeroHintText.Text = formParts.Count > 0
            ? string.Join(" · ", formParts)
            : "标准形态";
    }

    private void DetailShinyToggle_Click(object sender, RoutedEventArgs e)
    {
        UpdateDetailHeroShinyState();
    }

    private void VariantGroupFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string group })
        {
            SetVariantGroupFilter(group);
        }
    }

    private void SetVariantGroupFilter(string group)
    {
        _variantGroupFilter = group;
        VariantGroupAllToggle.IsChecked = group == "all";
        VariantGroupRegularToggle.IsChecked = group == "regular";
        VariantGroupBossToggle.IsChecked = group == "boss";

        VisibleVariants.Clear();
        foreach (var tile in _allDetailVariants)
        {
            var include = group switch
            {
                "regular" => !tile.IsBossForm,
                "boss" => tile.IsBossForm,
                _ => true
            };
            if (include)
            {
                VisibleVariants.Add(tile);
            }
        }
    }

    private void VariantsGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SpiritCatalogVariantTileItem tile)
        {
            SelectDetailVariant(tile);
        }
    }

    private void VariantTile_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        SetCardHoverOpacity(element, 1);
        if (element.DataContext is SpiritCatalogVariantTileItem tile)
        {
            if (tile.HasShiny)
            {
                tile.EnsureShinyAvatarLoaded();
            }

            tile.IsHovering = true;
        }
    }

    private void VariantTile_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        SetCardHoverOpacity(element, 0);
        if (element.DataContext is SpiritCatalogVariantTileItem tile)
        {
            tile.IsHovering = false;
        }
    }

    private void PopulateEvolutionChain(SpiritCatalogGridItem entry)
    {
        EvolutionNodes.Clear();
        if (entry.EvolutionChainIds.Count <= 1)
        {
            EvolutionSection.Visibility = Visibility.Collapsed;
            return;
        }

        for (var i = 0; i < entry.EvolutionChainIds.Count; i++)
        {
            var id = entry.EvolutionChainIds[i];
            if (!_entriesById.TryGetValue(id, out var memberEntry))
            {
                continue;
            }

            EvolutionNodes.Add(new SpiritCatalogEvolutionNodeItem(
                memberEntry.Id,
                memberEntry.Name,
                memberEntry.Representative.Stage,
                memberEntry.NormalAvatar,
                string.Equals(memberEntry.Id, entry.Id, StringComparison.OrdinalIgnoreCase),
                EvolutionNodes.Count > 0));
        }

        EvolutionCountText.Text = $"{EvolutionNodes.Count} 阶段";
        EvolutionSection.Visibility = EvolutionNodes.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EvolutionNodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string targetId }
            || !_entriesById.TryGetValue(targetId, out var targetEntry))
        {
            return;
        }

        OpenDetail(targetEntry, preferredVariant: null, animateOpen: false);
        if (FilteredItems.Contains(targetEntry))
        {
            CatalogGridView.ScrollIntoView(targetEntry);
        }
    }

    private void PopulateAliases(SpiritCatalogGridItem entry)
    {
        var excludedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            entry.Name,
            entry.Representative.Name
        };
        var extraAliases = entry.Variants
            .SelectMany(static v => v.Aliases)
            .Where(a => !string.IsNullOrWhiteSpace(a) && !excludedNames.Contains(a.Trim()))
            .Select(static a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (extraAliases.Count > 0)
        {
            AliasesText.Text = string.Join(" / ", extraAliases);
            AliasesSection.Visibility = Visibility.Visible;
        }
        else
        {
            AliasesText.Text = string.Empty;
            AliasesSection.Visibility = Visibility.Collapsed;
        }
    }

    private static void SetCardHoverOpacity(DependencyObject root, double opacity)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Border { Tag: "HoverHighlight" } border)
            {
                border.Opacity = opacity;
                return;
            }
        }
    }

    private static void AnimateDrawerEntrance(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!UiMotionHelper.IsMotionEnabled())
        {
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation.X");
            visual.Opacity = 1f;
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var compositor = visual.Compositor;
        var decelerate = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.InsertKeyFrame(0f, 0f);
        opacityAnimation.InsertKeyFrame(1f, 1f, decelerate);
        opacityAnimation.Duration = TimeSpan.FromMilliseconds(190);

        var slideAnimation = compositor.CreateScalarKeyFrameAnimation();
        slideAnimation.InsertKeyFrame(0f, 16f);
        slideAnimation.InsertKeyFrame(1f, 0f, decelerate);
        slideAnimation.Duration = TimeSpan.FromMilliseconds(220);

        visual.StartAnimation("Opacity", opacityAnimation);
        visual.StartAnimation("Translation.X", slideAnimation);
    }

    private static List<string> BuildEvolutionChainIds(
        SpiritCatalogItem item,
        Dictionary<string, List<SpiritCatalogItem>> variantsById)
    {
        var ids = (item.EvolutionChain.Count == 0
                ? [item.Id]
                : item.EvolutionChain.Select(member => member.Id))
            .Where(id => !string.IsNullOrWhiteSpace(id) && variantsById.ContainsKey(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(ParseId)
            .ToList();

        return ids;
    }

    private static IReadOnlyList<SpiritCatalogItem> GetShinyVariants(
        SpiritCatalogItem item,
        IReadOnlyList<SpiritCatalogItem> variants)
    {
        // 先保留按同阶段匹配的逻辑；若当前代表形态没有异色但同编号下有任意非首领变种带异色，也一并纳入以供列表角标提示。
        var stageMatched = FilterShinyVariants(item, variants);
        if (stageMatched.Count > 0)
        {
            return stageMatched;
        }

        return variants.Where(CanShowShiny).ToList();
    }

    internal static IReadOnlyList<SpiritCatalogItem> FilterShinyVariants(
        SpiritCatalogItem item,
        IEnumerable<SpiritCatalogItem> variants)
    {
        return variants
            .Where(variant =>
                string.Equals(variant.Id, item.Id, StringComparison.OrdinalIgnoreCase)
                && string.Equals(variant.Stage, item.Stage, StringComparison.Ordinal)
                && CanShowShiny(variant))
            .ToList();
    }

    internal static bool CanShowShiny(SpiritCatalogItem item)
    {
        return item.HasShiny
            && !string.IsNullOrWhiteSpace(item.ShinyAvatarPath)
            && !string.Equals(item.Stage, "首领形态", StringComparison.Ordinal)
            && !string.Equals(item.Form, "首领形态", StringComparison.Ordinal);
    }

    internal static SpiritCatalogItem? ChooseRepresentative(IReadOnlyList<SpiritCatalogItem> variants)
    {
        return variants
            .OrderBy(item => string.Equals(item.Form, "原始形态", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(item => IsDefaultRegionalForm(item.RegionalForm) ? 0 : 1)
            .ThenBy(item => item.Name.Length)
            .ThenBy(item => item.Name, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    internal static IEnumerable<SpiritCatalogItem> SortVariants(IEnumerable<SpiritCatalogItem> variants)
    {
        var list = variants.ToList();
        var representative = ChooseRepresentative(list);
        return list
            .OrderBy(item => ReferenceEquals(item, representative) ? 0 : 1)
            .ThenBy(item => SpiritCatalogHelpers.IsBossForm(item) ? 1 : 0)
            .ThenBy(item => item.Name, StringComparer.Ordinal);
    }

    private static bool IsDefaultRegionalForm(string? regionalForm)
    {
        return string.IsNullOrWhiteSpace(regionalForm)
            || string.Equals(regionalForm.Trim(), "本来的样子", StringComparison.Ordinal);
    }

    internal static int ParseId(string id)
    {
        return int.TryParse(id, out var value) ? value : int.MaxValue;
    }
}
