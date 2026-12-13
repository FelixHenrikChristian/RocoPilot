using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Core.RedeemCodes;
using RocoPilot.Models.RedeemCodes;

namespace RocoPilot.Services.RedeemCodes;

public sealed class RedeemCodeService : IRedeemCodeService, IDisposable
{
    private static readonly TimeSpan BackgroundRefreshInterval = TimeSpan.FromHours(24);

    private readonly ILocalSettingsService _localSettings;
    private readonly IAppNotificationService _notifications;
    private readonly RedeemCodeSourceOptions _sourceOptions;
    private readonly ILogger<RedeemCodeService> _logger;
    private readonly HttpClient _httpClient;
    private readonly Func<DateTimeOffset> _nowProvider;
    private readonly SemaphoreSlim _stateLock = new(1, 1);
    private readonly object _snapshotLock = new();

    private RedeemCodeLocalState _state = new();
    private IReadOnlyList<RedeemCodeEntry> _activeCodes = [];
    private IReadOnlyList<RedeemCodeEntry> _expiredCodes = [];
    private int _unreadActiveCount;
    private bool _isRefreshing;
    private DateTimeOffset? _lastSyncedAtUtc;
    private DateTimeOffset? _sourceUpdatedAtUtc;
    private string? _lastError;
    private bool _initialized;
    private CancellationTokenSource? _backgroundCts;
    private Task? _backgroundLoop;

    public event EventHandler? StateChanged;

    public IReadOnlyList<RedeemCodeEntry> ActiveCodes
    {
        get { lock (_snapshotLock) return _activeCodes; }
    }

    public IReadOnlyList<RedeemCodeEntry> ExpiredCodes
    {
        get { lock (_snapshotLock) return _expiredCodes; }
    }

    public bool HasUnreadActiveCodes => UnreadActiveCount > 0;

    public int UnreadActiveCount
    {
        get { lock (_snapshotLock) return _unreadActiveCount; }
    }

    public bool IsRefreshing
    {
        get { lock (_snapshotLock) return _isRefreshing; }
    }

    public DateTimeOffset? LastSyncedAtUtc
    {
        get { lock (_snapshotLock) return _lastSyncedAtUtc; }
    }

    public DateTimeOffset? SourceUpdatedAtUtc
    {
        get { lock (_snapshotLock) return _sourceUpdatedAtUtc; }
    }

    public string? LastError
    {
        get { lock (_snapshotLock) return _lastError; }
    }

    public RedeemCodeService(
        ILocalSettingsService localSettings,
        IAppNotificationService notifications,
        IOptions<RedeemCodeSourceOptions> sourceOptions,
        ILogger<RedeemCodeService> logger,
        HttpClient? httpClient = null,
        Func<DateTimeOffset>? nowProvider = null)
    {
        _localSettings = localSettings;
        _notifications = notifications;
        _sourceOptions = sourceOptions.Value;
        _logger = logger;
        _httpClient = httpClient ?? CreateHttpClient();
        _nowProvider = nowProvider ?? (() => DateTimeOffset.UtcNow);
    }

    public bool IsRedeemed(string codeId)
    {
        if (string.IsNullOrWhiteSpace(codeId))
        {
            return false;
        }

        lock (_snapshotLock)
        {
            return _state.RedeemedCodeIds.Contains(codeId.Trim());
        }
    }

    public IReadOnlyCollection<string> GetUnreadActiveCodeIds()
    {
        lock (_snapshotLock)
        {
            return RedeemCodeFeedParser.GetUnreadActiveCodes(_state.CachedFeed, _state, _nowProvider())
                .Select(item => item.Id)
                .ToArray();
        }
    }

    public IReadOnlyList<RedeemCodeEntry> GetPendingRedeemCodes()
    {
        lock (_snapshotLock)
        {
            return RedeemCodeFeedParser.GetPendingRedeemCodes(_state.CachedFeed, _state, _nowProvider());
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var shouldStartLoop = false;
        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            if (!_initialized)
            {
                await LoadStateCoreAsync();
                RebuildSnapshot();
                _initialized = true;
                shouldStartLoop = true;
            }
        }
        finally
        {
            _stateLock.Release();
        }

        if (shouldStartLoop)
        {
            NotifyStateChanged();
            StartBackgroundRefreshLoop();
            await RefreshAsync(notifyIfNew: true, cancellationToken);
        }
    }

    public async Task<bool> RefreshAsync(bool notifyIfNew = true, CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        var metadataUrl = _sourceOptions.MetadataUrl?.Trim();
        if (string.IsNullOrWhiteSpace(metadataUrl))
        {
            SetLastError("未配置兑换码数据源地址。");
            return false;
        }

        SetRefreshing(true);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, metadataUrl);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var statusError = $"拉取兑换码失败（HTTP {(int)response.StatusCode}）。";
                _logger.LogWarning("拉取兑换码失败：{StatusCode}，地址 {Url}", response.StatusCode, metadataUrl);
                SetLastError(statusError);
                return false;
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var feed = RedeemCodeFeedParser.Parse(json);

            IReadOnlyList<RedeemCodeEntry> newCodesToNotify = [];
            await _stateLock.WaitAsync(cancellationToken);
            try
            {
                _state.CachedFeed = feed;
                var now = _nowProvider();
                if (notifyIfNew)
                {
                    newCodesToNotify = RedeemCodeFeedParser.GetUnnotifiedActiveCodes(feed, _state, now);
                    if (newCodesToNotify.Count > 0)
                    {
                        foreach (var code in newCodesToNotify)
                        {
                            _state.NotifiedCodeIds.Add(code.Id);
                        }
                    }
                }

                await SaveStateCoreAsync();
                lock (_snapshotLock)
                {
                    _lastError = null;
                }
                RebuildSnapshot();
            }
            finally
            {
                _stateLock.Release();
            }

