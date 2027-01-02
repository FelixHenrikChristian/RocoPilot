using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.TextRecognition;
using RocoPilot.Core.Announcements;
using RocoPilot.Core.RedeemCodes;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Overlay;
using RocoPilot.Models.Runtime;
using RocoPilot.Settings;

namespace RocoPilot.ViewModels;

public partial class MainViewModel : ObservableRecipient
{
    private readonly IRuntimeTaskService _runtimeTaskService;
    private readonly IIndependentTaskService _independentTaskService;
    private readonly IRedeemCodeService _redeemCodeService;
    private readonly IAnnouncementService _announcementService;
    private readonly IInfoOverlayService _infoOverlayService;
    private readonly ITextRecognitionService _textRecognitionService;
    private readonly IInAppToastService? _inAppToastService;
    private readonly ILogger<MainViewModel> _logger;
    private readonly DispatcherQueue? _dispatcherQueue;
    private bool _isApplyingRuntimeTaskSettings;

    public IReadOnlyList<CaptureMethodOption> CaptureMethods
    {
        get;
    } =
    [
        new(CaptureMethod.WindowsGraphicsCapture, "Windows Graphics Capture", "高性能实时截图"),
        new(CaptureMethod.BitBlt, "BitBlt", "传统 GDI 兼容模式"),
        new(CaptureMethod.PrintWindow, "PrintWindow", "窗口后台截图尝试")
    ];

    public IReadOnlyList<KeyboardInputMethodOption> KeyboardInputMethods { get; } =
    [
        new(KeyboardInputMethod.Interception,
            "Interception",
            "需安装驱动并重启，游戏需保持前台。"),
        new(KeyboardInputMethod.PostMessage,
            "PostMessage（已失效）",
            "后台窗口消息，可能被游戏屏蔽。"),
        new(KeyboardInputMethod.SendInput,
            "SendInput（已失效）",
            "前台输入，程序权限不能低于游戏。")
    ];

    public IReadOnlyList<OverlayMaterialOption> OverlayMaterials { get; } =
    [
        new(InfoOverlayMaterial.ClassicObsidian,
            "经典黑曜石",
            "半透明深色面板，无额外画面渲染开销。"),
        new(InfoOverlayMaterial.LiquidGlass,
            "液态玻璃",
            "柔和雾面与边缘折射，实时呈现背后画面。")
    ];

