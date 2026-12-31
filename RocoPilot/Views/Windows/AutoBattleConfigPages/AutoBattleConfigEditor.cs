using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Microsoft.UI.Xaml;

using RocoPilot.Contracts.Services;
using RocoPilot.Models.Runtime;
using RocoPilot.Models.Spirits;
using RocoPilot.Services.Spirits;

namespace RocoPilot.Views.Windows.AutoBattleConfigPages;

internal sealed class AutoBattleConfigEditor : ObservableObject
{
    private const string SkillPlaceholder = "{skill}";

    private readonly IKeyboardInputService _keyboardInputService;
    private readonly HashSet<AutoBattlePresetEditorItem> _observedPresets = [];

    internal IKeyboardInputService KeyboardInputService => _keyboardInputService;

    public SpiritCaptureFilterSettings SpiritCaptureFilter { get; private set; } = new();

    public void AddSpiritChain(SpiritCatalogItem selected, IReadOnlyList<SpiritCatalogItem> catalog)
    {
        var chains = EditableSpiritChains();
        if (chains is null) return;

        var id = GetSpiritChainId(selected);
        var members = string.IsNullOrEmpty(selected.ChainId)
            ? catalog.Where(item => item.Name == selected.Name || selected.EvolutionChainNames.Contains(item.Name))
            : catalog.Where(item => item.ChainId == selected.ChainId);
        // 保留各形态原名，同时收录名称识别实际返回的图鉴显示名。
        var names = selected.EvolutionChainNames.Concat(members.SelectMany(item =>
                new[] { item.Name, SpiritCatalogIndex.BuildDisplayName(item) }))
            .Append(selected.Name).Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var existing = chains.FindIndex(chain => chain.Id == id);
        var chain = new SpiritCaptureChain { Id = id, Names = names };
        if (existing < 0) chains.Add(chain);
        else chains[existing] = chain;
    }

    /// <summary>名单按进化链去重用的标识；图鉴缺链编号时退回到链上第一个名字。</summary>
    internal static string GetSpiritChainId(SpiritCatalogItem item) => string.IsNullOrEmpty(item.ChainId)
        ? item.EvolutionChainNames?.FirstOrDefault() ?? item.Name : item.ChainId;

    public void RemoveSpiritChain(SpiritCaptureChain chain) => EditableSpiritChains()?.Remove(chain);

    private List<SpiritCaptureChain>? EditableSpiritChains() => SpiritCaptureFilter.Mode switch
    {
        SpiritCaptureListMode.Blacklist => SpiritCaptureFilter.Blacklist,
        SpiritCaptureListMode.Whitelist => SpiritCaptureFilter.Whitelist,
        _ => null
    };

    /// <summary>三种战斗类型各管各的配置，互不干扰。普通战斗无出招队列，跳过步骤仅展示不执行。</summary>
    public AutoBattleReleaseConfigSet NormalConfigs { get; } = new(supportsSkipTurn: false);

    public AutoBattleReleaseConfigSet FlowerSeedConfigs { get; } = new(supportsSkipTurn: true);

    public AutoBattleReleaseConfigSet LegendaryConfigs { get; } = new(supportsSkipTurn: true);

    public ObservableCollection<AutoBattlePresetEditorItem> SharedPresetItems
    {
        get;
    } = [];

    private bool _bloodlineCaptureFilterEnabled = true;
    private bool _captureBloodlineQiYi = true;
    private bool _captureBloodlineHunXue;
    private bool _captureBloodlineWuRan = true;
    private bool _captureBloodlineNormal;
    private bool _captureBloodlineUnrecognized = true;

    public bool BloodlineCaptureFilterEnabled
    {
        get => _bloodlineCaptureFilterEnabled;
        set
        {
            if (SetProperty(ref _bloodlineCaptureFilterEnabled, value))
            {
                OnPropertyChanged(nameof(BloodlineCaptureFilterOptionsEnabled));
                OnPropertyChanged(nameof(BloodlineCaptureFilterSummary));
            }
        }
    }

