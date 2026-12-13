using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Services.IndependentTasks;

namespace RocoPilot.Tests;

[TestClass]
public sealed class DailyTaskOutcomeTests
{
    [TestMethod]
    [DataRow("成功", nameof(DailyTaskOutcomeKind.Succeeded), "✅")]
    [DataRow("成功：已领取邮件附件", nameof(DailyTaskOutcomeKind.Succeeded), "✅")]
    [DataRow("成功：种了 15/15", nameof(DailyTaskOutcomeKind.Succeeded), "✅")]
    [DataRow("注意：种了 12/15，3 块已有作物", nameof(DailyTaskOutcomeKind.Attention), "\u26A0\uFE0F")]
    [DataRow("注意：通行证任务领取了 3/4", nameof(DailyTaskOutcomeKind.Attention), "\u26A0\uFE0F")]
    [DataRow("种了 12/15", nameof(DailyTaskOutcomeKind.Attention), "\u26A0\uFE0F")]
    [DataRow("跳过：体力不足", nameof(DailyTaskOutcomeKind.Skipped), "⚪")]
    [DataRow("失败：扫描结果过期", nameof(DailyTaskOutcomeKind.Failed), "❌")]
    [DataRow("已取消", nameof(DailyTaskOutcomeKind.PendingOrCancelled), "⚪")]
    [DataRow(null, nameof(DailyTaskOutcomeKind.PendingOrCancelled), "⚪")]
    public void ClassifiesOutcomeAndAssignsIcon(string? outcome, string expectedKind, string expectedIcon)
    {
        Assert.AreEqual(expectedKind, DailyTaskOutcome.Classify(outcome).ToString());
        Assert.AreEqual(expectedIcon, DailyTaskOutcome.Icon(outcome));
    }

    [TestMethod]
    public void DetectsIssuesAndFormatsSummaryLines()
    {
        (string Name, string? Outcome)[] clean =
        [
            ("邮件领取", "成功：已领取邮件附件"),
            ("体力合成", "跳过：体力不足"),
            ("自动出售", null)
        ];
        Assert.IsFalse(DailyTaskOutcome.HasIssues(clean));
        Assert.AreEqual(
            string.Join(Environment.NewLine,
                "✅ 邮件领取：成功：已领取邮件附件",
                "⚪ 体力合成：跳过：体力不足",
                "⚪ 自动出售：未执行"),
            DailyTaskOutcome.FormatSummary(clean));

        (string Name, string? Outcome)[] withAttention =
        [
            ("邮件领取", "成功：已领取邮件附件"),
            ("自动种菜", "注意：种了 12/15，3 块已有作物")
        ];
        Assert.IsTrue(DailyTaskOutcome.HasIssues(withAttention));
        Assert.AreEqual(
            string.Join(Environment.NewLine,
                "✅ 邮件领取：成功：已领取邮件附件",
                "\u26A0\uFE0F 自动种菜：注意：种了 12/15，3 块已有作物"),
            DailyTaskOutcome.FormatSummary(withAttention));
    }

    [TestMethod]
    [DataRow(15, 0, "成功：种了 15/15")]
    [DataRow(12, 0, "注意：种了 12/15，3 块已有作物")]
    [DataRow(0, 0, "注意：种了 0/15，15 块已有作物")]
    [DataRow(14, 1, "注意：种了 14/15，1 块未确认种上")]
    [DataRow(12, 1, "注意：种了 12/15，2 块已有作物，1 块未确认种上")]
    [DataRow(0, 15, "注意：种了 0/15，15 块未确认种上")]
    public void GardeningFormatOutcomeRequiresAllFifteenPlotsForSuccess(int totalSown, int unconfirmed, string expected)
    {
        Assert.AreEqual(expected, GardeningRunner.FormatOutcome(totalSown, unconfirmed));
    }

    [TestMethod]
    [DataRow(4, "成功：通行证任务领取了 4/4")]
    [DataRow(3, "注意：通行证任务领取了 3/4")]
    [DataRow(0, "注意：通行证任务领取了 0/4")]
    public void BattlePassFormatOutcomeRequiresAllFourTasksForSuccess(int totalClaimed, string expected)
    {
        Assert.AreEqual(expected, BattlePassRunner.FormatOutcome(totalClaimed));
    }
}