    [ObservableProperty]
    public partial CaptureMethodOption? SelectedCaptureMethod { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyboardInputMethodDescription))]
    public partial KeyboardInputMethodOption? SelectedKeyboardInputMethod { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartStopButtonText))]
    [NotifyPropertyChangedFor(nameof(StartStopButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(IsLaunchConfigurationEnabled))]
    public partial bool IsRealtimeCaptureRunning { get; set; }

    [ObservableProperty]
    public partial bool IsMaskOverlayEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsInfoOverlayEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsInfoOverlayLocked { get; set; }

    [ObservableProperty]
    public partial bool IsInfoOverlayEncounterPanelEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InfoOverlayOpacitySliderValue))]
    public partial int InfoOverlayOpacityPercent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InfoOverlayLiquidGlassTintSliderValue))]
    public partial int InfoOverlayLiquidGlassTintPercent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InfoOverlayLiquidGlassBlurSliderValue))]
    public partial double InfoOverlayLiquidGlassBlurPx { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlayMaterialDescription))]
    [NotifyPropertyChangedFor(nameof(IsClassicObsidianSelected))]
    [NotifyPropertyChangedFor(nameof(IsLiquidGlassSelected))]
    public partial OverlayMaterialOption? SelectedOverlayMaterial { get; set; }

    public double InfoOverlayOpacitySliderValue
    {
        get => InfoOverlayOpacityPercent;
        set => InfoOverlayOpacityPercent = InfoOverlayAppearance.ClampOpacityPercent((int)Math.Round(value));
    }

    public double InfoOverlayLiquidGlassTintSliderValue
    {
        get => InfoOverlayLiquidGlassTintPercent;
        set => InfoOverlayLiquidGlassTintPercent = InfoOverlayAppearance.ClampLiquidGlassTintPercent((int)Math.Round(value));
    }

    public double InfoOverlayLiquidGlassBlurSliderValue
    {
        get => InfoOverlayLiquidGlassBlurPx;
        set => InfoOverlayLiquidGlassBlurPx = InfoOverlayAppearance.ClampLiquidGlassBlurPx(value);
    }

    [ObservableProperty]
    public partial bool IsLaunchNotificationOpen { get; set; }

    [ObservableProperty]
    public partial InfoBarSeverity LaunchNotificationSeverity { get; set; }

    [ObservableProperty]
    public partial string LaunchNotificationTitle { get; set; }

    [ObservableProperty]
    public partial string LaunchNotificationMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnreadRedeemCodes))]
    [NotifyPropertyChangedFor(nameof(RedeemCodeButtonToolTip))]
    public partial int UnreadRedeemCodeCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnreadAnnouncements))]
    [NotifyPropertyChangedFor(nameof(AnnouncementButtonToolTip))]
    public partial int UnreadAnnouncementCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AnnouncementButtonToolTip))]
    public partial AnnouncementLevel HighestUnreadAnnouncementLevel { get; set; }

    public bool HasUnreadRedeemCodes => UnreadRedeemCodeCount > 0;

    public bool HasUnreadAnnouncements => UnreadAnnouncementCount > 0;

    public string RedeemCodeButtonToolTip => HasUnreadRedeemCodes
        ? $"发现 {UnreadRedeemCodeCount} 个新兑换码，点击查看并一键兑换"
        : "兑换码（查看可用兑换码与一键兑换）";

    public string AnnouncementButtonToolTip
    {
        get
        {
            if (!HasUnreadAnnouncements)
            {
                return "公告（查看版本适配进度、已知问题与维护通知）";
            }

            return HighestUnreadAnnouncementLevel switch
            {
                AnnouncementLevel.Urgent => $"有 {UnreadAnnouncementCount} 条未读公告（含紧急公告），点击立即查看",
                AnnouncementLevel.Important => $"有 {UnreadAnnouncementCount} 条未读公告（含重要公告），点击查看",
                _ => $"发现 {UnreadAnnouncementCount} 条未读新公告，点击查看"
            };
        }
    }

    public bool IsIndependentTaskRunning => _independentTaskService.IsRunning;

    public IRedeemCodeService RedeemCodeService => _redeemCodeService;

    public IAnnouncementService AnnouncementService => _announcementService;

    public string StartStopButtonText => IsRealtimeCaptureRunning ? "停止" : "启动";

    public string StartStopButtonGlyph => IsRealtimeCaptureRunning ? "\uF2D9" : "\uE768";

    public bool IsLaunchConfigurationEnabled => !IsRealtimeCaptureRunning;

    public string KeyboardInputMethodDescription => SelectedKeyboardInputMethod?.Description ?? string.Empty;

    public string OverlayMaterialDescription => SelectedOverlayMaterial?.Description ?? string.Empty;

    public bool IsClassicObsidianSelected => SelectedOverlayMaterial?.Material == InfoOverlayMaterial.ClassicObsidian;

    public bool IsLiquidGlassSelected => SelectedOverlayMaterial?.Material == InfoOverlayMaterial.LiquidGlass;

    public MainViewModel(
        IRuntimeTaskService runtimeTaskService,
        IIndependentTaskService independentTaskService,
        IRedeemCodeService redeemCodeService,
        IAnnouncementService announcementService,
        IInfoOverlayService infoOverlayService,
        ITextRecognitionService textRecognitionService,
        ILogger<MainViewModel> logger,
        IInAppToastService? inAppToastService = null)
    {
        _runtimeTaskService = runtimeTaskService;
        _independentTaskService = independentTaskService;
        _redeemCodeService = redeemCodeService;
        _announcementService = announcementService;
        _infoOverlayService = infoOverlayService;
        _textRecognitionService = textRecognitionService;
        _inAppToastService = inAppToastService;
        _logger = logger;
        _dispatcherQueue = TryGetCurrentDispatcherQueue();
        _runtimeTaskService.SettingsChanged += RuntimeTaskService_SettingsChanged;
        _runtimeTaskService.StateChanged += RuntimeTaskService_StateChanged;
        _redeemCodeService.StateChanged += RedeemCodeService_StateChanged;
        _announcementService.StateChanged += AnnouncementService_StateChanged;
        _isApplyingRuntimeTaskSettings = true;
        IsInfoOverlayEnabled = true;
        IsInfoOverlayLocked = true;
        LaunchNotificationSeverity = InfoBarSeverity.Informational;
        LaunchNotificationTitle = string.Empty;
        LaunchNotificationMessage = string.Empty;
        SelectedCaptureMethod = CaptureMethods[0];
        SelectedKeyboardInputMethod = FindKeyboardInputMethod(_runtimeTaskService.AutoBattleSettings.KeyboardInputMethod);
        IsInfoOverlayEncounterPanelEnabled = _runtimeTaskService.InfoOverlayEncounterPanelEnabled;
        InfoOverlayOpacityPercent = _runtimeTaskService.InfoOverlayOpacityPercent;
        InfoOverlayLiquidGlassTintPercent = _runtimeTaskService.InfoOverlayLiquidGlassTintPercent;
        InfoOverlayLiquidGlassBlurPx = _runtimeTaskService.InfoOverlayLiquidGlassBlurPx;
        SelectedOverlayMaterial = FindOverlayMaterial(_runtimeTaskService.InfoOverlayMaterial);
        IsRealtimeCaptureRunning = _runtimeTaskService.IsRunning;
        UnreadRedeemCodeCount = _redeemCodeService.UnreadActiveCount;
        UnreadAnnouncementCount = _announcementService.UnreadActiveCount;
        HighestUnreadAnnouncementLevel = _announcementService.HighestUnreadLevel;
        if (_runtimeTaskService.CurrentState is { } currentState)
        {
            IsMaskOverlayEnabled = currentState.Options.RecognitionOverlayEnabled;
            IsInfoOverlayEnabled = currentState.Options.InfoOverlayEnabled;
            IsInfoOverlayLocked = currentState.Options.InfoOverlayLocked;
        }

        _isApplyingRuntimeTaskSettings = false;
    }

    public Func<Task<bool>>? EnsureInterceptionDriverInstalledAsync { get; set; }

    [RelayCommand]
    private async Task ToggleRealtimeCaptureAsync()
    {
        if (_runtimeTaskService.IsRunning)
        {
            await _runtimeTaskService.StopAsync();
            IsRealtimeCaptureRunning = false;
            ShowLaunchNotification(InfoBarSeverity.Success, "任务已停止", "场景识别和实时任务已停止。");
            return;
        }

        if (SelectedCaptureMethod is null)
        {
            ShowLaunchNotification(
                InfoBarSeverity.Warning,
                "缺少配置",
                "请先选择截图方式。");
            return;
        }

        var recognitionMethod = _textRecognitionService.GetDefaultMethod();
        if (recognitionMethod is not { IsAvailable: true })
        {
            _logger.LogError("实时任务启动失败：文字识别不可用（{Reason}）", recognitionMethod?.UnavailableReason);
            ShowLaunchNotification(
                InfoBarSeverity.Error,
                "OCR 不可用",
                recognitionMethod?.UnavailableReason ?? "默认 OCR 引擎未能加载，请检查应用文件是否完整。");
            return;
        }

        await _runtimeTaskService.LoadSettingsAsync();

        var autoBattleSettings = _runtimeTaskService.AutoBattleSettings;
        if ((autoBattleSettings.IsEnabled || _runtimeTaskService.AutoSkipEnabled)
            && autoBattleSettings.KeyboardInputMethod == KeyboardInputMethod.Interception
            && EnsureInterceptionDriverInstalledAsync is not null
            && !await EnsureInterceptionDriverInstalledAsync())
        {
            return;
        }

        var result = await _runtimeTaskService.StartAsync(new RuntimeTaskStartOptions
        {
            CaptureMethod = SelectedCaptureMethod.Method,
            RecognitionOverlayEnabled = IsMaskOverlayEnabled,
            InfoOverlayEnabled = IsInfoOverlayEnabled,
            InfoOverlayLocked = IsInfoOverlayLocked,
            EncounterStatisticsEnabled = _runtimeTaskService.EncounterStatisticsEnabled,
            AutoBattleSettings = autoBattleSettings
        });

        if (!result.Success || result.State is null)
        {
            IsRealtimeCaptureRunning = false;
            ShowLaunchNotification(
                InfoBarSeverity.Error,
                "启动失败",
                result.Message);
            return;
        }

        IsRealtimeCaptureRunning = _runtimeTaskService.IsRunning;
        if (IsRealtimeCaptureRunning)
        {
            ShowLaunchNotification(
                InfoBarSeverity.Success,
                "启动成功",
                result.Message);
        }
    }

    public async Task LoadRuntimeTaskSettingsAsync()
    {
        await _runtimeTaskService.LoadSettingsAsync();
        ApplyRuntimeTaskSettings();
    }

    [RelayCommand]
    private void ToggleInfoOverlayLock() => IsInfoOverlayLocked = !IsInfoOverlayLocked;

    [RelayCommand]
    private void ResetInfoOverlayParameters()
    {
        IsInfoOverlayEncounterPanelEnabled = true;
        IsInfoOverlayLocked = true;
        SelectedOverlayMaterial = FindOverlayMaterial(InfoOverlayAppearance.DefaultMaterial);
        InfoOverlayOpacityPercent = InfoOverlayAppearance.DefaultOpacityPercent;
        InfoOverlayLiquidGlassTintPercent = InfoOverlayAppearance.DefaultLiquidGlassTintPercent;
        InfoOverlayLiquidGlassBlurPx = InfoOverlayAppearance.DefaultLiquidGlassBlurPx;
        _infoOverlayService.ResetPosition();
        ShowLaunchNotification(InfoBarSeverity.Informational, "参数已重置", "信息遮罩的位置与外观参数已恢复默认。");
    }

    partial void OnIsMaskOverlayEnabledChanged(bool value)
    {
        if (!_isApplyingRuntimeTaskSettings)
        {
            _runtimeTaskService.SetRecognitionOverlayEnabled(value);
        }
    }

    partial void OnIsInfoOverlayEnabledChanged(bool value)
    {
        if (!_isApplyingRuntimeTaskSettings)
        {
            _runtimeTaskService.SetInfoOverlayEnabled(value);
        }
    }

    partial void OnIsInfoOverlayLockedChanged(bool value)
    {
        if (!_isApplyingRuntimeTaskSettings)
        {
            _runtimeTaskService.SetInfoOverlayLocked(value);
        }
    }

    partial void OnIsInfoOverlayEncounterPanelEnabledChanged(bool value)
    {
        if (!_isApplyingRuntimeTaskSettings)
        {
            _runtimeTaskService.SetInfoOverlayEncounterPanelEnabled(value);
        }
    }

    partial void OnInfoOverlayOpacityPercentChanged(int value)
    {
        if (!_isApplyingRuntimeTaskSettings)
        {
            _runtimeTaskService.SetInfoOverlayOpacityPercent(value);
        }
    }

    partial void OnInfoOverlayLiquidGlassTintPercentChanged(int value)
    {
        if (!_isApplyingRuntimeTaskSettings)
        {
            _runtimeTaskService.SetInfoOverlayLiquidGlassTintPercent(value);
        }
    }

    partial void OnInfoOverlayLiquidGlassBlurPxChanged(double value)
    {
        if (!_isApplyingRuntimeTaskSettings)
        {
            _runtimeTaskService.SetInfoOverlayLiquidGlassBlurPx(value);
        }
    }

    partial void OnSelectedOverlayMaterialChanged(OverlayMaterialOption? value)
    {
        if (!_isApplyingRuntimeTaskSettings && value is not null)
        {
            _runtimeTaskService.SetInfoOverlayMaterial(value.Material);
        }
    }

    partial void OnSelectedKeyboardInputMethodChanged(KeyboardInputMethodOption? value)
    {
        if (_isApplyingRuntimeTaskSettings || value is null)
        {
            return;
        }

        var settings = _runtimeTaskService.AutoBattleSettings;
        settings.KeyboardInputMethod = value.Method;
        _runtimeTaskService.SetAutoBattleSettings(settings);
    }

    private void RuntimeTaskService_SettingsChanged(object? sender, EventArgs e)
    {
        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            ApplyRuntimeTaskSettings();
            return;
        }

        _dispatcherQueue.TryEnqueue(ApplyRuntimeTaskSettings);
    }

    private void RuntimeTaskService_StateChanged(object? sender, RuntimeTaskStateChangedEventArgs e)
    {
        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            SyncRuntimeRunningState();
            return;
        }

        _dispatcherQueue.TryEnqueue(SyncRuntimeRunningState);
    }

    private void SyncRuntimeRunningState()
    {
        IsRealtimeCaptureRunning = _runtimeTaskService.IsRunning;
        ApplyRuntimeTaskSettings();
    }

    private void RedeemCodeService_StateChanged(object? sender, EventArgs e)
    {
        void Sync() => UnreadRedeemCodeCount = _redeemCodeService.UnreadActiveCount;
        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            Sync();
            return;
        }

        _dispatcherQueue.TryEnqueue(Sync);
    }

    private void AnnouncementService_StateChanged(object? sender, EventArgs e)
    {
        void Sync()
        {
            UnreadAnnouncementCount = _announcementService.UnreadActiveCount;
            HighestUnreadAnnouncementLevel = _announcementService.HighestUnreadLevel;
        }

        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            Sync();
            return;
        }

        _dispatcherQueue.TryEnqueue(Sync);
    }

    public async Task StartRedeemCodesAsync(IReadOnlyList<RedeemCodeEntry> codes)
    {
        var result = await _independentTaskService.StartRedeemCodesAsync(codes);
        ShowLaunchNotification(
            result.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
            result.Success ? "已开始一键兑换" : "无法启动一键兑换",
            result.Message);
    }

    private void ApplyRuntimeTaskSettings()
    {
        _isApplyingRuntimeTaskSettings = true;
        try
        {
            IsRealtimeCaptureRunning = _runtimeTaskService.IsRunning;
            SelectedKeyboardInputMethod = FindKeyboardInputMethod(_runtimeTaskService.AutoBattleSettings.KeyboardInputMethod);
            IsInfoOverlayEncounterPanelEnabled = _runtimeTaskService.InfoOverlayEncounterPanelEnabled;
            InfoOverlayOpacityPercent = _runtimeTaskService.InfoOverlayOpacityPercent;
            InfoOverlayLiquidGlassTintPercent = _runtimeTaskService.InfoOverlayLiquidGlassTintPercent;
            InfoOverlayLiquidGlassBlurPx = _runtimeTaskService.InfoOverlayLiquidGlassBlurPx;
            SelectedOverlayMaterial = FindOverlayMaterial(_runtimeTaskService.InfoOverlayMaterial);
            if (_runtimeTaskService.CurrentState is { } state)
            {
                IsMaskOverlayEnabled = state.Options.RecognitionOverlayEnabled;
                IsInfoOverlayEnabled = state.Options.InfoOverlayEnabled;
                IsInfoOverlayLocked = state.Options.InfoOverlayLocked;
            }
        }
        finally
        {
            _isApplyingRuntimeTaskSettings = false;
        }
    }

    private void ShowLaunchNotification(InfoBarSeverity severity, string title, string message)
    {
        LaunchNotificationSeverity = severity;
        LaunchNotificationTitle = title;
        LaunchNotificationMessage = message;
        IsLaunchNotificationOpen = false;
        IsLaunchNotificationOpen = true;
        _inAppToastService?.Show(severity, title, message);
    }

    private KeyboardInputMethodOption FindKeyboardInputMethod(KeyboardInputMethod method)
    {
        return KeyboardInputMethods.First(option => option.Method == method);
    }

    private OverlayMaterialOption FindOverlayMaterial(InfoOverlayMaterial material)
    {
        return OverlayMaterials.FirstOrDefault(option => option.Material == material)
            ?? OverlayMaterials.First(option => option.Material == InfoOverlayAppearance.DefaultMaterial);
    }

    private static DispatcherQueue? TryGetCurrentDispatcherQueue()
    {
        try
        {
            return DispatcherQueue.GetForCurrentThread();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}

public sealed record KeyboardInputMethodOption(KeyboardInputMethod Method, string Name, string Description);

public sealed record OverlayMaterialOption(InfoOverlayMaterial Material, string Name, string Description);
