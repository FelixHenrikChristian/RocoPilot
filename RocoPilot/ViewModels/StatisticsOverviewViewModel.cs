using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using RocoPilot.Models.Encounters;
using RocoPilot.Models.Statistics;
using RocoPilot.Services.Encounters;

namespace RocoPilot.ViewModels;

/// <summary>只负责统计快照的展示、筛选和编辑草稿，不修改统计服务中的账号或数据。</summary>
public sealed class StatisticsOverviewViewModel : ObservableObject
{
    private AccountStatisticsData? _account;
    private Func<string, BitmapImage?>? _shinyAvatarResolver;
    private int _selectedSeasonIndex;
    private int _selectedShinyScopeIndex;
    private bool _isRefreshing;
    private bool _reviewingPendingShinies;
    private readonly Dictionary<string, string[]> _deferredShinyIdsByAccount = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<AccountStatisticsOption> Accounts { get; private set; } = [];

    public AccountStatisticsOption? SelectedAccount { get; private set; }

    public string SelectedAccountDisplayName => SelectedAccount?.DisplayName ?? "未选择账号";

    public IReadOnlyList<SeasonStatisticsGroup> Seasons { get; private set; } = [];

    public IReadOnlyList<ShinyScopeOption> ShinyScopes { get; private set; } = [new("全部")];

    public IReadOnlyList<SpiritCountItem> AllShinyCounts { get; private set; } = [];

    public IReadOnlyList<PendingShinyCaptureItem> PendingShinyCaptures { get; private set; } = [];

    public PendingShinyCaptureEditor PendingEditor { get; } = new();

    public IReadOnlyList<TemporaryStatisticsItem> TemporaryItems { get; private set; } = [];

    public int TemporaryGroupCount => TemporaryItems.Count;

    public Visibility TemporaryReviewVisibility => TemporaryGroupCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    public int SelectedSeasonIndex
    {
        get => _selectedSeasonIndex;
        set
        {
            if (!_isRefreshing && value >= 0 && value < Seasons.Count
                && SetProperty(ref _selectedSeasonIndex, value))
            {
                OnPropertyChanged(nameof(SelectedSeason));
                OnPropertyChanged(nameof(DefaultShinyAddSeasonId));
            }
        }
    }

    public int SelectedShinyScopeIndex
    {
        get => _selectedShinyScopeIndex;
        set
        {
            if (!_isRefreshing && value >= 0 && value < ShinyScopes.Count
                && SetProperty(ref _selectedShinyScopeIndex, value))
            {
                OnPropertyChanged(nameof(SelectedShinyScopeSeasonId));
                OnPropertyChanged(nameof(DefaultShinyAddSeasonId));
                UpdatePendingShiny();
                NotifySelectedShinyChanged();
            }
        }
    }

    public SeasonStatisticsGroup? SelectedSeason => Seasons.ElementAtOrDefault(SelectedSeasonIndex);

    public string? SelectedShinyScopeSeasonId => SelectedShinyScopeIndex == 0
        ? null : Seasons.ElementAtOrDefault(SelectedShinyScopeIndex - 1)?.Id;

    public string? DefaultShinyAddSeasonId => SelectedShinyScopeSeasonId
        ?? SelectedSeason?.Id
        ?? Seasons.FirstOrDefault()?.Id;

    public IReadOnlyList<SpiritCountItem> SelectedShinyCounts => SelectedShinyScopeIndex == 0
        ? AllShinyCounts : Seasons.ElementAtOrDefault(SelectedShinyScopeIndex - 1)?.ShinyCounts ?? [];

    public int TotalAllShiny => AllShinyCounts.Sum(item => item.Count);

    public int TotalSelectedShiny => SelectedShinyCounts.Sum(item => item.Count);

    public Visibility ShinyEmptyVisibility => SelectedShinyCounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public string SelectedShinyDateDisplay => SelectedShinyScopeIndex == 0
        ? StatisticsProjection.BuildAllSeasonDateDisplay(Seasons)
        : Seasons.ElementAtOrDefault(SelectedShinyScopeIndex - 1)?.SeasonDateDisplay ?? "无记录";

    public int PendingShinyCount => PendingShinyCaptures.Count;

    public PendingShinyCaptureItem? LatestPendingShinyCapture { get; private set; }

