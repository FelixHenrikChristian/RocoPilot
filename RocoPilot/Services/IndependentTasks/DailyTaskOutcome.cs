namespace RocoPilot.Services.IndependentTasks;

internal enum DailyTaskOutcomeKind
{
    Succeeded,
    Attention,
    Skipped,
    Failed,
    PendingOrCancelled
}

internal static class DailyTaskOutcome
{
    public static DailyTaskOutcomeKind Classify(string? outcome) => outcome switch
    {
        null or "已取消" => DailyTaskOutcomeKind.PendingOrCancelled,
        _ when outcome.StartsWith("跳过", StringComparison.Ordinal) => DailyTaskOutcomeKind.Skipped,
        _ when outcome.StartsWith("失败", StringComparison.Ordinal) => DailyTaskOutcomeKind.Failed,
        "成功" => DailyTaskOutcomeKind.Succeeded,
        _ when outcome.StartsWith("成功：", StringComparison.Ordinal) => DailyTaskOutcomeKind.Succeeded,
        _ => DailyTaskOutcomeKind.Attention
    };

    public static string Icon(string? outcome) => Classify(outcome) switch
    {
        DailyTaskOutcomeKind.Succeeded => "✅",
        DailyTaskOutcomeKind.Attention => "\u26A0\uFE0F",
        DailyTaskOutcomeKind.Failed => "❌",
        _ => "⚪"
    };

    public static bool HasIssues(IEnumerable<(string Name, string? Outcome)> items)
        => items.Any(item => Classify(item.Outcome) is DailyTaskOutcomeKind.Attention or DailyTaskOutcomeKind.Failed);

    public static string FormatSummary(IEnumerable<(string Name, string? Outcome)> items)
        => string.Join(Environment.NewLine, items.Select(item => $"{Icon(item.Outcome)} {item.Name}：{item.Outcome ?? "未执行"}"));
}
