using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Models.Runtime;
using RocoPilot.ViewModels;

namespace RocoPilot.Tests;

/// <summary>每日页的展示状态：清单摘要、正在执行的一项、右侧配置区的空状态。</summary>
[TestClass]
public sealed class DailyViewModelTests
{
    private sealed class Store : ILocalSettingsService
    {
        public Dictionary<string, object?> Data { get; } = [];
        public int Saves;
        public Task<T?> ReadSettingAsync<T>(string key) => Task.FromResult(Data.TryGetValue(key, out var v) ? (T?)v : default);
        public Task SaveSettingAsync<T>(string key, T value) { Data[key] = value; Saves++; return Task.CompletedTask; }
        public Task ResetAllAsync() => Task.CompletedTask;
    }

    private sealed class Tasks : IIndependentTaskService
    {
        public event EventHandler? StateChanged;
        public bool IsRunning { get; set; }
        public bool IsDailyRunning { get; set; }
        public string StatusMessage { get; set; } = "就绪";
        public IndependentTaskKind? RunningTaskKind { get; set; }
        public IndependentTaskSettings Settings { get; } = IndependentTaskSettings.CreateDefault();
        public IReadOnlyList<string> LegendaryTargets { get; } = ["圣羽翼王"];
        public IReadOnlyList<IndependentTaskKind>? Started;
        public IndependentTaskSettings? StartedChallenges;
        public Task LoadSettingsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void SetSettings(IndependentTaskSettings settings) { }
        public Task<IndependentTaskStartResult> StartAsync(IndependentTaskKind kind, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task StopAsync() { Set(false, false, null); return Task.CompletedTask; }
        public Task<IndependentTaskStartResult> StartDailyAsync(IReadOnlyList<IndependentTaskKind> tasks, IndependentTaskSettings challenges, CancellationToken cancellationToken = default)
        {
            Started = tasks;
            StartedChallenges = challenges;
            IsRunning = IsDailyRunning = true;
            RunningTaskKind = tasks[0];
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(IndependentTaskStartResult.Started("ok"));
        }
        public Task<IndependentTaskStartResult> StartRedeemCodesAsync(IReadOnlyList<RocoPilot.Core.RedeemCodes.RedeemCodeEntry> codes, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public void Set(bool running, bool daily, IndependentTaskKind? kind)
        {
            IsRunning = running; IsDailyRunning = daily; RunningTaskKind = kind;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static async Task<(DailyViewModel Vm, Tasks Tasks, Store Store)> CreateAsync(params DailyTaskEntry[] entries)
    {
        var store = new Store();
        if (entries.Length > 0) store.Data[SettingsKeys.DailyTaskSettings] = new DailyTaskSettings { Tasks = [.. entries] };
        var tasks = new Tasks();
        var vm = new DailyViewModel(tasks, store, NullLogger<DailyViewModel>.Instance);
        await vm.LoadAsync();
        return (vm, tasks, store);
    }

    [TestMethod]
    public async Task EveryTaskHasADistinctGlyphFromTheIconFont()
    {
        var (vm, _, _) = await CreateAsync();
        Assert.AreEqual(Enum.GetValues<DailyTaskKind>().Length, vm.Items.Count);
        var glyphs = vm.Items.Select(i => i.Glyph).ToList();
        Assert.AreEqual(glyphs.Count, glyphs.Distinct().Count(), "图标不应重复");
        foreach (var item in vm.Items)
        {
            Assert.AreEqual(1, item.Glyph.Length, item.Title);
            Assert.AreNotEqual(0xEC92, item.Glyph[0], $"{item.Title} 落到了默认图标");
            Assert.AreNotEqual(item.IsAvailable, item.IsUnavailable);
        }
    }

    [TestMethod]
    public async Task SummaryCountsEnabledTasksAndEmptyStateFollowsConfigurableOnes()
    {
        var (vm, _, _) = await CreateAsync();
        Assert.AreEqual("未启用任务", vm.ListSummary);
        Assert.IsTrue(vm.IsConfigurationEmpty);
        Assert.IsFalse(vm.CanStartOrStop);

        vm.Items.Single(i => i.Kind == DailyTaskKind.Mail).IsEnabled = true;
        Assert.AreEqual("已启用 1 项", vm.ListSummary);
        Assert.IsTrue(vm.IsConfigurationEmpty, "邮件领取没有配置项");
        Assert.IsTrue(vm.CanStartOrStop);

        vm.Items.Single(i => i.Kind == DailyTaskKind.Sell).IsEnabled = true;
        Assert.AreEqual("已启用 2 项", vm.ListSummary);
        Assert.IsFalse(vm.IsConfigurationEmpty);

        vm.Items.Single(i => i.Kind == DailyTaskKind.Sell).IsEnabled = false;
        Assert.IsTrue(vm.IsConfigurationEmpty);

        vm.Items.Single(i => i.Kind == DailyTaskKind.EveningRest).IsEnabled = true;
        Assert.IsFalse(vm.IsConfigurationEmpty);

        vm.Items.Single(i => i.Kind == DailyTaskKind.EveningRest).IsEnabled = false;
        Assert.IsTrue(vm.IsConfigurationEmpty);
    }

    [TestMethod]
    public async Task EveningRestStarlightThresholdSavesClampsAndPassesToDailyRun()
    {
        var (vm, tasks, store) = await CreateAsync(new DailyTaskEntry(DailyTaskKind.EveningRest, true));
        Assert.AreEqual(1200d, vm.EveningRestStarlightThreshold);

        vm.EveningRestStarlightThreshold = 0;
        var saved = (DailyTaskSettings)store.Data[SettingsKeys.DailyTaskSettings]!;
        Assert.AreEqual(0, saved.Challenges!.EveningRestStarlightThreshold);

        vm.EveningRestStarlightThreshold = 650;
        saved = (DailyTaskSettings)store.Data[SettingsKeys.DailyTaskSettings]!;
        Assert.AreEqual(650, saved.Challenges!.EveningRestStarlightThreshold);

        await vm.ToggleRunCommand.ExecuteAsync(null);
        Assert.AreEqual(650, tasks.StartedChallenges!.EveningRestStarlightThreshold);

        tasks.Set(false, false, null);
        vm.EveningRestStarlightThreshold = double.NaN;
        saved = (DailyTaskSettings)store.Data[SettingsKeys.DailyTaskSettings]!;
        Assert.AreEqual(1200, saved.Challenges!.EveningRestStarlightThreshold);

        vm.EveningRestStarlightThreshold = 1500;
        saved = (DailyTaskSettings)store.Data[SettingsKeys.DailyTaskSettings]!;
        Assert.AreEqual(1200, saved.Challenges!.EveningRestStarlightThreshold);
    }

    [TestMethod]
    public async Task RemovedLegacyTaskKindIsIgnoredWhilePreservingSubsequentKinds()
    {
        var (vm, _, _) = await CreateAsync(
            new((DailyTaskKind)6, true),
            new(DailyTaskKind.Sell, true),
            new(DailyTaskKind.EveningRest, true));
        Assert.IsFalse(vm.Items.Any(i => (int)i.Kind == 6));
        Assert.AreEqual(DailyTaskKind.Sell, vm.Items[0].Kind);
        Assert.IsTrue(vm.Items[0].IsEnabled);
        Assert.AreEqual(DailyTaskKind.EveningRest, vm.Items[1].Kind);
        Assert.IsTrue(vm.Items[1].IsEnabled);
        Assert.AreEqual("已启用 2 项", vm.ListSummary);
    }

    [TestMethod]
    public async Task FlowerSeedCheckDefaultsToBeforeChallengeAndRespectsSavedOrder()
    {
        var (vm, tasks, store) = await CreateAsync();
        Assert.AreEqual(DailyTaskKind.Mail, vm.Items[0].Kind);
        var check = vm.Items[1];
        Assert.AreEqual(DailyTaskKind.FlowerSeedCheck, check.Kind);
        Assert.AreEqual(DailyTaskKind.FlowerSeedChallenge, vm.Items[2].Kind);
        Assert.AreEqual("检查花种", check.Title);
        Assert.IsFalse(check.IsEnabled);
        check.IsEnabled = true;
        vm.Items[0].IsEnabled = true;
        Assert.IsTrue(vm.IsConfigurationEmpty);
        await vm.ToggleRunCommand.ExecuteAsync(null);
        CollectionAssert.AreEqual(new[] { IndependentTaskKind.Mail, IndependentTaskKind.FlowerSeedCheck }, tasks.Started!.ToArray());
        tasks.Set(true, true, IndependentTaskKind.FlowerSeedCheck);
        Assert.IsTrue(check.IsRunning);

        await tasks.StopAsync();
        vm.Items.Move(1, 0);
        var saved = (DailyTaskSettings)store.Data[SettingsKeys.DailyTaskSettings]!;
        Assert.AreEqual(new DailyTaskEntry(DailyTaskKind.FlowerSeedCheck, true), saved.Normalize().Tasks[0]);
    }

    [TestMethod]
    public async Task RunningMarksOnlyTheCurrentItemAndReportsItsPosition()
    {
        var (vm, tasks, _) = await CreateAsync(
            new(DailyTaskKind.Mail, true), new(DailyTaskKind.StaminaCrafting), new(DailyTaskKind.FlowerSeedChallenge, true),
            new(DailyTaskKind.Sell, true));
        Assert.AreEqual(DailyTaskKind.FlowerSeedCheck, vm.Items[2].Kind);
        Assert.IsFalse(vm.Items[2].IsEnabled);
        Assert.AreEqual(DailyTaskKind.FlowerSeedChallenge, vm.Items[3].Kind);
        await vm.ToggleRunCommand.ExecuteAsync(null);
        CollectionAssert.AreEqual(new[] { IndependentTaskKind.Mail, IndependentTaskKind.FlowerSeedChallenge, IndependentTaskKind.Sell },
            tasks.Started!.ToArray());
        Assert.IsTrue(vm.IsRunning);
        Assert.AreEqual("停止", vm.StartButtonLabel);
        Assert.AreEqual("正在执行第 1 / 3 项", vm.ListSummary);
        Assert.AreEqual(DailyTaskKind.Mail, vm.Items.Single(i => i.IsRunning).Kind);

        // 跳过未启用的体力合成和检查花种，花种挑战是第 2 个执行的任务。
        tasks.Set(true, true, IndependentTaskKind.FlowerSeedChallenge);
        Assert.AreEqual("正在执行第 2 / 3 项", vm.ListSummary);
        Assert.AreEqual(DailyTaskKind.FlowerSeedChallenge, vm.Items.Single(i => i.IsRunning).Kind);

        // 未启用的任务即便种类相同也不标记。
        tasks.Set(true, true, IndependentTaskKind.StaminaCrafting);
        Assert.AreEqual(0, vm.Items.Count(i => i.IsRunning));
        Assert.AreEqual("正在执行", vm.ListSummary);

        tasks.Set(true, true, IndependentTaskKind.Sell);
        Assert.AreEqual("正在执行第 3 / 3 项", vm.ListSummary);

        tasks.Set(false, false, null);
        Assert.IsFalse(vm.IsRunning);
        Assert.AreEqual("启动", vm.StartButtonLabel);
        Assert.AreEqual(0, vm.Items.Count(i => i.IsRunning));
        Assert.AreEqual("已启用 3 项", vm.ListSummary);
    }

    [TestMethod]
    public async Task AnotherTaskRunningExplainsWhyStartIsDisabled()
    {
        var (vm, tasks, _) = await CreateAsync(new DailyTaskEntry(DailyTaskKind.LegendaryChallenge, true));
        tasks.Set(true, false, IndependentTaskKind.LegendaryChallenge);
        Assert.IsFalse(vm.IsRunning);
        Assert.IsFalse(vm.CanStartOrStop);
        Assert.AreEqual("其他任务运行中", vm.ListSummary);
        Assert.AreEqual(0, vm.Items.Count(i => i.IsRunning), "任务页单独启动的挑战不算每日清单在执行");
        Assert.IsFalse(vm.IsConfigurationEmpty);
    }

    [TestMethod]
    public async Task PresentationChangesDoNotTriggerExtraSaves()
    {
        var (vm, tasks, store) = await CreateAsync(new DailyTaskEntry(DailyTaskKind.Mail, true));
        var saves = store.Saves;
        tasks.Set(true, true, IndependentTaskKind.Mail);
        tasks.Set(false, false, null);
        Assert.AreEqual(saves, store.Saves);
    }

    [TestMethod]
    public async Task ConfigurableCardOrderAndVisibilityFollowLeftChecklist()
    {
        var (vm, _, _) = await CreateAsync(
            new(DailyTaskKind.Mail, true),
            new(DailyTaskKind.EveningRest, true),
            new(DailyTaskKind.Sell, false),
            new(DailyTaskKind.Gardening, true),
            new(DailyTaskKind.StaminaCrafting, true));

        var orderChangedCount = 0;
        vm.ConfigurationOrderChanged += (_, _) => orderChangedCount++;

        CollectionAssert.AreEqual(
            new[] { DailyTaskKind.EveningRest, DailyTaskKind.Gardening, DailyTaskKind.StaminaCrafting },
            vm.EnabledConfigurableKinds.ToArray());

        // 模拟 ListView 拖拽排序（先移出再插入到最前）：将自动出售启用并拖到最前面。
        var sell = vm.Items.Single(i => i.Kind == DailyTaskKind.Sell);
        sell.IsEnabled = true;
        vm.Items.Remove(sell);
        vm.Items.Insert(0, sell);

        Assert.IsTrue(orderChangedCount > 0);
        Assert.AreEqual(DailyTaskKind.Sell, vm.OrderedConfigurableKinds[0]);
        CollectionAssert.AreEqual(
            new[] { DailyTaskKind.Sell, DailyTaskKind.EveningRest, DailyTaskKind.Gardening, DailyTaskKind.StaminaCrafting },
            vm.EnabledConfigurableKinds.ToArray());

        // 禁用后不再出现在右侧启用的配置列表中。
        vm.Items.Single(i => i.Kind == DailyTaskKind.EveningRest).IsEnabled = false;
        CollectionAssert.AreEqual(
            new[] { DailyTaskKind.Sell, DailyTaskKind.Gardening, DailyTaskKind.StaminaCrafting },
            vm.EnabledConfigurableKinds.ToArray());
    }
}
