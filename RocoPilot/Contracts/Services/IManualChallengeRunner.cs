using RocoPilot.Models.Runtime;

namespace RocoPilot.Contracts.Services;

public interface IManualChallengeRunner
{
    /// <summary>只返回稀兽花种首屏带有异色图标的行，不改变已扫描的挑战目标。</summary>
    Task<IReadOnlyList<FlowerSeedOption>> CheckFlowerSeedsAsync(
        RuntimeTaskState state,
        Action<IndependentTaskProgress> progress,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> ScanLegendaryAsync(
        RuntimeTaskState state,
        Action<IndependentTaskProgress> progress,
        CancellationToken cancellationToken);

    Task RunLegendaryAsync(
        RuntimeTaskState state,
        string targetName,
        int runCount,
        int difficulty,
        bool useLegendaryMark,
        bool atTargetLocation,
        AutoBattleSettings battleSettings,
        Action<IndependentTaskProgress> progress,
        CancellationToken cancellationToken);

    Task RunAsync(
        RuntimeTaskState state,
        FlowerSeedOption? target,
        int runCount,
        bool atTargetLocation,
        bool preferCondensedMark,
        AutoBattleSettings battleSettings,
        Action<IndependentTaskProgress> progress,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<FlowerSeedOption>> ScanAsync(
        RuntimeTaskState state,
        Action<IndependentTaskProgress> progress,
        CancellationToken cancellationToken);
}
