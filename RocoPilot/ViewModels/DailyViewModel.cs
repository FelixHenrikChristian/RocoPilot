using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Models.Runtime;

namespace RocoPilot.ViewModels;

public partial class DailyViewModel : ObservableObject
{
    private readonly IIndependentTaskService _tasks;
    private readonly ILocalSettingsService _settings;
    private readonly ILogger<DailyViewModel> _logger;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private bool _loaded;

    public ObservableCollection<DailyTaskItemViewModel> Items { get; } = [];

    public DailyTaskItemViewModel? GardeningTask => Items.FirstOrDefault(item => item.Kind == DailyTaskKind.Gardening);
    public bool CanSelectGardenSeed => CanReorder && !ReuseEquippedSeed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectGardenSeed))]
    public partial bool ReuseEquippedSeed { get; set; }

    [ObservableProperty]
    public partial string? GardenSeed { get; set; }

    [ObservableProperty]
    public partial int SeedCountIndex { get; set; }

    public DailyTaskItemViewModel? SaleTask => Items.FirstOrDefault(item => item.Kind == DailyTaskKind.Sell);
    public IReadOnlyList<string> SaleFlowers => IndependentTaskSettings.SaleFlowers;

    [ObservableProperty]
    public partial string? SelectedSaleFlower { get; set; }

    [ObservableProperty]
    public partial double SaleQuantity { get; set; }

    public DailyTaskItemViewModel? FlowerSeedTask => Items.FirstOrDefault(item => item.Kind == DailyTaskKind.FlowerSeedChallenge);
    public DailyTaskItemViewModel? LegendaryTask => Items.FirstOrDefault(item => item.Kind == DailyTaskKind.LegendaryChallenge);
    public DailyTaskItemViewModel? StaminaCraftingTask => Items.FirstOrDefault(item => item.Kind == DailyTaskKind.StaminaCrafting);
    public DailyTaskItemViewModel? EveningRestTask => Items.FirstOrDefault(item => item.Kind == DailyTaskKind.EveningRest);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartButtonText))]
    [NotifyPropertyChangedFor(nameof(StartButtonLabel))]
    [NotifyPropertyChangedFor(nameof(StartButtonGlyph))]
    public partial bool IsRunning { get; set; }

    /// <summary>清单标题下的一行说明：启用了几项，或正在执行第几项。</summary>
    [ObservableProperty]
    public partial string ListSummary { get; set; } = string.Empty;

    /// <summary>已启用的任务都没有可配置的参数，右侧显示空状态。</summary>
    [ObservableProperty]
    public partial bool IsConfigurationEmpty { get; set; }

    [ObservableProperty]
    public partial bool CanStartOrStop { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectGardenSeed))]
    public partial bool CanReorder { get; set; }

    [ObservableProperty]
    public partial string? SelectedLegendaryTarget { get; set; }

    [ObservableProperty]
    public partial int SelectedLegendaryDifficultyIndex { get; set; }

    [ObservableProperty]
    public partial double LegendaryChallengeRunCount { get; set; }

    [ObservableProperty]
    public partial FlowerSeedOption? SelectedFlowerSeed { get; set; }

    [ObservableProperty]
    public partial double FlowerSeedRunCount { get; set; }

    /// <summary>体力合成目标：0 赛季球，1 凝练印记。</summary>
    [ObservableProperty]
    public partial int StaminaCraftingTargetIndex { get; set; }

    /// <summary>晚风小憩星光阈值（0-1200），达到或超过此值即提前结束挂机。</summary>
    [ObservableProperty]
    public partial double EveningRestStarlightThreshold { get; set; }

    public event EventHandler<string>? NoticeRequested;
    public event EventHandler? ConfigurationOrderChanged;

    public static bool HasConfiguration(DailyTaskKind kind) => kind is
        DailyTaskKind.StaminaCrafting
        or DailyTaskKind.FlowerSeedChallenge
        or DailyTaskKind.LegendaryChallenge
        or DailyTaskKind.Gardening
        or DailyTaskKind.Sell
        or DailyTaskKind.EveningRest;

    /// <summary>按左侧清单当前顺序排列的全部可配置任务，供右侧配置卡片同步排序。</summary>
    public IReadOnlyList<DailyTaskKind> OrderedConfigurableKinds =>
        Items.Where(item => HasConfiguration(item.Kind))
            .Select(item => item.Kind)
            .ToArray();

    /// <summary>按左侧清单当前顺序排列且已启用的可配置任务。</summary>
    public IReadOnlyList<DailyTaskKind> EnabledConfigurableKinds =>
        Items.Where(item => item.IsEnabled && item.IsAvailable && HasConfiguration(item.Kind))
            .Select(item => item.Kind)
            .ToArray();

    public string StartButtonText => IsRunning ? "停止任务" : "开始每日";
    public string StartButtonLabel => IsRunning ? "停止" : "启动";
    public string StartButtonGlyph => IsRunning ? "\uF2D9" : "\uE768";

    public DailyViewModel(IIndependentTaskService tasks, ILocalSettingsService settings, ILogger<DailyViewModel> logger)
    {
        _tasks = tasks;
        _settings = settings;
        _logger = logger;
        _tasks.StateChanged += Tasks_StateChanged;
        Items.CollectionChanged += Items_CollectionChanged;
    }

    public async Task LoadAsync()
    {
        await _tasks.LoadSettingsAsync();
        if (!_loaded)
        {
            DailyTaskSettings? saved = null;
            try
            {
                saved = await _settings.ReadSettingAsync<DailyTaskSettings>(SettingsKeys.DailyTaskSettings);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取每日清单失败，已使用默认清单");
                NoticeRequested?.Invoke(this, "读取每日清单失败，已使用默认清单。");
            }

            Apply(saved ?? new(), _tasks.Settings);
        }

        Refresh();
    }

    private void Apply(DailyTaskSettings settings, IndependentTaskSettings defaults)
    {
        _loaded = false;
        foreach (var item in Items) item.PropertyChanged -= Item_PropertyChanged;
        Items.Clear();
        foreach (var entry in settings.Normalize().Tasks)
        {
            var item = new DailyTaskItemViewModel(entry.Kind);
            item.IsEnabled = item.IsAvailable && entry.IsEnabled;
            item.PropertyChanged += Item_PropertyChanged;
            Items.Add(item);
        }

        var challenges = (settings.Challenges ?? defaults).Normalize(_tasks.LegendaryTargets);
        ReuseEquippedSeed = challenges.ReuseEquippedSeed;
        GardenSeed = challenges.GardenSeed;
        SeedCountIndex = challenges.SeedsPerPlot - 1;
        OnPropertyChanged(nameof(GardeningTask));
        SelectedSaleFlower = challenges.SaleFlower;
        SaleQuantity = challenges.SaleQuantity;
        OnPropertyChanged(nameof(SaleTask));
        SelectedLegendaryTarget = challenges.LegendaryTargetName;
        SelectedLegendaryDifficultyIndex = challenges.LegendaryDifficulty - 1;
        LegendaryChallengeRunCount = challenges.LegendaryChallengeRunCount;
        SelectedFlowerSeed = _tasks.Settings.FlowerSeedOptions.FirstOrDefault(o => o.Number == challenges.FlowerSeedTargetNumber);
        FlowerSeedRunCount = challenges.FlowerSeedRunCount;
        StaminaCraftingTargetIndex = (int)challenges.StaminaCraftingProduct;
        EveningRestStarlightThreshold = challenges.EveningRestStarlightThreshold;
        OnPropertyChanged(nameof(FlowerSeedTask));
        OnPropertyChanged(nameof(LegendaryTask));
        OnPropertyChanged(nameof(StaminaCraftingTask));
        OnPropertyChanged(nameof(EveningRestTask));
        _loaded = true;
        ConfigurationOrderChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool CanReset() => _loaded && !_tasks.IsRunning;

    [RelayCommand(CanExecute = nameof(CanReset))]
    private async Task ResetAsync()
    {
        Apply(new(), IndependentTaskSettings.CreateDefault());
        Refresh();
        await SaveAsync();
    }

    private IndependentTaskSettings ChallengeSnapshot() => new()
    {
        ReuseEquippedSeed = ReuseEquippedSeed,
        GardenSeed = GardenSeed ?? string.Empty,
        SeedsPerPlot = SeedCountIndex + 1,
        SaleFlower = SelectedSaleFlower ?? string.Empty,
        SaleQuantity = SaleQuantity >= 1 && SaleQuantity <= int.MaxValue && SaleQuantity == Math.Truncate(SaleQuantity)
            ? (int)SaleQuantity : 0,
        LegendaryTargetName = SelectedLegendaryTarget ?? string.Empty,
        LegendaryDifficulty = SelectedLegendaryDifficultyIndex + 1,
        LegendaryChallengeRunCount = TasksViewModel.ToRunCount(LegendaryChallengeRunCount, IndependentTaskSettings.DefaultLegendaryChallengeRunCount),
        FlowerSeedTargetNumber = SelectedFlowerSeed?.Number ?? 0,
        FlowerSeedRunCount = TasksViewModel.ToRunCount(FlowerSeedRunCount, IndependentTaskSettings.DefaultFlowerSeedRunCount),
        StaminaCraftingProduct = StaminaCraftingTargetIndex == (int)StaminaCraftingProductKind.CondensedMark
            ? StaminaCraftingProductKind.CondensedMark
            : StaminaCraftingProductKind.SeasonBall,
        EveningRestStarlightThreshold = Math.Clamp(
            TasksViewModel.ToRunCount(EveningRestStarlightThreshold, IndependentTaskSettings.DefaultEveningRestStarlightThreshold),
            IndependentTaskSettings.MinimumEveningRestStarlightThreshold,
            IndependentTaskSettings.MaximumEveningRestStarlightThreshold)
    };

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loaded && e.PropertyName is nameof(SelectedLegendaryTarget) or nameof(SelectedLegendaryDifficultyIndex)
            or nameof(LegendaryChallengeRunCount) or nameof(SelectedFlowerSeed) or nameof(FlowerSeedRunCount)
            or nameof(StaminaCraftingTargetIndex) or nameof(EveningRestStarlightThreshold)
            or nameof(ReuseEquippedSeed) or nameof(GardenSeed) or nameof(SeedCountIndex)
            or nameof(SelectedSaleFlower) or nameof(SaleQuantity))
            _ = SaveAsync();
    }

    [RelayCommand]
    private async Task ToggleRunAsync()
    {
        if (_tasks.IsDailyRunning)
        {
            await _tasks.StopAsync();
        }
        else
        {
            var kinds = Items.Where(item => item.IsEnabled && item.IsAvailable)
                .Select(item => item.TaskKind!.Value).ToArray();
            var result = await _tasks.StartDailyAsync(kinds, ChallengeSnapshot());
            if (!result.Success) NoticeRequested?.Invoke(this, result.Message);
        }

        Refresh();
    }

    private void Items_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // ListView 原生拖动排序先移除再插入；清单成员固定，加载后的插入即代表一次排序完成。
        if (!_loaded || e.Action is not (NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Move)) return;
        Refresh();
        ConfigurationOrderChanged?.Invoke(this, EventArgs.Empty);
        _ = SaveAsync();
    }

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DailyTaskItemViewModel.IsEnabled)) return;
        Refresh();
        _ = SaveAsync();
    }

    private async Task SaveAsync()
    {
        var snapshot = new DailyTaskSettings
        {
            Challenges = ChallengeSnapshot(),
            Tasks = Items.Select(item => new DailyTaskEntry(item.Kind, item.IsEnabled)).ToList()
        };
        await _saveLock.WaitAsync();
        try
        {
            await _settings.SaveSettingAsync(SettingsKeys.DailyTaskSettings, snapshot);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存每日清单失败，本次修改重启后可能丢失");
            NoticeRequested?.Invoke(this, "每日清单保存失败，重新启动后可能丢失此次修改。");
        }
        finally { _saveLock.Release(); }
    }

    private void Tasks_StateChanged(object? sender, EventArgs e)
    {
        if (_uiContext is null || _uiContext == SynchronizationContext.Current) Refresh();
        else _uiContext.Post(_ => Refresh(), null);
    }

    private void Refresh()
    {
        ResetCommand.NotifyCanExecuteChanged();
        if (_loaded && !string.IsNullOrEmpty(SelectedLegendaryTarget)
            && !_tasks.LegendaryTargets.Contains(SelectedLegendaryTarget))
        {
            SelectedLegendaryTarget = string.Empty;
        }
        if (_loaded && SelectedFlowerSeed is { } selectedFlowerSeed)
        {
            var matched = _tasks.Settings.FlowerSeedOptions.FirstOrDefault(o => o.Number == selectedFlowerSeed.Number);
            if (!Equals(matched, selectedFlowerSeed))
            {
                SelectedFlowerSeed = matched;
            }
        }
        IsRunning = _tasks.IsDailyRunning;
        var enabledItems = Items.Where(item => item.IsEnabled && item.IsAvailable).ToList();
        var enabled = enabledItems.Count;
        CanStartOrStop = _loaded && (IsRunning || !_tasks.IsRunning && enabled > 0);
        CanReorder = _loaded && !_tasks.IsRunning;
        var runningKind = IsRunning ? _tasks.RunningTaskKind : null;
        foreach (var item in Items)
        {
            item.CanToggle = item.IsAvailable && !_tasks.IsRunning;
            item.IsRunning = runningKind is not null && item.IsEnabled && item.TaskKind == runningKind;
        }

        // 运行期间不能改顺序和开关，已启用的项就是本轮要执行的清单。
        var runningIndex = enabledItems.FindIndex(item => item.IsRunning);
        ListSummary = !_loaded ? string.Empty
            : IsRunning ? runningIndex >= 0 ? $"正在执行第 {runningIndex + 1} / {enabled} 项" : "正在执行"
            : _tasks.IsRunning ? "其他任务运行中"
            : enabled == 0 ? "未启用任务"
            : $"已启用 {enabled} 项";
        IsConfigurationEmpty = _loaded && !enabledItems.Any(item => HasConfiguration(item.Kind));
    }
}
