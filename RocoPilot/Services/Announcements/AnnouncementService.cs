using System.Reflection;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Core.Announcements;
using RocoPilot.Helpers;
using RocoPilot.Models.Announcements;

using Windows.ApplicationModel;

namespace RocoPilot.Services.Announcements;

public sealed class AnnouncementService : IAnnouncementService, IDisposable
{
    private static readonly TimeSpan BackgroundRefreshInterval = TimeSpan.FromHours(6);

    private readonly ILocalSettingsService _localSettings;
    private readonly IAppNotificationService _notifications;
    private readonly AnnouncementSourceOptions _sourceOptions;
    private readonly ILogger<AnnouncementService> _logger;
    private readonly HttpClient _httpClient;
    private readonly Func<DateTimeOffset> _nowProvider;
    private readonly Version _currentAppVersion;
    private readonly SemaphoreSlim _stateLock = new(1, 1);
    private readonly object _snapshotLock = new();

    private AnnouncementLocalState _state = new();
    private IReadOnlyList<AnnouncementEntry> _activeAnnouncements = [];
    private IReadOnlyList<AnnouncementEntry> _archivedAnnouncements = [];
    private int _unreadActiveCount;
    private AnnouncementLevel _highestUnreadLevel = AnnouncementLevel.Normal;
    private bool _isRefreshing;
    private DateTimeOffset? _lastSyncedAtUtc;
    private DateTimeOffset? _sourceUpdatedAtUtc;
    private string? _lastError;
    private bool _initialized;
    private CancellationTokenSource? _backgroundCts;
    private Task? _backgroundLoop;

    public event EventHandler? StateChanged;

    public IReadOnlyList<AnnouncementEntry> ActiveAnnouncements
    {
        get { lock (_snapshotLock) return _activeAnnouncements; }
    }

    public IReadOnlyList<AnnouncementEntry> ArchivedAnnouncements
    {
        get { lock (_snapshotLock) return _archivedAnnouncements; }
    }

    public bool HasUnreadActiveAnnouncements => UnreadActiveCount > 0;

    public int UnreadActiveCount
    {
        get { lock (_snapshotLock) return _unreadActiveCount; }
    }

    public AnnouncementLevel HighestUnreadLevel
    {
        get { lock (_snapshotLock) return _highestUnreadLevel; }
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

    public AnnouncementService(
        ILocalSettingsService localSettings,
        IAppNotificationService notifications,
        IOptions<AnnouncementSourceOptions> sourceOptions,
        ILogger<AnnouncementService> logger,
        HttpClient? httpClient = null,
        Func<DateTimeOffset>? nowProvider = null,
        Version? currentAppVersion = null)
    {
        _localSettings = localSettings;
        _notifications = notifications;
        _sourceOptions = sourceOptions.Value;
        _logger = logger;
        _httpClient = httpClient ?? CreateHttpClient();
        _nowProvider = nowProvider ?? (() => DateTimeOffset.UtcNow);
        _currentAppVersion = AnnouncementFeedParser.NormalizeVersion(currentAppVersion ?? ResolveCurrentAppVersion());
    }

    public IReadOnlyCollection<string> GetUnreadActiveAnnouncementIds()
    {
        lock (_snapshotLock)
        {
            return AnnouncementFeedParser
                .GetUnreadActiveAnnouncements(_state.CachedFeed, _state, _nowProvider(), _currentAppVersion)
                .Select(item => item.Id)
                .ToArray();
        }
    }

    public IReadOnlyList<AnnouncementEntry> GetPendingAutoPopupAnnouncements()
    {
        lock (_snapshotLock)
        {
            return AnnouncementFeedParser
                .GetPendingAutoPopupAnnouncements(_state.CachedFeed, _state, _nowProvider(), _currentAppVersion);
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
            await RefreshCoreAsync(notifyIfNew: true, isStartupFetch: true, cancellationToken);
        }
    }

    public Task<bool> RefreshAsync(bool notifyIfNew = true, CancellationToken cancellationToken = default)
        => RefreshCoreAsync(notifyIfNew, isStartupFetch: false, cancellationToken);

    private async Task<bool> RefreshCoreAsync(
        bool notifyIfNew,
        bool isStartupFetch,
        CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken);

        var metadataUrl = _sourceOptions.MetadataUrl?.Trim();
        if (string.IsNullOrWhiteSpace(metadataUrl))
        {
            SetLastError("未配置公告数据源地址。");
            return false;
        }

        SetRefreshing(true);
        try
        {
            string json;
            if (Uri.TryCreate(metadataUrl, UriKind.Absolute, out var metadataUri)
                && metadataUri.IsFile)
            {
                if (!File.Exists(metadataUri.LocalPath))
                {
                    SetLastError("未找到本地公告数据文件。");
                    return false;
                }

                json = await File.ReadAllTextAsync(metadataUri.LocalPath, cancellationToken);
            }
            else
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, metadataUrl);
                using var response = await _httpClient.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    var statusError = $"拉取公告失败（HTTP {(int)response.StatusCode}）。";
                    _logger.LogWarning("拉取公告失败：{StatusCode}，地址 {Url}", response.StatusCode, metadataUrl);
                    SetLastError(statusError);
                    return false;
                }

