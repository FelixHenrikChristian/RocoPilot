using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Contracts.Services;
using RocoPilot.Core.Announcements;
using RocoPilot.Models.Announcements;
using RocoPilot.Services.Announcements;

namespace RocoPilot.Tests;

[TestClass]
public sealed class AnnouncementServiceTests
{
    [TestMethod]
    public async Task InitializeQueuesAutoPopupForImportantWithoutDuplicateSystemToastAndTracksReadState()
    {
        var jsonV1 = """
            {
              "schemaVersion": 1,
              "updatedAtUtc": "2027-01-02T06:00:00Z",
              "announcements": [
                {
                  "id": "imp-1",
                  "title": "S6 赛季已知问题",
                  "content": "请保持 **16:9** 分辨率运行。",
                  "level": "important",
                  "isPinned": true,
                  "publishedAtUtc": "2027-01-02T05:30:00Z",
                  "maxVersion": "0.6.0.1"
                },
                {
                  "id": "norm-1",
                  "title": "常规优化预告",
                  "content": "下周更新图鉴缓存。",
                  "level": "normal",
                  "publishedAtUtc": "2027-01-02T05:00:00Z"
                },
                {
                  "id": "old-ver-only",
                  "title": "仅面向 0.5 旧版公告",
                  "content": "旧版提示",
                  "level": "urgent",
                  "maxVersion": "0.5.9.9"
                }
              ]
            }
            """;

        var jsonV2 = """
            {
              "schemaVersion": 1,
              "updatedAtUtc": "2027-01-02T12:00:00Z",
              "announcements": [
                {
                  "id": "urg-2",
                  "title": "游戏热更维护提示",
                  "content": "游戏更新后请重启一次客户端。",
                  "level": "urgent",
                  "publishedAtUtc": "2027-01-02T12:00:00Z"
                },
                {
                  "id": "imp-1",
                  "title": "S6 赛季已知问题",
                  "content": "请保持 **16:9** 分辨率运行。",
                  "level": "important",
                  "isPinned": true,
                  "publishedAtUtc": "2027-01-02T05:30:00Z",
                  "maxVersion": "0.6.0.1"
                },
                {
                  "id": "norm-1",
                  "title": "常规优化预告",
                  "content": "下周更新图鉴缓存。",
                  "level": "normal",
                  "publishedAtUtc": "2027-01-02T05:00:00Z"
                }
              ]
            }
            """;

        var currentPayload = jsonV1;
        var handler = new StubHttpHandler(() => currentPayload);
        using var httpClient = new HttpClient(handler);
        var settings = new MemorySettings();
        var notifications = new FakeNotifications();
        using var service = new AnnouncementService(
            settings,
            notifications,
            Options.Create(new AnnouncementSourceOptions { MetadataUrl = "https://example.test/announcements.json" }),
            NullLogger<AnnouncementService>.Instance,
            httpClient,
            () => DateTimeOffset.Parse("2027-01-02T06:30:00Z"),
            new Version(0, 6, 0, 1));

        await service.InitializeAsync();

        // old-ver-only 因 maxVersion=0.5.9.9 被过滤，仅 imp-1 与 norm-1 生效。
        Assert.AreEqual(2, service.ActiveAnnouncements.Count);
        Assert.AreEqual(2, service.UnreadActiveCount);
        Assert.AreEqual(AnnouncementLevel.Important, service.HighestUnreadLevel);

        // 启动拉取时：重要公告交给自动弹窗，系统通知仅推送普通新公告。
        var autoPopup = service.GetPendingAutoPopupAnnouncements();
        Assert.AreEqual(1, autoPopup.Count);
        Assert.AreEqual("imp-1", autoPopup[0].Id);
        Assert.AreEqual(1, notifications.Sent.Count);
        StringAssert.Contains(notifications.Sent[0].Title, "常规优化预告");

        // 启动自动弹窗展示并确认后，imp-1 记为已读，但普通公告 norm-1 仍保持未读。
        await service.MarkAnnouncementsAsReadAsync((string[])["imp-1"]);
        Assert.AreEqual(0, service.GetPendingAutoPopupAnnouncements().Count);
        Assert.AreEqual(1, service.UnreadActiveCount);
        Assert.AreEqual(AnnouncementLevel.Normal, service.HighestUnreadLevel);

        // 用户点开左上角公告按钮查看全部，未读清零。
        await service.MarkActiveAnnouncementsAsReadAsync();
        Assert.IsFalse(service.HasUnreadActiveAnnouncements);
        Assert.AreEqual(0, service.UnreadActiveCount);

        // 后台轮询拉到新的紧急公告 urg-2：亮起紧急未读、入队自动弹窗并推送系统通知。
        currentPayload = jsonV2;
        Assert.IsTrue(await service.RefreshAsync(notifyIfNew: true));
        Assert.IsTrue(service.HasUnreadActiveAnnouncements);
        Assert.AreEqual(1, service.UnreadActiveCount);
        Assert.AreEqual(AnnouncementLevel.Urgent, service.HighestUnreadLevel);
        Assert.AreEqual(1, service.GetPendingAutoPopupAnnouncements().Count);
        Assert.AreEqual("urg-2", service.GetPendingAutoPopupAnnouncements()[0].Id);
        Assert.AreEqual(2, notifications.Sent.Count);
        StringAssert.Contains(notifications.Sent[1].Title, "紧急公告");
    }

    private sealed class StubHttpHandler(Func<string> payloadProvider) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payloadProvider(), Encoding.UTF8, "application/json")
            });
    }

    private sealed class MemorySettings : ILocalSettingsService
    {
        private readonly Dictionary<string, object?> _store = [];
        public Task<T?> ReadSettingAsync<T>(string key)
            => Task.FromResult(_store.TryGetValue(key, out var value) ? (T?)value : default);
        public Task SaveSettingAsync<T>(string key, T value)
        {
            _store[key] = value;
            return Task.CompletedTask;
        }
        public Task ResetAllAsync() { _store.Clear(); return Task.CompletedTask; }
    }

    private sealed class FakeNotifications : IAppNotificationService
    {
        public List<(string Title, string Message)> Sent { get; } = [];
        public bool IsEnabled => true;
        public bool IsSoundEnabled => true;
        public string? LastError => null;
        public Task InitializeAsync() => Task.CompletedTask;
        public void Unregister() { }
        public Task SetEnabledAsync(bool enabled) => Task.CompletedTask;
        public Task SetSoundEnabledAsync(bool enabled) => Task.CompletedTask;
        public Task<bool> ShowAsync(string title, string message, string? imagePath = null, bool openGame = false)
        {
            Sent.Add((title, message));
            return Task.FromResult(true);
        }
    }
}
