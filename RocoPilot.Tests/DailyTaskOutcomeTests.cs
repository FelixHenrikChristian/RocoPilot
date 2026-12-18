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
    public void FormatsSummaryLines()
    {
        (string Name, string? Outcome)[] clean =
        [
            ("邮件领取", "成功：已领取邮件附件"),
            ("体力合成", "跳过：体力不足"),
            ("自动出售", null)
        ];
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

    [TestMethod]
    [DataRow(false, 30, 61, "成功：消耗 120 体力，合成 61 个赛季球（制造 30 次）")]
    [DataRow(false, 28, 28, "成功：消耗 112 体力，合成 28 个赛季球")]
    [DataRow(false, 30, null, "成功：消耗 120 体力，制造 30 次赛季球")]
    [DataRow(false, null, 12, "成功：合成 12 个赛季球")]
    [DataRow(false, null, null, "成功：已制造赛季球")]
    [DataRow(true, 1, 1, "成功：消耗 40 体力，合成 1 个凝练印记")]
    [DataRow(true, 3, null, "成功：消耗 120 体力，制造 3 次凝练印记")]
    [DataRow(true, null, null, "成功：已制造凝练印记")]
    public void StaminaCraftingFormatOutcomeIncludesStaminaAndCounts(bool isCondensedMark, int? craftCount, int? obtainedCount, string expected)
    {
        var formatted = StaminaCraftingRunner.FormatCraftOutcome(isCondensedMark, craftCount, obtainedCount);
        Assert.AreEqual(expected, formatted);
        Assert.AreEqual(DailyTaskOutcomeKind.Succeeded, DailyTaskOutcome.Classify(formatted));
    }

    [TestMethod]
    [DataRow("制造次数：30", 30)]
    [DataRow("制造次数: 1", 1)]
    [DataRow("次数：28", 28)]
    [DataRow("113/4", null)]
    [DataRow("60/600", null)]
    [DataRow("", null)]
    public void StaminaCraftingParsesCraftCountText(string text, int? expected)
    {
        Assert.AreEqual(expected, StaminaCraftingRunner.TryParseCraftCount(text));
    }

    [TestMethod]
    [DataRow("x61", 61)]
    [DataRow("X1", 1)]
    [DataRow("× 30", 30)]
    [DataRow("28", 28)]
    [DataRow("获得物品", null)]
    public void StaminaCraftingParsesObtainedCountText(string text, int? expected)
    {
        Assert.AreEqual(expected, StaminaCraftingRunner.TryParseObtainedCount(text));
    }
}
