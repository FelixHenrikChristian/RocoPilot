using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Encounters;
using RocoPilot.Contracts.Services.Spirits;
using RocoPilot.Contracts.Services.Statistics;
using RocoPilot.Models.Runtime;
using RocoPilot.Models.Spirits;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace RocoPilot.ViewModels;

public partial class RealtimeViewModel : ObservableRecipient
{
    private readonly ILogger<RealtimeViewModel> _logger;
    private readonly IRuntimeTaskService _runtimeTaskService;
    private readonly IEncounterSeasonConfigService _encounterSeasonConfigService;
    private readonly ISpiritCatalogService _spiritCatalogService;
    private readonly IStatisticsService _statisticsService;
    private readonly ILocalSettingsService _localSettingsService;
    private readonly DispatcherQueue? _dispatcherQueue;

    private bool _hasLoadedSettings;
    private bool _isApplyingSettings;
    private bool _isEncounterStatisticsEnabled = true;
    private bool _isSpiritCatalogSyncing;
    private SpiritCatalogSourceOption? _selectedSpiritCatalogSource;
    private string _spiritCatalogSourceSummary = string.Empty;
    private string _spiritCatalogSummary = "图鉴数据待加载";
    private string _spiritCatalogSyncStatus = "可手动同步 wiki 图鉴";
    private bool _isAutoBattleEnabled;
    private bool _isAutoSkipEnabled;
    private AutoBattleEncounterRelievedActionOption? _selectedAutoBattleEncounterRelievedActionOption;

    public IReadOnlyList<AutoBattleEncounterRelievedActionOption> AutoBattleEncounterRelievedActionOptions
    {
        get;
    } = AutoBattleEncounterRelievedActionOption.CreateDefaultOptions();

    public IReadOnlyList<SpiritCatalogSourceOption> SpiritCatalogSources
    {
        get;
    }

    public bool IsEncounterStatisticsEnabled
    {
        get => _isEncounterStatisticsEnabled;
        set
        {
            if (SetProperty(ref _isEncounterStatisticsEnabled, value))
            {
                if (CanPersistSettings)
                {
                    _runtimeTaskService.SetEncounterStatisticsEnabled(value);
                }
            }
        }
    }

    public string CurrentEncounterSeasonDisplay
    {
        get
        {
            var season = _encounterSeasonConfigService.GetCurrentSeason();
            if (season is null)
            {
                return "未配置赛季奇遇";
            }

            var parts = new[]
            {
                season.Id,
                season.EncounterTypeName,
                season.DateRange
            }.Where(part => !string.IsNullOrWhiteSpace(part));

            return string.Join(" · ", parts);
        }
    }

    public string SpiritCatalogSummary
    {
        get => _spiritCatalogSummary;
        private set => SetProperty(ref _spiritCatalogSummary, value);
    }

    public string SpiritCatalogSourceSummary
    {
        get => _spiritCatalogSourceSummary;
        private set => SetProperty(ref _spiritCatalogSourceSummary, value);
    }

    public string SpiritCatalogSyncStatus
    {
        get => _spiritCatalogSyncStatus;
        private set => SetProperty(ref _spiritCatalogSyncStatus, value);
    }

    public SpiritCatalogSourceOption? SelectedSpiritCatalogSource
    {
        get => _selectedSpiritCatalogSource;
        set => ApplySelectedSpiritCatalogSource(value, reloadSummary: true);
    }

    public string SelectedSpiritCatalogSourceId => SelectedSpiritCatalogSource?.Id ?? string.Empty;

    public bool IsSpiritCatalogSyncing
    {
        get => _isSpiritCatalogSyncing;
        private set
        {
            if (SetProperty(ref _isSpiritCatalogSyncing, value))
            {
                OnPropertyChanged(nameof(CanSyncSpiritCatalog));
                OnPropertyChanged(nameof(SpiritCatalogSyncProgressVisibility));
            }
        }
    }

