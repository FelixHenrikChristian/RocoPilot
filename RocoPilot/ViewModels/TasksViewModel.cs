using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

using RocoPilot.Contracts.Services;
using RocoPilot.Models.Runtime;
using RocoPilot.Services;

namespace RocoPilot.ViewModels;

public partial class TasksViewModel : ObservableRecipient
{
    private const string StopButtonText = "停止";
    private const string StartButtonText = "启动";

    // Segoe Fluent Icons：Stop（U+F2D9）与 Play（U+E768），与首页启动按钮一致。
    private static readonly string StopButtonGlyph = char.ConvertFromUtf32(0xF2D9);
    private static readonly string StartButtonGlyph = char.ConvertFromUtf32(0xE768);

    private readonly IIndependentTaskService _independentTaskService;
    private readonly IInAppToastService? _inAppToastService;
    private readonly ILogger<TasksViewModel> _logger;
    private readonly DispatcherQueue? _dispatcherQueue;
    private bool _hasLoadedSettings;
    private bool _isApplyingSettings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LegendaryChallengeButtonText))]
    [NotifyPropertyChangedFor(nameof(LegendaryChallengeButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryChallengeConfigurationEnabled))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryChallengeButtonEnabled))]
    public partial bool IsLegendaryChallengeRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FlowerSeedChallengeButtonText))]
    [NotifyPropertyChangedFor(nameof(FlowerSeedChallengeButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedChallengeButtonEnabled))]
    public partial bool IsFlowerSeedChallengeRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GiftBallButtonText))]
    [NotifyPropertyChangedFor(nameof(GiftBallButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(IsGiftBallButtonEnabled))]
    public partial bool IsGiftBallRunning { get; set; }

    [ObservableProperty]
    public partial int GiftBallSlotIndex { get; set; }

    [ObservableProperty]
    public partial double GiftBallQuantity { get; set; }

    [ObservableProperty]
    public partial double GiftBallRounds { get; set; }

    public IReadOnlyList<string> GiftBallSlots { get; } = Enumerable.Range(1, IndependentTaskSettings.GiftBallSlotCount)
        .Select(slot => $"第 {slot} 格").ToArray();

    public double MaximumGiftBallRounds => int.MaxValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FlowerSeedScanButtonLabel))]
    [NotifyPropertyChangedFor(nameof(FlowerSeedScanButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedScanButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(CanScanFlowerSeed))]
    public partial bool IsFlowerSeedScanning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LegendaryScanButtonLabel))]
    [NotifyPropertyChangedFor(nameof(LegendaryScanButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryScanButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(CanScanLegendary))]
    public partial bool IsLegendaryScanning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedConfigurationEnabled))]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedTargetSelectionEnabled))]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedChallengeButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedScanButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(CanScanFlowerSeed))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryChallengeConfigurationEnabled))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryTargetSelectionEnabled))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryChallengeButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryScanButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(CanScanLegendary))]
    [NotifyPropertyChangedFor(nameof(IsGiftBallConfigurationEnabled))]
    [NotifyPropertyChangedFor(nameof(IsGiftBallButtonEnabled))]
    public partial bool IsIndependentTaskRunning { get; set; }

    [ObservableProperty]
    public partial string SelectedLegendaryTarget { get; set; }

    [ObservableProperty]
    public partial bool UseLegendaryMarkWhenInsufficient { get; set; }

    public ObservableCollection<string> LegendaryTargets { get; } = new(IndependentTaskSettings.LegendaryTargets);
    public IReadOnlyList<string> LegendaryDifficulties { get; } = ["难度I", "难度II", "难度III"];

    [ObservableProperty]
    public partial int SelectedLegendaryDifficultyIndex { get; set; }

    [ObservableProperty]
    public partial FlowerSeedOption? SelectedFlowerSeed { get; set; }

    public ObservableCollection<FlowerSeedOption> FlowerSeedOptions { get; } = [];

    [ObservableProperty]
    public partial double LegendaryChallengeRunCount { get; set; }

    [ObservableProperty]
    public partial double FlowerSeedRunCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedTargetSelectionEnabled))]
    [NotifyPropertyChangedFor(nameof(IsFlowerSeedScanButtonEnabled))]
    public partial bool FlowerSeedAtTargetLocation { get; set; }

    [ObservableProperty]
    public partial bool FlowerSeedPreferCondensedMark { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLegendaryTargetSelectionEnabled))]
    [NotifyPropertyChangedFor(nameof(IsLegendaryScanButtonEnabled))]
    public partial bool LegendaryAtTargetLocation { get; set; }

    [ObservableProperty]
    public partial bool IsTaskNotificationOpen { get; set; }

    [ObservableProperty]
    public partial InfoBarSeverity TaskNotificationSeverity { get; set; }

    [ObservableProperty]
    public partial string TaskNotificationTitle { get; set; }

    [ObservableProperty]
    public partial string TaskNotificationMessage { get; set; }

    public string LegendaryChallengeButtonText => IsLegendaryChallengeRunning ? StopButtonText : StartButtonText;

    public string LegendaryChallengeButtonGlyph => IsLegendaryChallengeRunning ? StopButtonGlyph : StartButtonGlyph;

    public bool IsLegendaryChallengeConfigurationEnabled => !IsIndependentTaskRunning;

    public bool IsLegendaryTargetSelectionEnabled => IsLegendaryChallengeConfigurationEnabled && !LegendaryAtTargetLocation;

    public bool IsLegendaryChallengeButtonEnabled => IsLegendaryChallengeRunning || !IsIndependentTaskRunning;

    public string FlowerSeedChallengeButtonText => IsFlowerSeedChallengeRunning ? StopButtonText : StartButtonText;

    public string FlowerSeedChallengeButtonGlyph => IsFlowerSeedChallengeRunning ? StopButtonGlyph : StartButtonGlyph;

    public string GiftBallButtonText => IsGiftBallRunning ? StopButtonText : StartButtonText;

    public string GiftBallButtonGlyph => IsGiftBallRunning ? StopButtonGlyph : StartButtonGlyph;

    public bool IsGiftBallConfigurationEnabled => !IsIndependentTaskRunning;

    public bool IsGiftBallButtonEnabled => IsGiftBallRunning || !IsIndependentTaskRunning;

    public string FlowerSeedScanButtonLabel => IsFlowerSeedScanning ? "停止扫描" : "扫描花种";

    public string FlowerSeedScanButtonGlyph => IsFlowerSeedScanning ? StopButtonGlyph : "\uE72C";

    public bool IsFlowerSeedConfigurationEnabled => !IsIndependentTaskRunning;

    public bool IsFlowerSeedTargetSelectionEnabled => IsFlowerSeedConfigurationEnabled && !FlowerSeedAtTargetLocation;

    public bool IsFlowerSeedChallengeButtonEnabled => IsFlowerSeedChallengeRunning
        || !IsIndependentTaskRunning;

    public bool IsFlowerSeedScanButtonEnabled => IsFlowerSeedScanning || IsFlowerSeedTargetSelectionEnabled;

    /// <summary>每日页复用扫描入口时不受独立任务页“跳过导航与传送”开关影响。</summary>
    public bool CanScanFlowerSeed => IsFlowerSeedScanning || IsFlowerSeedConfigurationEnabled;

    public string LegendaryScanButtonLabel => IsLegendaryScanning ? "停止扫描" : "扫描传说精灵（仅本次启动有效）";

    public string LegendaryScanButtonGlyph => IsLegendaryScanning ? StopButtonGlyph : "\uE72C";

    public bool IsLegendaryScanButtonEnabled => IsLegendaryScanning || IsLegendaryTargetSelectionEnabled;

    /// <summary>每日页复用扫描入口时不受独立任务页“跳过导航与传送”开关影响。</summary>
    public bool CanScanLegendary => IsLegendaryScanning || IsLegendaryChallengeConfigurationEnabled;

    public TasksViewModel(
        IIndependentTaskService independentTaskService,
        ILogger<TasksViewModel> logger,
        IInAppToastService? inAppToastService = null)
    {
        _independentTaskService = independentTaskService;
        _inAppToastService = inAppToastService;
        _logger = logger;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        TaskNotificationSeverity = InfoBarSeverity.Informational;
        TaskNotificationTitle = string.Empty;
        TaskNotificationMessage = string.Empty;
        LegendaryChallengeRunCount = IndependentTaskSettings.DefaultLegendaryChallengeRunCount;
        LegendaryTargets.Clear();
        foreach (var name in _independentTaskService.LegendaryTargets) LegendaryTargets.Add(name);
        SelectedLegendaryTarget = LegendaryTargets.FirstOrDefault() ?? string.Empty;
        SelectedLegendaryDifficultyIndex = IndependentTaskSettings.DefaultLegendaryDifficulty - 1;
        UseLegendaryMarkWhenInsufficient = true;
        FlowerSeedRunCount = IndependentTaskSettings.DefaultFlowerSeedRunCount;
        _independentTaskService.StateChanged += IndependentTaskService_StateChanged;
        SyncRunningState();
    }

    public async Task LoadAsync()
    {
        await _independentTaskService.LoadSettingsAsync();
        _hasLoadedSettings = true;
        SyncRunningState();
    }

    [RelayCommand]
    private Task ToggleLegendaryChallengeAsync()
    {
        return ToggleTaskAsync(IndependentTaskKind.LegendaryChallenge);
    }

    [RelayCommand]
    private Task ToggleFlowerSeedChallengeAsync()
    {
        return ToggleTaskAsync(IndependentTaskKind.FlowerSeedChallenge);
    }

    [RelayCommand]
    private Task ToggleFlowerSeedScanAsync()
    {
        return ToggleTaskAsync(IndependentTaskKind.FlowerSeedScan);
    }

    [RelayCommand]
    private Task ToggleLegendaryScanAsync()
    {
        return ToggleTaskAsync(IndependentTaskKind.LegendaryScan);
    }

    [RelayCommand]
    private Task ToggleGiftBallAsync() => ToggleTaskAsync(IndependentTaskKind.GiftBall);

    private async Task ToggleTaskAsync(IndependentTaskKind kind)
    {
        var taskDisplayName = IndependentTaskService.GetTaskDisplayName(kind);
        if (_independentTaskService.RunningTaskKind == kind)
        {
            await _independentTaskService.StopAsync();
            SyncRunningState();
            ShowTaskNotification(
                InfoBarSeverity.Success,
                "任务已停止",
                $"{taskDisplayName}任务已停止。");
            return;
        }

        SaveSettings();
        var result = await _independentTaskService.StartAsync(kind);
        SyncRunningState();
        if (!result.Success)
        {
            _logger.LogError("任务启动失败：{Message}", result.Message);
            ShowTaskNotification(InfoBarSeverity.Error, "启动失败", result.Message);
            return;
        }

        ShowTaskNotification(InfoBarSeverity.Success, "启动成功", result.Message);
    }

    partial void OnLegendaryChallengeRunCountChanged(double value)
    {
        SaveSettingsIfLoaded();
    }

    partial void OnSelectedLegendaryTargetChanged(string value) => SaveSettingsIfLoaded();
    partial void OnSelectedLegendaryDifficultyIndexChanged(int value) => SaveSettingsIfLoaded();
    partial void OnUseLegendaryMarkWhenInsufficientChanged(bool value) => SaveSettingsIfLoaded();
    partial void OnFlowerSeedAtTargetLocationChanged(bool value) => SaveSettingsIfLoaded();
    partial void OnFlowerSeedPreferCondensedMarkChanged(bool value) => SaveSettingsIfLoaded();
    partial void OnLegendaryAtTargetLocationChanged(bool value) => SaveSettingsIfLoaded();
    partial void OnGiftBallSlotIndexChanged(int value) => SaveSettingsIfLoaded();
    partial void OnGiftBallQuantityChanged(double value) => SaveSettingsIfLoaded();
    partial void OnGiftBallRoundsChanged(double value) => SaveSettingsIfLoaded();

    partial void OnFlowerSeedRunCountChanged(double value)
    {
        SaveSettingsIfLoaded();
    }

    partial void OnSelectedFlowerSeedChanged(FlowerSeedOption? value)
    {
        SaveSettingsIfLoaded();
    }

    private void SaveSettingsIfLoaded()
    {
        if (_hasLoadedSettings && !_isApplyingSettings)
        {
            SaveSettings();
        }
    }

    private void SaveSettings()
    {
        _independentTaskService.SetSettings(BuildSettings());
    }

    private IndependentTaskSettings BuildSettings()
    {
        var settings = _independentTaskService.Settings;
        settings.LegendaryChallengeRunCount = ToRunCount(
            LegendaryChallengeRunCount, IndependentTaskSettings.DefaultLegendaryChallengeRunCount);
        settings.LegendaryTargetName = SelectedLegendaryTarget;
        settings.LegendaryDifficulty = SelectedLegendaryDifficultyIndex + 1;
        settings.UseLegendaryMarkWhenInsufficient = UseLegendaryMarkWhenInsufficient;
        settings.FlowerSeedRunCount = ToRunCount(FlowerSeedRunCount, IndependentTaskSettings.DefaultFlowerSeedRunCount);
        settings.FlowerSeedTargetNumber = SelectedFlowerSeed?.Number ?? 0;
        settings.FlowerSeedAtTargetLocation = FlowerSeedAtTargetLocation;
        settings.FlowerSeedPreferCondensedMark = FlowerSeedPreferCondensedMark;
        settings.LegendaryAtTargetLocation = LegendaryAtTargetLocation;
        settings.FlowerSeedOptions = [.. FlowerSeedOptions];
        settings.GiftBallSlot = GiftBallSlotIndex + 1;
        settings.GiftBallQuantity = ToRunCount(GiftBallQuantity, settings.GiftBallQuantity);
        settings.GiftBallRounds = ToRunCount(GiftBallRounds, settings.GiftBallRounds);
        return settings;
    }

    private void ApplySettings(IndependentTaskSettings settings)
    {
        _isApplyingSettings = true;
        try
        {
            LegendaryChallengeRunCount = settings.LegendaryChallengeRunCount;
            if (!LegendaryTargets.SequenceEqual(_independentTaskService.LegendaryTargets))
            {
                LegendaryTargets.Clear();
                foreach (var name in _independentTaskService.LegendaryTargets) LegendaryTargets.Add(name);
            }
            SelectedLegendaryTarget = settings.LegendaryTargetName;
            SelectedLegendaryDifficultyIndex = settings.LegendaryDifficulty - 1;
            UseLegendaryMarkWhenInsufficient = settings.UseLegendaryMarkWhenInsufficient;
            FlowerSeedRunCount = settings.FlowerSeedRunCount;
            FlowerSeedAtTargetLocation = settings.FlowerSeedAtTargetLocation;
            FlowerSeedPreferCondensedMark = settings.FlowerSeedPreferCondensedMark;
            LegendaryAtTargetLocation = settings.LegendaryAtTargetLocation;
            GiftBallSlotIndex = settings.GiftBallSlot - 1;
            GiftBallQuantity = settings.GiftBallQuantity;
            GiftBallRounds = settings.GiftBallRounds;
            if (!FlowerSeedOptions.SequenceEqual(settings.FlowerSeedOptions))
            {
                FlowerSeedOptions.Clear();
                foreach (var option in settings.FlowerSeedOptions)
                {
                    FlowerSeedOptions.Add(option);
                }
            }

            SelectedFlowerSeed = FlowerSeedOptions.FirstOrDefault(
                option => option.Number == settings.FlowerSeedTargetNumber);
        }
        finally
        {
            _isApplyingSettings = false;
        }
    }

    private void IndependentTaskService_StateChanged(object? sender, EventArgs e)
    {
        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            SyncRunningState();
            return;
        }

        _dispatcherQueue.TryEnqueue(SyncRunningState);
    }

    private void SyncRunningState()
    {
        var runningTaskKind = _independentTaskService.RunningTaskKind;
        IsLegendaryChallengeRunning = runningTaskKind == IndependentTaskKind.LegendaryChallenge;
        IsFlowerSeedChallengeRunning = runningTaskKind == IndependentTaskKind.FlowerSeedChallenge;
        IsFlowerSeedScanning = runningTaskKind == IndependentTaskKind.FlowerSeedScan;
        IsLegendaryScanning = runningTaskKind == IndependentTaskKind.LegendaryScan;
        IsGiftBallRunning = runningTaskKind == IndependentTaskKind.GiftBall;
        IsIndependentTaskRunning = _independentTaskService.IsRunning;
        ApplySettings(_independentTaskService.Settings);
    }

    private void ShowTaskNotification(InfoBarSeverity severity, string title, string message)
    {
        TaskNotificationSeverity = severity;
        TaskNotificationTitle = title;
        TaskNotificationMessage = message;
        IsTaskNotificationOpen = false;
        IsTaskNotificationOpen = true;
        _inAppToastService?.Show(severity, title, message);
    }

    internal static int ToRunCount(double value, int fallback)
    {
        return double.IsNaN(value) ? fallback : (int)Math.Clamp(Math.Round(value), int.MinValue, int.MaxValue);
    }
}
