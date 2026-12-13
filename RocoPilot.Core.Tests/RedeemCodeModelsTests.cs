using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Core.RedeemCodes;

namespace RocoPilot.Core.Tests;

[TestClass]
public sealed class RedeemCodeModelsTests
{
    [TestMethod]
    public void ParseDeduplicatesIdsTrimsFieldsAndEvaluatesExpiry()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "source": "hykb-data-175",
              "sourceUpdatedAtUtc": "2026-12-03T13:14:17Z",
              "syncedAtUtc": "2026-12-10T15:00:00Z",
              "codes": [
                {
                  "id": "24",
                  "code": " 魔方16岁生日快乐 ",
                  "reward": " 方块炫彩蛋*1 ",
                  "note": "",
                  "isExpired": false,
                  "createdDate": "12-03"
                },
                {
                  "id": "24",
                  "code": "重复ID应忽略",
                  "reward": "无",
                  "isExpired": false
                },
                {
                  "id": "25",
                  "code": "即将过期码",
                  "reward": "洛克贝*100",
                  "isExpired": false,
                  "expiresAtUtc": "2026-12-10T14:00:00Z"
                },
                {
                  "id": "18",
                  "code": "不要小瞧我们学校的羁绊啊",
                  "reward": "适格钥匙×3",
                  "isExpired": true,
                  "createdDate": "10-31"
                }
              ]
            }
            """;

        var feed = RedeemCodeFeedParser.Parse(json);
        var now = DateTimeOffset.Parse("2026-12-10T15:00:00Z");

        Assert.AreEqual(3, feed.Codes.Count);
        Assert.AreEqual("魔方16岁生日快乐", feed.Codes[0].Code);
        Assert.AreEqual("方块炫彩蛋*1", feed.Codes[0].Reward);

        var active = RedeemCodeFeedParser.GetActiveCodes(feed, now);
        var expired = RedeemCodeFeedParser.GetExpiredCodes(feed, now);

        Assert.AreEqual(1, active.Count);
        Assert.AreEqual("24", active[0].Id);
        Assert.AreEqual(2, expired.Count);
    }

    [TestMethod]
    public void ReadStateClearsUnreadPromptEvenWithoutRedeemingUntilNewActiveCodeArrives()
    {
        var now = DateTimeOffset.Parse("2026-12-10T15:00:00Z");
        var feed = new RedeemCodeFeed
        {
            Codes =
            [
                new RedeemCodeEntry { Id = "24", Code = "魔方16岁生日快乐", IsExpired = false },
                new RedeemCodeEntry { Id = "23", Code = "一起玩才Morefun", IsExpired = false },
                new RedeemCodeEntry { Id = "18", Code = "已失效码", IsExpired = true }
            ]
        };

        var state = new RedeemCodeLocalState();
        Assert.AreEqual(2, RedeemCodeFeedParser.GetUnreadActiveCodes(feed, state, now).Count);

        // 点开弹窗后记录已读（未兑换），未读清零但待兑换仍为 2。
        state.ReadCodeIds.Add("24");
        state.ReadCodeIds.Add("23");
        Assert.AreEqual(0, RedeemCodeFeedParser.GetUnreadActiveCodes(feed, state, now).Count);
        Assert.AreEqual(2, RedeemCodeFeedParser.GetPendingRedeemCodes(feed, state, now).Count);

        // 远端新增一条已失效码不触发未读；新增一条可用码才重新触发未读。
        feed.Codes.Add(new RedeemCodeEntry { Id = "99", Code = "历史补录失效码", IsExpired = true });
        Assert.AreEqual(0, RedeemCodeFeedParser.GetUnreadActiveCodes(feed, state, now).Count);

        feed.Codes.Insert(0, new RedeemCodeEntry { Id = "25", Code = "新赛季口令", IsExpired = false });
        var unread = RedeemCodeFeedParser.GetUnreadActiveCodes(feed, state, now);
        Assert.AreEqual(1, unread.Count);
        Assert.AreEqual("25", unread[0].Id);
    }

    [TestMethod]
    [DataRow("兑换成功!", RedeemCodeToastOutcome.Succeeded)]
    [DataRow(" 兑 换 成 功 ！ ", RedeemCodeToastOutcome.Succeeded)]
    [DataRow("达到限量", RedeemCodeToastOutcome.AlreadyRedeemed)]
    [DataRow("该兑换码已领取", RedeemCodeToastOutcome.AlreadyRedeemed)]
    [DataRow("您已兑换过同类型礼包", RedeemCodeToastOutcome.AlreadyRedeemed)]
    [DataRow("兑换码已过期", RedeemCodeToastOutcome.InvalidOrExpired)]
    [DataRow("兑换码不存在", RedeemCodeToastOutcome.InvalidOrExpired)]
    [DataRow("非常询歉您输入的口今码不在总换时间！", RedeemCodeToastOutcome.InvalidOrExpired)]
    [DataRow("操作过于频繁，请稍后再试", RedeemCodeToastOutcome.RateLimited)]
    [DataRow("", RedeemCodeToastOutcome.None)]
    [DataRow("   ", RedeemCodeToastOutcome.None)]
    [DataRow("服务器维护中", RedeemCodeToastOutcome.UnknownFailure)]
    public void ToastClassifierRecognizesCommonFeedbackMessages(string text, RedeemCodeToastOutcome expected)
    {
        Assert.AreEqual(expected, RedeemCodeToastClassifier.Classify(text));
    }
}
