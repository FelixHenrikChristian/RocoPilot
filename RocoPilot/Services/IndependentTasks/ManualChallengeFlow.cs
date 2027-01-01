using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Services.IndependentTasks;

internal enum ManualChallengeAction { None, OpenManual, Click, ScrollUp, ScrollDown, ScrollBalls, Approach, SelectChallenge, Interact, Battle, Capture, Complete, Escape, Stop }

internal readonly record struct ManualChallengeDecision(ManualChallengeAction Action, ImageMatchResult? Button = null);

// 动作只消费当前匹配画面；滚动前后行位置用于确认列表边界。
internal sealed class ManualChallengeFlow(FlowerSeedOption? target, int runCount = 6, string? legendaryTarget = null,
    bool useLegendaryMark = true, int legendaryDifficulty = IndependentTaskSettings.DefaultLegendaryDifficulty,
    bool atTargetLocation = false, bool firstPageOnly = false)
{
    private enum ChallengePhase { Navigation, Starting, Battle, Settlement, Result }
    private enum TargetStage { None, Selected, MapOpened, Confirmed }

    private const double RowPositionTolerance = .003;
    private readonly List<FlowerSeedOption> _options = [];
    private (string Name, double Y)[]? _beforeScroll;
    private int _unchangedScrolls;
    private bool _topConfirmed;
    // 已手动到达目标场景时视为目标已确认，跳过列表导航与地图传送，直接走向挑战点。
    private TargetStage _targetStage = atTargetLocation ? TargetStage.Confirmed : TargetStage.None;
    private ChallengePhase _challengePhase;
    private bool _captureSeen;
    private (int Number, double Y, bool Matched)[] _visibleRows = [];
    private double _rowSpacing = double.PositiveInfinity;
    private bool _useLegendaryForCapture;
    private int _ballScrolls;

    public string? StopReason { get; private set; }

    public IReadOnlyList<FlowerSeedOption> Options => _options;
    public bool IsTopConfirmed => _topConfirmed;
    public int CompletedCount { get; private set; }
    public int ConsecutiveFailures { get; private set; }
    public int BattleNumber { get; private set; }
    public bool IsApproachingTarget => (atTargetLocation || target is not null || legendaryTarget is not null) && _targetStage == TargetStage.Confirmed
        && _challengePhase == ChallengePhase.Navigation && StopReason is null;
    public bool IsBattleActive => _challengePhase == ChallengePhase.Battle;

    public ManualChallengeDecision Next(ManualChallengeScreen screen, int clientHeight)
    {
        if (StopReason is not null)
            return screen.Scene switch
            {
                ManualChallengeScene.World or ManualChallengeScene.Interaction => new(ManualChallengeAction.Stop),
                ManualChallengeScene.InsufficientContractMark or ManualChallengeScene.MissingLegendaryMark => Click(screen.ExitButton),
                ManualChallengeScene.LegendaryConfirmation => new(ManualChallengeAction.Escape),
                _ => default
            };
        if (screen.Scene is ManualChallengeScene.World or ManualChallengeScene.Interaction
            && _challengePhase is ChallengePhase.Battle or ChallengePhase.Result)
        {
            if (_challengePhase == ChallengePhase.Result && CompletedCount >= runCount)
                return new(ManualChallengeAction.Complete);
            if (_challengePhase == ChallengePhase.Battle && ++ConsecutiveFailures >= 3)
                throw new InvalidOperationException("挑战连续失败 3 次，任务已停止。请检查精灵状态后重新启动。");
            _challengePhase = ChallengePhase.Navigation;
            _useLegendaryForCapture = false;
        }
        if ((atTargetLocation || target is not null || legendaryTarget is not null) && CompletedCount >= runCount && screen.Scene != ManualChallengeScene.Result) return default;

        // 传说列表可直接传送到挑战场景；若实际打开了地图，仍须核对地图目标。
        if (legendaryTarget is not null && _targetStage == TargetStage.Selected
            && _challengePhase == ChallengePhase.Navigation
            && screen.Scene is ManualChallengeScene.World or ManualChallengeScene.Interaction)
            _targetStage = TargetStage.Confirmed;

        switch (screen.Scene)
        {
            case ManualChallengeScene.SkippableAnimation:
                return new(ManualChallengeAction.Escape);
            case ManualChallengeScene.World when _challengePhase == ChallengePhase.Navigation:
                return new(_targetStage == TargetStage.Confirmed ? ManualChallengeAction.Approach : ManualChallengeAction.OpenManual);
            case ManualChallengeScene.Manual when _challengePhase == ChallengePhase.Navigation:
            case ManualChallengeScene.ChallengePage when _challengePhase == ChallengePhase.Navigation:
            case ManualChallengeScene.Confirmation when _targetStage == TargetStage.Confirmed && _challengePhase == ChallengePhase.Navigation:
                return Click(screen.Button);
            case ManualChallengeScene.LegendaryConfirmation when _targetStage == TargetStage.Confirmed
                && _challengePhase is ChallengePhase.Navigation or ChallengePhase.Result:
                if (screen.Difficulty == 0) return default;
                return Click(screen.Difficulty == legendaryDifficulty ? screen.Button
                    : screen.Rows.FirstOrDefault(row => row.Number == legendaryDifficulty)?.Button);
            case ManualChallengeScene.MissingLegendaryMark when legendaryTarget is not null:
                StopReason = $"{legendaryTarget}缺少可用专属印记，无法捕捉，已退出挑战。";
                return Click(screen.ExitButton);
            case ManualChallengeScene.UnderfilledTeam when legendaryTarget is not null && _targetStage == TargetStage.Confirmed
                && _challengePhase is ChallengePhase.Navigation or ChallengePhase.Starting or ChallengePhase.Result:
                return Click(screen.Button);
            case ManualChallengeScene.InsufficientContractMark when _targetStage == TargetStage.Confirmed
                && _challengePhase is ChallengePhase.Navigation or ChallengePhase.Starting or ChallengePhase.Result:
                if (useLegendaryMark)
                {
                    _useLegendaryForCapture = true;
                    return Click(screen.Button);
                }
                StopReason = "契约印记或本周捕捉次数不足，已按配置停止。";
                return Click(screen.ExitButton);
            case ManualChallengeScene.LegendaryList when _challengePhase == ChallengePhase.Navigation:
            case ManualChallengeScene.FlowerList when _challengePhase == ChallengePhase.Navigation:
                if (screen.Rows.Count == 0) return default;
                if (legendaryTarget is not null && screen.Rows.FirstOrDefault(row => row.Name == legendaryTarget) is { } legendary)
                {
                    _targetStage = TargetStage.Selected;
                    return Click(legendary.Button);
                }
                var rows = ReadPositions(screen.Rows, clientHeight);
                int? overlapStart = null;
                if (_beforeScroll is { } previous)
                {
                    _unchangedScrolls = SameRows(previous, rows) ? _unchangedScrolls + 1 : 0;
                    if (_topConfirmed && _unchangedScrolls == 0)
                        overlapStart = FindOverlapStart(previous, rows);
                    _beforeScroll = null;
                }
                if (!_topConfirmed)
                {
                    if (_unchangedScrolls < 2) return new(ManualChallengeAction.ScrollUp);
                    _topConfirmed = true;
                    _unchangedScrolls = 0;
                }
                UpdateRowIdentities(screen.Rows, rows, overlapStart);
                if (firstPageOnly) return new(ManualChallengeAction.Complete);
                if (target is not null && screen.Rows.FirstOrDefault(row => row.Number == target.Number) is { } targetRow)
                {
                    // 上次扫描后解锁状态可能变化，点击前以当前列表为准。
                    if (targetRow.IsLocked)
                    {
                        StopReason = $"第 {target.Number} 个花种未解锁，请先在游戏中解锁后重新扫描。";
                        return new(ManualChallengeAction.Stop);
                    }
                    _targetStage = TargetStage.Selected;
                    return Click(targetRow.Button);
                }
                if (_unchangedScrolls < 2) return new(ManualChallengeAction.ScrollDown);
                if (target is not null)
                    throw new InvalidOperationException($"当前花种列表中未找到：{target.DisplayName}。");
                if (legendaryTarget is not null)
                    throw new InvalidOperationException($"当前传说精灵列表中未找到：{legendaryTarget}。");
                return new(ManualChallengeAction.Complete);
            case ManualChallengeScene.Map when _challengePhase == ChallengePhase.Navigation:
                if (_targetStage == TargetStage.None) return default;
                _targetStage = TargetStage.MapOpened;
                if (legendaryTarget is not null && screen.Text != legendaryTarget) return default;
                _targetStage = TargetStage.Confirmed;
                return Click(screen.Button);
            case ManualChallengeScene.Interaction when _challengePhase == ChallengePhase.Navigation:
                if (_targetStage != TargetStage.Confirmed) return new(ManualChallengeAction.OpenManual);
                if (string.IsNullOrWhiteSpace(screen.Text) && !IsApproachingTarget) return default;
                return new(ManualChallengeScreenRecognizer.Normalize(screen.Text) == "挑战"
                    ? ManualChallengeAction.Interact
                    : screen.HasChallengeOption ? ManualChallengeAction.SelectChallenge : ManualChallengeAction.Approach);
            case ManualChallengeScene.Preparation when _targetStage == TargetStage.Confirmed
                && _challengePhase is ChallengePhase.Navigation or ChallengePhase.Starting or ChallengePhase.Result:
                if (screen.Button is not { IsMatch: true }) return default;
                _challengePhase = ChallengePhase.Starting;
                return Click(screen.Button);
            case ManualChallengeScene.MedalConfirmation when _challengePhase == ChallengePhase.Starting:
                return Click(screen.Button);
            case ManualChallengeScene.Battle when _challengePhase is ChallengePhase.Starting or ChallengePhase.Battle or ChallengePhase.Result:
                if (!IsBattleActive)
                {
                    _challengePhase = ChallengePhase.Battle;
                    _captureSeen = false;
                    BattleNumber++;
                }
                return new(ManualChallengeAction.Battle);
            case ManualChallengeScene.CaptureConfirmation when legendaryTarget is not null
                && _challengePhase is ChallengePhase.Battle or ChallengePhase.Settlement:
                _challengePhase = ChallengePhase.Settlement;
                if (screen.Marks is not { } marks) return default;
                // 本场只依据已经确认的不足提示选择印记，不再读取资源数值。
                if (_useLegendaryForCapture != marks.LegendarySelected)
                    return Click(_useLegendaryForCapture ? marks.LegendaryButton : marks.ContractButton);
                return Click(screen.Button);
            case ManualChallengeScene.LegendaryRewards when legendaryTarget is not null && _challengePhase == ChallengePhase.Settlement:
                return new(ManualChallengeAction.Escape);
            case ManualChallengeScene.Capture when _challengePhase is ChallengePhase.Battle or ChallengePhase.Settlement:
                // 专属球保证捕捉成功；之后短暂出现的大世界 HUD 仍属于结算过渡。
                _challengePhase = ChallengePhase.Settlement;
                _captureSeen = true;
                _ballScrolls = 0;
                return new(ManualChallengeAction.Capture);
            case ManualChallengeScene.CaptureBallMissing when _challengePhase is ChallengePhase.Battle or ChallengePhase.Settlement:
                // 捕捉界面在但专属球未显示：滚轮向上切出专属球；多次无效则停止避免死循环。
                if (++_ballScrolls > 12)
                {
                    StopReason = "捕捉界面多次滚动后仍未出现专属球，已停止。";
                    return new(ManualChallengeAction.Stop);
                }

                return new(ManualChallengeAction.ScrollBalls);
            case ManualChallengeScene.RewardSettlement when _challengePhase == ChallengePhase.Settlement:
                return Click(screen.Button);
            case ManualChallengeScene.Result when _challengePhase is ChallengePhase.Battle or ChallengePhase.Settlement or ChallengePhase.Result:
                if (_challengePhase != ChallengePhase.Result)
                {
                    if (!_captureSeen) return default;
                    CompletedCount++;
                    ConsecutiveFailures = 0;
                    _useLegendaryForCapture = false;
                    _challengePhase = ChallengePhase.Result;
                }
                return Click(CompletedCount >= runCount ? screen.ExitButton : screen.Button);
            default:
                return default;
        }
    }

    public void RecordScroll(ManualChallengeScreen screen, int clientHeight)
        => _beforeScroll = ReadPositions(screen.Rows, clientHeight);

    // 滚动一整行时，新的传送按钮会落在旧按钮的位置。用前一屏末尾和当前屏开头的
    // 名称与位移一起对齐。至少两个不同名称吻合，且不能因为个别误读跳过重复的行。
    private static int? FindOverlapStart((string Name, double Y)[] previous, (string Name, double Y)[] current)
    {
        int? bestStart = null;
        var bestMatchCount = 0;
        for (var start = 0; start < previous.Length - 1; start++)
        {
            var distance = previous[start].Y - current[0].Y;
            if (distance < -RowPositionTolerance) continue;

            var length = Math.Min(previous.Length - start, current.Length);
            var matchedNames = new HashSet<string>();
            var consistent = true;
            for (var i = 0; i < length; i++)
            {
                var before = previous[start + i];
                var after = current[i];
                if (Math.Abs(before.Y - after.Y - distance) > RowPositionTolerance) consistent = false;
                if (string.IsNullOrWhiteSpace(before.Name) || string.IsNullOrWhiteSpace(after.Name)) continue;
                if (before.Name == after.Name) matchedNames.Add(before.Name);
                else consistent = false;
            }

            // 只有更多名称吻合才采用更远的位移。证据相同则保留较近的对齐方式。
            if (matchedNames.Count <= bestMatchCount) continue;
            bestMatchCount = matchedNames.Count;
            bestStart = consistent && bestMatchCount >= 2 ? start : null;
        }
        return bestStart;
    }

    private void UpdateRowIdentities(IReadOnlyList<ManualChallengeRow> rows, (string Name, double Y)[] positions, int? overlapStart)
    {
        for (var i = 1; i < positions.Length; i++)
            _rowSpacing = Math.Min(_rowSpacing, positions[i].Y - positions[i - 1].Y);

        var maxMovement = double.IsPositiveInfinity(_rowSpacing) ? RowPositionTolerance : _rowSpacing - RowPositionTolerance;
        List<(int Number, double Y, bool Matched)> current = [];
        foreach (var (row, position) in rows.Zip(positions))
        {
            var previous = overlapStart is { } start
                ? _visibleRows.ElementAtOrDefault(start + current.Count)
                : _visibleRows.Where(candidate => candidate.Y >= position.Y - RowPositionTolerance
                    && Math.Abs(candidate.Y - position.Y) < maxMovement
                    && current.All(item => item.Number != candidate.Number))
                    .OrderBy(candidate => Math.Abs(candidate.Y - position.Y)).FirstOrDefault();
            var sameRow = previous.Number != 0;
            row.Number = sameRow ? previous.Number : _options.Count + 1;
            row.HasMatched = !string.IsNullOrWhiteSpace(row.Name) || sameRow && previous.Matched;
            var name = string.IsNullOrWhiteSpace(row.Name) ? row.RawName.Trim() : row.Name;
            if (!sameRow) _options.Add(new(row.Number, name, row.IsLocked));
            else
            {
                var saved = _options[row.Number - 1];
                if (string.IsNullOrWhiteSpace(row.Name) && !string.IsNullOrWhiteSpace(saved.Name)) name = saved.Name;
                _options[row.Number - 1] = new(row.Number, name, row.IsLocked);
            }
            current.Add((row.Number, position.Y, row.HasMatched));
        }
        _visibleRows = current.ToArray();
    }

    private static ManualChallengeDecision Click(ImageMatchResult? button)
        => button is { IsMatch: true } ? new(ManualChallengeAction.Click, button) : default;

    private static (string Name, double Y)[] ReadPositions(IReadOnlyList<ManualChallengeRow> rows, int height)
        => rows.Select(row => (row.Name, (row.Button.Y + row.Button.Height / 2d) / height)).ToArray();

    private static bool SameRows((string Name, double Y)[] first, (string Name, double Y)[] second)
        => first.Length == second.Length && first.Zip(second).All(pair => Math.Abs(pair.First.Y - pair.Second.Y) <= RowPositionTolerance
            && (string.IsNullOrWhiteSpace(pair.First.Name) || string.IsNullOrWhiteSpace(pair.Second.Name)
                || pair.First.Name == pair.Second.Name));
}
