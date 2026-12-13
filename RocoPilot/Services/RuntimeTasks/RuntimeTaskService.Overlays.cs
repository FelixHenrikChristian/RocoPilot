using Microsoft.Extensions.Logging;

using RocoPilot.Configuration;
using RocoPilot.Models.Overlay;

namespace RocoPilot.Services;

public sealed partial class RuntimeTaskService
{
    public void ShowIndependentTaskResult(string title, string description)
    {
        if (!IsRunning) return;
        var now = DateTimeOffset.Now;
        _overlayActivities.CompleteTask(title, description, now);
        try
        {
            _infoOverlayService.UpdateSnapshot(CreateInfoOverlaySnapshot(Volatile.Read(ref _lastInfoOverlayStatus), now));
        }
        catch (Exception ex)
        {
            LogOverlayFailure(ex);
        }
    }

    public void SetRecognitionOverlayEnabled(bool isEnabled)
    {
        var state = CurrentState;
        if (state is null)
        {
            return;
        }

        if (state.Options.RecognitionOverlayEnabled == isEnabled)
        {
            return;
        }

        state.Options.RecognitionOverlayEnabled = isEnabled;
        _logger.LogInformation("识别区域遮罩{State}", isEnabled ? "已开启" : "已关闭");
        if (isEnabled)
        {
            if (!_isSuspended) _recognitionOverlayService.Show(state);
            NotifySettingsChanged();
            return;
        }

        _recognitionOverlayService.Hide();
        NotifySettingsChanged();
    }

    public void SetInfoOverlayEnabled(bool isEnabled)
    {
        var state = CurrentState;
        if (state is null)
        {
            return;
        }

        if (state.Options.InfoOverlayEnabled == isEnabled)
        {
            return;
        }

        state.Options.InfoOverlayEnabled = isEnabled;
        _logger.LogInformation("信息遮罩{State}", isEnabled ? "已开启" : "已关闭");
        if (isEnabled)
        {
            _infoOverlayService.Show(state);
            UpdateInfoOverlayTaskIndicators();
            NotifySettingsChanged();
            return;
        }

        _infoOverlayService.Hide();
        NotifySettingsChanged();
    }

    public void SetInfoOverlayLocked(bool isLocked)
    {
        var changed = false;
        if (CurrentState is { } state && state.Options.InfoOverlayLocked != isLocked)
        {
            state.Options.InfoOverlayLocked = isLocked;
            changed = true;
        }

        _infoOverlayService.SetLocked(isLocked);
        if (changed)
        {
            NotifySettingsChanged();
        }
    }

    public bool InfoOverlayEncounterPanelEnabled => _infoOverlayEncounterPanelEnabled;

    public void SetInfoOverlayEncounterPanelEnabled(bool isEnabled)
    {
        if (_infoOverlayEncounterPanelEnabled == isEnabled) return;
        _infoOverlayEncounterPanelEnabled = isEnabled;
        if (CurrentState is { } state)
        {
            state.Options.InfoOverlayEncounterPanelEnabled = isEnabled;
        }

        _infoOverlayService.SetEncounterPanelVisible(isEnabled);
        _logger.LogInformation("奇遇计数面板{State}", isEnabled ? "已开启" : "已关闭");
        _ = SaveInfoOverlayEncounterPanelEnabledAsync(isEnabled);
        NotifySettingsChanged();
    }

