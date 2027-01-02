using System.ComponentModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using RocoPilot.Contracts.Services;
using RocoPilot.Controls;
using RocoPilot.Core.Announcements;
using RocoPilot.Helpers;
using RocoPilot.Seasonal;
using RocoPilot.Services;
using RocoPilot.Settings;
using RocoPilot.ViewModels;

using Windows.UI;

namespace RocoPilot.Views;

public sealed partial class MainPage : Page
{
    private const double CoverAspectRatio = 5.0 / 2.0;
    private const double MinCoverHeight = 176.0;
    private const double MaxCoverHeight = 272.0;
    private static readonly Color IdleStatusBorderColor = Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
    private static readonly Color IdleCoverButtonForegroundColor = Color.FromArgb(0xFF, 0xF3, 0xF5, 0xF8);
    private static readonly Color UrgentUnreadColor = Color.FromArgb(0xFF, 0xF8, 0x71, 0x71);
    private readonly IInterceptionDriverService _interceptionDriverService;
    private readonly IThemeSelectorService _themeSelectorService;
    private bool _isRedeemCodeDialogOpen;
    private bool _isAnnouncementDialogOpen;
    private bool _isKeyboardInputMethodSelectionReady;
    private bool _isRuntimeSettingsLoaded;
    private string? _appliedCoverUri;

    public MainViewModel ViewModel
    {
        get;
    }

    public MainPage()
    {
        ViewModel = App.GetService<MainViewModel>();
        _interceptionDriverService = App.GetService<IInterceptionDriverService>();
        _themeSelectorService = App.GetService<IThemeSelectorService>();
        InitializeComponent();
        ApplyCoverImage(ResolveInitialIsDarkTheme());
    }

    private string GetEncounterPanelAction(bool isVisible) => isVisible ? "隐藏奇遇计数面板" : "显示奇遇计数面板";

    private string GetRecognitionOverlayAction(bool isVisible) => isVisible ? "隐藏识别区域" : "显示识别区域";

    // x:Load 不能用 ! 取反的 x:Bind 表达式（XamlCompiler 解析报 token recognition error），改由方法返回。
    private bool IsOverlayHidden(bool isVisible) => !isVisible;

    private string GetLockGlyph(bool isLocked) => isLocked ? "\uE72E" : "\uE785";

    private string GetLockAction(bool isLocked) => isLocked ? "解锁位置" : "锁定位置";

    private string FormatOverlayOpacityPercent(int opacityPercent) => $"{opacityPercent}%";

    private string FormatLiquidGlassBlurPx(double blurPx) => $"{blurPx:0.#} px";

    private Visibility ToVisibility(bool isVisible) => isVisible ? Visibility.Visible : Visibility.Collapsed;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ActualThemeChanged -= OnActualThemeChanged;
        ActualThemeChanged += OnActualThemeChanged;
        AppAccentPaletteManager.PaletteChanged -= OnAccentPaletteChanged;
        AppAccentPaletteManager.PaletteChanged += OnAccentPaletteChanged;
        SeasonalThemeManager.StateChanged -= OnSeasonalStateChanged;
        SeasonalThemeManager.StateChanged += OnSeasonalStateChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.EnsureInterceptionDriverInstalledAsync = EnsureInterceptionDriverReadyForLaunchAsync;
        ApplyCoverImage(ReleaseNotesHtmlHelper.ResolveIsDarkTheme(this));
        UpdateAnnouncementIndicator(ViewModel.HasUnreadAnnouncements, ViewModel.HighestUnreadAnnouncementLevel);
        UpdateRedeemCodeIndicator(ViewModel.HasUnreadRedeemCodes);
        UpdateInterceptionDriverInstallButtonVisibility();

        if (_isRuntimeSettingsLoaded)
        {
            return;
        }

