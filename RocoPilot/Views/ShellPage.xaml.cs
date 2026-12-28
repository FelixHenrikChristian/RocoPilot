using Microsoft.UI.Xaml;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Contracts.Services;
using RocoPilot.Controls;
using RocoPilot.Helpers;
using RocoPilot.Models;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.Encounters;
using RocoPilot.ViewModels;

using Windows.System;

namespace RocoPilot.Views;

// TODO: Update NavigationViewItem titles and icons in ShellPage.xaml.
public sealed partial class ShellPage : Page
{
    public ShellViewModel ViewModel
    {
        get;
    }

    private readonly IUpdateService _updateService;
    private readonly IRedeemCodeService _redeemCodeService;
    private readonly IHotkeyService _hotkeyService;
    private readonly IRuntimeTaskService _runtimeTaskService;
    private readonly EncounterSeasonReminderService _seasonReminderService;
    private readonly IInAppToastService _inAppToastService;
    private readonly ILogger<ShellPage> _logger;
    private bool _areStartupChecksStarted;
    private bool _isRedeemCodeStartupNotified;
    private int _lastKnownUnreadRedeemCount;

    public ShellPage(
        ShellViewModel viewModel,
        IUpdateService updateService,
        IRedeemCodeService redeemCodeService,
        IHotkeyService hotkeyService,
        IRuntimeTaskService runtimeTaskService,
        EncounterSeasonReminderService seasonReminderService,
        IInAppToastService inAppToastService,
        ILogger<ShellPage> logger)
    {
        ViewModel = viewModel;
        _updateService = updateService;
        _redeemCodeService = redeemCodeService;
        _hotkeyService = hotkeyService;
        _runtimeTaskService = runtimeTaskService;
        _seasonReminderService = seasonReminderService;
        _inAppToastService = inAppToastService;
        _logger = logger;
        InitializeComponent();
        ToastHost.Attach(_inAppToastService);
#if DEBUG
        AddDebugNavigationItems();
#endif

        ViewModel.NavigationService.Frame = NavigationFrame;
        ViewModel.NavigationViewService.Initialize(NavigationViewControl);

        // TODO: Set the title bar icon by updating /Assets/WindowIcon.ico.
        // A custom title bar is required for full window theme and Mica support.
        // https://docs.microsoft.com/windows/apps/develop/title-bar?tabs=winui3#full-customization
        App.MainWindow.ExtendsContentIntoTitleBar = true;
        App.MainWindow.SetTitleBar(AppTitleBar);
        App.MainWindow.Activated += MainWindow_Activated;
        AppTitleBarText.Text = "AppDisplayName".GetLocalized();

        NavigationViewControl.Loaded += NavigationViewControl_Loaded;
        Unloaded += OnUnloaded;
    }

#if DEBUG
    private void AddDebugNavigationItems()
    {
        var testItem = new NavigationViewItem
        {
            Content = "测试",
            Icon = new FontIcon
            {
                FontSize = 20,
                FontFamily = (FontFamily)Application.Current.Resources["AppIconFont"],
                Glyph = "\uF1D7"
            }
        };
        NavigationHelper.SetNavigateTo(testItem, typeof(TestViewModel).FullName!);

        NavigationViewControl.MenuItems.Add(testItem);
    }
#endif

    private void NavigationViewControl_Loaded(object sender, RoutedEventArgs e)
    {
        NavigationViewControl.Loaded -= NavigationViewControl_Loaded;

        if (NavigationViewControl.SettingsItem is NavigationViewItem settingsItem)
        {
            settingsItem.Content = "设置";
            settingsItem.Icon = new FontIcon
            {
                FontSize = 20,
                FontFamily = (FontFamily)Application.Current.Resources["AppIconFont"],
                Glyph = "\uF6A9"
            };
            AutomationProperties.SetName(settingsItem, "设置");
        }

        _ = RunStartupChecksAsync();
    }