    public bool CaptureBloodlineQiYi
    {
        get => _captureBloodlineQiYi;
        set
        {
            if (SetProperty(ref _captureBloodlineQiYi, value))
            {
                OnPropertyChanged(nameof(BloodlineCaptureFilterSummary));
            }
        }
    }

    public bool CaptureBloodlineHunXue
    {
        get => _captureBloodlineHunXue;
        set
        {
            if (SetProperty(ref _captureBloodlineHunXue, value))
            {
                OnPropertyChanged(nameof(CaptureBloodlineNormalOrHunXue));
                OnPropertyChanged(nameof(BloodlineCaptureFilterSummary));
            }
        }
    }

    public bool CaptureBloodlineWuRan
    {
        get => _captureBloodlineWuRan;
        set
        {
            if (SetProperty(ref _captureBloodlineWuRan, value))
            {
                OnPropertyChanged(nameof(BloodlineCaptureFilterSummary));
            }
        }
    }

    public bool CaptureBloodlineNormal
    {
        get => _captureBloodlineNormal;
        set
        {
            if (SetProperty(ref _captureBloodlineNormal, value))
            {
                OnPropertyChanged(nameof(CaptureBloodlineNormalOrHunXue));
                OnPropertyChanged(nameof(BloodlineCaptureFilterSummary));
            }
        }
    }

    /// <summary>
    /// 界面合并开关：S6 战斗内无法区分普通与混血，合并展示并同步写入底层两个字段，保留未来拆回独立选项的能力。
    /// </summary>
    public bool CaptureBloodlineNormalOrHunXue
    {
        get => _captureBloodlineNormal || _captureBloodlineHunXue;
        set
        {
            var changed = SetProperty(ref _captureBloodlineNormal, value, nameof(CaptureBloodlineNormal));
            if (SetProperty(ref _captureBloodlineHunXue, value, nameof(CaptureBloodlineHunXue)))
            {
                changed = true;
            }

            if (changed)
            {
                OnPropertyChanged(nameof(CaptureBloodlineNormalOrHunXue));
                OnPropertyChanged(nameof(BloodlineCaptureFilterSummary));
            }
        }
    }

    public bool CaptureBloodlineUnrecognized
    {
        get => _captureBloodlineUnrecognized;
        set
        {
            if (SetProperty(ref _captureBloodlineUnrecognized, value))
            {
                OnPropertyChanged(nameof(BloodlineCaptureFilterSummary));
            }
        }
    }

    public bool BloodlineCaptureFilterOptionsEnabled => BloodlineCaptureFilterEnabled;

    public string BloodlineCaptureFilterSummary
    {
        get
        {
            if (!BloodlineCaptureFilterEnabled)
            {
                return "已关闭：奇遇解除选择捕捉时不按血脉筛选";
            }

            var selected = new List<string>();
            if (CaptureBloodlineQiYi)
            {
                selected.Add("奇异");
            }

            if (CaptureBloodlineWuRan)
            {
                selected.Add("污染");
            }

            if (CaptureBloodlineNormalOrHunXue)
            {
                selected.Add("普通/混血");
            }

            if (CaptureBloodlineUnrecognized)
            {
                selected.Add("未识别");
            }

            return selected.Count == 0
                ? "已启用：不捕捉任何血脉，一律释放战技"
                : $"已启用：仅捕捉 {string.Join("、", selected)}";
        }
    }

    public Visibility SharedPresetEmptyVisibility => SharedPresetItems.Count == 0
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility SharedPresetListVisibility => SharedPresetItems.Count > 0
        ? Visibility.Visible
        : Visibility.Collapsed;

    public string SharedPresetSummary => SharedPresetItems.Count == 0
        ? "尚未创建自定义动作"
        : $"已创建 {SharedPresetItems.Count} 个自定义动作";

    public AutoBattleConfigEditor(
        AutoBattleSettings settings,
        IKeyboardInputService keyboardInputService)
    {
        _keyboardInputService = keyboardInputService;

        SharedPresetItems.CollectionChanged += SharedPresetItems_CollectionChanged;

        LoadSettings(AutoBattleSettingsRules.Normalize(settings));
    }

