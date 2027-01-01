using RocoPilot.Models.Overlay;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Contracts.Services;

public interface IRuntimeTaskService
{
    event EventHandler? SettingsChanged;

    event EventHandler<RuntimeTaskStateChangedEventArgs>? StateChanged;

    bool IsRunning
    {
        get;
    }

    RuntimeTaskState? CurrentState
    {
        get;
    }

    bool EncounterStatisticsEnabled
    {
        get;
    }

    bool AutoSkipEnabled { get; }

    bool InfoOverlayEncounterPanelEnabled
    {
        get;
    }

    int InfoOverlayOpacityPercent
    {
        get;
    }

    InfoOverlayMaterial InfoOverlayMaterial
    {
        get;
    }

    int InfoOverlayLiquidGlassTintPercent
    {
        get;
    }

    double InfoOverlayLiquidGlassBlurPx
    {
        get;
    }

    AutoBattleSettings AutoBattleSettings
    {
        get;
    }

    Task<RuntimeTaskStartResult> StartAsync(
        RuntimeTaskStartOptions options,
        CancellationToken cancellationToken = default);

    Task LoadSettingsAsync(CancellationToken cancellationToken = default);

    void SetEncounterStatisticsEnabled(bool isEnabled);

    void SetAutoSkipEnabled(bool isEnabled);

    void SetRecognitionOverlayEnabled(bool isEnabled);

    void SetInfoOverlayEnabled(bool isEnabled);

    void SetInfoOverlayLocked(bool isLocked);

    void SetInfoOverlayEncounterPanelEnabled(bool isEnabled);

    void SetInfoOverlayOpacityPercent(int opacityPercent);

    void SetInfoOverlayMaterial(InfoOverlayMaterial material);

    void SetInfoOverlayLiquidGlassTintPercent(int tintPercent);

    void SetInfoOverlayLiquidGlassBlurPx(double blurPx);

    void SetAutoBattleSettings(AutoBattleSettings settings);

    Task StopAsync();
}