    private void OnLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        TitleBarHelper.UpdateTitleBar(RequestedTheme);
        _runtimeTaskService.StateChanged -= RuntimeTaskService_StateChanged;
        _runtimeTaskService.StateChanged += RuntimeTaskService_StateChanged;
        _redeemCodeService.StateChanged -= RedeemCodeService_StateChanged;
        _redeemCodeService.StateChanged += RedeemCodeService_StateChanged;

        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu));
        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.GoBack));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.MainWindow.Activated -= MainWindow_Activated;
        _runtimeTaskService.StateChanged -= RuntimeTaskService_StateChanged;
        _redeemCodeService.StateChanged -= RedeemCodeService_StateChanged;
    }

    private void RuntimeTaskService_StateChanged(object? sender, RuntimeTaskStateChangedEventArgs e)
    {
        if (e.IsRunning || e.StopReason != RuntimeStopReason.GameExited)
        {
            return;
        }

        void Notify() => ShowStartupInfoBar(
            InfoBarSeverity.Informational,
            "任务已自动停止",
            "检测到游戏已终止，已自动停止所有任务。");

        if (DispatcherQueue.HasThreadAccess)
        {
            Notify();
        }
        else
        {
            DispatcherQueue.TryEnqueue(Notify);
        }
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        App.AppTitlebar = AppTitleBarText as UIElement;

        var resourceKey = args.WindowActivationState == WindowActivationState.Deactivated
            ? "WindowCaptionForegroundDisabled"
            : "WindowCaptionForeground";
        if (Application.Current.Resources.TryGetValue(resourceKey, out var brushObj) && brushObj is Brush brush)
        {
            AppTitleBarText.Foreground = brush;
        }
    }

    private void NavigationViewControl_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        AppTitleBar.Margin = new Thickness()
        {
            Left = sender.CompactPaneLength * (sender.DisplayMode == NavigationViewDisplayMode.Minimal ? 2 : 1),
            Top = AppTitleBar.Margin.Top,
            Right = AppTitleBar.Margin.Right,
            Bottom = AppTitleBar.Margin.Bottom
        };
    }

    private static KeyboardAccelerator BuildKeyboardAccelerator(VirtualKey key, VirtualKeyModifiers? modifiers = null)
    {
        var keyboardAccelerator = new KeyboardAccelerator() { Key = key };

        if (modifiers.HasValue)
        {
            keyboardAccelerator.Modifiers = modifiers.Value;
        }

        keyboardAccelerator.Invoked += OnKeyboardAcceleratorInvoked;

        return keyboardAccelerator;
    }

    private static void OnKeyboardAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        var navigationService = App.GetService<INavigationService>();

        var result = navigationService.GoBack();

        args.Handled = result;
    }

    private async Task RunStartupChecksAsync()
    {
        if (_areStartupChecksStarted)
        {
            return;
        }

        _areStartupChecksStarted = true;

        _ = InitializeRedeemCodesOnStartupAsync();
        await ShowHotkeyStartupWarningAsync();
        await ShowSeasonReminderOnStartupAsync();
        await CheckForUpdatesOnStartupAsync();
    }

    private async Task InitializeRedeemCodesOnStartupAsync()
    {
        try
        {
            await _redeemCodeService.InitializeAsync();
            var unreadCount = _redeemCodeService.UnreadActiveCount;
            Volatile.Write(ref _lastKnownUnreadRedeemCount, unreadCount);
            Volatile.Write(ref _isRedeemCodeStartupNotified, true);
            if (unreadCount > 0)
            {
                ShowUnreadRedeemCodesToast(unreadCount);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "启动时拉取兑换码失败");
        }
    }

    private void RedeemCodeService_StateChanged(object? sender, EventArgs e)
    {
        if (!Volatile.Read(ref _isRedeemCodeStartupNotified))
        {
            return;
        }

        var unreadCount = _redeemCodeService.UnreadActiveCount;
        var previousCount = Interlocked.Exchange(ref _lastKnownUnreadRedeemCount, unreadCount);
        if (unreadCount > previousCount)
        {
            ShowUnreadRedeemCodesToast(unreadCount);
        }
    }

    private void ShowUnreadRedeemCodesToast(int unreadCount)
    {
        var title = unreadCount == 1
            ? "发现新兑换码"
            : $"发现 {unreadCount} 个新兑换码";
        _inAppToastService.Show(
            InfoBarSeverity.Informational,
            title,
            "点击启动页封面右上角礼包图标可查看并一键兑换。",
            TimeSpan.FromSeconds(5));
    }

    private async Task ShowHotkeyStartupWarningAsync()
    {
        try
        {
            await _hotkeyService.LoadSettingsAsync();
            if (_hotkeyService.UnavailableReason is null || XamlRoot is null)
            {
                return;
            }

            var warningIcon = new FontIcon
            {
                Glyph = "\uE7BA",
                Style = (Style)Application.Current.Resources["DialogRowIconStyle"],
                Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"]
            };
            var message = new TextBlock
            {
                Text = "管理员授权失败，游戏热键可能失效。",
                FontSize = 13,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap
            };
            var body = new Grid { ColumnSpacing = 10 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(message, 1);
            body.Children.Add(warningIcon);
            body.Children.Add(message);

            var hintIcon = new FontIcon
            {
                Glyph = DialogGlyphs.Info,
                Style = (Style)Application.Current.Resources["DialogRowIconStyle"]
            };
            var hintText = new TextBlock
            {
                Text = "可尝试重启应用，并在 UAC 提示中选择“是”。",
                Style = (Style)Application.Current.Resources["DialogCaptionTextStyle"]
            };
            var hint = new Grid { ColumnSpacing = 10 };
            hint.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hint.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(hintText, 1);
            hint.Children.Add(hintIcon);
            hint.Children.Add(hintText);

            var content = new StackPanel { Spacing = 12, MaxWidth = 380 };
            content.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["DialogCardStyle"],
                Padding = new Thickness(16),
                Child = body
            });
            content.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["ConfigHintBarStyle"],
                Child = hint
            });

            var dialog = new AppContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "未获得管理员权限",
                TitleGlyph = DialogGlyphs.Warning,
                Tone = AppDialogTone.Caution,
                Content = content,
                CloseButtonText = "知道了",
                DefaultButton = ContentDialogButton.Close
            };

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "启动时没能显示热键助手提示");
        }
    }

    private async Task ShowSeasonReminderOnStartupAsync()
    {
        try
        {
            var reminder = await _seasonReminderService.GetPendingReminderAsync(
                DateOnly.FromDateTime(DateTime.Now));
            if (reminder is null || XamlRoot is null)
            {
                return;
            }

            var dialog = new EncounterSeasonReminderDialog(reminder)
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await _seasonReminderService.DismissAsync(reminder);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "启动时没能处理赛季到期提醒");
        }
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            var result = await _updateService.CheckUpdateAsync(new UpdateOption { Trigger = UpdateTrigger.Auto });
            switch (result.Status)
            {
                case UpdateCheckStatus.UpToDate:
                    ShowStartupInfoBar(
                        InfoBarSeverity.Success,
                        "已是最新版本",
                        string.IsNullOrWhiteSpace(result.Message) ? "当前已是最新版本。" : result.Message);
                    break;

                case UpdateCheckStatus.Failed:
                    ShowStartupInfoBar(
                        InfoBarSeverity.Warning,
                        "检查更新失败",
                        string.IsNullOrWhiteSpace(result.Message) ? "请检查网络连接后重试。" : result.Message);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "启动时自动检查更新失败");
            ShowStartupInfoBar(InfoBarSeverity.Warning, "检查更新失败", "请检查网络连接后重试。");
        }
    }

    public void ShowStartupInfoBar(InfoBarSeverity severity, string title, string message)
    {
        _inAppToastService.Show(severity, title, message);
    }
}