                json = await response.Content.ReadAsStringAsync(cancellationToken);
            }

            var feed = AnnouncementFeedParser.Parse(json);

            IReadOnlyList<AnnouncementEntry> itemsToNotify = [];
            await _stateLock.WaitAsync(cancellationToken);
            try
            {
                var now = _nowProvider();
                _state.CachedFeed = feed;
                _state.LastSyncedAtUtc = now;

                if (notifyIfNew)
                {
                    var unnotified = AnnouncementFeedParser.GetUnnotifiedActiveAnnouncements(
                        feed,
                        _state,
                        now,
                        _currentAppVersion);
                    if (unnotified.Count > 0)
                    {
                        foreach (var item in unnotified)
                        {
                            _state.NotifiedAnnouncementIds.Add(item.Id);
                        }

                        // 启动阶段重要/紧急公告会直接自动弹窗展示，避免同刻叠加重复的右下角系统通知。
                        itemsToNotify = isStartupFetch
                            ? unnotified.Where(item => !item.RequiresAutoPopup).ToList()
                            : unnotified;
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

            if (itemsToNotify.Count > 0)
            {
                await SendNewAnnouncementsNotificationAsync(itemsToNotify);
            }

            _logger.LogInformation(
                "公告已同步：有效 {Active} 条，归档 {Archived} 条，未读 {Unread} 条",
                ActiveAnnouncements.Count,
                ArchivedAnnouncements.Count,
                UnreadActiveCount);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "拉取公告失败");
            SetLastError("拉取公告失败，请检查网络连接后重试。");
            return false;
        }
        finally
        {
            SetRefreshing(false);
        }
    }

    public async Task MarkActiveAnnouncementsAsReadAsync(CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        var changed = false;
        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            var active = AnnouncementFeedParser.GetActiveAnnouncements(
                _state.CachedFeed,
                _nowProvider(),
                _currentAppVersion);
            foreach (var item in active)
            {
                if (_state.ReadAnnouncementIds.Add(item.Id))
                {
                    changed = true;
                }

                _state.AutoShownAnnouncementIds.Add(item.Id);
                _state.NotifiedAnnouncementIds.Add(item.Id);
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

    public async Task MarkAnnouncementsAsReadAsync(
        IEnumerable<string> announcementIds,
        CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        var changed = false;
        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            foreach (var rawId in announcementIds)
            {
                var id = rawId?.Trim();
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (_state.ReadAnnouncementIds.Add(id))
                {
                    changed = true;
                }

                _state.AutoShownAnnouncementIds.Add(id);
                _state.NotifiedAnnouncementIds.Add(id);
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

    public async Task MarkAutoPopupShownAsync(
        IEnumerable<string> announcementIds,
        CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        var changed = false;
        await _stateLock.WaitAsync(cancellationToken);
        try
        {
            foreach (var rawId in announcementIds)
            {
                var id = rawId?.Trim();
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (_state.AutoShownAnnouncementIds.Add(id))
                {
                    changed = true;
                }

                _state.NotifiedAnnouncementIds.Add(id);
            }

            if (changed)
            {
                await SaveStateCoreAsync();
            }
        }
        finally
        {
            _stateLock.Release();
        }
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
            var stored = await _localSettings.ReadSettingAsync<AnnouncementLocalState>(SettingsKeys.AnnouncementState);
            _state = stored ?? new AnnouncementLocalState();
            _state.Normalize();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取本地公告状态失败，已使用空状态");
            _state = new AnnouncementLocalState();
        }
    }

    private async Task SaveStateCoreAsync()
    {
        try
        {
            await _localSettings.SaveSettingAsync(SettingsKeys.AnnouncementState, _state);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "保存本地公告状态失败");
        }
    }

    private void RebuildSnapshot()
    {
        var now = _nowProvider();
        var active = AnnouncementFeedParser.GetActiveAnnouncements(_state.CachedFeed, now, _currentAppVersion);
        var archived = AnnouncementFeedParser.GetArchivedAnnouncements(_state.CachedFeed, now, _currentAppVersion);
        var unreadItems = AnnouncementFeedParser.GetUnreadActiveAnnouncements(_state.CachedFeed, _state, now, _currentAppVersion);
        var highestLevel = unreadItems.Count == 0
            ? AnnouncementLevel.Normal
            : unreadItems.Max(item => item.Level);

        lock (_snapshotLock)
        {
            _activeAnnouncements = active;
            _archivedAnnouncements = archived;
            _unreadActiveCount = unreadItems.Count;
            _highestUnreadLevel = highestLevel;
            _lastSyncedAtUtc = _state.LastSyncedAtUtc;
            _sourceUpdatedAtUtc = _state.CachedFeed?.UpdatedAtUtc;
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
                        _logger.LogDebug(ex, "后台定时检查公告失败");
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task SendNewAnnouncementsNotificationAsync(IReadOnlyList<AnnouncementEntry> newItems)
    {
        if (!_notifications.IsEnabled || newItems.Count == 0)
        {
            return;
        }

        var top = newItems
            .OrderByDescending(item => item.Level)
            .ThenByDescending(item => item.IsPinned)
            .First();

        var prefix = top.Level switch
        {
            AnnouncementLevel.Urgent => "紧急公告",
            AnnouncementLevel.Important => "重要公告",
            _ => "新公告"
        };

        var title = newItems.Count == 1
            ? $"{prefix}：{top.Title}"
            : $"{prefix}：{top.Title}（共 {newItems.Count} 条）";
        var message = top.GetPreviewText(72);

        try
        {
            await _notifications.ShowAsync(title, message, imagePath: null, openGame: false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "发送新公告系统通知失败");
        }
    }

    private void NotifyStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    private static Version ResolveCurrentAppVersion()
    {
        try
        {
            if (RuntimeHelper.IsMSIX)
            {
                var v = Package.Current.Id.Version;
                return new Version(v.Major, v.Minor, v.Build, v.Revision);
            }
        }
        catch
        {
        }

        return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0);
    }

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
