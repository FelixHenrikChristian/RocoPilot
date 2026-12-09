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
    EveningRest = 8
}

public sealed record DailyTaskEntry(DailyTaskKind Kind, bool IsEnabled = false);

/// <summary>每日清单及其专用挑战参数。</summary>
public sealed class DailyTaskSettings
{
    private static readonly DailyTaskKind[] DefaultOrder =
    [
        DailyTaskKind.Mail, DailyTaskKind.FlowerSeedChallenge, DailyTaskKind.LegendaryChallenge,
        DailyTaskKind.StaminaCrafting, DailyTaskKind.Gardening,
        DailyTaskKind.Sell, DailyTaskKind.EveningRest, DailyTaskKind.BattlePassRewards
    ];

    public IndependentTaskSettings? Challenges { get; set; }

    public List<DailyTaskEntry> Tasks { get; set; } = [];

    public DailyTaskSettings Normalize()
    {
        var tasks = (Tasks ?? []).Where(task => task is not null && Enum.IsDefined(task.Kind))
            .DistinctBy(task => task.Kind).ToList();
        foreach (var kind in DefaultOrder)
        {
            if (!tasks.Any(task => task.Kind == kind)) tasks.Add(new(kind));
        }

        return new() { Tasks = tasks, Challenges = Challenges };
    }
}
