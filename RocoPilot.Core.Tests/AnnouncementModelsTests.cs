using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Core.Announcements;

namespace RocoPilot.Core.Tests;

[TestClass]
public sealed class AnnouncementModelsTests
{
    [TestMethod]
    public void ParseDeduplicatesIdsSanitizesLinksAndOrdersPinnedFirst()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "updatedAtUtc": "2027-01-02T06:00:00Z",
              "announcements": [
                {
                  "id": " normal-1 ",
                  "title": " 常规维护通知 ",
                  "content": "日常优化说明",
                  "level": "normal",
                  "isPinned": false,
                  "publishedAtUtc": "2027-01-02T05:00:00Z",
                  "linkText": "恶意脚本应被过滤",
                  "linkUrl": "javascript:alert(1)"
                },
                {
                  "id": "normal-1",
                  "title": "重复ID应忽略",
                  "content": "忽略内容",
                  "level": "urgent"
                },
                {
                  "id": "pinned-1",
                  "title": "S6 赛季适配进度",
                  "content": "已完成 **S6 赛季** 核心适配。",
                  "level": "important",
                  "isPinned": true,
                  "publishedAtUtc": "2027-01-01T10:00:00Z",
                  "linkUrl": "https://felixhenrikchristian.github.io/RocoPilot/document/"
                },
                {
                  "id": "expired-1",
                  "title": "已过期活动说明",
                  "content": "旧内容",
                  "level": "normal",
                  "publishedAtUtc": "2026-12-01T00:00:00Z",
                  "expiresAtUtc": "2026-12-20T00:00:00Z"
                },
                {
                  "id": "future-1",
                  "title": "尚未到生效时间的定时公告",
                  "content": "未来内容",
                  "level": "urgent",
                  "startsAtUtc": "2027-01-10T00:00:00Z"
                }
              ]
            }
            """;

        var feed = AnnouncementFeedParser.Parse(json);
        var now = DateTimeOffset.Parse("2027-01-02T06:30:00Z");

        Assert.AreEqual(4, feed.Announcements.Count);

        var active = AnnouncementFeedParser.GetActiveAnnouncements(feed, now);
        var archived = AnnouncementFeedParser.GetArchivedAnnouncements(feed, now);

        Assert.AreEqual(2, active.Count);
        Assert.AreEqual("pinned-1", active[0].Id);
        Assert.AreEqual("查看详情", active[0].LinkText);
        Assert.AreEqual("https://felixhenrikchristian.github.io/RocoPilot/document/", active[0].LinkUrl);

        Assert.AreEqual("normal-1", active[1].Id);
        Assert.AreEqual("常规维护通知", active[1].Title);
        Assert.AreEqual(string.Empty, active[1].LinkUrl);
        Assert.AreEqual(string.Empty, active[1].LinkText);

        // 已过期公告进入历史归档，尚未到达 startsAtUtc 的定时公告不提前暴露在归档或当前列表中。
        Assert.AreEqual(1, archived.Count);
        Assert.AreEqual("expired-1", archived[0].Id);
    }

    [TestMethod]
    public void VersionRangeFilteringHandlesThreeAndFourPartVersionsConsistently()
    {
        var now = DateTimeOffset.Parse("2027-01-02T06:00:00Z");
        var entry = new AnnouncementEntry
        {
            Id = "bugfix-0601",
            Title = "0.6.0.1 已知问题说明",
            Content = "将在 0.6.0.2 修复。",
            Level = AnnouncementLevel.Important,
            MinVersion = "0.6.0",
            MaxVersion = "0.6.0.1"
        };

        Assert.IsFalse(entry.IsActiveAt(now, new Version(0, 5, 9, 9)));
        Assert.IsTrue(entry.IsActiveAt(now, new Version(0, 6, 0, 0)));
        Assert.IsTrue(entry.IsActiveAt(now, new Version(0, 6, 0, 1)));
        Assert.IsFalse(entry.IsActiveAt(now, new Version(0, 6, 0, 2)));
    }

    [TestMethod]
    public void AutoPopupSelectsOnlyUnreadImportantAndUrgentOrderedBySeverity()
    {
        var now = DateTimeOffset.Parse("2027-01-02T06:00:00Z");
        var feed = new AnnouncementFeed
        {
            Announcements =
            [
                new AnnouncementEntry
                {
                    Id = "n1",
                    Title = "普通公告",
                    Content = "普通说明",
                    Level = AnnouncementLevel.Normal
                },
                new AnnouncementEntry
                {
                    Id = "i1",
                    Title = "重要公告",
                    Content = "重要说明",
                    Level = AnnouncementLevel.Important,
                    PublishedAtUtc = DateTimeOffset.Parse("2027-01-02T05:00:00Z")
                },
                new AnnouncementEntry
                {
                    Id = "u1",
                    Title = "紧急公告",
                    Content = "紧急说明",
                    Level = AnnouncementLevel.Urgent,
                    PublishedAtUtc = DateTimeOffset.Parse("2027-01-02T04:00:00Z")
                }
            ]
        };

        var state = new AnnouncementLocalState();
        var pending = AnnouncementFeedParser.GetPendingAutoPopupAnnouncements(feed, state, now);

        Assert.AreEqual(2, pending.Count);
        Assert.AreEqual("u1", pending[0].Id);
        Assert.AreEqual("i1", pending[1].Id);

        // 标记自动弹窗已读后不再重复自动弹出，但未读的普通公告仍保留在未读列表中。
        state.ReadAnnouncementIds.Add("u1");
        state.ReadAnnouncementIds.Add("i1");
        state.AutoShownAnnouncementIds.Add("u1");
        state.AutoShownAnnouncementIds.Add("i1");

        Assert.AreEqual(0, AnnouncementFeedParser.GetPendingAutoPopupAnnouncements(feed, state, now).Count);
        var remainingUnread = AnnouncementFeedParser.GetUnreadActiveAnnouncements(feed, state, now);
        Assert.AreEqual(1, remainingUnread.Count);
        Assert.AreEqual("n1", remainingUnread[0].Id);
    }

    [TestMethod]
    public void GetPreviewTextStripsMarkdownFormattingAndTruncatesCleanly()
    {
        var entry = new AnnouncementEntry
        {
            Id = "p1",
            Title = "标题",
            Content = "## 适配说明\n\n已完成 **S6 赛季** 适配，详见 [官网文档](https://felixhenrikchristian.github.io/RocoPilot/) 与 `Interception` 配置。"
        };

        var preview = entry.GetPreviewText(80);
        StringAssert.Contains(preview, "适配说明");
        StringAssert.Contains(preview, "已完成 S6 赛季 适配");
        StringAssert.Contains(preview, "官网文档");
        Assert.IsFalse(preview.Contains("**", StringComparison.Ordinal));
        Assert.IsFalse(preview.Contains("https://", StringComparison.Ordinal));
    }
}
