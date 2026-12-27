using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Contracts.Services;
using RocoPilot.Helpers;
using RocoPilot.Models.Runtime;
using RocoPilot.ViewModels;

namespace RocoPilot.Views;

public sealed partial class DailyPage : Page
{
    private static readonly TimeSpan FocusHighlightDuration = TimeSpan.FromMilliseconds(780);

    private readonly Dictionary<DailyTaskKind, Grid> _configCards;
    private Border? _activeHighlightBorder;
    private DispatcherQueueTimer? _highlightTimer;

    public DailyViewModel ViewModel { get; } = App.GetService<DailyViewModel>();

    public TasksViewModel Challenges { get; } = App.GetService<TasksViewModel>();

    public DailyPage()
    {
        InitializeComponent();
        _configCards = new()
        {
            [DailyTaskKind.StaminaCrafting] = StaminaCraftingCard,
            [DailyTaskKind.FlowerSeedChallenge] = FlowerSeedCard,
            [DailyTaskKind.LegendaryChallenge] = LegendaryCard,
            [DailyTaskKind.Gardening] = GardeningCard,
            [DailyTaskKind.Sell] = SaleCard,
            [DailyTaskKind.EveningRest] = EveningRestCard
        };
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.NoticeRequested -= ShowNotice;
        ViewModel.NoticeRequested += ShowNotice;
        ViewModel.ConfigurationOrderChanged -= ViewModel_ConfigurationOrderChanged;
        ViewModel.ConfigurationOrderChanged += ViewModel_ConfigurationOrderChanged;
        await Challenges.LoadAsync();
        await ViewModel.LoadAsync();
        SyncConfigCardOrder();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.NoticeRequested -= ShowNotice;
        ViewModel.ConfigurationOrderChanged -= ViewModel_ConfigurationOrderChanged;
        ClearFocusHighlight();
    }

    private void ViewModel_ConfigurationOrderChanged(object? sender, EventArgs e)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            SyncConfigCardOrder();
            return;
        }

        DispatcherQueue.TryEnqueue(SyncConfigCardOrder);
    }

    private void SyncConfigCardOrder()
    {
        var orderedKinds = ViewModel.OrderedConfigurableKinds;
        uint targetIndex = 0;
        foreach (var kind in orderedKinds)
        {
            if (!_configCards.TryGetValue(kind, out var card))
            {
                continue;
            }

            var currentIndex = ConfigCardsPanel.Children.IndexOf(card);
            if (currentIndex >= 0 && (uint)currentIndex != targetIndex)
            {
                ConfigCardsPanel.Children.Move((uint)currentIndex, targetIndex);
            }

            targetIndex++;
        }
    }

    private void DailyList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not DailyTaskItemViewModel item
            || !item.IsEnabled
            || !_configCards.TryGetValue(item.Kind, out var card)
            || card.Visibility != Visibility.Visible)
        {
            return;
        }

        card.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = UiMotionHelper.IsMotionEnabled(),
            VerticalAlignmentRatio = 0.12
        });
        FlashCardHighlight(card);
    }

    private void FlashCardHighlight(Grid card)
    {
        ClearFocusHighlight();

        var highlight = FindFocusHighlightBorder(card);
        if (highlight is null)
        {
            return;
        }

        _activeHighlightBorder = highlight;
        highlight.Opacity = 1;

        _highlightTimer ??= CreateHighlightTimer();
        _highlightTimer.Stop();
        _highlightTimer.Start();
    }

    private DispatcherQueueTimer CreateHighlightTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = FocusHighlightDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => ClearFocusHighlight();
        return timer;
    }

    private void ClearFocusHighlight()
    {
        _highlightTimer?.Stop();
        if (_activeHighlightBorder is not null)
        {
            _activeHighlightBorder.Opacity = 0;
            _activeHighlightBorder = null;
        }
    }

    private static Border? FindFocusHighlightBorder(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is Border { Tag: "FocusHighlight" } border)
            {
                return border;
            }
        }

        return null;
    }

    private void ShowNotice(object? sender, string message)
    {
        App.GetService<IInAppToastService>().Show(InfoBarSeverity.Warning, "每日任务", message);
    }
}
