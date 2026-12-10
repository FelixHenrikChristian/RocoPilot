using RocoPilot.Core.RedeemCodes;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Contracts.Services;

public interface IIndependentTaskService
{
    event EventHandler? StateChanged;

    bool IsRunning
    {
        get;
    }

    bool IsDailyRunning { get; }

    string StatusMessage { get; }

    IndependentTaskKind? RunningTaskKind
    {
        get;
    }

    IndependentTaskSettings Settings
    {
        get;
    }

    Task LoadSettingsAsync(CancellationToken cancellationToken = default);

    void SetSettings(IndependentTaskSettings settings);

    IReadOnlyList<string> LegendaryTargets { get; }

    Task<IndependentTaskStartResult> StartAsync(
        IndependentTaskKind kind,
        CancellationToken cancellationToken = default);

    Task StopAsync();

    Task<IndependentTaskStartResult> StartDailyAsync(
        IReadOnlyList<IndependentTaskKind> tasks, IndependentTaskSettings challenges,
        CancellationToken cancellationToken = default);

    Task<IndependentTaskStartResult> StartRedeemCodesAsync(
        IReadOnlyList<RedeemCodeEntry> codes,
        CancellationToken cancellationToken = default);
}