    private async Task SaveInfoOverlayEncounterPanelEnabledAsync(bool isEnabled)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.InfoOverlayEncounterPanelEnabled, isEnabled);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存奇遇计数面板开关失败，下次启动会恢复为之前的状态");
        }
    }

    public int InfoOverlayOpacityPercent => _infoOverlayOpacityPercent;

    public void SetInfoOverlayOpacityPercent(int opacityPercent)
    {
        var clamped = Models.Overlay.InfoOverlayAppearance.ClampOpacityPercent(opacityPercent);
        if (_infoOverlayOpacityPercent == clamped)
        {
            return;
        }

        _infoOverlayOpacityPercent = clamped;
        if (CurrentState is { } state)
        {
            state.Options.InfoOverlayOpacityPercent = clamped;
        }

        _infoOverlayService.SetOpacity(clamped);
        _ = SaveInfoOverlayOpacityPercentAsync(clamped);
        NotifySettingsChanged();
    }

    private async Task SaveInfoOverlayOpacityPercentAsync(int opacityPercent)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.InfoOverlayOpacityPercent, opacityPercent);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存信息遮罩透明度设置失败，下次启动会恢复为之前的状态");
        }
    }

    public InfoOverlayMaterial InfoOverlayMaterial => _infoOverlayMaterial;

    public void SetInfoOverlayMaterial(InfoOverlayMaterial material)
    {
        if (!Enum.IsDefined(material) || _infoOverlayMaterial == material)
        {
            return;
        }

        _infoOverlayMaterial = material;
        if (CurrentState is { } state)
        {
            state.Options.InfoOverlayMaterial = material;
        }

        _infoOverlayService.SetMaterial(material);
        _logger.LogInformation("信息遮罩外观材质已切换为 {Material}", material);
        _ = SaveInfoOverlayMaterialAsync(material);
        NotifySettingsChanged();
    }

    private async Task SaveInfoOverlayMaterialAsync(InfoOverlayMaterial material)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.InfoOverlayMaterial, material.ToString());
            await _localSettingsService.SaveSettingAsync(
                SettingsKeys.InfoOverlayLiquidGlassEnabled,
                InfoOverlayAppearance.IsLiquidGlass(material));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存信息遮罩外观材质设置失败，下次启动会恢复为之前的状态");
        }
    }

    public int InfoOverlayLiquidGlassTintPercent => _infoOverlayLiquidGlassTintPercent;

    public void SetInfoOverlayLiquidGlassTintPercent(int tintPercent)
    {
        var clamped = InfoOverlayAppearance.ClampLiquidGlassTintPercent(tintPercent);
        if (_infoOverlayLiquidGlassTintPercent == clamped)
        {
            return;
        }

        _infoOverlayLiquidGlassTintPercent = clamped;
        if (CurrentState is { } state)
        {
            state.Options.InfoOverlayLiquidGlassTintPercent = clamped;
        }

        _infoOverlayService.SetLiquidGlassAppearance(clamped, _infoOverlayLiquidGlassBlurPx);
        _ = SaveInfoOverlayLiquidGlassTintPercentAsync(clamped);
        NotifySettingsChanged();
    }

    private async Task SaveInfoOverlayLiquidGlassTintPercentAsync(int tintPercent)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.InfoOverlayLiquidGlassTintPercent, tintPercent);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存液态玻璃着色浓度设置失败，下次启动会恢复为之前的状态");
        }
    }

    public double InfoOverlayLiquidGlassBlurPx => _infoOverlayLiquidGlassBlurPx;

    public void SetInfoOverlayLiquidGlassBlurPx(double blurPx)
    {
        var clamped = InfoOverlayAppearance.ClampLiquidGlassBlurPx(blurPx);
        if (Math.Abs(_infoOverlayLiquidGlassBlurPx - clamped) < 1e-6)
        {
            return;
        }

        _infoOverlayLiquidGlassBlurPx = clamped;
        if (CurrentState is { } state)
        {
            state.Options.InfoOverlayLiquidGlassBlurPx = clamped;
        }

        _infoOverlayService.SetLiquidGlassAppearance(_infoOverlayLiquidGlassTintPercent, clamped);
        _ = SaveInfoOverlayLiquidGlassBlurPxAsync(clamped);
        NotifySettingsChanged();
    }

    private async Task SaveInfoOverlayLiquidGlassBlurPxAsync(double blurPx)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.InfoOverlayLiquidGlassBlurPx, blurPx);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存液态玻璃柔焦设置失败，下次启动会恢复为之前的状态");
        }
    }

    private void UpdateInfoOverlayTaskIndicators()
    {
        _infoOverlayService.UpdateTaskIndicators(EncounterStatisticsEnabled, _autoBattleSettings.IsEnabled);
    }
}