    public bool CanSyncSpiritCatalog => !IsSpiritCatalogSyncing;

    public Visibility SpiritCatalogSyncProgressVisibility => IsSpiritCatalogSyncing
        ? Visibility.Visible
        : Visibility.Collapsed;

    public bool IsAutoBattleEnabled
    {
        get => _isAutoBattleEnabled;
        set
        {
            if (SetProperty(ref _isAutoBattleEnabled, value))
            {
                SaveAutoBattleSettings();
            }
        }
    }

    public bool IsAutoSkipEnabled
    {
        get => _isAutoSkipEnabled;
        set
        {
            if (SetProperty(ref _isAutoSkipEnabled, value) && CanPersistSettings)
            {
                _runtimeTaskService.SetAutoSkipEnabled(value);
            }
        }
    }

    public string AutoBattleConfigurationSummary =>
        "分别配置普通、花种和传说精灵战斗的释放顺序，自定义动作可复用。";

    public AutoBattleEncounterRelievedActionOption? SelectedAutoBattleEncounterRelievedActionOption
    {
        get => _selectedAutoBattleEncounterRelievedActionOption;
        set
        {
            if (value is not null
                && SetProperty(ref _selectedAutoBattleEncounterRelievedActionOption, value))
            {
                SaveAutoBattleSettings();
                OnPropertyChanged(nameof(AutoBattleEncounterRelievedActionDescription));
            }
        }
    }

    public string AutoBattleEncounterRelievedActionDescription =>
        SelectedAutoBattleEncounterRelievedActionOption?.Description ?? string.Empty;

    private AutoBattleEncounterRelievedAction SelectedAutoBattleEncounterRelievedAction =>
        SelectedAutoBattleEncounterRelievedActionOption?.Action ?? AutoBattleEncounterRelievedAction.RecoverEnergy;

    public RealtimeViewModel(
        IRuntimeTaskService runtimeTaskService,
        IEncounterSeasonConfigService encounterSeasonConfigService,
        ISpiritCatalogService spiritCatalogService,
        ILocalSettingsService localSettingsService,
        IStatisticsService statisticsService,
        ILogger<RealtimeViewModel> logger)
    {
        _logger = logger;
        _runtimeTaskService = runtimeTaskService;
        _encounterSeasonConfigService = encounterSeasonConfigService;
        _spiritCatalogService = spiritCatalogService;
        _statisticsService = statisticsService;
        _localSettingsService = localSettingsService;
        SpiritCatalogSources = _spiritCatalogService.GetSources();
        _selectedSpiritCatalogSource = SpiritCatalogSources.FirstOrDefault();
        if (_selectedSpiritCatalogSource is not null)
        {
            _spiritCatalogSourceSummary = $"当前：{_selectedSpiritCatalogSource.Name}";
            _spiritCatalogSyncStatus = $"可手动同步 {_selectedSpiritCatalogSource.Name}";
        }

        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _runtimeTaskService.SettingsChanged += RuntimeTaskService_SettingsChanged;
        _isEncounterStatisticsEnabled = _runtimeTaskService.EncounterStatisticsEnabled;
        ApplyAutoBattleSettings(_runtimeTaskService.AutoBattleSettings);
    }

    public async Task LoadAsync()
    {
        await _runtimeTaskService.LoadSettingsAsync();
        ApplyRuntimeTaskSettings();
        await LoadSpiritCatalogSourceSelectionAsync();
        _hasLoadedSettings = true;
        await LoadSpiritCatalogSummaryAsync();
    }