    public void AddSharedPreset()
    {
        AddSharedPreset($"动作 {SharedPresetItems.Count + 1}", "1");
    }

    public void AddSharedPreset(string name, string sequence)
    {
        SharedPresetItems.Add(new AutoBattlePresetEditorItem
        {
            Name = name,
            Sequence = sequence
        });
    }

    /// <summary>导入的配置加入指定战斗类型的列表并选中；名称为空时取默认「配置x」。</summary>
    public AutoBattleReleaseConfigEditorItem AddImportedConfig(
        AutoBattleReleaseConfigSet set,
        AutoBattleReleaseConfig config)
    {
        var item = set.AddConfig(string.IsNullOrWhiteSpace(config.Name) ? null : config.Name);
        item.Sequence.Items.Clear();
        foreach (var step in config.Steps)
        {
            item.Sequence.Items.Add(CreateReleaseEditorItem(
                step,
                AutoBattleSettings.DefaultTurnSequence,
                set.SupportsSkipTurn));
        }

        return item;
    }

    public void RemoveSharedPreset(AutoBattlePresetEditorItem preset)
    {
        SharedPresetItems.Remove(preset);
    }

    public bool TryInsertSharedPreset(
        AutoBattlePresetEditorItem preset,
        AutoBattleReleaseSequenceEditor releaseEditor,
        out AutoBattleConfigValidationError error)
    {
        if (!TryValidateNamedSequence(
                preset.Name,
                preset.Sequence,
                "自定义动作",
                AutoBattleConfigSection.SharedSequences,
                out error))
        {
            return false;
        }

        releaseEditor.Items.Add(AutoBattleReleaseEditorItem.CreateCustom(
            preset.Name.Trim(),
            preset.Sequence.Trim(),
            preset.Id));
        return true;
    }

    public bool TryBuildSettings(
        AutoBattleSettings source,
        out AutoBattleSettings settings,
        out AutoBattleConfigValidationError error)
    {
        settings = source.Clone();

        if (!TryBuildReleaseConfigs(
                NormalConfigs,
                "普通战斗",
                AutoBattleConfigSection.Normal,
                out var normalConfigs,
                out var normalSelectedId,
                out var releaseSequence,
                out error))
        {
            return false;
        }

        if (!TryBuildReleaseConfigs(
                FlowerSeedConfigs,
                "花种战斗",
                AutoBattleConfigSection.FlowerSeed,
                out var flowerSeedConfigs,
                out var flowerSeedSelectedId,
                out var flowerSeedReleaseSequence,
                out error))
        {
            return false;
        }

        if (!TryBuildReleaseConfigs(
                LegendaryConfigs,
                "传说精灵战斗",
                AutoBattleConfigSection.Legendary,
                out var legendaryConfigs,
                out var legendarySelectedId,
                out var legendaryReleaseSequence,
                out error))
        {
            return false;
        }

        var presets = new List<AutoBattleTurnSequencePreset>();
        foreach (var preset in SharedPresetItems)
        {
            var name = preset.Name.Trim();
            var sequence = preset.Sequence.Trim();
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(sequence))
            {
                continue;
            }

            if (!TryValidateNamedSequence(
                    name,
                    sequence,
                    "自定义动作",
                    AutoBattleConfigSection.SharedSequences,
                    out error))
            {
                return false;
            }

            presets.Add(new AutoBattleTurnSequencePreset
            {
                Id = preset.Id,
                Name = name,
                Sequence = sequence
            });
        }

