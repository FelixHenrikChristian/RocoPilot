using Microsoft.Extensions.Logging;
using RocoPilot.Configuration;

namespace RocoPilot.Services;

public sealed partial class RuntimeTaskService
{
    public bool AutoSkipEnabled => _autoSkip.Enabled;

    public void SetAutoSkipEnabled(bool isEnabled)
    {
        if (AutoSkipEnabled == isEnabled) return;
        _autoSkip.Enabled = isEnabled;
        _logger.LogInformation("自动跳过{State}", isEnabled ? "已开启" : "已关闭");
        NotifySettingsChanged();
        _ = SaveAutoSkipEnabledAsync(isEnabled);
    }

    private async Task SaveAutoSkipEnabledAsync(bool isEnabled)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.AutoSkipEnabled, isEnabled);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存自动跳过开关失败，下次启动会恢复为之前的状态");
        }
    }
}