    public Visibility PendingShinyBadgeVisibility => PendingShinyCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility PendingShinyConfirmationVisibility => LatestPendingShinyCapture is null ? Visibility.Collapsed : Visibility.Visible;

    public string PendingShinyConfirmationHint => LatestPendingShinyCapture?.Season == EncounterSeasonTimeline.PendingSeasonId
        ? "确认捕获后记录在临时子页，并清空对应临时奇遇累计；更新后再确认正式赛季，届时不会再次清零。"
        : "确认后计入异色统计，并清空该精灵在对应赛季的全部奇遇累计。";

    public string PendingShinySeasonDisplay => LatestPendingShinyCapture?.SeasonDisplay ?? "--";

    public string PendingShinyDetectedAtDisplay => LatestPendingShinyCapture?.DetectedAtDisplay ?? "--";

    public BitmapImage? LatestPendingShinyAvatar => LatestPendingShinyCapture?.Avatar;

    public Visibility LatestPendingShinyAvatarVisibility => LatestPendingShinyAvatar is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility LatestPendingShinyAvatarFallbackVisibility => LatestPendingShinyAvatar is null ? Visibility.Visible : Visibility.Collapsed;

    public string PendingShinyNameHint => LatestPendingShinyCapture is { } capture && string.IsNullOrWhiteSpace(capture.Name)
        ? (string.IsNullOrWhiteSpace(capture.RawText) ? "暂未识别到精灵名。" : $"原始识别：{capture.RawText}。")
            + "可手动填写名称，或更新图鉴后再确认。"
        : string.Empty;

    public Visibility PendingShinyNameHintVisibility => PendingShinyNameHint.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public IReadOnlyList<ShinyCaptureDetailItem> GetShinyCaptureDetails(SpiritCountItem item) =>
        StatisticsProjection.BuildShinyCaptureDetails(_account, SelectedShinyScopeSeasonId, item.Name, _shinyAvatarResolver);

    internal void RestoreDeferredShinies(Dictionary<string, string[]> deferredIds)
    {
        foreach (var (uid, ids) in deferredIds)
        {
            _deferredShinyIdsByAccount[uid] = ids;
        }
    }

    internal Dictionary<string, string[]> DeferPendingShinies()
    {
        // 只收起当前账号已有的记录，后续新识别的异色仍自动提醒。
        if (_account is not null && PendingShinyCount > 0)
        {
            _deferredShinyIdsByAccount[_account.Uid] = PendingShinyCaptures.Select(item => item.Id).ToArray();
        }
        _reviewingPendingShinies = false;
        UpdatePendingShiny();
        return new(_deferredShinyIdsByAccount);
    }

    public void ReviewPendingShinies()
    {
        _reviewingPendingShinies = PendingShinyCount > 0;
        UpdatePendingShiny();
    }

