using System.ComponentModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using RocoPilot.Contracts.Services;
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
    private static readonly Color IdleStatusDotColor = Color.FromArgb(0xFF, 0x9C, 0xA3, 0xAF);
    private static readonly Color RunningStatusDotColor = Color.FromArgb(0xFF, 0x34, 0xD3, 0x99);
    private static readonly Color IdleStatusBorderColor = Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
    private static readonly Color RunningStatusBorderColor = Color.FromArgb(0x4D, 0x34, 0xD3, 0x99);
    private static readonly Color IdleGiftIconColor = Color.FromArgb(0xFF, 0xF3, 0xF5, 0xF8);
    private readonly IInterceptionDriverService _interceptionDriverService;
    private readonly IThemeSelectorService _themeSelectorService;
    private bool _isRedeemCodeDialogOpen;
    private KeyboardInputMethodOption? _confirmedKeyboardInputMethod;
    private bool _isKeyboardInputMethodSelectionReady;
    private bool _isRestoringKeyboardInputMethodSelection;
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
        ApplyCoverImage(ReleaseNotesHtmlHelper.ResolveIsDarkTheme(this));
        UpdateRealtimeStatusIndicator(ViewModel.IsRealtimeCaptureRunning);
        UpdateRedeemCodeIndicator(ViewModel.HasUnreadRedeemCodes);

        if (_isRuntimeSettingsLoaded)
        {
            return;
        }

        _isRuntimeSettingsLoaded = true;
        await ViewModel.LoadRuntimeTaskSettingsAsync();
        _confirmedKeyboardInputMethod = ViewModel.SelectedKeyboardInputMethod;
        _isKeyboardInputMethodSelectionReady = true;
        UpdateRealtimeStatusIndicator(ViewModel.IsRealtimeCaptureRunning);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ActualThemeChanged -= OnActualThemeChanged;
        AppAccentPaletteManager.PaletteChanged -= OnAccentPaletteChanged;
        SeasonalThemeManager.StateChanged -= OnSeasonalStateChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        UiMotionHelper.SetBreathing(RealtimeStatusDotHalo, isActive: false);
        UiMotionHelper.SetBreathing(RedeemCodeDotHalo, isActive: false);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsRealtimeCaptureRunning) or null)
        {
            UpdateRealtimeStatusIndicator(ViewModel.IsRealtimeCaptureRunning);
        }

        if (e.PropertyName is nameof(MainViewModel.UnreadRedeemCodeCount) or nameof(MainViewModel.HasUnreadRedeemCodes) or null)
        {
            UpdateRedeemCodeIndicator(ViewModel.HasUnreadRedeemCodes);
        }
    }

    private void OnAccentPaletteChanged(object? sender, BrandPaletteColors colors)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            UpdateRedeemCodeIndicator(ViewModel.HasUnreadRedeemCodes);
        }
        else
        {
            DispatcherQueue.TryEnqueue(() => UpdateRedeemCodeIndicator(ViewModel.HasUnreadRedeemCodes));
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

    private void UpdateRedeemCodeIndicator(bool hasUnread)
    {
        var accent = AppAccentPaletteManager.CurrentPaletteColors.DarkFillDefault;
        var litBorder = Color.FromArgb(0xB8, accent.R, accent.G, accent.B);
        var haloColor = Color.FromArgb(0x6B, accent.R, accent.G, accent.B);

        RedeemCodesButton.BorderBrush = new SolidColorBrush(hasUnread ? litBorder : IdleStatusBorderColor);
        RedeemCodeGiftIcon.Foreground = new SolidColorBrush(hasUnread ? accent : IdleGiftIconColor);
        RedeemCodeDotCore.Fill = new SolidColorBrush(accent);
        RedeemCodeDotHalo.Fill = new SolidColorBrush(haloColor);
        RedeemCodeDotContainer.Visibility = hasUnread ? Visibility.Visible : Visibility.Collapsed;
        UiMotionHelper.SetBreathing(RedeemCodeDotHalo, isActive: hasUnread);
    }

    private async void RedeemCodesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRedeemCodeDialogOpen || XamlRoot is null)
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

    private void UpdateRealtimeStatusIndicator(bool isRunning)
    {
        RealtimeStatusDotCore.Fill = new SolidColorBrush(isRunning ? RunningStatusDotColor : IdleStatusDotColor);
        RealtimeStatusPill.BorderBrush = new SolidColorBrush(isRunning ? RunningStatusBorderColor : IdleStatusBorderColor);
        UiMotionHelper.SetBreathing(RealtimeStatusDotHalo, isActive: isRunning);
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
        if (!_isKeyboardInputMethodSelectionReady
            || _isRestoringKeyboardInputMethodSelection
            || KeyboardInputMethodComboBox.SelectedItem is not KeyboardInputMethodOption selectedOption)
        {
            return;
        }

        if (selectedOption.Method != KeyboardInputMethod.Interception
            || _interceptionDriverService.IsDriverInstalled())
        {
            _confirmedKeyboardInputMethod = selectedOption;
            return;
        }

        var fallbackOption = _confirmedKeyboardInputMethod?.Method == KeyboardInputMethod.Interception
            ? ViewModel.KeyboardInputMethods.First(option => option.Method == KeyboardInputMethod.PostMessage)
            : _confirmedKeyboardInputMethod;

        KeyboardInputMethodComboBox.IsEnabled = false;
        try
        {
            var installed = await InterceptionDriverInstallDialog.EnsureInstalledAsync(
                XamlRoot,
                _interceptionDriverService);

            if (installed)
            {
                _confirmedKeyboardInputMethod = selectedOption;
                return;
            }

            _isRestoringKeyboardInputMethodSelection = true;
            try
            {
                ViewModel.SelectedKeyboardInputMethod = fallbackOption;
                _confirmedKeyboardInputMethod = fallbackOption;
            }
            finally
            {
                _isRestoringKeyboardInputMethodSelection = false;
            }
        }
        finally
        {
            KeyboardInputMethodComboBox.IsEnabled = ViewModel.IsLaunchConfigurationEnabled;
        }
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