        settings.RoundOrder = BuildRoundOrder(releaseSequence);
        settings.TurnSequence = AutoBattleSettings.DefaultTurnSequence;
        settings.ReleaseSequence = releaseSequence;
        settings.FlowerSeedReleaseSequence = flowerSeedReleaseSequence;
        settings.LegendaryReleaseSequence = legendaryReleaseSequence;
        settings.NormalReleaseConfigs = normalConfigs;
        settings.SelectedNormalReleaseConfigId = normalSelectedId;
        settings.FlowerSeedReleaseConfigs = flowerSeedConfigs;
        settings.SelectedFlowerSeedReleaseConfigId = flowerSeedSelectedId;
        settings.LegendaryReleaseConfigs = legendaryConfigs;
        settings.SelectedLegendaryReleaseConfigId = legendarySelectedId;
        settings.TurnSequencePresets = presets;
        settings.SpiritCaptureFilter = SpiritCaptureFilter.Clone();
        settings.BloodlineCaptureFilter = new BloodlineCaptureFilterSettings
        {
            IsEnabled = BloodlineCaptureFilterEnabled,
            CaptureQiYi = CaptureBloodlineQiYi,
            CaptureHunXue = CaptureBloodlineHunXue,
            CaptureWuRan = CaptureBloodlineWuRan,
            CaptureNormal = CaptureBloodlineNormal,
            CaptureUnrecognized = CaptureBloodlineUnrecognized
        };
        error = default;
        return true;
    }

    private void LoadSettings(AutoBattleSettings settings)
    {
        SpiritCaptureFilter = settings.SpiritCaptureFilter;
        LoadReleaseConfigs(
            settings.NormalReleaseConfigs,
            settings.SelectedNormalReleaseConfigId,
            NormalConfigs,
            settings.TurnSequence);
        LoadReleaseConfigs(
            settings.FlowerSeedReleaseConfigs,
            settings.SelectedFlowerSeedReleaseConfigId,
            FlowerSeedConfigs,
            AutoBattleSettings.DefaultTurnSequence);
        LoadReleaseConfigs(
            settings.LegendaryReleaseConfigs,
            settings.SelectedLegendaryReleaseConfigId,
            LegendaryConfigs,
            AutoBattleSettings.DefaultTurnSequence);

        foreach (var preset in settings.TurnSequencePresets ?? [])
        {
            SharedPresetItems.Add(new AutoBattlePresetEditorItem
            {
                Id = preset.Id,
                Name = preset.Name,
                Sequence = preset.Sequence
            });
        }

        var bloodlineFilter = settings.BloodlineCaptureFilter
            ?? BloodlineCaptureFilterSettings.CreateDefault();
        BloodlineCaptureFilterEnabled = bloodlineFilter.IsEnabled;
        CaptureBloodlineQiYi = bloodlineFilter.CaptureQiYi;
        CaptureBloodlineHunXue = bloodlineFilter.CaptureHunXue;
        CaptureBloodlineWuRan = bloodlineFilter.CaptureWuRan;
        CaptureBloodlineNormal = bloodlineFilter.CaptureNormal;
        CaptureBloodlineUnrecognized = bloodlineFilter.CaptureUnrecognized;
    }

    private static void LoadReleaseConfigs(
        IEnumerable<AutoBattleReleaseConfig> configs,
        string selectedId,
        AutoBattleReleaseConfigSet set,
        string turnSequence)
    {
        foreach (var config in configs)
        {
            var item = new AutoBattleReleaseConfigEditorItem(set.SupportsSkipTurn)
            {
                Id = config.Id,
                Name = config.Name
            };
            foreach (var step in config.Steps)
            {
                item.Sequence.Items.Add(CreateReleaseEditorItem(step, turnSequence, set.SupportsSkipTurn));
            }

            set.Items.Add(item);
        }

        set.Selected = set.Items.FirstOrDefault(item => item.Id == selectedId) ?? set.Items[0];
    }

    /// <summary>构建某战斗类型的配置列表；返回选中配置的步骤作为该类型的运行时扁平序列。</summary>
    private bool TryBuildReleaseConfigs(
        AutoBattleReleaseConfigSet set,
        string battleTypeName,
        AutoBattleConfigSection section,
        out List<AutoBattleReleaseConfig> configs,
        out string selectedConfigId,
        out List<AutoBattleReleaseStep> selectedSteps,
        out AutoBattleConfigValidationError error)
    {
        configs = [];
        selectedSteps = [];
        selectedConfigId = string.Empty;
        if (set.Items.Count == 0)
        {
            error = new AutoBattleConfigValidationError(
                "配置为空",
                $"请为{battleTypeName}至少保留一个配置。",
                section);
            return false;
        }

        foreach (var item in set.Items)
        {
            var name = item.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                error = new AutoBattleConfigValidationError(
                    "配置名称为空",
                    $"请为{battleTypeName}的配置填写名称。",
                    section);
                return false;
            }

            if (!item.Sequence.Items.Any(step => section != AutoBattleConfigSection.Normal || !step.IsSkipStep))
            {
                error = new AutoBattleConfigValidationError(
                    "释放顺序为空",
                    $"请为{battleTypeName}的配置「{name}」至少保留一个可执行的释放动作。",
                    section);
                return false;
            }

            if (!TryBuildReleaseSequence(
                    item.Sequence.Items,
                    battleTypeName,
                    section,
                    out var steps,
                    out error))
            {
                return false;
            }

            configs.Add(new AutoBattleReleaseConfig
            {
                Id = item.Id,
                Name = name,
                Steps = steps
            });
        }

        var selected = set.Selected ?? set.Items[0];
        // out 参数不能被 lambda 捕获，先拷贝到局部变量。
        var selectedId = selected.Id;
        selectedConfigId = selectedId;
        selectedSteps = configs
            .First(config => config.Id == selectedId)
            .Steps.Select(step => step.Clone())
            .ToList();
        error = default;
        return true;
    }

    private bool TryBuildReleaseSequence(
        IReadOnlyCollection<AutoBattleReleaseEditorItem> editorItems,
        string battleTypeName,
        AutoBattleConfigSection section,
        out List<AutoBattleReleaseStep> releaseSequence,
        out AutoBattleConfigValidationError error)
    {
        releaseSequence = [];
        if (editorItems.Count == 0)
        {
            error = new AutoBattleConfigValidationError(
                "释放顺序为空",
                $"请为{battleTypeName}至少保留一个释放动作。",
                section);
            return false;
        }

        foreach (var item in editorItems)
        {
            if (item.IsCustom)
            {
                if (!TryValidateNamedSequence(
                        item.Name,
                        item.Sequence,
                        item.DisplayText,
                        SharedPresetItems.Any(preset => preset.Id == item.PresetId)
                            ? AutoBattleConfigSection.SharedSequences
                            : section,
                        out error))
                {
                    return false;
                }

                releaseSequence.Add(AutoBattleReleaseStep.CreateCustom(
                    item.Name.Trim(),
                    item.Sequence.Trim(),
                    item.PresetId));
                continue;
            }

            releaseSequence.Add(AutoBattleReleaseStep.CreateSkill(item.SkillKey));
        }

        error = default;
        return true;
    }

    private bool TryValidateNamedSequence(
        string name,
        string sequence,
        string label,
        AutoBattleConfigSection section,
        out AutoBattleConfigValidationError error)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            error = new AutoBattleConfigValidationError(
                "名称为空",
                $"{label}需要填写名称。",
                section);
            return false;
        }

        if (string.IsNullOrWhiteSpace(sequence))
        {
            error = new AutoBattleConfigValidationError(
                "按键序列为空",
                $"{label}需要填写按键序列。",
                section);
            return false;
        }

        if (sequence.Contains(SkillPlaceholder, StringComparison.OrdinalIgnoreCase))
        {
            error = new AutoBattleConfigValidationError(
                "按键序列无效",
                "请写入实际按键，例如 1, Space。",
                section);
            return false;
        }

        if (!_keyboardInputService.TryParseSequence(sequence, out _, out var parseError))
        {
            error = new AutoBattleConfigValidationError(
                "按键序列无效",
                parseError,
                section);
            return false;
        }

        error = default;
        return true;
    }

    private void SharedPresetItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var removed in _observedPresets.Where(preset => !SharedPresetItems.Contains(preset)).ToArray())
        {
            removed.PropertyChanged -= SharedPreset_PropertyChanged;
            _observedPresets.Remove(removed);
        }

        foreach (var preset in SharedPresetItems)
        {
            if (_observedPresets.Add(preset))
            {
                preset.PropertyChanged += SharedPreset_PropertyChanged;
            }
        }

        OnPropertyChanged(nameof(SharedPresetEmptyVisibility));
        OnPropertyChanged(nameof(SharedPresetListVisibility));
        OnPropertyChanged(nameof(SharedPresetSummary));
    }

    private void SharedPreset_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not AutoBattlePresetEditorItem preset)
        {
            return;
        }

        foreach (var set in new[] { NormalConfigs, FlowerSeedConfigs, LegendaryConfigs })
        {
            foreach (var item in set.Items)
            {
                item.Sequence.UpdatePreset(preset);
            }
        }
    }

    private static AutoBattleReleaseEditorItem CreateReleaseEditorItem(
        AutoBattleReleaseStep step,
        string turnSequence,
        bool supportsSkipTurn)
    {
        if (step.IsCustom)
        {
            return AutoBattleReleaseEditorItem.CreateCustom(step.Name, step.Sequence, step.PresetId);
        }

        var skillKey = AutoBattleSettingsRules.NormalizeSkillKey(step.SkillKey) ?? "1";
        if (!string.IsNullOrWhiteSpace(turnSequence)
            && !string.Equals(
                turnSequence.Trim(),
                AutoBattleSettings.DefaultTurnSequence,
                StringComparison.Ordinal))
        {
            return AutoBattleReleaseEditorItem.CreateCustom(
                skillKey,
                AutoBattleSettingsRules.BuildTurnSequence(turnSequence, skillKey));
        }

        return AutoBattleReleaseEditorItem.CreateSkill(
            skillKey,
            skipIgnored: !supportsSkipTurn && skillKey == RocoPilot.Core.Battle.AutoBattleSettingsRules.SkipTurnSkillKey);
    }

    private static string BuildRoundOrder(IEnumerable<AutoBattleReleaseStep> releaseSequence)
    {
        var skillKeys = releaseSequence
            .Where(step => !step.IsCustom)
            .Select(step => step.SkillKey)
            .Where(skillKey => AutoBattleSettingsRules.NormalizeSkillKey(skillKey) is not null)
            .ToArray();

        return skillKeys.Length == 0
            ? AutoBattleSettings.DefaultRoundOrder
            : string.Join(", ", skillKeys);
    }

}

