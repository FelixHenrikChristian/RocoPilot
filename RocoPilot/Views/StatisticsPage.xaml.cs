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
    private FrameworkElement? _hoveredRow;
    private FrameworkElement? _contextMenuRow;
    private AppContentDialog? _activeEncounterDetailDialog;
    private StatisticDetailAction _requestedEncounterDetailAction = StatisticDetailAction.None;
    private AppContentDialog? _activeShinyDetailDialog;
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
        _hoveredRow = null;
        _contextMenuRow = null;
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
        if (sender is FrameworkElement row)
        {
            _hoveredRow = row;
        }

        if (FindRowHoverHighlight(sender) is { } highlight)
        {
            highlight.Opacity = 1;
        }
    }

    private void StatisticsRow_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (ReferenceEquals(_hoveredRow, sender))
        {
            _hoveredRow = null;
        }

        if (ReferenceEquals(_contextMenuRow, sender))
        {
            return;
        }

        if (FindRowHoverHighlight(sender) is { } highlight)
        {
            highlight.Opacity = 0;
        }
    }

    private void AttachContextMenuHighlight(FrameworkElement row, MenuFlyout menu)
    {
        if (_contextMenuRow is { } previous && !ReferenceEquals(previous, row))
        {
            if (!ReferenceEquals(_hoveredRow, previous) && FindRowHoverHighlight(previous) is { } prevHighlight)
            {
                prevHighlight.Opacity = 0;
            }
        }

        _contextMenuRow = row;
        if (FindRowHoverHighlight(row) is { } highlight)
        {
            highlight.Opacity = 1;
        }

        menu.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_contextMenuRow, row))
            {
                return;
            }

            _contextMenuRow = null;
            if (!ReferenceEquals(_hoveredRow, row) && FindRowHoverHighlight(row) is { } closingHighlight)
            {
                closingHighlight.Opacity = 0;
            }
        };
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

    private async void PollutionCountItem_Invoked(object? sender, EventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SpiritCountItem item }
            || string.IsNullOrWhiteSpace(item.Season))
        {
            return;
        }

        await ShowEncounterDetailsAsync(item.Season, item);
    }

    private async void ShinyCountItem_Invoked(object? sender, EventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SpiritCountItem item })
        {
            return;
        }

        await ShowShinyDetailsAsync(item);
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
        AttachContextMenuHighlight(target, menu);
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
        AttachContextMenuHighlight(target, menu);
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

        if (_activeEncounterDetailDialog is not null)
        {
            return;
        }

        var threshold = Math.Max(1, item.PityThreshold);
        var ratio = Math.Clamp(item.Count / threshold, 0, 1);
        var detailItem = new EncounterDetailViewItem(
            Name: item.Name,
            Subtitle: $"{FormatSeasonDisplay(seasonId)} · 奇遇统计",
            Avatar: item.Avatar,
            Count: item.Count,
            ProgressRatio: ratio,
            ProgressPercentDisplay: $"{ratio:P0}",
            ProgressFractionDisplay: $"{item.Count} / {(int)Math.Round(threshold)}",
            LatestCapturedDisplay: item.LastCapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));

        var contentWidth = Math.Min(420, Math.Max(280, xamlRoot.Size.Width - 96));
        var presenter = new ContentPresenter
        {
            Width = contentWidth,
            ContentTemplate = Resources["EncounterDetailTemplate"] as DataTemplate,
            Content = detailItem
        };

        var dialog = new AppContentDialog
        {
            XamlRoot = xamlRoot,
            Title = "奇遇详情",
            TitleGlyph = "\uE81D",
            Content = presenter,
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.None
        };

        _activeEncounterDetailDialog = dialog;
        _requestedEncounterDetailAction = StatisticDetailAction.None;
        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            if (ReferenceEquals(_activeEncounterDetailDialog, dialog))
            {
                _activeEncounterDetailDialog = null;
            }
        }

        var action = _requestedEncounterDetailAction;
        _requestedEncounterDetailAction = StatisticDetailAction.None;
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

    private void EncounterDetailEditButton_Click(object sender, RoutedEventArgs e)
    {
        _requestedEncounterDetailAction = StatisticDetailAction.Edit;
        _activeEncounterDetailDialog?.Hide();
    }

    private void EncounterDetailDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        _requestedEncounterDetailAction = StatisticDetailAction.Delete;
        _activeEncounterDetailDialog?.Hide();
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
        if (details.Count == 0 || _activeShinyDetailDialog is not null)
        {
            return;
        }

        var currentIndex = 0;
        var contentWidth = Math.Min(420, Math.Max(280, xamlRoot.Size.Width - 96));
        var cardPresenter = new ContentPresenter
        {
            ContentTemplate = Resources["ShinyCaptureDetailTemplate"] as DataTemplate,
            Content = details[0]
        };

        var rootPanel = new StackPanel
        {
            Width = contentWidth,
            Spacing = 12
        };
        rootPanel.Children.Add(cardPresenter);

        TextBlock? pageIndicatorText = null;
        void SelectRecord(int index)
        {
            currentIndex = (index + details.Count) % details.Count;
            cardPresenter.Content = details[currentIndex];
            if (pageIndicatorText is not null)
            {
                pageIndicatorText.Text = $"{currentIndex + 1} / {details.Count}";
            }
        }

        if (details.Count > 1)
        {
            var prevButton = CreatePagerButton("\uE76B", "上一条", () => SelectRecord(currentIndex - 1));
            var nextButton = CreatePagerButton("\uE76C", "下一条", () => SelectRecord(currentIndex + 1));
            pageIndicatorText = new TextBlock
            {
                Text = $"1 / {details.Count}",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(pageIndicatorText, FontNumeralAlignment.Tabular);
            var indicatorPill = new Border
            {
                Style = (Style)Application.Current.Resources["DialogMetaPillStyle"],
                Child = pageIndicatorText
            };
            var pager = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children = { prevButton, indicatorPill, nextButton }
            };
            rootPanel.Children.Add(pager);

            rootPanel.PointerWheelChanged += (_, args) =>
            {
                var wheelDelta = args.GetCurrentPoint(rootPanel).Properties.MouseWheelDelta;
                SelectRecord(currentIndex + (wheelDelta > 0 ? -1 : 1));
                args.Handled = true;
            };
        }

        var dialog = new AppContentDialog
        {
            XamlRoot = xamlRoot,
            Title = "异色详情",
            TitleGlyph = "\uE794",
            Content = rootPanel,
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.None
        };

        _activeShinyDetailDialog = dialog;
        _requestedShinyDetailAction = StatisticDetailAction.None;
        _requestedShinyDetailItem = null;

        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            if (ReferenceEquals(_activeShinyDetailDialog, dialog))
            {
                _activeShinyDetailDialog = null;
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

    private static Button CreatePagerButton(string glyph, string tooltip, Action onClick)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.Resources["DialogHeaderIconButtonStyle"],
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = 12,
                FontFamily = Application.Current.Resources["SymbolThemeFontFamily"] as FontFamily
            }
        };
        ToolTipService.SetToolTip(button, tooltip);
        button.Click += (_, _) => onClick();
        return button;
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
        _activeShinyDetailDialog?.Hide();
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

    private void StatisticsHeaderSpace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 标题旁的待确认数量、账号提醒和窗口宽度都会改变两个按钮之间的可用空间。
        const double syncIconAndSpacing = 28 + 14;
        var wrap = e.NewSize.Width < 160 + syncIconAndSpacing;
        Grid.SetRow(TemporaryStatisticsButton, wrap ? 1 : 0);
        TemporaryStatisticsButton.HorizontalAlignment = wrap ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        TemporaryStatisticsButton.Margin = wrap ? new Thickness(0, 10, 0, 0) : new Thickness(0, 0, syncIconAndSpacing, 0);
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

    private void PendingShinyButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Overview.ReviewPendingShinies();
    }

    private async void DeferPendingShinyButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RunOperationAsync("保存稍后处理状态失败", ViewModel.DeferPendingShiniesAsync);
        if (ViewModel.Overview.PendingShinyConfirmationVisibility == Visibility.Collapsed)
        {
            PendingShinyButton.Focus(FocusState.Programmatic);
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

public sealed record EncounterDetailViewItem(
    string Name,
    string Subtitle,
    BitmapImage? Avatar,
    int Count,
    double ProgressRatio,
    string ProgressPercentDisplay,
    string ProgressFractionDisplay,
    string LatestCapturedDisplay)
{
    public Visibility AvatarVisibility => Avatar is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility AvatarFallbackVisibility => Avatar is null ? Visibility.Visible : Visibility.Collapsed;
}
