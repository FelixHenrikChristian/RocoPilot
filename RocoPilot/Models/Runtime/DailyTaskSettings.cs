namespace RocoPilot.Models.Runtime;

public enum DailyTaskKind
{
    StaminaCrafting = 0,
    Mail = 1,
    LegendaryChallenge = 2,
    FlowerSeedChallenge = 3,
    Gardening = 4,
    BattlePassRewards = 5,
    // 6 曾用于已移除的“自动灵感”，保留后续编号以避免旧配置中自动出售与晚风小憩错位。
    Sell = 7,
    EveningRest = 8,
    FlowerSeedCheck = 9
}

public sealed record DailyTaskEntry(DailyTaskKind Kind, bool IsEnabled = false);

/// <summary>每日清单及其专用挑战参数。</summary>
public sealed class DailyTaskSettings
{
    private static readonly DailyTaskKind[] DefaultOrder =
    [
        DailyTaskKind.Mail, DailyTaskKind.FlowerSeedCheck, DailyTaskKind.FlowerSeedChallenge,
        DailyTaskKind.LegendaryChallenge,
        DailyTaskKind.StaminaCrafting, DailyTaskKind.Gardening,
        DailyTaskKind.Sell, DailyTaskKind.EveningRest, DailyTaskKind.BattlePassRewards
    ];

    public IndependentTaskSettings? Challenges { get; set; }

    public List<DailyTaskEntry> Tasks { get; set; } = [];

    public DailyTaskSettings Normalize()
    {
        var tasks = (Tasks ?? []).Where(task => task is not null && Enum.IsDefined(task.Kind))
            .DistinctBy(task => task.Kind).ToList();
        // 旧清单可能已调整过挑战的位置，首次补入检查时紧挨挑战，之后保留用户的拖动顺序。
        var challengeIndex = tasks.FindIndex(task => task.Kind == DailyTaskKind.FlowerSeedChallenge);
        if (challengeIndex >= 0 && !tasks.Any(task => task.Kind == DailyTaskKind.FlowerSeedCheck))
            tasks.Insert(challengeIndex, new(DailyTaskKind.FlowerSeedCheck));

        foreach (var kind in DefaultOrder)
        {
            if (!tasks.Any(task => task.Kind == kind)) tasks.Add(new(kind));
        }

        return new() { Tasks = tasks, Challenges = Challenges };
    }
}