        _isRuntimeSettingsLoaded = true;
        await ViewModel.LoadRuntimeTaskSettingsAsync();
        _isKeyboardInputMethodSelectionReady = true;
        UpdateInterceptionDriverInstallButtonVisibility();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ActualThemeChanged -= OnActualThemeChanged;
        AppAccentPaletteManager.PaletteChanged -= OnAccentPaletteChanged;
        SeasonalThemeManager.StateChanged -= OnSeasonalStateChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.EnsureInterceptionDriverInstalledAsync = null;
        UiMotionHelper.SetBreathing(AnnouncementDotHalo, isActive: false);
        UiMotionHelper.SetBreathing(RedeemCodeDotHalo, isActive: false);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.UnreadAnnouncementCount)
            or nameof(MainViewModel.HasUnreadAnnouncements)
            or nameof(MainViewModel.HighestUnreadAnnouncementLevel)
            or null)
        {
            UpdateAnnouncementIndicator(ViewModel.HasUnreadAnnouncements, ViewModel.HighestUnreadAnnouncementLevel);
        }

        if (e.PropertyName is nameof(MainViewModel.UnreadRedeemCodeCount) or nameof(MainViewModel.HasUnreadRedeemCodes) or null)
        {
            UpdateRedeemCodeIndicator(ViewModel.HasUnreadRedeemCodes);
        }

        if (e.PropertyName is nameof(MainViewModel.SelectedKeyboardInputMethod)
            or nameof(MainViewModel.IsLaunchConfigurationEnabled)
            or nameof(MainViewModel.IsRealtimeCaptureRunning)
            or null)
        {
            UpdateInterceptionDriverInstallButtonVisibility();
        }
    }

    private void OnAccentPaletteChanged(object? sender, BrandPaletteColors colors)
    {
        void RefreshIndicators()
        {
            UpdateAnnouncementIndicator(ViewModel.HasUnreadAnnouncements, ViewModel.HighestUnreadAnnouncementLevel);
            UpdateRedeemCodeIndicator(ViewModel.HasUnreadRedeemCodes);
        }

        if (DispatcherQueue.HasThreadAccess)
        {
            RefreshIndicators();
        }
        else
        {
            DispatcherQueue.TryEnqueue(RefreshIndicators);
        }
    }

    private void OnSeasonalStateChanged(object? sender, SeasonalThemeState state)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            ApplyCoverImage(ReleaseNotesHtmlHelper.ResolveIsDarkTheme(this));
        }
        else
        {
            DispatcherQueue.TryEnqueue(() => ApplyCoverImage(ReleaseNotesHtmlHelper.ResolveIsDarkTheme(this)));
        }
    }

    private void UpdateAnnouncementIndicator(bool hasUnread, AnnouncementLevel highestLevel)
    {
        var highlightColor = highestLevel == AnnouncementLevel.Urgent
            ? UrgentUnreadColor
            : AppAccentPaletteManager.CurrentPaletteColors.DarkFillDefault;
        var litBorder = Color.FromArgb(0xB8, highlightColor.R, highlightColor.G, highlightColor.B);
        var haloColor = Color.FromArgb(0x6B, highlightColor.R, highlightColor.G, highlightColor.B);

        AnnouncementButton.BorderBrush = new SolidColorBrush(hasUnread ? litBorder : IdleStatusBorderColor);
        AnnouncementButtonIcon.Foreground = new SolidColorBrush(hasUnread ? highlightColor : IdleCoverButtonForegroundColor);
        AnnouncementDotCore.Fill = new SolidColorBrush(highlightColor);
        AnnouncementDotHalo.Fill = new SolidColorBrush(haloColor);
        AnnouncementDotContainer.Visibility = hasUnread ? Visibility.Visible : Visibility.Collapsed;
        UiMotionHelper.SetBreathing(AnnouncementDotHalo, isActive: hasUnread);
    }

    private async void AnnouncementButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isAnnouncementDialogOpen || XamlRoot is null || AppContentDialog.IsAnyDialogOpen(XamlRoot))
        {
            return;
        }

        _isAnnouncementDialogOpen = true;
        try
        {
            var unreadSnapshot = ViewModel.AnnouncementService.GetUnreadActiveAnnouncementIds();
            await ViewModel.AnnouncementService.MarkActiveAnnouncementsAsReadAsync();

            var dialog = new AnnouncementDialog(
                ViewModel.AnnouncementService,
                unreadSnapshot)
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme
            };

            await dialog.ShowAsync();
        }
        finally
        {
            _isAnnouncementDialogOpen = false;
        }
    }

    private void UpdateRedeemCodeIndicator(bool hasUnread)
    {
        var accent = AppAccentPaletteManager.CurrentPaletteColors.DarkFillDefault;
        var litBorder = Color.FromArgb(0xB8, accent.R, accent.G, accent.B);
        var haloColor = Color.FromArgb(0x6B, accent.R, accent.G, accent.B);

        RedeemCodesButton.BorderBrush = new SolidColorBrush(hasUnread ? litBorder : IdleStatusBorderColor);
        RedeemCodeGiftIcon.Foreground = new SolidColorBrush(hasUnread ? accent : IdleCoverButtonForegroundColor);
        RedeemCodeDotCore.Fill = new SolidColorBrush(accent);
        RedeemCodeDotHalo.Fill = new SolidColorBrush(haloColor);
        RedeemCodeDotContainer.Visibility = hasUnread ? Visibility.Visible : Visibility.Collapsed;
        UiMotionHelper.SetBreathing(RedeemCodeDotHalo, isActive: hasUnread);
    }

    private async void RedeemCodesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRedeemCodeDialogOpen || XamlRoot is null || AppContentDialog.IsAnyDialogOpen(XamlRoot))
        {
            return;
        }

        _isRedeemCodeDialogOpen = true;
        try
        {
            // 点开即已读：先记录本次弹窗内用于展示“新”角标的快照，再立即清除未读提示。
            var unreadSnapshot = ViewModel.RedeemCodeService.GetUnreadActiveCodeIds();
            await ViewModel.RedeemCodeService.MarkActiveCodesAsReadAsync();

            var dialog = new RedeemCodeDialog(
                ViewModel.RedeemCodeService,
                ViewModel.IsRealtimeCaptureRunning,
                ViewModel.IsIndependentTaskRunning,
                unreadSnapshot)
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary
                && dialog.CodesToRedeem.Count > 0)
            {
                await ViewModel.StartRedeemCodesAsync(dialog.CodesToRedeem);
            }
        }
        finally
        {
            _isRedeemCodeDialogOpen = false;
        }
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        ApplyCoverImage(ReleaseNotesHtmlHelper.ResolveIsDarkTheme(this));
    }

    private bool ResolveInitialIsDarkTheme()
    {
        return _themeSelectorService.Theme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => Application.Current.RequestedTheme == ApplicationTheme.Dark,
        };
    }

    private void ApplyCoverImage(bool isDark)
    {
        var targetUri = SeasonalThemeManager.GetLaunchCoverAssetUri(
            SeasonalThemeManager.CurrentState.ActiveEvent,
            isDark);
        if (string.Equals(_appliedCoverUri, targetUri, StringComparison.Ordinal))
        {
            return;
        }

        _appliedCoverUri = targetUri;
        CoverImageBrush.ImageSource = new BitmapImage(new Uri(targetUri));
    }

    private async void KeyboardInputMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateInterceptionDriverInstallButtonVisibility();

        if (!_isKeyboardInputMethodSelectionReady
            || KeyboardInputMethodComboBox.SelectedItem is not KeyboardInputMethodOption selectedOption)
        {
            return;
        }

        if (selectedOption.Method != KeyboardInputMethod.Interception
            || _interceptionDriverService.IsDriverInstalled())
        {
            return;
        }

        await PromptInstallInterceptionDriverAsync();
    }

    private async void InstallInterceptionDriverButton_Click(object sender, RoutedEventArgs e)
    {
        await PromptInstallInterceptionDriverAsync();
    }

    private async Task<bool> EnsureInterceptionDriverReadyForLaunchAsync()
    {
        if (_interceptionDriverService.IsDriverInstalled())
        {
            return true;
        }

        await PromptInstallInterceptionDriverAsync();
        return _interceptionDriverService.IsDriverInstalled();
    }

    private async Task PromptInstallInterceptionDriverAsync()
    {
        KeyboardInputMethodComboBox.IsEnabled = false;
        InstallInterceptionDriverButton.IsEnabled = false;
        try
        {
            await InterceptionDriverInstallDialog.EnsureInstalledAsync(
                XamlRoot,
                _interceptionDriverService);
        }
        finally
        {
            KeyboardInputMethodComboBox.IsEnabled = ViewModel.IsLaunchConfigurationEnabled;
            InstallInterceptionDriverButton.IsEnabled = true;
            UpdateInterceptionDriverInstallButtonVisibility();
        }
    }

    private void UpdateInterceptionDriverInstallButtonVisibility()
    {
        var shouldShow = ViewModel.IsLaunchConfigurationEnabled
            && ViewModel.SelectedKeyboardInputMethod?.Method == KeyboardInputMethod.Interception
            && !_interceptionDriverService.IsDriverInstalled();
        InstallInterceptionDriverButton.Visibility = ToVisibility(shouldShow);
    }

    private void CoverContainer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0)
        {
            return;
        }

        var targetHeight = Math.Clamp(e.NewSize.Width / CoverAspectRatio, MinCoverHeight, MaxCoverHeight);
        if (double.IsNaN(CoverContainer.Height) || Math.Abs(CoverContainer.Height - targetHeight) > 0.5)
        {
            CoverContainer.Height = targetHeight;
        }
    }
}
