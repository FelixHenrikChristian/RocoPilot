using RocoPilot.Models.Overlay;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Contracts.Services;

public interface IInfoOverlayService
{
    void Show(RuntimeTaskState state);

    void Hide();

    void ResetPosition();

    void SetLocked(bool isLocked);

    void SetEncounterPanelVisible(bool isVisible);

    void SetOpacity(int opacityPercent);

    void SetMaterial(InfoOverlayMaterial material);

    void UpdateTaskIndicators(bool isEncounterStatisticsEnabled, bool isAutoBattleEnabled);

    void UpdateSnapshot(InfoOverlaySnapshot snapshot);
}
