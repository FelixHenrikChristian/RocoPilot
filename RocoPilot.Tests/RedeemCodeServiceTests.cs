using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Contracts.Services;
using RocoPilot.Models.RedeemCodes;
using RocoPilot.Services.RedeemCodes;

namespace RocoPilot.Tests;

[TestClass]
public sealed class RedeemCodeServiceTests
{
    [TestMethod]
    public async Task RefreshNotifiesOnceAndOpeningDialogMarksActiveCodesAsRead()
    {
        var jsonV1 = """
            {
              "schemaVersion": 1,
              "source": "hykb-data-175",
              "sourceUpdatedAtUtc": "2026-12-03T13:14:17Z",
              "syncedAtUtc": "2026-12-10T15:00:00Z",
              "codes": [
                { "id": "24", "code": "魔方16岁生日快乐", "reward": "方块炫彩蛋*1", "isExpired": false },
                { "id": "23", "code": "一起玩才Morefun", "reward": "许愿星*16", "isExpired": false },
                { "id": "18", "code": "已失效码", "reward": "旧奖励", "isExpired": true }
              ]
            }
            """;

        var jsonV2 = """
            {
              "schemaVersion": 1,
              "source": "hykb-data-175",
              "sourceUpdatedAtUtc": "2026-12-11T10:00:00Z",
              "syncedAtUtc": "2026-12-11T10:15:00Z",
              "codes": [
                { "id": "25", "code": "圣诞快乐", "reward": "国王球*1", "isExpired": false },
                { "id": "24", "code": "魔方16岁生日快乐", "reward": "方块炫彩蛋*1", "isExpired": false },
                { "id": "23", "code": "一起玩才Morefun", "reward": "许愿星*16", "isExpired": false }
              ]
            }
            """;

        var currentPayload = jsonV1;
        var handler = new StubHttpHandler(() => currentPayload);
        using var httpClient = new HttpClient(handler);
        var settings = new MemorySettings();
        var notifications = new FakeNotifications();
        using var service = new RedeemCodeService(
            settings,
            notifications,
            Options.Create(new RedeemCodeSourceOptions { MetadataUrl = "https://example.test/redeem-codes.json" }),
            NullLogger<RedeemCodeService>.Instance,
            httpClient,
            () => DateTimeOffset.Parse("2026-12-10T16:00:00Z"));

        Assert.IsTrue(await service.RefreshAsync(notifyIfNew: true));
        Assert.AreEqual(2, service.ActiveCodes.Count);
        Assert.AreEqual(1, service.ExpiredCodes.Count);
        Assert.IsTrue(service.HasUnreadActiveCodes);
        Assert.AreEqual(2, service.UnreadActiveCount);
        Assert.AreEqual(1, notifications.Sent.Count);

        // 再次刷新同一批数据不重复发通知，但未点开前仍保持未读。
        Assert.IsTrue(await service.RefreshAsync(notifyIfNew: true));
        Assert.AreEqual(1, notifications.Sent.Count);
        Assert.IsTrue(service.HasUnreadActiveCodes);

        // 点开弹窗即标记已读，不管是否兑换。
        await service.MarkActiveCodesAsReadAsync();
        Assert.IsFalse(service.HasUnreadActiveCodes);
        Assert.AreEqual(0, service.UnreadActiveCount);
        Assert.AreEqual(2, service.GetPendingRedeemCodes().Count);

        // 再刷新同一批数据不再亮起未读。
        Assert.IsTrue(await service.RefreshAsync(notifyIfNew: true));
        Assert.IsFalse(service.HasUnreadActiveCodes);
        Assert.AreEqual(1, notifications.Sent.Count);

        // 出现新可用码后重新点亮未读并仅推送新码。
        currentPayload = jsonV2;
        Assert.IsTrue(await service.RefreshAsync(notifyIfNew: true));
        Assert.IsTrue(service.HasUnreadActiveCodes);
        Assert.AreEqual(1, service.UnreadActiveCount);
        Assert.AreEqual(2, notifications.Sent.Count);
        StringAssert.Contains(notifications.Sent[1].Message, "圣诞快乐");

        // 标记已兑换会同步从待兑换清单移除。
        await service.MarkCodesRedeemedAsync(["24"]);
        Assert.IsTrue(service.IsRedeemed("24"));
        Assert.AreEqual(2, service.GetPendingRedeemCodes().Count);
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