internal sealed class AutoBattleReleaseSequenceEditor : ObservableObject
{
    private readonly bool _supportsSkipTurn;

    public ObservableCollection<AutoBattleReleaseEditorItem> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    public Visibility EmptyVisibility => Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public string Summary => Items.Count == 0
        ? "未配置释放顺序"
        : $"{string.Join(" → ", Items.Take(8).Select(item => item.DisplayText))} · "
            + (Items.Count > 8 ? $"等 {Items.Count} 步" : $"{Items.Count} 步");

    /// <param name="supportsSkipTurn">普通战斗传 false：跳过步骤仅展示并标注执行时忽略。</param>
    public AutoBattleReleaseSequenceEditor(bool supportsSkipTurn)
    {
        _supportsSkipTurn = supportsSkipTurn;
        Items.CollectionChanged += Items_CollectionChanged;
    }

    public void AppendSkill(string? skillKey)
    {
        if (AutoBattleSettingsRules.NormalizeSkillKey(skillKey) is { } key)
        {
            Items.Add(AutoBattleReleaseEditorItem.CreateSkill(
                key,
                skipIgnored: !_supportsSkipTurn
                    && key == RocoPilot.Core.Battle.AutoBattleSettingsRules.SkipTurnSkillKey));
        }
    }

    public void UpdatePreset(AutoBattlePresetEditorItem preset)
    {
        foreach (var item in Items.Where(item => item.PresetId == preset.Id))
        {
            item.UpdatePresetValues(preset.Name, preset.Sequence);
        }

        OnPropertyChanged(nameof(Summary));
    }

