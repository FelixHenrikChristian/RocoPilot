using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Overlay;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Views.Test;

public sealed partial class OverlayDemoTestPage : Page
{
    private readonly IGameWindowService _gameWindowService = App.GetService<IGameWindowService>();
    private readonly IScreenCaptureService _screenCaptureService = App.GetService<IScreenCaptureService>();
    private readonly IInfoOverlayService _infoOverlayService = App.GetService<IInfoOverlayService>();
    private readonly IInfoOverlayNotificationService _overlayNotificationService = App.GetService<IInfoOverlayNotificationService>();
    private readonly IRuntimeTaskService _runtimeTaskService = App.GetService<IRuntimeTaskService>();
    private readonly IInAppToastService _toastService = App.GetService<IInAppToastService>();

    private CaptureTargetWindow? _demoTargetWindow;
    private DateTimeOffset _demoSessionStartedAt;
    private long _demoRevision;
    private int _featuredEncounterCount = 16;
    private DemoScenario _currentScenario = DemoScenario.ShinyProtection;
    private bool _isInitializing = true;

    private enum DemoScenario
    {
        ShinyProtection,
        ShinyBadge,
        AutoBattle,
        WorldIdle
    }

    public OverlayDemoTestPage()
    {
        InitializeComponent();
        MaterialComboBox.SelectedIndex = 0;
        _isInitializing = false;
        Unloaded += OverlayDemoTestPage_Unloaded;
    }

    private void OverlayDemoTestPage_Unloaded(object sender, RoutedEventArgs e)
    {
        StopDemoSession();
    }

