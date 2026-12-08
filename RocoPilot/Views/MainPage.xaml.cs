using System.ComponentModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using RocoPilot.Contracts.Services;
using RocoPilot.Helpers;
using RocoPilot.ViewModels;

using Windows.UI;

namespace RocoPilot.Views;

public sealed partial class MainPage : Page
{
    private const double CoverAspectRatio = 5.0 / 2.0;
    private static readonly Uri LightCoverUri = new("ms-appx:///Assets/LaunchPageCover.png");
    private static readonly Uri DarkCoverUri = new("ms-appx:///Assets/LaunchPageCoverDark.png");
    private static readonly Color IdleStatusDotColor = Color.FromArgb(0xFF, 0x9C, 0xA3, 0xAF);
    private static readonly Color RunningStatusDotColor = Color.FromArgb(0xFF, 0x34, 0xD3, 0x99);
    private static readonly Color IdleStatusBorderColor = Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
    private static readonly Color RunningStatusBorderColor = Color.FromArgb(0x4D, 0x34, 0xD3, 0x99);
    private readonly IInterceptionDriverService _interceptionDriverService;
    private readonly IThemeSelectorService _themeSelectorService;
    private KeyboardInputMethodOption? _confirmedKeyboardInputMethod;
    private bool _isKeyboardInputMethodSelectionReady;
    private bool _isRestoringKeyboardInputMethodSelection;
    private bool _isRuntimeSettingsLoaded;
    private bool? _isDarkCoverApplied;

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

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ActualThemeChanged -= OnActualThemeChanged;
        ActualThemeChanged += OnActualThemeChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ApplyCoverImage(ReleaseNotesHtmlHelper.ResolveIsDarkTheme(this));
        UpdateRealtimeStatusIndicator(ViewModel.IsRealtimeCaptureRunning);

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
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        UiMotionHelper.SetBreathing(RealtimeStatusDotHalo, isActive: false);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsRealtimeCaptureRunning) or null)
        {
            UpdateRealtimeStatusIndicator(ViewModel.IsRealtimeCaptureRunning);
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
        if (_isDarkCoverApplied == isDark)
        {
            return;
        }

        _isDarkCoverApplied = isDark;
        CoverImageBrush.ImageSource = new BitmapImage(isDark ? DarkCoverUri : LightCoverUri);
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

        var targetHeight = e.NewSize.Width / CoverAspectRatio;
        if (double.IsNaN(CoverContainer.Height) || Math.Abs(CoverContainer.Height - targetHeight) > 0.5)
        {
            CoverContainer.Height = targetHeight;
        }
    }
}