    private void Items_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        for (var index = 0; index < Items.Count; index++)
        {
            Items[index].Position = index + 1;
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(EmptyVisibility));
        OnPropertyChanged(nameof(Summary));
    }
}

internal enum AutoBattleConfigSection
{
    Normal,
    FlowerSeed,
    Legendary,
    SharedSequences,
    BloodlineCapture
}

internal readonly record struct AutoBattleConfigValidationError(
    string Title,
    string Message,
    AutoBattleConfigSection Section);

internal sealed class AutoBattleReleaseEditorItem : ObservableObject
{
    private int _position;
    private string _name = string.Empty;
    private string _sequence = string.Empty;

    public string PresetId { get; private set; } = string.Empty;

    public bool IsCustom
    {
        get;
        private init;
    }

    public string SkillKey
    {
        get;
        private init;
    } = string.Empty;

    /// <summary>是否为跳过回合步骤（技能键 S）。</summary>
    public bool IsSkipStep => !IsCustom
        && SkillKey == RocoPilot.Core.Battle.AutoBattleSettingsRules.SkipTurnSkillKey;

    /// <summary>普通战斗上下文中该跳过步骤仅展示、不执行。</summary>
    public bool SkipIgnored
    {
        get;
        private set;
    }

    public string Name
    {
        get => _name;
        private set
        {
            if (SetProperty(ref _name, value))
            {
                OnPropertyChanged(nameof(StepTitle));
                OnPropertyChanged(nameof(StepDisplayTitle));
                OnPropertyChanged(nameof(DisplayText));
            }
        }
    }