    private void ToggleDemoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_demoTargetWindow is not null)
        {
            StopDemoSession();
            return;
        }

        StartDemoSession();
    }

    private void BringGameToForegroundButton_Click(object sender, RoutedEventArgs e)
    {
        if (_demoTargetWindow is { } target)
        {
            _ = _gameWindowService.TryBringGameWindowToForeground(target);
        }
    }

    private void ScenarioShinyProtectionButton_Click(object sender, RoutedEventArgs e) =>
        ApplyScenario(DemoScenario.ShinyProtection);

    private void ScenarioShinyBadgeButton_Click(object sender, RoutedEventArgs e) =>
        ApplyScenario(DemoScenario.ShinyBadge);

    private void ScenarioAutoBattleButton_Click(object sender, RoutedEventArgs e) =>
        ApplyScenario(DemoScenario.AutoBattle);

    private void ScenarioWorldIdleButton_Click(object sender, RoutedEventArgs e) =>
        ApplyScenario(DemoScenario.WorldIdle);

    private void IncrementEncounterButton_Click(object sender, RoutedEventArgs e)
    {
        if (_demoTargetWindow is null)
        {
            return;
        }

        _featuredEncounterCount++;
        PushDemoSnapshot();
    }

    private void MaterialComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _demoTargetWindow is null)
        {
            return;
        }

        _infoOverlayService.SetMaterial(GetSelectedMaterial());
    }

    private void TintSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var tint = InfoOverlayAppearance.ClampLiquidGlassTintPercent((int)Math.Round(e.NewValue));
        TintValueText.Text = $"{tint}%";
        if (_demoTargetWindow is not null)
        {
            _infoOverlayService.SetLiquidGlassAppearance(tint, GetBlurPx());
        }
    }

    private void BlurSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var blur = InfoOverlayAppearance.ClampLiquidGlassBlurPx(e.NewValue);
        BlurValueText.Text = $"{blur:0.#} px";
        if (_demoTargetWindow is not null)
        {
            _infoOverlayService.SetLiquidGlassAppearance(GetTintPercent(), blur);
        }
    }

    private void ObsidianOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var opacity = InfoOverlayAppearance.ClampOpacityPercent((int)Math.Round(e.NewValue));
        ObsidianOpacityValueText.Text = $"{opacity}%";
        if (_demoTargetWindow is not null)
        {
            _infoOverlayService.SetOpacity(opacity);
        }
    }

    private void EncounterPanelToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _demoTargetWindow is null)
        {
            return;
        }

        _infoOverlayService.SetEncounterPanelVisible(EncounterPanelToggle.IsOn);
    }

    private void LockOverlayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _demoTargetWindow is null)
        {
            return;
        }

        _infoOverlayService.SetLocked(LockOverlayToggle.IsOn);
    }

    private void ResetPositionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_demoTargetWindow is not null)
        {
            _infoOverlayService.ResetPosition();
        }
    }

    private void StartDemoSession()
    {
        if (_runtimeTaskService.IsRunning)
        {
            _toastService.Show(InfoBarSeverity.Warning, "请先停止实时任务", "启动页实时任务正在运行，停止后再启动演示遮罩。");
            return;
        }

        var targetWindow = _gameWindowService.FindGameWindow();
        if (targetWindow is null)
        {
            _toastService.Show(InfoBarSeverity.Warning, "未找到游戏窗口", $"请先打开游戏窗口（{_gameWindowService.TargetProcessName}）。");
            return;
        }

        // 启动一次 WGC 捕获以建立后台 GPU 折射帧流（不启动 OCR 或任何模拟输入），首帧即刻释放。
        using var warmupFrame = _screenCaptureService.Capture(targetWindow, CaptureMethod.WindowsGraphicsCapture);
        if (warmupFrame is null)
        {
            _screenCaptureService.Release(targetWindow, CaptureMethod.WindowsGraphicsCapture);
            _toastService.Show(InfoBarSeverity.Error, "未能获取游戏画面", "WGC 捕获首帧失败，请确认游戏窗口未最小化。");
            return;
        }

        _demoTargetWindow = targetWindow;
        _demoSessionStartedAt = DateTimeOffset.Now;
        _demoRevision = 0;
        _featuredEncounterCount = 16;

        var options = new RuntimeTaskStartOptions
        {
            CaptureMethod = CaptureMethod.WindowsGraphicsCapture,
            InfoOverlayEnabled = true,
            InfoOverlayLocked = LockOverlayToggle.IsOn,
            InfoOverlayEncounterPanelEnabled = EncounterPanelToggle.IsOn,
            InfoOverlayMaterial = GetSelectedMaterial(),
            InfoOverlayOpacityPercent = GetObsidianOpacityPercent(),
            InfoOverlayLiquidGlassTintPercent = GetTintPercent(),
            InfoOverlayLiquidGlassBlurPx = GetBlurPx(),
            EncounterStatisticsEnabled = true,
            AutoBattleSettings = AutoBattleSettings.CreateDefault()
        };

        var state = new RuntimeTaskState(
            targetWindow,
            new RecognitionRegionConfig(),
            options,
            _demoSessionStartedAt);

        _overlayNotificationService.UpdateUidNotice(null);
        _infoOverlayService.Show(state);
        _infoOverlayService.UpdateTaskIndicators(isEncounterStatisticsEnabled: true, isAutoBattleEnabled: true);
        ApplyScenario(DemoScenario.ShinyProtection);

        UpdateControlsState(isRunning: true);
        SessionStatusText.Text = $"演示运行中：{targetWindow.DisplayName}（{targetWindow.ClientWidth}×{targetWindow.ClientHeight}）。切换场景后点击「切到游戏前台」即可直接截图。";
    }

    private void StopDemoSession()
    {
        if (_demoTargetWindow is not { } target)
        {
            return;
        }

        _demoTargetWindow = null;
        _overlayNotificationService.UpdateUidNotice(null);
        _infoOverlayService.Hide();
        _screenCaptureService.Release(target, CaptureMethod.WindowsGraphicsCapture);

        UpdateControlsState(isRunning: false);
        SessionStatusText.Text = "仅开启 WGC 背景画面与虚拟演示数据，不启动 OCR、不发送按键、不修改真实统计。";
    }

    private void ApplyScenario(DemoScenario scenario)
    {
        _currentScenario = scenario;
        if (_demoTargetWindow is null)
        {
            return;
        }

        PushDemoSnapshot();
    }

    private void PushDemoSnapshot()
    {
        var now = DateTimeOffset.Now;
        var counters = BuildDemoCounters(now);
        var revision = ++_demoRevision;

        var snapshot = _currentScenario switch
        {
            DemoScenario.ShinyProtection => new InfoOverlaySnapshot(
                StatusText: "异色保护",
                Counters: counters,
                UpdatedAt: now,
                MagicPointCount: 6,
                MagicPointMaximum: 6,
                PendingShinyCapture: new InfoOverlayPendingShinyCapture("吸泥鸥", "S5", now, TotalCount: 1),
                Activity: null,
                IsShinyProtectionActive: true,
                Revision: revision,
                SessionStartedAt: _demoSessionStartedAt,
                Scene: InfoOverlayScene.Battle,
                IsAutoBattleEnabled: true,
                BattleCreatureName: "吸泥鸥"),

            DemoScenario.ShinyBadge => new InfoOverlaySnapshot(
                StatusText: "大世界",
                Counters: counters,
                UpdatedAt: now,
                MagicPointCount: 6,
                MagicPointMaximum: 6,
                PendingShinyCapture: new InfoOverlayPendingShinyCapture("吸泥鸥", "S5", now.AddMinutes(-1), TotalCount: 1),
                Activity: null,
                IsShinyProtectionActive: false,
                Revision: revision,
                SessionStartedAt: _demoSessionStartedAt,
                Scene: InfoOverlayScene.World,
                IsAutoBattleEnabled: true),

            DemoScenario.AutoBattle => new InfoOverlaySnapshot(
                StatusText: "自动战斗中",
                Counters: counters,
                UpdatedAt: now,
                MagicPointCount: 4,
                MagicPointMaximum: 6,
                PendingShinyCapture: null,
                Activity: new InfoOverlayActivity(
                    Id: revision,
                    Kind: InfoOverlayActivityKind.Skill,
                    Title: "技能 2",
                    Description: string.Empty,
                    CreatureName: "雪巨人",
                    CreatedAt: now,
                    ExpiresAt: now.AddMinutes(30),
                    IsBattleBound: true),
                IsShinyProtectionActive: false,
                Revision: revision,
                SessionStartedAt: _demoSessionStartedAt,
                Scene: InfoOverlayScene.Battle,
                IsAutoBattleEnabled: true,
                BattleCreatureName: "雪巨人"),

            _ => new InfoOverlaySnapshot(
                StatusText: "大世界",
                Counters: counters,
                UpdatedAt: now,
                MagicPointCount: 6,
                MagicPointMaximum: 6,
                PendingShinyCapture: null,
                Activity: null,
                IsShinyProtectionActive: false,
                Revision: revision,
                SessionStartedAt: _demoSessionStartedAt,
                Scene: InfoOverlayScene.World,
                IsAutoBattleEnabled: true)
        };

        _overlayNotificationService.UpdateUidNotice(null);
        _infoOverlayService.UpdateSnapshot(snapshot);
    }

    private IReadOnlyList<InfoOverlayCounter> BuildDemoCounters(DateTimeOffset now) =>
    [
        new("星尘虫", _featuredEncounterCount, 0, now),
        new("吸泥鸥", 2, 1, now.AddMinutes(-2)),
        new("果冻", 21, 0, now.AddMinutes(-5)),
        new("豆粒鹅", 6, 0, now.AddMinutes(-9)),
        new("小翼龙", 3, 0, now.AddMinutes(-14))
    ];

    private void UpdateControlsState(bool isRunning)
    {
        ToggleDemoButton.Content = isRunning ? "关闭演示遮罩" : "启动演示遮罩";
        BringGameToForegroundButton.IsEnabled = isRunning;
        ScenarioShinyProtectionButton.IsEnabled = isRunning;
        ScenarioShinyBadgeButton.IsEnabled = isRunning;
        ScenarioAutoBattleButton.IsEnabled = isRunning;
        ScenarioWorldIdleButton.IsEnabled = isRunning;
        IncrementEncounterButton.IsEnabled = isRunning;
    }

    private InfoOverlayMaterial GetSelectedMaterial() =>
        MaterialComboBox.SelectedItem is ComboBoxItem { Tag: "ClassicObsidian" }
            ? InfoOverlayMaterial.ClassicObsidian
            : InfoOverlayMaterial.LiquidGlass;

    private int GetTintPercent() =>
        InfoOverlayAppearance.ClampLiquidGlassTintPercent((int)Math.Round(TintSlider.Value));

    private double GetBlurPx() =>
        InfoOverlayAppearance.ClampLiquidGlassBlurPx(BlurSlider.Value);

    private int GetObsidianOpacityPercent() =>
        InfoOverlayAppearance.ClampOpacityPercent((int)Math.Round(ObsidianOpacitySlider.Value));
}