    internal void ApplyDocument(
        StatisticsDocument document,
        string? selectedUid,
        EncounterSeasonConfig seasonConfig,
        Func<string, BitmapImage?>? avatarResolver = null,
        Func<string, BitmapImage?>? shinyAvatarResolver = null)
    {
        var seasonId = SelectedSeason?.Id;
        var accounts = StatisticsProjection.BuildAccounts(document);
        var account = document.Accounts.FirstOrDefault(item =>
            string.Equals(item.Uid, selectedUid, StringComparison.OrdinalIgnoreCase)) ?? document.Accounts.FirstOrDefault();
        shinyAvatarResolver ??= avatarResolver;
        var seasons = StatisticsProjection.BuildSeasons(account, seasonConfig, avatarResolver, shinyAvatarResolver);
        var shinySeasonId = Seasons.Count == 0 ? seasons.FirstOrDefault()?.Id : SelectedShinyScopeSeasonId;
        var scopes = StatisticsProjection.BuildShinyScopes(seasons);
        var shinyCounts = StatisticsProjection.BuildAllShinyCounts(account, shinyAvatarResolver);
        var pendingCaptures = StatisticsProjection.BuildPendingShinyCaptures(account, shinyAvatarResolver);

        // 先替换完整状态，再通知绑定；列表重建期间的 TwoWay 回写不能改变用户的筛选。
        _isRefreshing = true;
        try
        {
            if (pendingCaptures.Count == 0 || !string.Equals(_account?.Uid, account?.Uid, StringComparison.OrdinalIgnoreCase))
            {
                _reviewingPendingShinies = false;
            }
            _account = account;
            _shinyAvatarResolver = shinyAvatarResolver;
            Accounts = accounts;
            SelectedAccount = accounts.FirstOrDefault(item => item.Uid == account?.Uid);
            Seasons = seasons;
            ShinyScopes = scopes;
            AllShinyCounts = shinyCounts;
            PendingShinyCaptures = pendingCaptures;
            TemporaryItems = TemporaryStatisticsItem.Build(account, seasonConfig);
            _selectedSeasonIndex = Math.Max(0, FindSeasonIndex(seasons, seasonId));
            _selectedShinyScopeIndex = FindSeasonIndex(seasons, shinySeasonId) + 1;
            UpdatePendingShiny();

            OnPropertyChanged(nameof(Accounts));
            OnPropertyChanged(nameof(SelectedAccount));
            OnPropertyChanged(nameof(SelectedAccountDisplayName));
            OnPropertyChanged(nameof(Seasons));
            OnPropertyChanged(nameof(ShinyScopes));
            OnPropertyChanged(nameof(AllShinyCounts));
            OnPropertyChanged(nameof(PendingShinyCaptures));
            OnPropertyChanged(nameof(TemporaryItems));
            OnPropertyChanged(nameof(TemporaryGroupCount));
            OnPropertyChanged(nameof(TemporaryReviewVisibility));
            OnPropertyChanged(nameof(SelectedSeasonIndex));
            OnPropertyChanged(nameof(SelectedShinyScopeIndex));
            OnPropertyChanged(nameof(SelectedSeason));
            OnPropertyChanged(nameof(SelectedShinyScopeSeasonId));
            OnPropertyChanged(nameof(DefaultShinyAddSeasonId));
            OnPropertyChanged(nameof(TotalAllShiny));
            NotifySelectedShinyChanged();
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private static int FindSeasonIndex(IReadOnlyList<SeasonStatisticsGroup> seasons, string? id)
    {
        for (var i = 0; i < seasons.Count; i++)
        {
            if (string.Equals(seasons[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    private void NotifySelectedShinyChanged()
    {
        OnPropertyChanged(nameof(SelectedShinyCounts));
        OnPropertyChanged(nameof(TotalSelectedShiny));
        OnPropertyChanged(nameof(ShinyEmptyVisibility));
        OnPropertyChanged(nameof(SelectedShinyDateDisplay));
    }

    private void UpdatePendingShiny()
    {
        var seasonId = SelectedShinyScopeSeasonId;
        var deferredIds = _deferredShinyIdsByAccount.GetValueOrDefault(_account?.Uid ?? string.Empty) ?? [];
        var inScope = PendingShinyCaptures.Where(item => seasonId is null || item.Season == seasonId);
        // 徽章显示整个账号的待确认数。手动打开时也能处理其他赛季，不改变页面筛选。
        var reviewTarget = inScope.FirstOrDefault() ?? PendingShinyCaptures.FirstOrDefault();
        LatestPendingShinyCapture = _reviewingPendingShinies
            ? reviewTarget
            : inScope.FirstOrDefault(item => !deferredIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase));

        // 收起时保留手填草稿，但不能通过确认或忽略命令处理隐藏的记录。
        PendingEditor.Update(_account, LatestPendingShinyCapture ?? reviewTarget);

        OnPropertyChanged(nameof(PendingShinyCount));
        OnPropertyChanged(nameof(LatestPendingShinyCapture));
        OnPropertyChanged(nameof(PendingShinyBadgeVisibility));
        OnPropertyChanged(nameof(PendingShinyConfirmationVisibility));
        OnPropertyChanged(nameof(PendingShinySeasonDisplay));
        OnPropertyChanged(nameof(PendingShinyConfirmationHint));
        OnPropertyChanged(nameof(PendingShinyDetectedAtDisplay));
        OnPropertyChanged(nameof(LatestPendingShinyAvatar));
        OnPropertyChanged(nameof(LatestPendingShinyAvatarVisibility));
        OnPropertyChanged(nameof(LatestPendingShinyAvatarFallbackVisibility));
        OnPropertyChanged(nameof(PendingShinyNameHint));
        OnPropertyChanged(nameof(PendingShinyNameHintVisibility));
    }
}