    public string Sequence
    {
        get => _sequence;
        private set
        {
            if (SetProperty(ref _sequence, value))
            {
                OnPropertyChanged(nameof(DetailText));
                OnPropertyChanged(nameof(StepSubtitle));
            }
        }
    }

    public void UpdatePresetValues(string name, string sequence)
    {
        Name = name.Trim();
        Sequence = sequence.Trim();
    }

    public int Position
    {
        get => _position;
        set
        {
            if (SetProperty(ref _position, value))
            {
                OnPropertyChanged(nameof(PositionText));
            }
        }
    }

    public string StepTitle => IsCustom
        ? $"自定义动作 · {Name}"
        : SkillKey == RocoPilot.Core.Battle.AutoBattleSettingsRules.SkipTurnSkillKey
            ? SkipIgnored ? "跳过回合（普通战斗忽略）" : "跳过回合"
            : $"技能 {SkillKey}";

    /// <summary>步骤卡片主标题：自定义动作直接显示名称，跳过回合精简展示，技能显示键位名。</summary>
    public string StepDisplayTitle => IsCustom
        ? Name
        : IsSkipStep
            ? "跳过回合"
            : $"技能 {SkillKey}";

    /// <summary>步骤卡片副标题：自定义序列显示按键串，普通战斗的忽略跳过显示提示。</summary>
    public string StepSubtitle => IsCustom
        ? Sequence
        : SkipIgnored
            ? "普通战斗忽略"
            : string.Empty;

    public Visibility StepSubtitleVisibility => IsCustom || SkipIgnored
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility SkillBadgeVisibility => !IsCustom && !IsSkipStep
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility SkipBadgeVisibility => IsSkipStep
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility CustomBadgeVisibility => IsCustom
        ? Visibility.Visible
        : Visibility.Collapsed;

    /// <summary>普通战斗中被忽略的跳过步骤整卡置灰。</summary>
    public double CardOpacity => SkipIgnored ? 0.45 : 1.0;

    public Visibility SequenceVisibility => IsCustom ? Visibility.Visible : Visibility.Collapsed;

    public string PositionText => $"#{Position}";

    public string DisplayText => IsCustom ? Name : SkillKey;