    public async Task SyncSpiritCatalogAsync()
    {
        if (IsSpiritCatalogSyncing)
        {
            return;
        }

        IsSpiritCatalogSyncing = true;
        var source = SelectedSpiritCatalogSource ?? SpiritCatalogSources.FirstOrDefault();
        if (source is null)
        {
            SpiritCatalogSyncStatus = "同步失败：未配置图鉴源";
            IsSpiritCatalogSyncing = false;
            return;
        }

        SpiritCatalogSyncStatus = $"正在同步 {source.Name}";
        try
        {
            var progress = new Progress<SpiritCatalogSyncProgress>(UpdateSpiritCatalogSyncProgress);
            var document = await _spiritCatalogService.SyncAsync(source.Id, progress);
            ApplySpiritCatalogSummary(document);
            SpiritCatalogSyncStatus = $"同步完成：{document.Count} 个图鉴编号 · {document.Source.Name}";
            try
            {
                var count = await _statisticsService.RefreshTemporaryNamesAsync(document);
                if (count > 0) SpiritCatalogSyncStatus += $" · 已更新 {count} 组暂存名称，等待确认";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "图鉴已同步，但暂存记录的精灵名没有更新成功，可重新同步后再试");
                SpiritCatalogSyncStatus += $" · 暂存记录处理失败，可重新同步后重试：{ex.Message}";
            }
        }
        catch (Exception ex)
        {
            SpiritCatalogSyncStatus = $"同步失败：{ex.Message}";
        }
        finally
        {
            IsSpiritCatalogSyncing = false;
        }
    }

    private async Task LoadSpiritCatalogSummaryAsync()
    {
        try
        {
            var source = SelectedSpiritCatalogSource ?? SpiritCatalogSources.FirstOrDefault();
            if (source is null)
            {
                SpiritCatalogSummary = "未配置图鉴源";
                return;
            }

            var document = await _spiritCatalogService.LoadAsync(source.Id);
            ApplySpiritCatalogSummary(document);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取图鉴摘要失败，页面上显示为加载失败");
            SpiritCatalogSummary = "图鉴数据加载失败";
            SpiritCatalogSyncStatus = ex.Message;
        }
    }

    private void ApplySpiritCatalogSummary(SpiritCatalogDocument document)
    {
        SpiritCatalogSummary = document.Source.ScrapedAt == default
            ? $"{document.Count} 个图鉴编号 · 未同步"
            : $"{document.Count} 个图鉴编号 · {document.Source.ScrapedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
    }

    private async Task LoadSpiritCatalogSourceSelectionAsync()
    {
        try
        {
            var savedSourceId = await _localSettingsService.ReadSettingAsync<string>(SettingsKeys.SpiritCatalogSourceId);
            var source = ResolveSpiritCatalogSource(savedSourceId) ?? SpiritCatalogSources.FirstOrDefault();
            ApplySelectedSpiritCatalogSource(source, reloadSummary: false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取图鉴来源失败，已使用默认来源");
            ApplySelectedSpiritCatalogSource(SpiritCatalogSources.FirstOrDefault(), reloadSummary: false);
        }
    }

    private SpiritCatalogSourceOption? ResolveSpiritCatalogSource(string? sourceId)
    {
        return SpiritCatalogSources.FirstOrDefault(source =>
            string.Equals(source.Id, sourceId, StringComparison.OrdinalIgnoreCase));
    }

    private void ApplySelectedSpiritCatalogSource(
        SpiritCatalogSourceOption? source,
        bool reloadSummary)
    {
        if (source is null || !SetProperty(ref _selectedSpiritCatalogSource, source, nameof(SelectedSpiritCatalogSource)))
        {
            return;
        }

        OnPropertyChanged(nameof(SelectedSpiritCatalogSourceId));
        SpiritCatalogSourceSummary = $"当前：{source.Name}";
        if (!IsSpiritCatalogSyncing)
        {
            SpiritCatalogSyncStatus = $"可手动同步 {source.Name}";
        }

        if (CanPersistSettings)
        {
            _ = SaveSpiritCatalogSourceSelectionAsync(source.Id);
        }

        if (reloadSummary && _hasLoadedSettings)
        {
            _ = LoadSpiritCatalogSummaryAsync();
        }
    }

    private async Task SaveSpiritCatalogSourceSelectionAsync(string sourceId)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.SpiritCatalogSourceId, sourceId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存图鉴来源失败：{Source}", sourceId);
        }
    }

    private void UpdateSpiritCatalogSyncProgress(SpiritCatalogSyncProgress progress)
    {
        SpiritCatalogSyncStatus = progress.Total > 0
            ? $"{progress.Message}：{progress.Completed}/{progress.Total}"
            : progress.Message;
    }

    private bool CanPersistSettings => _hasLoadedSettings && !_isApplyingSettings;

    private void ApplyRuntimeTaskSettings()
    {
        _isApplyingSettings = true;
        try
        {
            _isEncounterStatisticsEnabled = _runtimeTaskService.EncounterStatisticsEnabled;
            OnPropertyChanged(nameof(IsEncounterStatisticsEnabled));
            ApplyAutoBattleSettings(_runtimeTaskService.AutoBattleSettings);
            IsAutoSkipEnabled = _runtimeTaskService.AutoSkipEnabled;
        }
        finally
        {
            _isApplyingSettings = false;
        }
    }

    private void RuntimeTaskService_SettingsChanged(object? sender, EventArgs e)
    {
        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            ApplyRuntimeTaskSettings();
            return;
        }

        _dispatcherQueue.TryEnqueue(ApplyRuntimeTaskSettings);
    }

    private void ApplyAutoBattleSettings(AutoBattleSettings settings)
    {
        _isAutoBattleEnabled = settings.IsEnabled;
        _selectedAutoBattleEncounterRelievedActionOption =
            FindAutoBattleEncounterRelievedActionOption(settings.EncounterRelievedAction);

        OnPropertyChanged(nameof(IsAutoBattleEnabled));
        OnPropertyChanged(nameof(SelectedAutoBattleEncounterRelievedActionOption));
        OnPropertyChanged(nameof(AutoBattleEncounterRelievedActionDescription));
    }

    private void SaveAutoBattleSettings()
    {
        if (CanPersistSettings)
        {
            var settings = _runtimeTaskService.AutoBattleSettings;
            settings.IsEnabled = IsAutoBattleEnabled;
            settings.EncounterRelievedAction = SelectedAutoBattleEncounterRelievedAction;
            _runtimeTaskService.SetAutoBattleSettings(settings);
        }
    }

    private AutoBattleEncounterRelievedActionOption FindAutoBattleEncounterRelievedActionOption(
        AutoBattleEncounterRelievedAction action)
    {
        return AutoBattleEncounterRelievedActionOptions.FirstOrDefault(option => option.Action == action)
            ?? AutoBattleEncounterRelievedActionOptions.First(option => option.Action == AutoBattleEncounterRelievedAction.RecoverEnergy);
    }
}

public sealed record AutoBattleEncounterRelievedActionOption(
    AutoBattleEncounterRelievedAction Action,
    string Name,
    string Description)
{
    public static IReadOnlyList<AutoBattleEncounterRelievedActionOption> CreateDefaultOptions()
    {
        return
        [
            new(
                AutoBattleEncounterRelievedAction.NoAction,
                "无操作",
                "识别到奇遇解除后不再按键，等待手动释放技能。"),
            new(
                AutoBattleEncounterRelievedAction.RecoverEnergy,
                "回能",
                "识别到奇遇解除后只按 X 回能，直到退出战斗。"),
            new(
                AutoBattleEncounterRelievedAction.ReleaseSkill,
                "战技",
                "不等待奇遇解除，始终按战斗配置释放技能。"),
            new(
                AutoBattleEncounterRelievedAction.Capture,
                "捕捉",
                "奇遇解除后按 W、1、Space 捕捉。可在战斗配置「捕捉筛选」中选择血脉和精灵名单。")
        ];
    }
}
