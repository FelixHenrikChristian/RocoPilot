using System.Text.Json;
using System.Text.Json.Serialization;

using CommunityToolkit.Mvvm.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Encounters;
using RocoPilot.Contracts.Services.Spirits;
using RocoPilot.Contracts.Services.Statistics;
using RocoPilot.Helpers;
using RocoPilot.Models.Encounters;
using RocoPilot.Models.Statistics;
using RocoPilot.Models.Spirits;
using RocoPilot.Services.Encounters;

namespace RocoPilot.ViewModels;

public partial class StatisticsViewModel : ObservableRecipient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private readonly IStatisticsService _statisticsService;
    private readonly ILocalSettingsService _localSettingsService;
    private readonly IStatisticsUidCoordinatorService _statisticsUidCoordinatorService;
    private readonly IStatisticsSyncService _statisticsSyncService;
    private readonly IEncounterSeasonConfigService _encounterSeasonConfigService;
    private readonly ISpiritCatalogService _spiritCatalogService;
    private readonly IInAppToastService? _inAppToastService;
    private readonly ILogger<StatisticsViewModel> _logger;
    private readonly Action<Action> _dispatch;

    private Task? _loadTask;
    private bool _isLoaded;
    private int _statisticsRefreshQueued;
    private EncounterSeasonConfig _seasonConfig = new();

    private IReadOnlyDictionary<string, string> _spiritAvatarPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, string> _shinyAvatarPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public StatisticsOverviewViewModel Overview { get; } = new();

    public bool IsPendingShinyReviewReady { get; private set; }

    public StatisticsUidConfirmationRequest? PendingUidConfirmation =>
        _statisticsUidCoordinatorService.PendingConfirmation;

    public Visibility UidConfirmationWarningVisibility =>
        PendingUidConfirmation is null ? Visibility.Collapsed : Visibility.Visible;

    public string UidConfirmationWarningToolTip =>
        PendingUidConfirmation?.Message ?? "统计账号尚未确认";

    public event EventHandler? UidConfirmationChanged;

    private bool _isNotificationOpen;
    private InfoBarSeverity _notificationSeverity = InfoBarSeverity.Informational;
    private string _notificationTitle = string.Empty;
    private string _notificationMessage = string.Empty;
    private StatisticsSyncStatus _syncStatus = new();

    public bool IsNotificationOpen
    {
        get => _isNotificationOpen;
        set => SetProperty(ref _isNotificationOpen, value);
    }

    public InfoBarSeverity NotificationSeverity
    {
        get => _notificationSeverity;
        private set => SetProperty(ref _notificationSeverity, value);
    }

    public string NotificationTitle
    {
        get => _notificationTitle;
        private set => SetProperty(ref _notificationTitle, value);
    }

    public string NotificationMessage
    {
        get => _notificationMessage;
        private set => SetProperty(ref _notificationMessage, value);
    }

    public string SyncStatusSummary => BuildSyncStatusSummary(_syncStatus);

    public string SyncStatusToolTip
    {
        get
        {
            if (!_syncStatus.HasError && _syncStatus.IsEnabled && _syncStatus.IsConfigured)
            {
                var info = _syncStatus.IsBusy
                    ? $"{_syncStatus.ProviderName} · {_syncStatus.Message}"
                    : SyncStatusSummary;
                return $"云同步：已启用\n{info}";
            }

            var detail = _syncStatus.HasError ? _syncStatus.ErrorMessage : _syncStatus.Message;
            var summary = SyncStatusSummary;
            if (_syncStatus.IsBusy && _syncStatus.HasError)
            {
                return $"{summary}\n{_syncStatus.Message}\n上次失败：{detail}";
            }
            return string.IsNullOrWhiteSpace(detail) || summary.Contains(detail, StringComparison.Ordinal)
                ? summary
                : $"{summary}\n{detail}";
        }
    }

    public Visibility SyncNormalIconVisibility => !_syncStatus.HasError
        && _syncStatus.IsEnabled && _syncStatus.IsConfigured
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility SyncDisabledIconVisibility => !_syncStatus.HasError && !_syncStatus.IsEnabled
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility SyncWarningIconVisibility => !_syncStatus.HasError
        && _syncStatus.IsEnabled && !_syncStatus.IsConfigured
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility SyncErrorIconVisibility => _syncStatus.HasError
        ? Visibility.Visible
        : Visibility.Collapsed;

    public bool IsSyncBusy => _syncStatus.IsBusy;

    public bool HasSyncError => _syncStatus.HasError;

    public bool HasPendingSyncChanges => _syncStatus.HasPendingChanges;

    public IReadOnlyList<StatisticsSyncProviderOption> SyncProviders => _statisticsSyncService.GetProviders();

    public StatisticsViewModel(
        IStatisticsService statisticsService,
        IStatisticsUidCoordinatorService statisticsUidCoordinatorService,
        IStatisticsSyncService statisticsSyncService,
        IEncounterSeasonConfigService encounterSeasonConfigService,
        ISpiritCatalogService spiritCatalogService,
        ILocalSettingsService localSettingsService,
        ILogger<StatisticsViewModel> logger,
        IInAppToastService? inAppToastService = null)
        : this(statisticsService, statisticsUidCoordinatorService, statisticsSyncService,
            encounterSeasonConfigService, spiritCatalogService, localSettingsService, logger, CreateDispatcher(), inAppToastService)
    {
    }

    internal StatisticsViewModel(
        IStatisticsService statisticsService,
        IStatisticsUidCoordinatorService statisticsUidCoordinatorService,
        IStatisticsSyncService statisticsSyncService,
        IEncounterSeasonConfigService encounterSeasonConfigService,
        ISpiritCatalogService spiritCatalogService,
        ILocalSettingsService localSettingsService,
        ILogger<StatisticsViewModel> logger,
        Action<Action> dispatch,
        IInAppToastService? inAppToastService = null)
    {
        _statisticsService = statisticsService;
        _localSettingsService = localSettingsService;
        _statisticsUidCoordinatorService = statisticsUidCoordinatorService;
        _statisticsSyncService = statisticsSyncService;
        _encounterSeasonConfigService = encounterSeasonConfigService;
        _spiritCatalogService = spiritCatalogService;
        _inAppToastService = inAppToastService;
        _logger = logger;
        _dispatch = dispatch;
        _seasonConfig = LoadEncounterSeasonConfig();
        _statisticsService.DocumentChanged += StatisticsService_DocumentChanged;
        _statisticsService.SelectedAccountChanged += StatisticsService_SelectedAccountChanged;
        _statisticsUidCoordinatorService.PendingConfirmationChanged +=
            StatisticsUidCoordinatorService_PendingConfirmationChanged;
        _statisticsSyncService.StatusChanged += StatisticsSyncService_StatusChanged;
        RefreshStatistics();
        ApplySyncStatus(_statisticsSyncService.CurrentStatus);
    }

    public void MarkPendingUidConfirmationPresented()
    {
        _statisticsUidCoordinatorService.MarkPendingConfirmationPresented();
    }

    public Task<StatisticsUidDetectionResult> RetryUidDetectionAsync(
        CancellationToken cancellationToken = default)
    {
        return _statisticsUidCoordinatorService.RetryDetectionAsync(cancellationToken);
    }

    public Task<string> ConfirmUidAsync(
        string uid,
        CancellationToken cancellationToken = default)
    {
        return _statisticsUidCoordinatorService.ConfirmUidAsync(uid, cancellationToken);
    }

    public Task LoadAsync()
    {
        // 同一页面重复 Loaded 时共用加载任务；读取失败后下次进入仍可重试。
        return _loadTask is { IsCompleted: false } ? _loadTask : _loadTask = LoadCoreAsync();
    }

    private async Task LoadCoreAsync()
    {
        if (_isLoaded)
        {
            _seasonConfig = LoadEncounterSeasonConfig();
        }
        else
        {
            try
            {
                await _statisticsService.LoadAsync();
                _isLoaded = true;
            }
            catch (Exception)
            {
                // 统计服务已经记录过失败原因，这里只提示用户。
                ShowNotification(InfoBarSeverity.Warning, "读取统计失败", "已使用当前内存统计数据。");
            }
        }

        if (!IsPendingShinyReviewReady)
        {
            try
            {
                var deferred = await _localSettingsService.ReadSettingAsync<Dictionary<string, string[]>>(
                    SettingsKeys.DeferredShinyIdsByAccount);
                if (deferred is not null) Overview.RestoreDeferredShinies(deferred);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取待确认异色的稍后处理状态失败");
            }
        }

        RefreshStatistics();
        if (!IsPendingShinyReviewReady)
        {
            // 先恢复本机已收起的记录，再加载弹窗，避免重启时闪现旧记录。
            IsPendingShinyReviewReady = true;
            OnPropertyChanged(nameof(IsPendingShinyReviewReady));
        }
        await LoadSpiritAvatarPathsAsync();
        await _statisticsSyncService.LoadStatusAsync();
        ApplySyncStatus(_statisticsSyncService.CurrentStatus);
    }

    public void SelectAccount(AccountStatisticsOption account)
    {
        _statisticsService.SetSelectedAccountUid(account.Uid);
    }

    public string ExportToJson()
    {
        var exportDocument = _statisticsService.CurrentDocument;
        exportDocument.Info = new StatisticsDocumentInfo
        {
            Format = StatisticsDocumentFormats.RocoPilotStatistics,
            Version = StatisticsDocumentFormats.CurrentVersion,
            ExportApp = "RocoPilot",
            ExportedAt = DateTimeOffset.Now
        };

        return JsonSerializer.Serialize(exportDocument, JsonOptions);
    }

    public async Task ImportFromJsonAsync(string json)
    {
        var document = JsonSerializer.Deserialize<StatisticsDocument>(json, JsonOptions)
            ?? throw new InvalidOperationException("统计文件为空或格式不正确。");

        if (!string.Equals(
                document.Info?.Format,
                StatisticsDocumentFormats.RocoPilotStatistics,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("不是 RocoPilot 统计数据文件。");
        }

        var imported = await _statisticsService.ReplaceAsync(document);
        ShowNotification(
            InfoBarSeverity.Success,
            "导入完成",
            $"已导入 {imported.Accounts.Count} 个账号的统计记录。");
    }

    public async Task<bool> AddAccountAsync(string uid)
    {
        uid = uid.Trim();
        if (string.IsNullOrWhiteSpace(uid))
        {
            ShowNotification(InfoBarSeverity.Warning, "添加失败", "UID 不能为空。");
            return false;
        }

        if (_statisticsService.CurrentDocument.Accounts.Any(account => string.Equals(account.Uid, uid, StringComparison.OrdinalIgnoreCase)))
        {
            ShowNotification(InfoBarSeverity.Warning, "添加失败", $"账号 {uid} 已存在。");
            return false;
        }

        await _statisticsService.AddAccountAsync(uid);
        _statisticsService.SetSelectedAccountUid(uid);
        ShowNotification(InfoBarSeverity.Success, "已添加账号", $"已添加账号 {uid}。");
        return true;
    }

    public async Task DeleteAccountAsync(string uid)
    {
        var exists = _statisticsService.CurrentDocument.Accounts.Any(account =>
            string.Equals(account.Uid, uid, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            return;
        }

        await _statisticsService.DeleteAccountAsync(uid);
        ShowNotification(InfoBarSeverity.Success, "已删除账号", $"已删除账号 {uid} 及其统计记录。");
    }

    public async Task ClearAllAsync()
    {
        await _statisticsService.ClearAsync();
        ShowNotification(InfoBarSeverity.Success, "已清空", "已清空所有账号和统计记录。");
    }

    public async Task<bool> AddEncounterAsync(string seasonId, string name, int count)
    {
        name = CleanSpiritName(name);
        if (!ValidateStatisticInput(Overview.SelectedAccount?.Uid, seasonId, name, count))
        {
            return false;
        }

        await _statisticsService.UpsertEncounterAsync(seasonId, name, count, DateTimeOffset.Now);
        ShowNotification(InfoBarSeverity.Success, "已添加奇遇", $"已添加 {name} x{count}。");
        return true;
    }

    public async Task<bool> EditEncounterAsync(string accountUid, string seasonId, SpiritCountItem item, string nextName, int nextCount)
    {
        nextName = CleanSpiritName(nextName);
        if (!ValidateStatisticInput(accountUid, seasonId, nextName, nextCount))
        {
            return false;
        }

        await _statisticsService.EditEncounterAsync(
            accountUid,
            seasonId,
            item.Name,
            nextName,
            nextCount,
            DateTimeOffset.Now);
        ShowNotification(InfoBarSeverity.Success, "已更新奇遇", $"已更新 {nextName}。");
        return true;
    }

    public async Task DeleteEncounterAsync(string accountUid, string seasonId, SpiritCountItem item)
    {
        await _statisticsService.DeleteEncounterAsync(accountUid, seasonId, item.Name);
        ShowNotification(InfoBarSeverity.Success, "已删除奇遇", $"已删除 {item.Name}。");
    }

    public async Task<bool> AddShinyAsync(
        string? seasonId,
        string name,
        int count,
        DateTimeOffset? capturedAt = null,
        bool resetEncounterCount = false,
        int? encounterCountBeforeCapture = null)
    {
        seasonId = string.IsNullOrWhiteSpace(seasonId) ? Overview.DefaultShinyAddSeasonId : seasonId.Trim();
        name = CleanSpiritName(name);
        if (!ValidateStatisticInput(Overview.SelectedAccount?.Uid, seasonId, name, count))
        {
            return false;
        }

        await _statisticsService.AddShinyCapturesAsync(
            seasonId!,
            name,
            count,
            capturedAt ?? DateTimeOffset.Now,
            resetEncounterCount,
            encounterCountBeforeCapture);
        var message = resetEncounterCount
            ? $"已添加 {name} x{count}，并清空对应奇遇计数。"
            : $"已添加 {name} x{count}。";
        ShowNotification(InfoBarSeverity.Success, "已添加异色", message);
        return true;
    }

    public async Task<bool> EditShinyCaptureAsync(
        string accountUid,
        ShinyCaptureDetailItem item,
        string nextName,
        int encounterCountBeforeCapture,
        DateTimeOffset capturedAt)
    {
        nextName = CleanSpiritName(nextName);
        if (string.IsNullOrWhiteSpace(nextName))
        {
            ShowNotification(InfoBarSeverity.Warning, "操作失败", "精灵名不能为空。");
            return false;
        }

        await _statisticsService.EditShinyCaptureAsync(
            accountUid,
            item.Id,
            nextName,
            Math.Max(0, encounterCountBeforeCapture),
            capturedAt);
        ShowNotification(InfoBarSeverity.Success, "已更新异色", $"已更新 {nextName}。");
        return true;
    }

    public async Task DeleteShinyCaptureAsync(string accountUid, ShinyCaptureDetailItem item)
    {
        await _statisticsService.DeleteShinyCaptureAsync(accountUid, item.Id);
        ShowNotification(InfoBarSeverity.Success, "已删除异色", $"已删除 {item.Name}。");
    }

    public IReadOnlyList<EncounterSeasonDefinition> TransferSeasons => _seasonConfig.Seasons
        .Where(x => x.Id != EncounterSeasonTimeline.PendingSeasonId).ToList();

    public async Task ConfirmTemporaryStatisticsAsync(IReadOnlyList<TemporaryStatisticsTransfer> transfers)
    {
        await _statisticsService.TransferTemporaryStatisticsAsync(transfers);
        ShowNotification(InfoBarSeverity.Success, "已确认归入正式赛季", "对应暂存数据已清理，未选择的数据继续保留。");
    }

    public Task DeferPendingShiniesAsync()
    {
        var deferred = Overview.DeferPendingShinies();
        return _localSettingsService.SaveSettingAsync(SettingsKeys.DeferredShinyIdsByAccount, deferred);
    }

    public async Task ConfirmLatestPendingShinyAsync()
    {
        var pendingCapture = Overview.LatestPendingShinyCapture;
        if (pendingCapture is null)
        {
            return;
        }

        var spiritName = CleanSpiritName(Overview.PendingEditor.Name);
        if (string.IsNullOrWhiteSpace(spiritName))
        {
            ShowNotification(InfoBarSeverity.Warning, "确认失败", "精灵名不能为空。");
            return;
        }

        var document = await _statisticsService.ConfirmPendingShinyCaptureAsync(
            pendingCapture.Id,
            spiritName,
            Overview.PendingEditor.EncounterCountOverride,
            DateTimeOffset.Now);
        var encounterCount = document.Accounts.SelectMany(account => account.Seasons)
            .SelectMany(season => season.ShinyCaptures)
            .FirstOrDefault(item => item.Id == pendingCapture.Id)?.EncounterCountBeforeCapture ?? 0;
        ShowNotification(
            InfoBarSeverity.Success,
            "已确认异色",
            $"已计入 {spiritName}，并清空对应赛季 {encounterCount} 次奇遇计数。");
    }

    public async Task DiscardLatestPendingShinyAsync()
    {
        var pendingCapture = Overview.LatestPendingShinyCapture;
        if (pendingCapture is null)
        {
            return;
        }

        await _statisticsService.DiscardPendingShinyCaptureAsync(pendingCapture.Id);
        ShowNotification(InfoBarSeverity.Informational, "已忽略待确认异色", pendingCapture.Name);
    }

    public void ShowExported(string path)
    {
        ShowNotification(InfoBarSeverity.Success, "导出完成", path);
    }

    public async Task<StatisticsSyncSettings> LoadSyncSettingsAsync()
    {
        var settings = await _statisticsSyncService.LoadSettingsAsync();
        await _statisticsSyncService.LoadStatusAsync();
        ApplySyncStatus(_statisticsSyncService.CurrentStatus);
        return settings;
    }

    public async Task SaveSyncSettingsAsync(StatisticsSyncSettings settings, string? password)
    {
        await _statisticsSyncService.SaveSettingsAsync(settings, password);
        ShowNotification(InfoBarSeverity.Success, "云同步设置已保存", SyncStatusSummary);
    }

    public async Task TestSyncConnectionAsync()
    {
        await _statisticsSyncService.TestConnectionAsync();
        ShowNotification(InfoBarSeverity.Success, "云同步连接成功", SyncStatusSummary);
    }

    public async Task RefreshSyncRemoteInfoAsync()
    {
        var info = await _statisticsSyncService.RefreshRemoteInfoAsync();
        var message = info.Exists
            ? $"云端更新时间：{FormatSyncDate(info.LastModifiedAt)}"
            : "云端暂无统计数据。";
        ShowNotification(InfoBarSeverity.Success, "已刷新云端时间", message);
    }

    public Task ResolveSyncConflictAsync(StatisticsSyncConflictException conflict, bool useRemote) =>
        _statisticsSyncService.ResolveConflictAsync(conflict, useRemote);

    public async Task UploadStatisticsToCloudAsync()
    {
        await _statisticsSyncService.UploadAsync();
        ShowNotification(InfoBarSeverity.Success, "上传完成", SyncStatusSummary);
    }

    public async Task DownloadStatisticsFromCloudAsync()
    {
        await _statisticsSyncService.DownloadAsync();
        ShowNotification(InfoBarSeverity.Success, "合并完成", "已将云端统计数据合并到本地记录。");
    }

    public void ShowOperationFailed(string title, Exception exception)
    {
        _logger.LogError(exception, "统计页：{Title}", title);
        ShowNotification(InfoBarSeverity.Error, title, exception.Message);
    }

    public async Task RunOperationAsync(string failureTitle, Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception ex) { ShowOperationFailed(failureTitle, ex); }
    }

    private void StatisticsSyncService_StatusChanged(object? sender, StatisticsSyncStatusChangedEventArgs e)
    {
        _dispatch(() => ApplySyncStatus(_statisticsSyncService.CurrentStatus));
    }

    private void StatisticsService_DocumentChanged(object? sender, StatisticsDocumentChangedEventArgs e)
    {
        RequestStatisticsRefresh();
    }

    private void StatisticsService_SelectedAccountChanged(object? sender, EventArgs e)
    {
        RequestStatisticsRefresh();
    }

    private void RequestStatisticsRefresh()
    {
        if (Interlocked.Exchange(ref _statisticsRefreshQueued, 1) != 0) return;
        _dispatch(() =>
        {
            Volatile.Write(ref _statisticsRefreshQueued, 0);
            RefreshStatistics();
        });
    }

    public void RefreshStatistics()
    {
        // 事件只表示需要刷新。处理 UI 队列时重新取值，避免旧事件回滚文档或账号选择。
        Overview.ApplyDocument(_statisticsService.CurrentDocument,
            _statisticsService.SelectedAccountUid, _seasonConfig, ResolveSpiritAvatar, ResolveShinyAvatar);
    }

    private void StatisticsUidCoordinatorService_PendingConfirmationChanged(object? sender, EventArgs e)
    {
        _dispatch(NotifyUidConfirmationChanged);
    }

    private static Action<Action> CreateDispatcher()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        return action =>
        {
            if (queue is null || queue.HasThreadAccess) action();
            else queue.TryEnqueue(() => action());
        };
    }

    private void NotifyUidConfirmationChanged()
    {
        OnPropertyChanged(nameof(PendingUidConfirmation));
        OnPropertyChanged(nameof(UidConfirmationWarningVisibility));
        OnPropertyChanged(nameof(UidConfirmationWarningToolTip));
        UidConfirmationChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplySyncStatus(StatisticsSyncStatus status)
    {
        _syncStatus = status;
        OnPropertyChanged(nameof(SyncStatusSummary));
        OnPropertyChanged(nameof(SyncStatusToolTip));
        OnPropertyChanged(nameof(SyncNormalIconVisibility));
        OnPropertyChanged(nameof(SyncDisabledIconVisibility));
        OnPropertyChanged(nameof(SyncWarningIconVisibility));
        OnPropertyChanged(nameof(SyncErrorIconVisibility));
        OnPropertyChanged(nameof(IsSyncBusy));
        OnPropertyChanged(nameof(HasSyncError));
        OnPropertyChanged(nameof(HasPendingSyncChanges));
    }

    private EncounterSeasonConfig LoadEncounterSeasonConfig()
    {
        try
        {
            return _encounterSeasonConfigService.Load();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取赛季奇遇配置失败，统计页只显示已有统计的赛季");
            return new EncounterSeasonConfig();
        }
    }

    private async Task LoadSpiritAvatarPathsAsync()
    {
        try
        {
            var catalog = await _spiritCatalogService.LoadAsync();
            _spiritAvatarPaths = BuildSpiritAvatarPaths(catalog);
            _shinyAvatarPaths = BuildSpiritAvatarPaths(catalog, shiny: true);
            RefreshStatistics();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取精灵头像失败，统计页先不显示头像");
        }
    }

    private IReadOnlyDictionary<string, string> BuildSpiritAvatarPaths(SpiritCatalogDocument document, bool shiny = false)
    {
        var avatarPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in document.Spirits)
        {
            var path = (shiny ? _spiritCatalogService.ResolveAvatarPath(item.ShinyAvatarPath) : null)
                ?? _spiritCatalogService.ResolveAvatarPath(item.AvatarPath);
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            AddSpiritAvatarName(avatarPaths, item.Name, path);
            AddSpiritAvatarName(avatarPaths, item.WikiName, path);
            AddSpiritAvatarName(avatarPaths, item.BaseName, path);
            foreach (var alias in item.Aliases)
            {
                AddSpiritAvatarName(avatarPaths, alias, path);
            }
        }

        return avatarPaths;
    }

    private BitmapImage? ResolveSpiritAvatar(string spiritName) => ResolveAvatar(spiritName, _spiritAvatarPaths);

    private BitmapImage? ResolveShinyAvatar(string spiritName) => ResolveAvatar(spiritName, _shinyAvatarPaths);

    private static BitmapImage? ResolveAvatar(string spiritName, IReadOnlyDictionary<string, string> avatarPaths)
    {
        var key = TextMatchingHelper.NormalizeSpiritNameForMatching(spiritName);
        if (key.Length == 0 || !avatarPaths.TryGetValue(key, out var path))
        {
            return null;
        }

        return new BitmapImage(new Uri(path, UriKind.Absolute));
    }

    private static void AddSpiritAvatarName(Dictionary<string, string> avatarPaths, string? name, string path)
    {
        var key = TextMatchingHelper.NormalizeSpiritNameForMatching(name);
        if (key.Length > 0)
        {
            avatarPaths.TryAdd(key, path);
        }
    }

    private bool ValidateStatisticInput(string? accountUid, string? seasonId, string name, int count)
    {
        if (string.IsNullOrWhiteSpace(accountUid))
        {
            ShowNotification(InfoBarSeverity.Warning, "操作失败", "请先添加或选择账号。");
            return false;
        }

        if (string.IsNullOrWhiteSpace(seasonId))
        {
            ShowNotification(InfoBarSeverity.Warning, "操作失败", "请先选择一个赛季。");
            return false;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            ShowNotification(InfoBarSeverity.Warning, "操作失败", "精灵名不能为空。");
            return false;
        }

        if (count <= 0)
        {
            ShowNotification(InfoBarSeverity.Warning, "操作失败", "计数必须大于 0。");
            return false;
        }

        return true;
    }

    private static string CleanSpiritName(string name)
    {
        return TextMatchingHelper.NormalizeSpiritNameInput(name);
    }

    private void ShowNotification(InfoBarSeverity severity, string title, string message)
    {
        NotificationSeverity = severity;
        NotificationTitle = title;
        NotificationMessage = message;
        IsNotificationOpen = false;
        IsNotificationOpen = true;
        _inAppToastService?.Show(severity, title, message);
    }

    private static string BuildSyncStatusSummary(StatisticsSyncStatus status)
    {
        if (status.HasError)
        {
            return "云同步：发生错误";
        }

        if (!status.IsEnabled)
        {
            return "云同步：未启用";
        }

        if (!status.IsConfigured)
        {
            return "云同步：配置不完整";
        }

        if (status.IsBusy) return $"{status.ProviderName} · {status.Message}";
        if (status.HasPendingChanges) return $"{status.ProviderName} · 有本地修改等待上传";

        if (status.RemoteLastModifiedAt is not null)
        {
            return $"{status.ProviderName} · 云端 {FormatSyncDate(status.RemoteLastModifiedAt)}";
        }

        return $"{status.ProviderName} · {status.Message}";
    }

    private static string FormatSyncDate(DateTimeOffset? value)
    {
        return value is null
            ? "未同步"
            : value.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }
}
