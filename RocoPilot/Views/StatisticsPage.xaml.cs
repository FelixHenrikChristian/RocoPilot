using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using RocoPilot.Controls;
using RocoPilot.Helpers;
using RocoPilot.Services.Encounters;
using RocoPilot.ViewModels;
using RocoPilot.Views.Windows;

using Windows.UI;

namespace RocoPilot.Views;

public sealed partial class StatisticsPage : Page
{
    private static readonly TimeSpan ScrollBarHideDelay = TimeSpan.FromMilliseconds(700);

    private readonly Dictionary<ScrollViewer, DispatcherTimer> _scrollBarHideTimers = [];
    private StatisticsDetailWindow? _activeShinyDetailWindow;
    private StatisticDetailAction _requestedShinyDetailAction = StatisticDetailAction.None;
    private ShinyCaptureDetailItem? _requestedShinyDetailItem;
    private StatisticsSyncWindow? _statisticsSyncWindow;
    private bool _uidConfirmationDialogOpen;
    private bool _uidConfirmationSubscribed;
    private readonly DispatcherTimer _seasonRefreshTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateOnly _displayDate;

    public StatisticsViewModel ViewModel
    {
        get;
    }

    public StatisticsPage()
    {
        ViewModel = App.GetService<StatisticsViewModel>();
        InitializeComponent();
        _seasonRefreshTimer.Tick += (_, _) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            if (today == _displayDate) return;
            _displayDate = today;
            ViewModel.RefreshStatistics();
        };
        Loaded += StatisticsPage_Loaded;
        Unloaded += StatisticsPage_Unloaded;
    }

    private async void StatisticsPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_uidConfirmationSubscribed)
        {
            ViewModel.UidConfirmationChanged += ViewModel_UidConfirmationChanged;
            _uidConfirmationSubscribed = true;
        }

        await ViewModel.LoadAsync();
        // 加载期间可能已切走页面，不能在 Unloaded 停止后重新启动计时器。
        if (!_uidConfirmationSubscribed) return;
        _displayDate = DateOnly.FromDateTime(DateTime.Now);
        ViewModel.RefreshStatistics();
        _seasonRefreshTimer.Start();
        await ShowPendingUidConfirmationAsync(force: false, retryFirst: false);
    }

    private void StatisticsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _seasonRefreshTimer.Stop();
        if (!_uidConfirmationSubscribed)
        {
            return;
        }

        ViewModel.UidConfirmationChanged -= ViewModel_UidConfirmationChanged;
        _uidConfirmationSubscribed = false;
    }

    private async void ViewModel_UidConfirmationChanged(object? sender, EventArgs e)
    {
        await ShowPendingUidConfirmationAsync(force: false, retryFirst: false);
    }

    private async void AccountListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not AccountStatisticsOption account)
        {
            return;
        }

        await ViewModel.RunOperationAsync("统计账号确认失败", async () =>
        {
            if (ViewModel.PendingUidConfirmation is not null)
                await ViewModel.ConfirmUidAsync(account.Uid);
            else
                ViewModel.SelectAccount(account);
            AccountSelectorFlyout.Hide();
        });
    }

    private void UidWarningButton_PointerEntered(
        object sender,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (ViewModel.PendingUidConfirmation is not null)
        {
            UidWarningFlyout.ShowAt(UidWarningButton);
        }
    }

    private async void RetryUidConfirmationMenuItem_Click(object sender, RoutedEventArgs e)
    {
        await ShowPendingUidConfirmationAsync(force: true, retryFirst: true);
    }

    private async void ManualUidConfirmationMenuItem_Click(object sender, RoutedEventArgs e)
    {
        await ShowPendingUidConfirmationAsync(force: true, retryFirst: false);
    }

    private async Task ShowPendingUidConfirmationAsync(bool force, bool retryFirst)
    {
        var pending = ViewModel.PendingUidConfirmation;
        if (_uidConfirmationDialogOpen
            || pending is null
            || (!force && pending.WasPresented))
        {
            return;
        }

        _uidConfirmationDialogOpen = true;
        try
        {
            if (retryFirst)
            {
                await ViewModel.RetryUidDetectionAsync();
            }
            else
            {
                ViewModel.MarkPendingUidConfirmationPresented();
            }

            while (ViewModel.PendingUidConfirmation is { } request)
            {
                var result = await StatisticsUidConfirmationDialog.ShowAsync(
                    XamlRoot,
                    request);
                if (result.Action == StatisticsUidConfirmationDialogAction.Retry)
                {
                    await ViewModel.RetryUidDetectionAsync();
                    continue;
                }

                if (result.Action == StatisticsUidConfirmationDialogAction.Confirm
                    && result.Uid is { } uid)
                {
                    await ViewModel.ConfirmUidAsync(uid);
                }

                return;
            }
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("统计账号确认失败", ex);
        }
        finally
        {
            _uidConfirmationDialogOpen = false;
        }
    }

    private async void AddAccountButton_Click(object sender, RoutedEventArgs e)
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null)
        {
            return;
        }

        var dialog = new StatisticsAccountAddDialog
        {
            XamlRoot = xamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.RunOperationAsync("添加账号失败", async () =>
        {
            if (await ViewModel.AddAccountAsync(dialog.Uid))
            {
                if (ViewModel.PendingUidConfirmation is not null)
                    await ViewModel.ConfirmUidAsync(dialog.Uid);

                AccountSelectorFlyout.Hide();
            }
        });
    }

    private void AccountItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement target
            || target.DataContext is not AccountStatisticsOption account)
        {
            return;
        }

        var deleteItem = new MenuFlyoutItem
        {
            Text = "删除账号"
        };
        deleteItem.Click += async (_, _) => await ConfirmDeleteAccountAsync(account);

        var flyout = new MenuFlyout();
        flyout.Items.Add(deleteItem);
        flyout.ShowAt(target);
        e.Handled = true;
    }

    private async Task ConfirmDeleteAccountAsync(AccountStatisticsOption account)
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null)
        {
            return;
        }

        var dialog = new StatisticsAccountDeleteDialog(account.Uid)
        {
            XamlRoot = xamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RunOperationAsync("删除账号失败", async () =>
            {
                await ViewModel.DeleteAccountAsync(account.Uid);
                AccountSelectorFlyout.Hide();
            });
        }
    }

    private void StatisticsRow_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (FindRowHoverHighlight(sender) is { } highlight)
        {
            highlight.Opacity = 1;
        }
    }

    private void StatisticsRow_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (FindRowHoverHighlight(sender) is { } highlight)
        {
            highlight.Opacity = 0;
        }
    }

    private static UIElement? FindRowHoverHighlight(object sender)
    {
        if (sender is not Panel panel)
        {
            return null;
        }

        foreach (var child in panel.Children)
        {
            if (child is FrameworkElement { Tag: "HoverHighlight" })
            {
                return child;
            }
        }

        return null;
    }

    private async void PollutionCountItem_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement target
            || target.DataContext is not SpiritCountItem item
            || string.IsNullOrWhiteSpace(item.Season))
        {
            return;
        }

        await ShowEncounterDetailsAsync(item.Season, item);
        e.Handled = true;
    }

    private async void ShinyCountItem_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement target || target.DataContext is not SpiritCountItem item)
        {
            return;
        }

        await ShowShinyDetailsAsync(item);
        e.Handled = true;
    }

    private void PollutionCountItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: SpiritCountItem item } target
            || ViewModel.Overview.SelectedAccount is not { } account)
            return;

        var menu = new MenuFlyout();
        if (item.Season == EncounterSeasonTimeline.PendingSeasonId)
        {
            menu.Items.Add(CreateStatisticMenuItem("确认归入正式赛季", () => ShowEncounterDetailsAsync(item.Season, item)));
        }
        else
        {
            menu.Items.Add(CreateStatisticMenuItem("详情", () => ShowEncounterDetailsAsync(item.Season, item)));
            menu.Items.Add(CreateStatisticMenuItem("编辑", () => EditEncounterAsync(account.Uid, item.Season, item)));
            menu.Items.Add(CreateStatisticMenuItem("删除", () => DeleteEncounterAsync(account.Uid, item.Season, item)));
        }
        menu.ShowAt(target, e.GetPosition(target));
    }

    private void ShinyCountItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: SpiritCountItem item } target
            || ViewModel.Overview.SelectedAccount is not { } account)
            return;

        var records = ViewModel.Overview.GetShinyCaptureDetails(item);
        if (records.Count == 0) return;

        var menu = new MenuFlyout();
        menu.Items.Add(CreateStatisticMenuItem("详情", () => ShowShinyDetailsAsync(item)));
        menu.Items.Add(CreateRecordAction("编辑", record => EditShinyCaptureAsync(account.Uid, record)));
        menu.Items.Add(CreateRecordAction("删除", record => DeleteShinyCaptureAsync(account.Uid, record)));
        menu.ShowAt(target, e.GetPosition(target));

        MenuFlyoutItemBase CreateRecordAction(string label, Func<ShinyCaptureDetailItem, Task> action)
        {
            if (records.Count == 1)
                return CreateStatisticMenuItem(label, () => action(records[0]));

            var submenu = new MenuFlyoutSubItem { Text = label };
            foreach (var record in records)
            {
                var text = $"{record.Position}. {record.SeasonDisplay} · {record.CapturedDateDisplay} {record.CapturedTimeDisplay}";
                submenu.Items.Add(CreateStatisticMenuItem(text, () => action(record)));
            }
            return submenu;
        }
    }

    private void PollutionBlank_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement target || target.DataContext is not SeasonStatisticsGroup season)
        {
            return;
        }

        var flyout = season.Id == EncounterSeasonTimeline.PendingSeasonId
            ? CreateAddStatisticMenu(() => ShowTemporaryStatisticsAsync(shiny: false), "确认归入正式赛季")
            : CreateAddStatisticMenu(() => AddEncounterAsync(season.Id));
        flyout.ShowAt(target, e.GetPosition(target));
        e.Handled = true;
    }

    private void ShinyBlank_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement target)
        {
            return;
        }

        var flyout = ViewModel.Overview.DefaultShinyAddSeasonId == EncounterSeasonTimeline.PendingSeasonId
            ? CreateAddStatisticMenu(() => ShowTemporaryStatisticsAsync(shiny: true), "确认归入正式赛季")
            : CreateAddStatisticMenu(AddShinyAsync);
        flyout.ShowAt(target, e.GetPosition(target));
        e.Handled = true;
    }

    private MenuFlyout CreateAddStatisticMenu(Func<Task> addHandler, string label = "新增条目")
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(CreateStatisticMenuItem(label, addHandler));
        return flyout;
    }

    private MenuFlyoutItem CreateStatisticMenuItem(string label, Func<Task> action)
    {
        var item = new MenuFlyoutItem { Text = label };
        item.Click += async (_, _) => await ViewModel.RunOperationAsync($"{label}失败", action);
        return item;
    }

    private async Task AddEncounterAsync(string seasonId)
    {
        var input = await StatisticsEntryDialogs.ShowStatisticEntryAsync(XamlRoot, "新增奇遇条目", "新增");
        if (input is null)
        {
            return;
        }

        await ViewModel.AddEncounterAsync(seasonId, input.Name, input.Count);
    }

    private async Task EditEncounterAsync(string accountUid, string seasonId, SpiritCountItem item)
    {
        var input = await StatisticsEntryDialogs.ShowStatisticEntryAsync(
            XamlRoot,
            "编辑奇遇条目",
            "保存",
            item.Name,
            item.Count);
        if (input is null)
        {
            return;
        }

        await ViewModel.EditEncounterAsync(accountUid, seasonId, item, input.Name, input.Count);
    }

    private async Task DeleteEncounterAsync(string accountUid, string seasonId, SpiritCountItem item)
    {
        if (await ConfirmDeleteEncounterAsync(seasonId, item))
        {
            await ViewModel.DeleteEncounterAsync(accountUid, seasonId, item);
        }
    }

    private async Task<bool> ConfirmDeleteEncounterAsync(string seasonId, SpiritCountItem item)
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null)
        {
            return false;
        }

        var dialog = StatisticsRecordDeleteDialog.ForEncounter(FormatSeasonDisplay(seasonId), item);
        dialog.XamlRoot = xamlRoot;

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task ShowEncounterDetailsAsync(string seasonId, SpiritCountItem item)
    {
        if (seasonId == EncounterSeasonTimeline.PendingSeasonId)
        {
            await ViewModel.RunOperationAsync("确认新赛季统计失败", () => ShowTemporaryStatisticsAsync(item.Name, false));
            return;
        }
        var xamlRoot = XamlRoot;
        if (xamlRoot is null || ViewModel.Overview.SelectedAccount is not { } account)
        {
            return;
        }

        var action = StatisticDetailAction.None;
        StatisticsDetailWindow? detailWindow = null;
        var editButton = CreateDialogIconButton("\uE70F", "编辑", GetResourceBrush("TextFillColorSecondaryBrush", new SolidColorBrush(Color.FromArgb(0xFF, 0x72, 0x76, 0x83))));
        var deleteButton = CreateDialogIconButton("\uE74D", "删除", new SolidColorBrush(Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C)));
        editButton.Click += (_, _) =>
        {
            action = StatisticDetailAction.Edit;
            detailWindow?.Close();
        };
        deleteButton.Click += (_, _) =>
        {
            action = StatisticDetailAction.Delete;
            detailWindow?.Close();
        };

        var headerCard = new Border
        {
            Style = (Style)Application.Current.Resources["DialogCardStyle"]
        };
        var headerGrid = new Grid { ColumnSpacing = 10 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.Children.Add(new Border
        {
            Width = 42,
            Height = 42,
            VerticalAlignment = VerticalAlignment.Center,
            Background = GetResourceBrush("ControlFillColorDefaultBrush", new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF))),
            CornerRadius = (CornerRadius)Application.Current.Resources["OverlayCornerRadius"],
            Child = CreateDialogAvatarContent(
                item.Avatar,
                "\uE77B",
                GetResourceBrush("AccentFillColorDefaultBrush", new SolidColorBrush(Color.FromArgb(0xFF, 0xEB, 0xB0, 0x5B))),
                19)
        });
        var titlePanel = new StackPanel { Spacing = 3 };
        titlePanel.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        });
        titlePanel.Children.Add(new TextBlock
        {
            Text = $"{FormatSeasonDisplay(seasonId)} · 奇遇统计",
            FontSize = 13,
            Foreground = GetResourceBrush("TextFillColorSecondaryBrush", new SolidColorBrush(Color.FromArgb(0xFF, 0x5F, 0x64, 0x73))),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        });
        Grid.SetColumn(titlePanel, 1);
        Grid.SetColumn(editButton, 2);
        Grid.SetColumn(deleteButton, 3);
        headerGrid.Children.Add(titlePanel);
        headerGrid.Children.Add(editButton);
        headerGrid.Children.Add(deleteButton);
        headerCard.Child = headerGrid;

        var detailGrid = new Grid
        {
            ColumnSpacing = 10,
            RowSpacing = 10
        };
        detailGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        detailGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        detailGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        detailGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var countTile = CreateDialogInfoTile("\uE81D", "奇遇计数", $"{item.Count} 次");
        var progressTile = CreateDialogInfoTile("\uE9D2", "保底进度", $"{Math.Clamp(item.Count / Math.Max(1, item.PityThreshold), 0, 1):P0}");
        var latestTile = CreateDialogInfoTile("\uE787", "最近记录", item.LastCapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        Grid.SetColumn(progressTile, 1);
        Grid.SetRow(latestTile, 1);
        Grid.SetColumnSpan(latestTile, 2);
        detailGrid.Children.Add(countTile);
        detailGrid.Children.Add(progressTile);
        detailGrid.Children.Add(latestTile);

        var content = new StackPanel
        {
            Width = 420,
            Spacing = 14,
            Children =
            {
                headerCard,
                detailGrid
            }
        };

        detailWindow = new StatisticsDetailWindow("奇遇详情", content, App.MainWindow);
        await detailWindow.ShowAsync();

        try
        {
            if (action == StatisticDetailAction.Edit)
                await EditEncounterAsync(account.Uid, seasonId, item);
            else if (action == StatisticDetailAction.Delete)
                await DeleteEncounterAsync(account.Uid, seasonId, item);
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("奇遇操作失败", ex);
        }
    }

    private async Task AddShinyAsync()
    {
        var input = await StatisticsEntryDialogs.ShowShinyEntryAsync(XamlRoot);
        if (input is null)
        {
            return;
        }

        await ViewModel.AddShinyAsync(
            ViewModel.Overview.DefaultShinyAddSeasonId,
            input.Name,
            input.Count,
            input.CapturedAt,
            input.ResetEncounterCount,
            input.EncounterCountBeforeCapture);
    }

    private async Task ShowShinyDetailsAsync(SpiritCountItem item)
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null || ViewModel.Overview.SelectedAccount is not { } account)
        {
            return;
        }

        var details = ViewModel.Overview.GetShinyCaptureDetails(item).ToList();
        if (details.Count == 0)
        {
            return;
        }

        if (_activeShinyDetailWindow is not null)
        {
            _activeShinyDetailWindow.Activate();
            return;
        }

        var flipView = new FlipView
        {
            Width = 470,
            Height = 226,
            Background = null,
            ItemTemplate = Resources["ShinyCaptureDetailTemplate"] as DataTemplate,
            ItemsSource = details,
            SelectedIndex = 0
        };

        flipView.PointerWheelChanged += (_, args) =>
        {
            if (details.Count < 2)
            {
                return;
            }

            var wheelDelta = args.GetCurrentPoint(flipView).Properties.MouseWheelDelta;
            var direction = wheelDelta > 0 ? -1 : 1;
            flipView.SelectedIndex = (flipView.SelectedIndex + direction + details.Count) % details.Count;
            args.Handled = true;
        };

        var detailWindow = new StatisticsDetailWindow("异色详情", flipView, App.MainWindow);

        _activeShinyDetailWindow = detailWindow;
        _requestedShinyDetailAction = StatisticDetailAction.None;
        _requestedShinyDetailItem = null;

        try
        {
            await detailWindow.ShowAsync();
        }
        finally
        {
            if (ReferenceEquals(_activeShinyDetailWindow, detailWindow))
            {
                _activeShinyDetailWindow = null;
            }
        }

        var action = _requestedShinyDetailAction;
        var selectedDetail = _requestedShinyDetailItem;
        _requestedShinyDetailAction = StatisticDetailAction.None;
        _requestedShinyDetailItem = null;
        if (selectedDetail is null)
        {
            return;
        }

        try
        {
            if (action == StatisticDetailAction.Edit)
                await EditShinyCaptureAsync(account.Uid, selectedDetail);
            else if (action == StatisticDetailAction.Delete)
                await DeleteShinyCaptureAsync(account.Uid, selectedDetail);
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("异色操作失败", ex);
        }
    }

    private void ShinyCaptureEditButton_Click(object sender, RoutedEventArgs e)
    {
        RequestShinyDetailAction(sender, StatisticDetailAction.Edit);
    }

    private void ShinyCaptureDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        RequestShinyDetailAction(sender, StatisticDetailAction.Delete);
    }

    private void RequestShinyDetailAction(object sender, StatisticDetailAction action)
    {
        if (sender is not FrameworkElement { DataContext: ShinyCaptureDetailItem item })
        {
            return;
        }

        _requestedShinyDetailAction = action;
        _requestedShinyDetailItem = item;
        _activeShinyDetailWindow?.Close();
    }

    private async Task EditShinyCaptureAsync(string accountUid, ShinyCaptureDetailItem item)
    {
        var input = await StatisticsEntryDialogs.ShowShinyCaptureEditAsync(XamlRoot, item);
        if (input is null)
        {
            return;
        }

        await ViewModel.EditShinyCaptureAsync(
            accountUid,
            item,
            input.Name,
            input.EncounterCountBeforeCapture,
            input.CapturedAt);
    }

    private async Task DeleteShinyCaptureAsync(string accountUid, ShinyCaptureDetailItem item)
    {
        if (await ConfirmDeleteShinyCaptureAsync(item))
        {
            await ViewModel.DeleteShinyCaptureAsync(accountUid, item);
        }
    }

    private async Task<bool> ConfirmDeleteShinyCaptureAsync(ShinyCaptureDetailItem item)
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null)
        {
            return false;
        }

        var dialog = StatisticsRecordDeleteDialog.ForShiny(item);
        dialog.XamlRoot = xamlRoot;

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private static UIElement CreateDialogAvatarContent(
        BitmapImage? avatar,
        string fallbackGlyph,
        Brush fallbackBrush,
        double fallbackFontSize)
    {
        if (avatar is not null)
        {
            return new Image
            {
                Margin = new Thickness(2),
                Source = avatar,
                Stretch = Stretch.Uniform
            };
        }

        return new FontIcon
        {
            Glyph = fallbackGlyph,
            FontSize = fallbackFontSize,
            Foreground = fallbackBrush,
            FontFamily = Application.Current.Resources["SymbolThemeFontFamily"] as FontFamily
        };
    }

    private static Border CreateDialogInfoTile(string glyph, string label, string value)
    {
        var tile = new Border
        {
            Style = (Style)Application.Current.Resources["DialogCardStyle"]
        };
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = 13,
            Foreground = GetResourceBrush("AccentFillColorDefaultBrush", new SolidColorBrush(Color.FromArgb(0xFF, 0xEB, 0xB0, 0x5B))),
            FontFamily = Application.Current.Resources["SymbolThemeFontFamily"] as FontFamily
        });
        var textPanel = new StackPanel { Spacing = 3 };
        textPanel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = GetResourceBrush("TextFillColorSecondaryBrush", new SolidColorBrush(Color.FromArgb(0xFF, 0x72, 0x76, 0x83))),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        });
        var valueBlock = new TextBlock
        {
            Text = value,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        };
        Typography.SetNumeralAlignment(valueBlock, FontNumeralAlignment.Tabular);
        textPanel.Children.Add(valueBlock);
        Grid.SetColumn(textPanel, 1);
        grid.Children.Add(textPanel);
        tile.Child = grid;
        return tile;
    }

    private static Brush GetResourceBrush(string key, Brush fallback)
    {
        return Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : fallback;
    }

    private static Button CreateDialogIconButton(string glyph, string tooltip, Brush foreground)
    {
        var button = new Button
        {
            Width = 32,
            Height = 32,
            MinHeight = 32,
            Padding = new Thickness(0),
            Background = GetResourceBrush("ControlFillColorDefaultBrush", new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF))),
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = 14,
                Foreground = foreground,
                FontFamily = Application.Current.Resources["SymbolThemeFontFamily"] as FontFamily
            }
        };
        ToolTipService.SetToolTip(button, tooltip);
        return button;
    }

    private static string FormatSeasonDisplay(string seasonId)
    {
        if (seasonId == EncounterSeasonTimeline.PendingSeasonId) return EncounterSeasonTimeline.PendingSeasonName;
        return string.IsNullOrWhiteSpace(seasonId) || seasonId.EndsWith("赛季", StringComparison.Ordinal)
            ? seasonId
            : $"{seasonId}赛季";
    }

    private async Task ShowTemporaryStatisticsAsync(string? name = null, bool? shiny = null)
    {
        var items = ViewModel.Overview.TemporaryItems
            .Where(x => (name is null || x.Name == name) && (shiny is null || x.IsShiny == shiny)).ToList();
        var input = await TemporaryStatisticsDialog.ShowAsync(XamlRoot, items, ViewModel.TransferSeasons);
        if (input is not null) await ViewModel.ConfirmTemporaryStatisticsAsync(input);
    }

    private async void TemporaryStatisticsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        button.IsEnabled = false;
        try
        {
            await ShowTemporaryStatisticsAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("确认新赛季统计失败", ex);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private async void ConfirmPendingShinyButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RunOperationAsync("确认异色失败", ViewModel.ConfirmLatestPendingShinyAsync);
    }

    private async void DiscardPendingShinyButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RunOperationAsync("忽略异色失败", ViewModel.DiscardLatestPendingShinyAsync);
    }

    private async void ImportStatisticsMenuFlyoutItem_Click(object sender, RoutedEventArgs e)
    {
        string? filePath;
        try
        {
            var picker = new FileOpenPicker(App.MainWindow.AppWindow.Id)
            {
                Title = "导入统计数据",
                SuggestedStartFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                FileTypeFilter = { ".json", "*" }
            };
            filePath = (await picker.PickSingleFileAsync())?.Path;
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("打开导入窗口失败", ex);
            return;
        }

        if (filePath is null)
        {
            return;
        }

        try
        {
            var json = await File.ReadAllTextAsync(filePath);
            await ViewModel.ImportFromJsonAsync(json);
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("导入失败", ex);
        }
    }

    private async void ExportStatisticsMenuFlyoutItem_Click(object sender, RoutedEventArgs e)
    {
        string? filePath;
        try
        {
            var picker = new FileSavePicker(App.MainWindow.AppWindow.Id)
            {
                Title = "导出统计数据",
                SuggestedStartFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                SuggestedFileName = $"RocoPilot_Statistics_{DateTimeOffset.Now:yyyyMMdd_HHmmss}.json",
                DefaultFileExtension = ".json",
                FileTypeChoices = { { "JSON 文件", new List<string> { ".json" } } }
            };
            filePath = (await picker.PickSaveFileAsync())?.Path;
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("打开导出窗口失败", ex);
            return;
        }

        if (filePath is null)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(filePath, ViewModel.ExportToJson());
            ViewModel.ShowExported(filePath);
        }
        catch (Exception ex)
        {
            ViewModel.ShowOperationFailed("导出失败", ex);
        }
    }

    private void OpenStatisticsSyncWindowMenuFlyoutItem_Click(object sender, RoutedEventArgs e)
    {
        if (_statisticsSyncWindow is not null)
        {
            _statisticsSyncWindow.Activate();
            return;
        }

        _statisticsSyncWindow = new StatisticsSyncWindow(ViewModel);
        _statisticsSyncWindow.Closed += (_, _) => _statisticsSyncWindow = null;
        WindowPlacementHelper.SetOwner(_statisticsSyncWindow, App.MainWindow);
        WindowPlacementHelper.CenterOnParent(_statisticsSyncWindow, App.MainWindow);
        _statisticsSyncWindow.Activate();
    }

    private async void ClearStatisticsMenuFlyoutItem_Click(object sender, RoutedEventArgs e)
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null)
        {
            return;
        }

        var dialog = new StatisticsClearDialog
        {
            XamlRoot = xamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RunOperationAsync("清空统计失败", ViewModel.ClearAllAsync);
        }
    }

    private void CardScrollViewer_ViewChanging(object sender, ScrollViewerViewChangingEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer)
        {
            return;
        }

        scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        RestartScrollBarHideTimer(scrollViewer);
    }

    private void CardScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        if (e.IsIntermediate || sender is not ScrollViewer scrollViewer)
        {
            return;
        }

        RestartScrollBarHideTimer(scrollViewer);
    }

    private void RestartScrollBarHideTimer(ScrollViewer scrollViewer)
    {
        if (!_scrollBarHideTimers.TryGetValue(scrollViewer, out var timer))
        {
            timer = new DispatcherTimer { Interval = ScrollBarHideDelay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            };
            _scrollBarHideTimers[scrollViewer] = timer;
        }

        timer.Stop();
        timer.Start();
    }

    private enum StatisticDetailAction
    {
        None,
        Edit,
        Delete
    }
}