            NotifyStateChanged();

            if (newCodesToNotify.Count > 0)
            {
                await SendNewCodesNotificationAsync(newCodesToNotify);
            }

            _logger.LogInformation("兑换码已更新：可用 {Active} 条，历史失效 {Expired} 条，未读 {Unread} 条",
                ActiveCodes.Count, ExpiredCodes.Count, UnreadActiveCount);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "拉取兑换码失败");
            SetLastError("拉取兑换码失败，请检查网络连接后重试。");
            return false;
        }
        finally
        {
            SetRefreshing(false);
        }
    }

    public async Task MarkActiveCodesAsReadAsync(CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        var changed = false;
        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            var active = RedeemCodeFeedParser.GetActiveCodes(_state.CachedFeed, _nowProvider());
            foreach (var item in active)
            {
                if (_state.ReadCodeIds.Add(item.Id))
                {
                    changed = true;
                }

                _state.NotifiedCodeIds.Add(item.Id);
            }

            if (changed)
            {
                await SaveStateCoreAsync();
                RebuildSnapshot();
            }
        }
        finally
        {
            _stateLock.Release();
        }

        if (changed)
        {
            NotifyStateChanged();
        }
    }

    public async Task MarkCodesRedeemedAsync(IEnumerable<string> codeIds, CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        var changed = false;
        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            foreach (var rawId in codeIds)
            {
                var id = rawId?.Trim();
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (_state.RedeemedCodeIds.Add(id))
                {
                    changed = true;
                }

                _state.ReadCodeIds.Add(id);
                _state.NotifiedCodeIds.Add(id);
            }

            if (changed)
            {
                await SaveStateCoreAsync();
                RebuildSnapshot();
            }
        }
        finally
        {
            _stateLock.Release();
        }

        if (changed)
        {
            NotifyStateChanged();
        }
    }

    public async Task ToggleCodeRedeemedAsync(string codeId, CancellationToken cancellationToken = default)
    {
        var id = codeId?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        await EnsureLoadedAsync(cancellationToken);

        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            if (!_state.RedeemedCodeIds.Remove(id))
            {
                _state.RedeemedCodeIds.Add(id);
            }

            await SaveStateCoreAsync();
            RebuildSnapshot();
        }
        finally
        {
            _stateLock.Release();
        }

        NotifyStateChanged();
    }

    public void Dispose()
    {
        try
        {
            _backgroundCts?.Cancel();
            _backgroundCts?.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        _stateLock.Dispose();
    }

    private async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            if (!_initialized)
            {
                await LoadStateCoreAsync();
                RebuildSnapshot();
                _initialized = true;
            }
        }
        finally
        {
            _stateLock.Release();
        }
    }

    private async Task LoadStateCoreAsync()
    {
        try
        {
            var stored = await _localSettings.ReadSettingAsync<RedeemCodeLocalState>(SettingsKeys.RedeemCodeState);
            _state = stored ?? new RedeemCodeLocalState();
            _state.Normalize();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取本地兑换码状态失败，已使用空状态");
            _state = new RedeemCodeLocalState();
        }
    }

    private async Task SaveStateCoreAsync()
    {
        try
        {
            await _localSettings.SaveSettingAsync(SettingsKeys.RedeemCodeState, _state);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "保存本地兑换码状态失败");
        }
    }

    private void RebuildSnapshot()
    {
        var now = _nowProvider();
        var active = RedeemCodeFeedParser.GetActiveCodes(_state.CachedFeed, now);
        var expired = RedeemCodeFeedParser.GetExpiredCodes(_state.CachedFeed, now);
        var unread = RedeemCodeFeedParser.GetUnreadActiveCodes(_state.CachedFeed, _state, now).Count;

        lock (_snapshotLock)
        {
            _activeCodes = active;
            _expiredCodes = expired;
            _unreadActiveCount = unread;
            _lastSyncedAtUtc = _state.CachedFeed?.SyncedAtUtc;
            _sourceUpdatedAtUtc = _state.CachedFeed?.SourceUpdatedAtUtc;
        }
    }

    private void SetRefreshing(bool refreshing)
    {
        lock (_snapshotLock)
        {
            _isRefreshing = refreshing;
        }

        NotifyStateChanged();
    }

    private void SetLastError(string error)
    {
        lock (_snapshotLock)
        {
            _lastError = error;
        }

        NotifyStateChanged();
    }

    private void StartBackgroundRefreshLoop()
    {
        if (_backgroundLoop is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _backgroundCts = cts;
        _backgroundLoop = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(BackgroundRefreshInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    try
                    {
                        await RefreshAsync(notifyIfNew: true, cts.Token);
                    }
                    catch (OperationCanceledException) when (cts.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "后台定时检查兑换码失败");
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task SendNewCodesNotificationAsync(IReadOnlyList<RedeemCodeEntry> newCodes)
    {
        if (!_notifications.IsEnabled || newCodes.Count == 0)
        {
            return;
        }

        var title = newCodes.Count == 1
            ? "发现新兑换码"
            : $"发现 {newCodes.Count} 个新兑换码";

        var first = newCodes[0];
        var detail = string.IsNullOrWhiteSpace(first.Reward)
            ? first.Code
            : $"{first.Code}（{first.Reward}）";
        var message = newCodes.Count == 1
            ? $"{detail}，可在启动页右上角礼包入口一键兑换。"
            : $"{detail} 等 {newCodes.Count} 条可用兑换码，可在启动页右上角礼包入口一键兑换。";

        try
        {
            await _notifications.ShowAsync(title, message, imagePath: null, openGame: false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "发送新兑换码通知失败");
        }
    }

    private void NotifyStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RocoPilot");
        return client;
    }
}