    public string DetailText => IsCustom
        ? Sequence
        : SkillKey == RocoPilot.Core.Battle.AutoBattleSettingsRules.SkipTurnSkillKey
            ? SkipIgnored
                ? "普通战斗无出招队列，执行时自动跳过"
                : "等待轮到本玩家（P 角标）后继续"
            : "技能键";

    public static AutoBattleReleaseEditorItem CreateSkill(string skillKey, bool skipIgnored = false)
    {
        return new AutoBattleReleaseEditorItem
        {
            IsCustom = false,
            SkillKey = skillKey,
            Name = skillKey,
            Sequence = string.Empty,
            SkipIgnored = skipIgnored
        };
    }

    public static AutoBattleReleaseEditorItem CreateCustom(string name, string sequence, string presetId = "")
    {
        return new AutoBattleReleaseEditorItem
        {
            IsCustom = true,
            PresetId = presetId,
            SkillKey = string.Empty,
            Name = string.IsNullOrWhiteSpace(name) ? "自定义" : name.Trim(),
            Sequence = sequence.Trim()
        };
    }
}

internal sealed class AutoBattlePresetEditorItem : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    private string _name = string.Empty;
    private string _sequence = string.Empty;

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string Sequence
    {
        get => _sequence;
        set => SetProperty(ref _sequence, value);
    }
}

/// <summary>一个命名战斗配置的编辑草稿；各类型配置独立，切换配置不丢失未保存修改。</summary>
internal sealed class AutoBattleReleaseConfigEditorItem : ObservableObject
{
    private string _name = string.Empty;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public AutoBattleReleaseSequenceEditor Sequence { get; }

    public AutoBattleReleaseConfigEditorItem(bool supportsSkipTurn)
    {
        Sequence = new AutoBattleReleaseSequenceEditor(supportsSkipTurn);
    }
}

/// <summary>某战斗类型下的配置集合，与其他类型互不干扰；选中配置即该类型运行时应用的配置。</summary>
internal sealed class AutoBattleReleaseConfigSet : ObservableObject
{
    private readonly bool _supportsSkipTurn;
    private AutoBattleReleaseConfigEditorItem _selected = null!;

    public ObservableCollection<AutoBattleReleaseConfigEditorItem> Items { get; } = [];

    public AutoBattleReleaseConfigEditorItem Selected
    {
        get => _selected;
        set
        {
            // ComboBox 的 SelectedItem 在列表变化时会短暂回写 null，忽略以避免绑定链路出现空引用。
            if (value is null || SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(SelectedSequence));
            }
        }
    }

    public AutoBattleReleaseSequenceEditor SelectedSequence => Selected.Sequence;

    public bool SupportsSkipTurn => _supportsSkipTurn;

    /// <summary>至少保留一个配置，否则不允许删除。</summary>
    public bool CanRemove => Items.Count > 1;

    public AutoBattleReleaseConfigSet(bool supportsSkipTurn)
    {
        _supportsSkipTurn = supportsSkipTurn;
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanRemove));
    }

    public AutoBattleReleaseConfigEditorItem AddConfig(string? name = null)
    {
        var item = new AutoBattleReleaseConfigEditorItem(_supportsSkipTurn)
        {
            Name = string.IsNullOrWhiteSpace(name)
                ? AutoBattleSettingsRules.CreateDefaultConfigName(Items.Select(existing => existing.Name))
                : name.Trim()
        };
        item.Sequence.AppendSkill("1");
        Items.Add(item);
        Selected = item;
        return item;
    }

    public void RemoveConfig(AutoBattleReleaseConfigEditorItem item)
    {
        var index = Items.IndexOf(item);
        if (index < 0 || Items.Count <= 1)
        {
            return;
        }

        // 先把选中项切走再删除：删除触发 ComboBox 更新时会将 SelectedItem 回写 null，
        // 若此时被删项仍是选中项，绑定链路会出现空引用导致崩溃。
        if (ReferenceEquals(Selected, item))
        {
            Selected = Items[index + 1 < Items.Count ? index + 1 : index - 1];
        }

        Items.RemoveAt(index);
    }
}

