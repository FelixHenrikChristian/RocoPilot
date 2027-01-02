using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Encounters;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Encounters;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Services;
using RocoPilot.Services.Encounters;
using RocoPilot.Services.IndependentTasks.Engine;
using RocoPilot.Tests.TestDoubles;

namespace RocoPilot.Tests;

[TestClass]
public sealed class IndependentTaskServiceTests
{
    [TestMethod]
    [DataRow("success")]
    [DataRow("failure")]
    [DataRow("cancel")]
    public async Task DailySummaryReportsEachScheduledTaskInOrder(string outcome)
    {
        var log = new TestLogger();
        var fixture = new Fixture(logger: log);
        await fixture.Service.LoadSettingsAsync();
        fixture.Runner.Hold = outcome == "cancel";
        if (outcome == "failure") fixture.Runner.Failure = "扫描结果过期";
        var options = new IndependentTaskSettings { FlowerSeedTargetNumber = 1, FlowerSeedRunCount = 2 };
        var start = await fixture.Service.StartDailyAsync(
            [IndependentTaskKind.FlowerSeedChallenge, IndependentTaskKind.LegendaryChallenge], options);
        Assert.IsTrue(start.Success);
        if (outcome == "cancel")
        {
            await fixture.Runner.ChallengeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.Service.StopAsync();
        }
        await WaitStoppedAsync(fixture.Service);
        string[] expected = outcome switch
        {
            // 一项失败不终止清单：后面的任务照常执行（这里同一个桩，同样失败）。
            "failure" => ["花种挑战：失败：扫描结果过期", "传说精灵挑战：失败：扫描结果过期"],
            "cancel" => ["花种挑战：已取消", "传说精灵挑战：未执行"],
            _ => ["花种挑战：成功：花种 1，2 次", "传说精灵挑战：成功：圣羽翼王，3 次"]
        };
        var summaryEntry = log.Entries.Single(entry => entry.Message.StartsWith("每日任务汇总：", StringComparison.Ordinal));
        Assert.AreEqual(LogLevel.Information, summaryEntry.Level);
        var summary = summaryEntry.Message;
        var expectedIcon = outcome switch
        {
            "failure" => "❌",
            "cancel" => "⚪",
            _ => "✅"
        };
        CollectionAssert.AreEqual(
            new[] { "每日任务汇总：", $"{expectedIcon} {expected[0]}", $"{expectedIcon} {expected[1]}" },
            summary.Split(Environment.NewLine));
        if (outcome != "cancel") StringAssert.Contains(fixture.Runtime.Results.Last().Description, string.Join("；", expected));
        // 通知不照搬灵动岛的逐项汇总：标题说成没成，正文只留原因和计数。
        var notifications = fixture.Notifications.Payloads.ToArray();
        if (outcome == "cancel") Assert.HasCount(0, notifications);
        else Assert.AreEqual(outcome == "failure"
            ? ("每日清单未完成", "花种挑战：扫描结果过期。\n共失败 2 项。")
            : ("每日清单完成", "共 2 项，全部完成。"), notifications.Single());
    }

    [TestMethod]
    public async Task IndependentTaskPromptsAndBlocksWhenInterceptionDriverMissing()
    {
        var driver = new InterceptionDriverStub { Installed = false };
        var promptCalls = 0;
        var fixture = new Fixture(
            interceptionDriverService: driver,
            ensureInterceptionDriverInstalledAsync: () =>
            {
                promptCalls++;
                return Task.FromResult(false);
            });
        await fixture.Service.LoadSettingsAsync();

        var blocked = await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge);
        Assert.IsFalse(blocked.Success);
        Assert.AreEqual(1, promptCalls);
        StringAssert.Contains(blocked.Message, "Interception");

        driver.Installed = true;
        var started = await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge);
        Assert.IsTrue(started.Success);
        Assert.AreEqual(1, promptCalls);
        await WaitStoppedAsync(fixture.Service);
    }

    [TestMethod]
    [DataRow(1, true)]
    [DataRow(2, false)]
    public async Task StalledChallengeIsRetriedOnceForTheRemainingRuns(int stalls, bool succeeds)
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        // 每次卡住前已经成功 2 次；默认共 6 次。
        fixture.Runner.Stalls = stalls;
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge)).Success);
        await WaitStoppedAsync(fixture.Service);

        CollectionAssert.AreEqual(new[] { 6, 4 }, fixture.Runner.RunCounts.ToArray());
        Assert.AreEqual(succeeds ? "花种挑战完成" : "花种挑战未完成", fixture.Notifications.Payloads.Single().Title);
        Assert.AreEqual(1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    public async Task DailyListContinuesAfterOneTaskStallsTwice()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        fixture.Runner.Stalls = 2;
        var options = new IndependentTaskSettings { FlowerSeedTargetNumber = 1, FlowerSeedRunCount = 6 };
        Assert.IsTrue((await fixture.Service.StartDailyAsync(
            [IndependentTaskKind.FlowerSeedChallenge, IndependentTaskKind.LegendaryChallenge], options)).Success);
        await WaitStoppedAsync(fixture.Service);

        // 花种挑战重试一次后仍卡住，记为失败；传说挑战照常执行。
        StringAssert.Contains(fixture.Runtime.Results.Last().Description, "花种挑战：失败：测试卡住");
        StringAssert.Contains(fixture.Runtime.Results.Last().Description, "传说精灵挑战：成功");
        Assert.AreEqual("每日清单未完成", fixture.Notifications.Payloads.Single().Title);
    }

    [TestMethod]
    public async Task DailyResetRestoresOrderAndDefaultsWithoutChangingIndependentSettings()
    {
        var fixture = new Fixture();
        fixture.Store.Seed(SettingsKeys.DailyTaskSettings, new DailyTaskSettings
        {
            Tasks = [new(DailyTaskKind.StaminaCrafting, true), new(DailyTaskKind.Mail)],
            Challenges = new() { LegendaryDifficulty = 1, FlowerSeedRunCount = 9 }
        });
        var vm = new RocoPilot.ViewModels.DailyViewModel(fixture.Service, fixture.Store,
            NullLogger<RocoPilot.ViewModels.DailyViewModel>.Instance);
        await vm.LoadAsync();
        Assert.AreEqual(DailyTaskKind.StaminaCrafting, vm.Items[0].Kind);
        Assert.AreEqual(DailyTaskKind.FlowerSeedCheck, vm.Items[2].Kind);
        Assert.AreEqual(DailyTaskKind.FlowerSeedChallenge, vm.Items[3].Kind);
        Assert.AreEqual(9d, vm.FlowerSeedRunCount);
        Assert.IsTrue(vm.SaleTask!.IsAvailable);
        Assert.AreEqual(36d, vm.SaleQuantity);
        Assert.AreEqual(1200d, vm.EveningRestStarlightThreshold);
        Assert.IsTrue(vm.ReuseEquippedSeed);
        Assert.IsFalse(vm.CanSelectGardenSeed);
        vm.ReuseEquippedSeed = false;
        Assert.IsTrue(vm.CanSelectGardenSeed);
        vm.GardenSeed = "恶魔雪茄";
        vm.SeedCountIndex = 2;
        vm.SelectedSaleFlower = "象牙花";
        vm.SaleQuantity = 17;
        vm.EveningRestStarlightThreshold = 600;
        var sale = fixture.Store.ReadSaved<DailyTaskSettings>(SettingsKeys.DailyTaskSettings)!.Challenges!;
        Assert.AreEqual("象牙花", sale.SaleFlower);
        Assert.AreEqual(17, sale.SaleQuantity);
        Assert.AreEqual(600, sale.EveningRestStarlightThreshold);
        var garden = sale.Clone().Normalize();
        Assert.IsFalse(garden.ReuseEquippedSeed);
        Assert.AreEqual("恶魔雪茄", garden.GardenSeed);
        Assert.AreEqual(3, garden.SeedsPerPlot);
        Assert.AreEqual(600, garden.EveningRestStarlightThreshold);
        Assert.AreEqual(0, new IndependentTaskSettings { EveningRestStarlightThreshold = -10 }.Normalize().EveningRestStarlightThreshold);
        Assert.AreEqual(1200, new IndependentTaskSettings { EveningRestStarlightThreshold = 2000 }.Normalize().EveningRestStarlightThreshold);
        var savedBefore = fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!;
        await vm.ResetCommand.ExecuteAsync(null);
        var saved = fixture.Store.ReadSaved<DailyTaskSettings>(SettingsKeys.DailyTaskSettings)!;
        CollectionAssert.AreEqual(new DailyTaskSettings().Normalize().Tasks.ToArray(), saved.Tasks.ToArray());
        Assert.AreEqual(DailyTaskKind.EveningRest, saved.Tasks[^2].Kind);
        Assert.AreEqual(DailyTaskKind.BattlePassRewards, saved.Tasks[^1].Kind);
        Assert.AreEqual(IndependentTaskSettings.DefaultFlowerSeedRunCount, saved.Challenges!.FlowerSeedRunCount);
        Assert.AreEqual(IndependentTaskSettings.DefaultLegendaryDifficulty, saved.Challenges.LegendaryDifficulty);
        Assert.AreEqual("向阳花", saved.Challenges.SaleFlower);
        Assert.AreEqual(36, saved.Challenges.SaleQuantity);
        Assert.AreEqual(1200, saved.Challenges.EveningRestStarlightThreshold);
        Assert.IsTrue(saved.Challenges.ReuseEquippedSeed);
        Assert.IsFalse(vm.CanSelectGardenSeed);
        Assert.AreEqual(savedBefore.FlowerSeedTargetNumber, fixture.Service.Settings.FlowerSeedTargetNumber);
        Assert.AreEqual(savedBefore.FlowerSeedTargetNumber,
            fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!.FlowerSeedTargetNumber);
    }

    [TestMethod]
    public async Task DailyNativeReorderSavesFinalOrderOnce()
    {
        var fixture = new Fixture();
        var vm = new RocoPilot.ViewModels.DailyViewModel(fixture.Service, fixture.Store,
            NullLogger<RocoPilot.ViewModels.DailyViewModel>.Instance);
        await vm.LoadAsync();
        Assert.IsTrue(vm.CanReorder);
        var first = vm.Items[0];
        var second = vm.Items[1];
        var count = vm.Items.Count;
        var savesBefore = fixture.Store.SaveCount;

        // ListView 原生拖动排序先移除再插入，移除后的中间状态不应保存。
        vm.Items.RemoveAt(0);
        Assert.AreEqual(savesBefore, fixture.Store.SaveCount);
        vm.Items.Insert(2, first);

        Assert.AreEqual(savesBefore + 1, fixture.Store.SaveCount);
        var saved = fixture.Store.ReadSaved<DailyTaskSettings>(SettingsKeys.DailyTaskSettings)!;
        Assert.AreEqual(count, saved.Tasks.Count);
        Assert.AreEqual(second.Kind, saved.Tasks[0].Kind);
        Assert.AreEqual(first.Kind, saved.Tasks[2].Kind);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public async Task DailyFlowerSeedCheckReportsResultWithoutChangingTargetsOrSendingExtraNotification(bool found, bool enabled)
    {
        var log = new TestLogger();
        var fixture = new Fixture(logger: log);
        await fixture.Service.LoadSettingsAsync();
        if (found) fixture.Runner.ShinySeeds = [new(1, "燃薪虫"), new(2, "")];
        await fixture.Notifications.SetEnabledAsync(enabled);
        var outcome = found ? "成功：发现异色花种 第 1 行 燃薪虫、第 2 行" : "成功：首屏未发现异色";
        var previous = fixture.Service.Settings;
        var result = await fixture.Service.StartDailyAsync([IndependentTaskKind.FlowerSeedCheck], new());
        Assert.IsTrue(result.Success);
        await WaitStoppedAsync(fixture.Service);
        var summary = log.Entries.Single(entry => entry.Message.StartsWith("每日任务汇总：", StringComparison.Ordinal));
        StringAssert.Contains(summary.Message, $"✅ 检查花种：{outcome}");
        Assert.AreEqual($"检查花种：{outcome}", fixture.Runtime.Results.Last().Description);
        Assert.IsTrue(log.Entries.Any(entry => entry.Message == $"检查花种：{outcome}"));
        Assert.HasCount(found && enabled ? 1 : 0, fixture.Notifications.Payloads);
        if (found && enabled)
        {
            Assert.AreEqual(("燃薪虫", string.Empty), fixture.Notifications.Payloads.Single());
            Assert.IsTrue(fixture.Notifications.OpenGame.Single());
        }
        Assert.IsFalse(fixture.Runner.ScanStarted.Task.IsCompleted);
        Assert.IsFalse(fixture.Runner.ChallengeStarted.Task.IsCompleted);
        Assert.AreEqual(previous.FlowerSeedTargetNumber, fixture.Service.Settings.FlowerSeedTargetNumber);
        CollectionAssert.AreEqual(previous.FlowerSeedOptions, fixture.Service.Settings.FlowerSeedOptions);
    }

    [TestMethod]
    public async Task DailyChallengeUsesDailyTargetAndCountWithScannedOptions()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        var result = await fixture.Service.StartDailyAsync([IndependentTaskKind.FlowerSeedChallenge],
            new() { FlowerSeedTargetNumber = 2, FlowerSeedRunCount = 7 });
        Assert.IsTrue(result.Success);
        await WaitStoppedAsync(fixture.Service);
        Assert.AreEqual(2, fixture.Runner.Target!.Number);
        Assert.AreEqual(7, fixture.Runner.RunCount);
        Assert.AreEqual(1, fixture.Service.Settings.FlowerSeedTargetNumber);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(false, false)]
    public async Task MissingLegendaryMarkReportsStopAndRespectsNotificationSetting(bool allowMarks, bool notificationsEnabled)
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        await fixture.Notifications.SetEnabledAsync(notificationsEnabled);
        var settings = fixture.Service.Settings;
        settings.LegendaryTargetName = "圣羽翼王";
        settings.UseLegendaryMarkWhenInsufficient = allowMarks;
        fixture.Service.SetSettings(settings);
        fixture.Runner.Failure = "圣羽翼王缺少可用专属印记，无法捕捉，已退出挑战。";

        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryChallenge)).Success);
        await WaitStoppedAsync(fixture.Service);

        Assert.AreEqual(("传说精灵挑战已停止", fixture.Runner.Failure), fixture.Runtime.Results.Single());
        Assert.AreEqual(notificationsEnabled ? 1 : 0, fixture.Notifications.Payloads.Count);
        if (notificationsEnabled)
            Assert.AreEqual(("传说精灵挑战未完成", fixture.Runner.Failure), fixture.Notifications.Payloads.Single());
        Assert.AreEqual(1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    [DataRow(IndependentTaskKind.FlowerSeedChallenge, false)]
    [DataRow(IndependentTaskKind.FlowerSeedChallenge, true)]
    [DataRow(IndependentTaskKind.LegendaryChallenge, false)]
    [DataRow(IndependentTaskKind.LegendaryChallenge, true)]
    [DataRow(IndependentTaskKind.FlowerSeedScan, false)]
    [DataRow(IndependentTaskKind.FlowerSeedScan, true)]
    [DataRow(IndependentTaskKind.LegendaryScan, false)]
    [DataRow(IndependentTaskKind.LegendaryScan, true)]
    public async Task TaskResultsRespectNotificationSettingsAndSkipSuccessfulScans(IndependentTaskKind kind, bool fails)
    {
        foreach (var enabled in new[] { true, false })
        {
            var fixture = new Fixture();
            await fixture.Notifications.SetEnabledAsync(enabled);
            if (fails) fixture.Runner.Failure = "测试失败原因";
            await fixture.Service.LoadSettingsAsync();
            Assert.IsTrue((await fixture.Service.StartAsync(kind)).Success);

            await WaitStoppedAsync(fixture.Service);

            var shouldNotify = enabled && (kind is not (IndependentTaskKind.FlowerSeedScan or IndependentTaskKind.LegendaryScan) || fails);
            Assert.AreEqual(shouldNotify ? 1 : 0, fixture.Notifications.Payloads.Count);
            if (shouldNotify)
            {
                var notification = fixture.Notifications.Payloads.Single();
                var taskName = IndependentTaskService.GetTaskDisplayName(kind);
                Assert.AreEqual(taskName + (fails ? "未完成" : "完成"), notification.Title);
                if (fails) Assert.AreEqual("测试失败原因。", notification.Message);
                else StringAssert.EndsWith(notification.Message, " 次");
                // 出错要回游戏处理，完成只是告知。
                Assert.AreEqual(fails, fixture.Notifications.OpenGame.Single());
            }
            Assert.AreEqual(1, fixture.Runtime.Resumes);
            Assert.IsFalse(fixture.Service.IsRunning);
        }
    }

    [TestMethod]
    [DataRow(IndependentTaskKind.LegendaryChallenge)]
    [DataRow(IndependentTaskKind.FlowerSeedScan)]
    public async Task ManuallyStoppedTasksDoNotNotify(IndependentTaskKind kind)
    {
        var fixture = new Fixture();
        fixture.Runner.Hold = true;
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(kind)).Success);
        await (kind == IndependentTaskKind.FlowerSeedScan ? fixture.Runner.ScanStarted : fixture.Runner.ChallengeStarted)
            .Task.WaitAsync(TimeSpan.FromSeconds(5));

        await fixture.Service.StopAsync();

        Assert.HasCount(0, fixture.Notifications.Payloads);
        Assert.HasCount(0, fixture.Runtime.Results);
        Assert.AreEqual(1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    public async Task LegendaryUsesConfiguredTargetCountAndMarkPreference()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        var settings = fixture.Service.Settings;
        Assert.AreEqual(3, settings.LegendaryChallengeRunCount);
        Assert.AreEqual(3, settings.LegendaryDifficulty);
        Assert.IsTrue(settings.UseLegendaryMarkWhenInsufficient);
        settings.LegendaryTargetName = "龙息帕尔";
        settings.LegendaryChallengeRunCount = 5;
        settings.LegendaryDifficulty = 2;
        settings.UseLegendaryMarkWhenInsufficient = false;
        fixture.Service.SetSettings(settings);

        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryChallenge)).Success);
        await fixture.Runner.ChallengeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitStoppedAsync(fixture.Service);

        Assert.AreEqual("龙息帕尔", fixture.Runner.Target!.Name);
        Assert.AreEqual(5, fixture.Runner.RunCount);
        Assert.AreEqual(2, fixture.Runner.Difficulty);
        Assert.AreEqual(2, fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!.LegendaryDifficulty);
        Assert.IsFalse(fixture.Runner.UseLegendaryMark);
        Assert.AreEqual(1, fixture.Runtime.Resumes);
        Assert.IsTrue(fixture.Runtime.Results.Any(result => result.Title == "传说精灵挑战完成，成功 5 次"));
    }

    [TestMethod]
    public async Task LegendaryScanAndSelectionAreTemporaryWhileOtherSettingsStillPersist()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        CollectionAssert.AreEqual(new[] { "圣羽翼王", "龙息帕尔", "机幕方舟" }, fixture.Service.LegendaryTargets.ToArray());
        var settings = fixture.Service.Settings;
        settings.LegendaryTargetName = "龙息帕尔";
        fixture.Service.SetSettings(settings);
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryScan)).Success);
        await WaitStoppedAsync(fixture.Service);

        CollectionAssert.AreEqual(fixture.Runner.LegendaryNames.ToArray(), fixture.Service.LegendaryTargets.ToArray());
        Assert.AreEqual(string.Empty, fixture.Service.Settings.LegendaryTargetName);
        Assert.IsFalse((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryChallenge)).Success);
        settings = fixture.Service.Settings;
        settings.LegendaryTargetName = "新传说精灵";
        settings.LegendaryDifficulty = 1;
        settings.LegendaryChallengeRunCount = 7;
        fixture.Service.SetSettings(settings);
        // 页面重新加载、再次扫描以及花种扫描的保存路径均不能持久化临时选择。
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryScan)).Success);
        await WaitStoppedAsync(fixture.Service);
        Assert.AreEqual("新传说精灵", fixture.Service.Settings.LegendaryTargetName);
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);
        await WaitStoppedAsync(fixture.Service);
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryChallenge)).Success);
        await WaitStoppedAsync(fixture.Service);
        Assert.AreEqual("新传说精灵", fixture.Runner.Target!.Name);

        var restarted = new IndependentTaskService(fixture.Runtime, fixture.Store, fixture.Runner,
            fixture.Notifications, fixture.Window, null!, null!, null!, null!, null!, null!, NullLogger<IndependentTaskService>.Instance);
        await restarted.LoadSettingsAsync();
        CollectionAssert.AreEqual(IndependentTaskSettings.LegendaryTargets.ToArray(), restarted.LegendaryTargets.ToArray());
        Assert.AreEqual("龙息帕尔", restarted.Settings.LegendaryTargetName);
        Assert.AreEqual(1, restarted.Settings.LegendaryDifficulty);
        Assert.AreEqual(7, restarted.Settings.LegendaryChallengeRunCount);
    }

    [TestMethod]
    public async Task BuiltInLimitedLegendaryPersistsWhileActiveAndClearsAfterExpiry()
    {
        var seasonService = new SeasonConfigStub(CreateS5Config());
        var fixture = new Fixture();
        var activeNow = new DateTimeOffset(2026, 12, 9, 20, 53, 0, TimeSpan.FromHours(8));
        var service = new IndependentTaskService(fixture.Runtime, fixture.Store, fixture.Runner,
            fixture.Notifications, fixture.Window, null!, null!, null!, null!, null!, null!,
            NullLogger<IndependentTaskService>.Instance, encounterSeasons: seasonService, nowProvider: () => activeNow);
        await service.LoadSettingsAsync();
        CollectionAssert.AreEqual(new[] { "冥古龙", "圣羽翼王", "龙息帕尔", "机幕方舟" }, service.LegendaryTargets.ToArray());

        // 选中内置限时目标并保存，赛季有效期内重启继续保留。
        var settings = service.Settings;
        settings.LegendaryTargetName = "冥古龙";
        service.SetSettings(settings);

        var sameSeasonRestart = new IndependentTaskService(fixture.Runtime, fixture.Store, fixture.Runner,
            fixture.Notifications, fixture.Window, null!, null!, null!, null!, null!, null!,
            NullLogger<IndependentTaskService>.Instance, encounterSeasons: seasonService, nowProvider: () => activeNow.AddDays(5));
        await sameSeasonRestart.LoadSettingsAsync();
        CollectionAssert.AreEqual(new[] { "冥古龙", "圣羽翼王", "龙息帕尔", "机幕方舟" }, sameSeasonRestart.LegendaryTargets.ToArray());
        Assert.AreEqual("冥古龙", sameSeasonRestart.Settings.LegendaryTargetName);

        // 2026-12-31 04:00（S5 结束）后重启，自动隐藏已过期限时目标并清空失效选择。
        var afterS5Restart = new IndependentTaskService(fixture.Runtime, fixture.Store, fixture.Runner,
            fixture.Notifications, fixture.Window, null!, null!, null!, null!, null!, null!,
            NullLogger<IndependentTaskService>.Instance, encounterSeasons: seasonService,
            nowProvider: () => new DateTimeOffset(2026, 12, 31, 4, 0, 0, TimeSpan.FromHours(8)));
        await afterS5Restart.LoadSettingsAsync();
        CollectionAssert.AreEqual(new[] { "圣羽翼王", "龙息帕尔", "机幕方舟" }, afterS5Restart.LegendaryTargets.ToArray());
        Assert.AreEqual(string.Empty, afterS5Restart.Settings.LegendaryTargetName);
    }

    [TestMethod]
    public void BundledSeasonsJsonResolvesAllHistoricalAndCurrentLegendaryWindowsAtFourAm()
    {
        var service = new EncounterSeasonConfigService(NullLogger<EncounterSeasonConfigService>.Instance);
        var config = service.Load();
        CollectionAssert.AreEqual(new[] { "圣羽翼王", "龙息帕尔", "机幕方舟" }, config.PermanentLegendaryTargets.ToArray());

        // S5 冥古龙：2026/11/20 04:00 生效，2026/12/31 04:00 过期。
        CollectionAssert.AreEqual(
            new[] { "圣羽翼王", "龙息帕尔", "机幕方舟" },
            EncounterSeasonTimeline.ResolveLegendaryTargets(config, new(2026, 11, 20, 3, 59, 59, TimeSpan.FromHours(8))).ToArray());
        CollectionAssert.AreEqual(
            new[] { "冥古龙", "圣羽翼王", "龙息帕尔", "机幕方舟" },
            EncounterSeasonTimeline.ResolveLegendaryTargets(config, new(2026, 11, 20, 4, 0, 0, TimeSpan.FromHours(8))).ToArray());
        CollectionAssert.AreEqual(
            new[] { "冥古龙", "圣羽翼王", "龙息帕尔", "机幕方舟" },
            EncounterSeasonTimeline.ResolveLegendaryTargets(config, new(2026, 12, 31, 3, 59, 59, TimeSpan.FromHours(8))).ToArray());
        CollectionAssert.AreEqual(
            new[] { "圣羽翼王", "龙息帕尔", "机幕方舟" },
            EncounterSeasonTimeline.ResolveLegendaryTargets(config, new(2026, 12, 31, 4, 0, 0, TimeSpan.FromHours(8))).ToArray());

        // 历史赛季限时记录：S3 加尔（7/31-9/10 04:00）、S4 银月狼王（9/25-11/5 04:00）。
        Assert.AreEqual("加尔", EncounterSeasonTimeline.ResolveLegendaryTargets(config, new(2026, 8, 15, 12, 0, 0, TimeSpan.FromHours(8)))[0]);
        Assert.AreEqual("银月狼王", EncounterSeasonTimeline.ResolveLegendaryTargets(config, new(2026, 10, 25, 12, 0, 0, TimeSpan.FromHours(8)))[0]);
    }

    [TestMethod]
    [DataRow("empty")]
    [DataRow("failure")]
    [DataRow("cancel")]
    public async Task UnsuccessfulLegendaryRefreshPreservesPreviousScanAndSelection(string outcome)
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryScan)).Success);
        await WaitStoppedAsync(fixture.Service);
        var original = fixture.Service.LegendaryTargets.ToArray();
        var settings = fixture.Service.Settings;
        settings.LegendaryTargetName = "新传说精灵";
        fixture.Service.SetSettings(settings);
        fixture.Runner.LegendaryNames = [];
        fixture.Runner.Failure = outcome == "failure" ? "识别失败" : null;
        fixture.Runner.Hold = outcome == "cancel";
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryScan)).Success);
        if (outcome == "cancel") await fixture.Service.StopAsync();
        else await WaitStoppedAsync(fixture.Service);
        CollectionAssert.AreEqual(original, fixture.Service.LegendaryTargets.ToArray());
        Assert.AreEqual("新传说精灵", fixture.Service.Settings.LegendaryTargetName);
        Assert.AreEqual("圣羽翼王", fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!.LegendaryTargetName);
    }

    [TestMethod]
    public void DifficultySurvivesSettingsRoundTripAndOldSettingsDefaultToThree()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<IndependentTaskSettings>("{}")!;
        Assert.AreEqual(3, old.Normalize().LegendaryDifficulty);
        var settings = new IndependentTaskSettings { LegendaryDifficulty = 1 };
        var saved = System.Text.Json.JsonSerializer.Serialize(settings.Clone().Normalize());
        Assert.AreEqual(1, System.Text.Json.JsonSerializer.Deserialize<IndependentTaskSettings>(saved)!.LegendaryDifficulty);
        settings.LegendaryDifficulty = 4;
        Assert.AreEqual(3, settings.Normalize().LegendaryDifficulty);
    }

    [TestMethod]
    public async Task ChallengeWithoutTargetDoesNotSuspendRuntime()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        fixture.Service.SetSettings(new());

        var result = await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Message, "目标花种");
        Assert.AreEqual(0, fixture.Runtime.Suspends);
        Assert.AreEqual(0, fixture.Window.ForegroundCalls);
        Assert.IsFalse(fixture.Service.IsRunning);
    }

    [TestMethod]
    public async Task SkippingNavigationDisablesTargetControlsAndPreservesSelections()
    {
        // VSTest runs outside the application's WinRT activation manifest.
        Microsoft.Windows.ApplicationModel.DynamicDependency.Bootstrap.Initialize(0x00020001);
        try
        {
            var fixture = new Fixture();
            var vm = new RocoPilot.ViewModels.TasksViewModel(fixture.Service,
                NullLogger<RocoPilot.ViewModels.TasksViewModel>.Instance);
            await vm.LoadAsync();
            var flower = vm.SelectedFlowerSeed;
            var legendary = vm.SelectedLegendaryTarget;
            List<string?> changed = [];
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            vm.FlowerSeedAtTargetLocation = true;
            Assert.IsFalse(vm.IsFlowerSeedTargetSelectionEnabled);
            Assert.IsFalse(vm.IsFlowerSeedScanButtonEnabled);
            Assert.IsTrue(vm.IsLegendaryTargetSelectionEnabled);
            vm.LegendaryAtTargetLocation = true;
            Assert.IsFalse(vm.IsLegendaryTargetSelectionEnabled);
            Assert.IsFalse(vm.IsLegendaryScanButtonEnabled);
            Assert.IsTrue(vm.IsFlowerSeedConfigurationEnabled);
            Assert.IsTrue(vm.IsLegendaryChallengeConfigurationEnabled);
            CollectionAssert.Contains(changed, nameof(vm.IsFlowerSeedTargetSelectionEnabled));
            CollectionAssert.Contains(changed, nameof(vm.IsFlowerSeedScanButtonEnabled));
            CollectionAssert.Contains(changed, nameof(vm.IsLegendaryTargetSelectionEnabled));
            CollectionAssert.Contains(changed, nameof(vm.IsLegendaryScanButtonEnabled));

            vm.FlowerSeedAtTargetLocation = false;
            vm.LegendaryAtTargetLocation = false;
            Assert.IsTrue(vm.IsFlowerSeedTargetSelectionEnabled && vm.IsFlowerSeedScanButtonEnabled);
            Assert.IsTrue(vm.IsLegendaryTargetSelectionEnabled && vm.IsLegendaryScanButtonEnabled);
            Assert.AreEqual(flower, vm.SelectedFlowerSeed);
            Assert.AreEqual(legendary, vm.SelectedLegendaryTarget);
            changed.Clear();
            vm.IsIndependentTaskRunning = true;
            Assert.IsFalse(vm.IsFlowerSeedTargetSelectionEnabled || vm.IsFlowerSeedScanButtonEnabled);
            Assert.IsFalse(vm.IsLegendaryTargetSelectionEnabled || vm.IsLegendaryScanButtonEnabled);
            CollectionAssert.Contains(changed, nameof(vm.IsFlowerSeedTargetSelectionEnabled));
            CollectionAssert.Contains(changed, nameof(vm.IsLegendaryTargetSelectionEnabled));
            vm.IsFlowerSeedScanning = true;
            vm.IsLegendaryScanning = true;
            Assert.IsTrue(vm.IsFlowerSeedScanButtonEnabled && vm.IsLegendaryScanButtonEnabled);
        }
        finally
        {
            Microsoft.Windows.ApplicationModel.DynamicDependency.Bootstrap.Shutdown();
        }
    }

    [TestMethod]
    [DataRow(IndependentTaskKind.FlowerSeedChallenge, false)]
    [DataRow(IndependentTaskKind.FlowerSeedChallenge, true)]
    [DataRow(IndependentTaskKind.LegendaryChallenge, false)]
    [DataRow(IndependentTaskKind.LegendaryChallenge, true)]
    public async Task ChallengeAtCurrentLocationDoesNotRequireTargetSelection(IndependentTaskKind kind, bool hasSelection)
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        if (kind == IndependentTaskKind.LegendaryChallenge)
        {
            Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.LegendaryScan)).Success);
            await WaitStoppedAsync(fixture.Service);
        }
        fixture.Service.SetSettings(new()
        {
            FlowerSeedOptions = hasSelection ? [new(1, "旧花种")] : [],
            FlowerSeedTargetNumber = hasSelection ? 1 : 0,
            LegendaryTargetName = hasSelection ? "圣羽翼王" : string.Empty,
            FlowerSeedAtTargetLocation = true,
            LegendaryAtTargetLocation = true
        });
        if (kind == IndependentTaskKind.LegendaryChallenge && !hasSelection)
            Assert.AreEqual(string.Empty, fixture.Service.Settings.LegendaryTargetName);
        var resumes = fixture.Runtime.Resumes;

        Assert.IsTrue((await fixture.Service.StartAsync(kind)).Success);
        await WaitStoppedAsync(fixture.Service);

        Assert.IsTrue(fixture.Runner.ChallengeStarted.Task.IsCompleted);
        Assert.IsTrue(fixture.Runner.AtTargetLocation);
        if (kind == IndependentTaskKind.FlowerSeedChallenge) Assert.IsNull(fixture.Runner.Target);
        Assert.AreEqual(resumes + 1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    public async Task LockedFlowerSeedCannotStartAnAutomaticChallenge()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        var settings = new IndependentTaskSettings
        {
            FlowerSeedOptions = [new(1, "小皮球"), new(2, "小皮球", IsLocked: true)],
            FlowerSeedTargetNumber = 2
        };
        fixture.Service.SetSettings(settings);

        var challenge = await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge);
        Assert.IsFalse(challenge.Success);
        StringAssert.Contains(challenge.Message, "未解锁");
        StringAssert.Contains(challenge.Message, "重新扫描");

        settings.FlowerSeedAtTargetLocation = true;
        fixture.Service.SetSettings(settings);
        var daily = await fixture.Service.StartDailyAsync([IndependentTaskKind.FlowerSeedChallenge], settings);
        Assert.IsFalse(daily.Success);
        StringAssert.Contains(daily.Message, "未解锁");
        Assert.AreEqual(0, fixture.Runtime.Suspends);
        Assert.IsFalse(fixture.Runner.ChallengeStarted.Task.IsCompleted);
    }

    [TestMethod]
    public async Task ChallengeRequiresASelectedNumberFromTheCurrentScan()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        fixture.Service.SetSettings(new()
        {
            FlowerSeedOptions = [new(1, "小皮球")],
            FlowerSeedTargetNumber = 2
        });

        var result = await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(0, fixture.Runtime.Suspends);
        Assert.IsFalse(fixture.Runner.ChallengeStarted.Task.IsCompleted);
        Assert.AreEqual(0, fixture.Window.ForegroundCalls);
    }

    [TestMethod]
    [DataRow(IndependentTaskKind.FlowerSeedChallenge)]
    [DataRow(IndependentTaskKind.FlowerSeedScan)]
    public async Task StartingAnIndependentTaskBringsTheGameForwardOnceAfterRuntimeDrains(IndependentTaskKind kind)
    {
        var fixture = new Fixture(blockDrain: true);
        fixture.Runner.Hold = true;
        await fixture.Service.LoadSettingsAsync();
        fixture.Window.OnForeground = window =>
        {
            Assert.IsTrue(fixture.Runtime.IsSuspended && fixture.Runtime.Drained);
            Assert.AreSame(fixture.Runtime.CurrentState.TargetWindow, window);
        };
        try
        {
            Assert.IsTrue((await fixture.Service.StartAsync(kind)).Success);
            await fixture.Runtime.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(0, fixture.Window.ForegroundCalls);
            fixture.Runtime.DrainRelease.TrySetResult();
            await (kind == IndependentTaskKind.FlowerSeedScan ? fixture.Runner.ScanStarted : fixture.Runner.ChallengeStarted)
                .Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(1, fixture.Window.ForegroundCalls);
            Assert.IsFalse((await fixture.Service.StartAsync(kind)).Success);
            Assert.AreEqual(1, fixture.Window.ForegroundCalls);
        }
        finally
        {
            fixture.Runtime.DrainRelease.TrySetResult();
            await fixture.Service.StopAsync();
        }
        Assert.AreEqual(1, fixture.Window.ForegroundCalls);
    }

    [TestMethod]
    [DataRow(false, 0)]
    [DataRow(false, 1)]
    [DataRow(true, 2)]
    [DataRow(true, 3)]
    [DataRow(false, 4)]
    public async Task StartupChecksWorldAndTriesAtMostThreeEscapes(bool daily, int menuDepth)
    {
        var capture = new FlowerSeedChallengeRunnerTests.FreshListCapture();
        if (menuDepth == 0) capture.Scene = 0;
        var worldFrames = 0;
        var images = new FlowerSeedChallengeRunnerTests.Images { BeforeWorldMatch = () => worldFrames++ };
        var keyboard = new FlowerSeedChallengeRunnerTests.Keyboard();
        keyboard.DuringSequence = _ =>
        {
            if (keyboard.Keys.Count == menuDepth) capture.Scene = 0;
        };
        var fixture = new Fixture(worldRecovery: new(capture, images, keyboard));
        await fixture.Service.LoadSettingsAsync();

        var result = daily
            ? await fixture.Service.StartDailyAsync(
                [IndependentTaskKind.FlowerSeedChallenge, IndependentTaskKind.LegendaryChallenge], fixture.Service.Settings)
            : await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge);
        Assert.IsTrue(result.Success, result.Message);
        await WaitStoppedAsync(fixture.Service, timeoutSeconds: 10);

        CollectionAssert.AreEqual(Enumerable.Repeat("Esc", Math.Min(menuDepth, 3)).ToArray(), keyboard.Keys.Select(k => k.Key).ToArray());
        Assert.AreEqual(1, fixture.Runtime.Resumes);
        if (menuDepth > 3)
        {
            Assert.IsFalse(fixture.Runner.ChallengeStarted.Task.IsCompleted);
            StringAssert.Contains(fixture.Service.StatusMessage, "未能回到大世界");
            return;
        }
        Assert.AreEqual(2, worldFrames);
        Assert.HasCount(daily ? 2 : 1, fixture.Runner.RunCounts);
    }

    [TestMethod]
    public async Task StoppingDuringStartupRecoveryDoesNotStartTheTask()
    {
        var keyboard = new FlowerSeedChallengeRunnerTests.Keyboard();
        var fixture = new Fixture(worldRecovery: new(new FlowerSeedChallengeRunnerTests.FreshListCapture(),
            new FlowerSeedChallengeRunnerTests.Images(), keyboard));
        await fixture.Service.LoadSettingsAsync();

        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge)).Success);
        await keyboard.Released.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.Service.StopAsync();

        Assert.AreEqual("Esc", keyboard.Keys.Single().Key);
        Assert.IsFalse(fixture.Runner.ChallengeStarted.Task.IsCompleted);
        Assert.AreEqual(1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    public async Task ChallengeAcceptsAnOptionWithoutACatalogMatch()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        fixture.Service.SetSettings(new()
        {
            FlowerSeedOptions = [new(1, "电球羊羊")],
            FlowerSeedTargetNumber = 1
        });

        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge)).Success);
        await WaitStoppedAsync(fixture.Service);

        Assert.AreEqual(new FlowerSeedOption(1, "电球羊羊"), fixture.Runner.Target);
        Assert.AreEqual(6, fixture.Runner.RunCount);
        Assert.AreEqual(("花种挑战完成，成功 6 次", "已退出并返回大世界"), fixture.Runtime.Results.Single());
        Assert.HasCount(1, fixture.Notifications.Payloads);
        Assert.AreEqual(1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task FailedChallengeReportsResultNotifiesAndResumesRuntime(bool notificationAccepted)
    {
        var fixture = new Fixture();
        fixture.Runner.Failure = "连续 3 次失败：<友爱星飞> & 等待检查";
        fixture.Notifications.ShowSucceeds = notificationAccepted;
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge)).Success);

        await WaitStoppedAsync(fixture.Service);

        Assert.AreEqual(("花种挑战已停止", fixture.Runner.Failure), fixture.Runtime.Results.Single());
        Assert.AreEqual(("花种挑战未完成", fixture.Runner.Failure + "。"), fixture.Notifications.Payloads.Single());
        Assert.IsTrue(fixture.Runtime.Progress.Any(item => item.Name == "花种挑战"
            && item.Progress?.Stage == "任务失败" && item.Progress.Operation == fixture.Runner.Failure));
        Assert.AreEqual(1, fixture.Runtime.Resumes);
        Assert.IsFalse(fixture.Runtime.IsSuspended);
        Assert.IsFalse(fixture.Service.IsRunning);
        Assert.IsNull(fixture.Runtime.LastTaskName);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CancelledChallengeDoesNotNotifyOrReportCompletionAndResumesRuntime(bool cancelWhileDraining)
    {
        var fixture = new Fixture(blockDrain: cancelWhileDraining);
        fixture.Runner.Hold = true;
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge)).Success);
        if (cancelWhileDraining)
            await fixture.Runtime.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        else
            await fixture.Runner.ChallengeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await fixture.Service.StopAsync();

        Assert.AreEqual(0, fixture.Notifications.Payloads.Count);
        Assert.AreEqual(0, fixture.Runtime.Results.Count);
        Assert.IsFalse(fixture.Runtime.Progress.Any(item => item.Progress?.Stage == "任务失败"));
        Assert.AreEqual(1, fixture.Runtime.Resumes);
        Assert.IsFalse(fixture.Runtime.IsSuspended);
        Assert.IsFalse(fixture.Service.IsRunning);
        Assert.IsNull(fixture.Runtime.LastTaskName);
        Assert.AreEqual(!cancelWhileDraining, fixture.Runner.ChallengeStarted.Task.IsCompleted);
    }

    [TestMethod]
    public async Task ScanClearsSavedChoicesBeforeWaitingForRuntimeToDrain()
    {
        var fixture = new Fixture(blockDrain: true);
        await fixture.Service.LoadSettingsAsync();
        try
        {
            Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);
            await fixture.Runtime.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.AreEqual(0, fixture.Service.Settings.FlowerSeedOptions.Count);
            Assert.AreEqual(0, fixture.Service.Settings.FlowerSeedTargetNumber);
            AssertCleared(fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!);
            Assert.IsFalse(fixture.Runner.ScanStarted.Task.IsCompleted, "实时任务排空前不得截图或输入。");
            Assert.AreEqual(0, fixture.Runtime.Results.Count);

            fixture.Runtime.DrainRelease.TrySetResult();
            await fixture.Runner.ScanStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitStoppedAsync(fixture.Service);
            Assert.AreEqual(1, fixture.Runtime.Resumes);
        }
        finally
        {
            await fixture.Service.StopAsync();
        }
    }

    [TestMethod]
    public async Task CancelledScanKeepsPreviousChoicesClearedAndResumesRuntime()
    {
        var fixture = new Fixture();
        fixture.Runner.Hold = true;
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);
        await fixture.Runner.ScanStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await fixture.Service.StopAsync();

        AssertCleared(fixture.Service.Settings);
        AssertCleared(fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!);
        Assert.AreEqual(0, fixture.Runtime.Results.Count);
        Assert.AreEqual(1, fixture.Runtime.Resumes);
        Assert.IsFalse(fixture.Service.IsRunning);
        Assert.IsNull(fixture.Runtime.LastTaskName);
    }

    [TestMethod]
    public async Task FailedScanKeepsChoicesClearedAndReportsFailure()
    {
        var fixture = new Fixture();
        fixture.Runner.Failure = "未识别到花种列表";
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);

        await WaitStoppedAsync(fixture.Service);

        AssertCleared(fixture.Service.Settings);
        AssertCleared(fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!);
        Assert.AreEqual(("扫描花种已停止", fixture.Runner.Failure), fixture.Runtime.Results.Single());
        Assert.HasCount(1, fixture.Notifications.Payloads);
        Assert.IsTrue(fixture.Runtime.Progress.Any(item => item.Progress?.Stage == "任务失败"
            && item.Progress.Operation == "未识别到花种列表"));
        Assert.AreEqual(1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    public async Task SuccessfulScanPreservesEveryNumberIncludingDuplicateAndUnmatchedNamesAndReplacesPreviousChoices()
    {
        var fixture = new Fixture();
        fixture.Runner.Options = [new(1, "小皮球"), new(2, "电球羊羊"), new(3, "小皮球"), new(4, "")];
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);

        await WaitStoppedAsync(fixture.Service);

        CollectionAssert.AreEqual(fixture.Runner.Options.ToArray(), fixture.Service.Settings.FlowerSeedOptions);
        Assert.AreEqual(0, fixture.Service.Settings.FlowerSeedTargetNumber);
        var saved = fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!;
        CollectionAssert.AreEqual(fixture.Service.Settings.FlowerSeedOptions, saved.FlowerSeedOptions);
        Assert.AreEqual(0, saved.FlowerSeedTargetNumber);
        Assert.AreEqual(4, saved.FlowerSeedOptions.Count);
        Assert.AreEqual(1, fixture.Runtime.Results.Count);
        Assert.AreEqual("扫描完成，共识别 4 个花种", fixture.Runtime.Results.Single().Title);
        Assert.AreEqual(1, fixture.Runtime.Resumes);
        Assert.IsFalse((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge)).Success);

        fixture.Runner.Options = [new(1, "怖哭菇")];
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);
        await WaitStoppedAsync(fixture.Service);
        var rescanned = fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!;
        CollectionAssert.AreEqual(new[] { new FlowerSeedOption(1, "怖哭菇") }, rescanned.FlowerSeedOptions);
        Assert.AreEqual(0, rescanned.FlowerSeedTargetNumber);
        Assert.AreEqual(1, rescanned.FlowerSeedOptions.Count);
        Assert.AreEqual("扫描完成，共识别 1 个花种", fixture.Runtime.Results.Last().Title);
        Assert.AreEqual(2, fixture.Runtime.Results.Count);
        Assert.HasCount(0, fixture.Notifications.Payloads);
    }

    [TestMethod]
    public async Task PendingSettingsWriteCannotRestorePreviousScanChoices()
    {
        var fixture = new Fixture();
        await fixture.Service.LoadSettingsAsync();
        using var oldSave = new AsyncPause();
        fixture.Store.BeforeSave = _ => fixture.Store.SaveCount == 1 ? oldSave.PauseAsync("") : Task.CompletedTask;
        fixture.Service.SetSettings(fixture.Service.Settings);
        await oldSave.WaitUntilEnteredAsync();

        var start = fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan);
        Assert.IsFalse(start.IsCompleted, "新扫描必须等旧设置写入结束后再持久化清空。");
        oldSave.Dispose();
        Assert.IsTrue((await start.WaitAsync(TimeSpan.FromSeconds(5))).Success);
        await WaitStoppedAsync(fixture.Service);

        var saved = fixture.Store.ReadSaved<IndependentTaskSettings>(SettingsKeys.IndependentTaskSettings)!;
        CollectionAssert.AreEqual(new[] { new FlowerSeedOption(1, "小皮球") }, saved.FlowerSeedOptions);
        Assert.AreEqual(0, saved.FlowerSeedTargetNumber);
    }

    [TestMethod]
    public async Task ChallengeKeepsStartupTargetRunCountAndCurrentBattleSettingsWhileRuntimeDrains()
    {
        var fixture = new Fixture(blockDrain: true);
        fixture.Runner.Hold = true;
        await fixture.Service.LoadSettingsAsync();
        fixture.Service.SetSettings(new()
        {
            FlowerSeedOptions = [new(1, "小皮球"), new(2, "小皮球")],
            FlowerSeedTargetNumber = 2,
            FlowerSeedRunCount = 4
        });
        fixture.Runtime.BattleSettings.ReleaseSequence = [AutoBattleReleaseStep.CreateSkill("2")];
        fixture.Runtime.BattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        fixture.Runtime.BattleSettings.KeyboardHoldDurationMs = 250;
        try
        {
            Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedChallenge)).Success);
            await fixture.Runtime.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var settings = fixture.Service.Settings;
            settings.FlowerSeedTargetNumber = 1;
            settings.FlowerSeedRunCount = 9;
            fixture.Service.SetSettings(settings);
            fixture.Runtime.BattleSettings.ReleaseSequence[0].SkillKey = "1";
            fixture.Runtime.BattleSettings.FlowerSeedReleaseSequence[0].SkillKey = "3";
            fixture.Runtime.BattleSettings.KeyboardHoldDurationMs = 500;
            fixture.Runtime.BattleSettings.IsEnabled = true;
            Assert.IsFalse(fixture.Runner.ChallengeStarted.Task.IsCompleted);

            fixture.Runtime.DrainRelease.TrySetResult();
            await fixture.Runner.ChallengeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(new FlowerSeedOption(2, "小皮球"), fixture.Runner.Target);
            Assert.AreEqual(4, fixture.Runner.RunCount);
            Assert.IsNotNull(fixture.Runner.BattleSettings);
            Assert.AreEqual("2", fixture.Runner.BattleSettings.ReleaseSequence.Single().SkillKey);
            Assert.AreEqual("4", fixture.Runner.BattleSettings.FlowerSeedReleaseSequence.Single().SkillKey);
            Assert.AreEqual(250, fixture.Runner.BattleSettings.KeyboardHoldDurationMs);
            Assert.IsFalse(fixture.Runner.BattleSettings.IsEnabled);
            Assert.AreNotSame(fixture.Runtime.CurrentState.Options.AutoBattleSettings, fixture.Runner.BattleSettings);
            Assert.IsTrue(fixture.Runtime.Progress.Any(item => item.Name == "花种挑战"
                && item.Progress?.Stage == "魔法师手册"));
        }
        finally
        {
            await fixture.Service.StopAsync();
        }

        Assert.AreEqual(1, fixture.Runtime.Resumes);
    }

    [TestMethod]
    public async Task IndependentTaskDoesNotResumeAnExistingExternalSuspension()
    {
        var fixture = new Fixture(suspended: true);
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);

        await WaitStoppedAsync(fixture.Service);

        Assert.AreEqual(1, fixture.Runtime.Suspends);
        Assert.AreEqual(0, fixture.Runtime.Resumes);
        Assert.IsTrue(fixture.Runtime.IsSuspended);
    }

    [TestMethod]
    [DataRow(IndependentTaskKind.FlowerSeedChallenge)]
    [DataRow(IndependentTaskKind.LegendaryChallenge)]
    public async Task ExistingTasksRemainExclusiveAndRunUntilStopped(IndependentTaskKind kind)
    {
        var fixture = new Fixture();
        fixture.Runner.Hold = true;
        await fixture.Service.LoadSettingsAsync();
        Assert.IsTrue((await fixture.Service.StartAsync(kind)).Success);
        await fixture.Runtime.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(fixture.Service.IsRunning);
        Assert.IsFalse((await fixture.Service.StartAsync(IndependentTaskKind.FlowerSeedScan)).Success);
        CollectionAssert.AreEqual(new[] { new FlowerSeedOption(1, "友爱星飞"), new FlowerSeedOption(2, "旧花种") },
            fixture.Service.Settings.FlowerSeedOptions);
        Assert.IsFalse(fixture.Runner.ScanStarted.Task.IsCompleted);

        await fixture.Service.StopAsync();

        Assert.AreEqual(1, fixture.Runtime.Resumes);
        Assert.IsFalse(fixture.Service.IsRunning);
    }

    private static void AssertCleared(IndependentTaskSettings settings)
    {
        Assert.AreEqual(0, settings.FlowerSeedOptions.Count);
        Assert.AreEqual(0, settings.FlowerSeedTargetNumber);
    }

    private static async Task WaitStoppedAsync(IndependentTaskService service, int timeoutSeconds = 5)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnStateChanged(object? sender, EventArgs args)
        {
            if (!service.IsRunning) stopped.TrySetResult();
        }

        service.StateChanged += OnStateChanged;
        try
        {
            if (!service.IsRunning) stopped.TrySetResult();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(timeoutSeconds));
        }
        finally
        {
            service.StateChanged -= OnStateChanged;
        }
    }

    private sealed class TestLogger : ILogger<IndependentTaskService>
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> format) => Entries.Enqueue((level, format(state, error)));
    }

    private sealed class Fixture
    {
        public RuntimeStub Runtime { get; }
        public RunnerStub Runner { get; }
        public ControlledSettingsStore Store { get; } = new();
        public NotificationStub Notifications { get; } = new();
        public WindowStub Window { get; } = new();
        public IndependentTaskService Service { get; }

        public Fixture(bool blockDrain = false, bool suspended = false, ILogger<IndependentTaskService>? logger = null,
            WorldRecovery? worldRecovery = null, IInterceptionDriverService? interceptionDriverService = null,
            Func<Task<bool>>? ensureInterceptionDriverInstalledAsync = null)
        {
            Runtime = new(blockDrain, suspended);
            Runner = new(Runtime);
            Store.Seed(SettingsKeys.IndependentTaskSettings, new IndependentTaskSettings
            {
                FlowerSeedOptions = [new(1, "友爱星飞"), new(2, "旧花种")],
                FlowerSeedTargetNumber = 1
            });
            Service = new(Runtime, Store, Runner, Notifications, Window, null!, null!, null!, null!, null!, null!,
                logger ?? NullLogger<IndependentTaskService>.Instance, worldRecovery: worldRecovery,
                interceptionDriverService: interceptionDriverService,
                ensureInterceptionDriverInstalledAsync: ensureInterceptionDriverInstalledAsync);
        }
    }

    private sealed class InterceptionDriverStub : IInterceptionDriverService
    {
        public bool Installed { get; set; } = true;
        public Uri ReleasePageUri { get; } = new("https://example.invalid/interception");
        public bool IsDriverInstalled() => Installed;
        public Task<InterceptionDriverInstallResult> InstallAsync(
            IProgress<InterceptionDriverInstallProgress>? progress = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new InterceptionDriverInstallResult(Installed, string.Empty));
    }

    private sealed class WindowStub : IGameWindowService
    {
        public bool Alive = true;
        public int ForegroundCalls;
        public Action<CaptureTargetWindow>? OnForeground;
        public string TargetProcessName => "test-game";
        public CaptureTargetWindow? FindGameWindow() => throw new NotSupportedException();
        public bool TryBringGameWindowToForeground(CaptureTargetWindow window)
        {
            ForegroundCalls++;
            OnForeground?.Invoke(window);
            return true;
        }
        public bool IsGameWindowAlive(CaptureTargetWindow window) => Alive;
        public Task WaitForGameExitAsync(CaptureTargetWindow window, CancellationToken cancellationToken = default)
            => Task.Delay(Timeout.Infinite, cancellationToken);
    }

    private sealed class RuntimeStub : IRuntimeSessionControl
    {
        public bool IsRunning => true;
        public bool IsSuspended { get; private set; }
        public AutoBattleSettings BattleSettings { get; } = new();
        public AutoBattleSettings AutoBattleSettings => BattleSettings.Clone();
        public RuntimeTaskState CurrentState { get; } = new(new CaptureTargetWindow { Hwnd = 1 },
            new RecognitionRegionConfig(), new RuntimeTaskStartOptions(), DateTimeOffset.Now);
        public int Suspends;
        public int Resumes;
        public bool Drained;
        public string? LastTaskName;
        public ConcurrentQueue<(string? Name, IndependentTaskProgress? Progress)> Progress = new();
        public ConcurrentQueue<(string Title, string Description)> Results = new();
        public TaskCompletionSource DrainStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DrainRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public RuntimeStub(bool blockDrain, bool suspended)
        {
            IsSuspended = suspended;
            if (!blockDrain) DrainRelease.TrySetResult();
        }

        public void Suspend(string reason) => IsSuspended = true;
        public async Task SuspendAsync(string reason, CancellationToken cancellationToken = default)
        {
            Suspends++;
            Suspend(reason);
            DrainStarted.TrySetResult();
            await DrainRelease.Task.WaitAsync(cancellationToken);
            Drained = true;
        }

        public void Resume() { Resumes++; IsSuspended = false; }
        public void ShowIndependentTaskResult(string title, string description) => Results.Enqueue((title, description));
        public void UpdateIndependentTaskStatus(string? taskName, IndependentTaskProgress? progress = null)
        {
            LastTaskName = taskName;
            Progress.Enqueue((taskName, progress));
        }
    }

    private sealed class RunnerStub(RuntimeStub runtime) : IManualChallengeRunner
    {
        public IReadOnlyList<string> LegendaryNames = ["圣羽翼王", "银月狼王", "新传说精灵"];
        public IReadOnlyList<FlowerSeedOption> ShinySeeds { get; set; } = [];

        public Task<IReadOnlyList<FlowerSeedOption>> CheckFlowerSeedsAsync(RuntimeTaskState state,
            Action<IndependentTaskProgress> progress, CancellationToken cancellationToken)
        {
            Assert.IsTrue(runtime.IsSuspended && runtime.Drained);
            Assert.AreSame(runtime.CurrentState, state);
            progress(new("检查花种", "检查首屏异色"));
            return Task.FromResult(ShinySeeds);
        }

        public async Task<IReadOnlyList<string>> ScanLegendaryAsync(RuntimeTaskState state,
            Action<IndependentTaskProgress> progress, CancellationToken cancellationToken)
        {
            await ScanAsync(state, progress, cancellationToken);
            return LegendaryNames;
        }

        public Task RunLegendaryAsync(RuntimeTaskState state, string targetName, int runCount,
            int difficulty, bool useLegendaryMark, bool atTargetLocation, AutoBattleSettings battleSettings,
            Action<IndependentTaskProgress> progress, CancellationToken cancellationToken)
        {
            UseLegendaryMark = useLegendaryMark;
            Difficulty = difficulty;
            return RunAsync(state, new(0, targetName), runCount, atTargetLocation, preferCondensedMark: false,
                battleSettings, progress, cancellationToken);
        }

        public bool UseLegendaryMark;
        public int Difficulty;

        public IReadOnlyList<FlowerSeedOption> Options = [new(1, "小皮球")];
        public bool Hold;
        public string? Failure;
        public FlowerSeedOption? Target;
        public int RunCount;
        public int Stalls;
        public List<int> RunCounts { get; } = [];
        public AutoBattleSettings? BattleSettings;
        public TaskCompletionSource ScanStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ChallengeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(RuntimeTaskState state, FlowerSeedOption? target,
            int runCount, bool atTargetLocation, bool preferCondensedMark, AutoBattleSettings battleSettings,
            Action<IndependentTaskProgress> progress, CancellationToken cancellationToken)
        {
            Assert.IsTrue(runtime.IsSuspended && runtime.Drained);
            Assert.AreSame(runtime.CurrentState, state);
            Target = target;
            RunCount = runCount;
            BattleSettings = battleSettings;
            AtTargetLocation = atTargetLocation;
            PreferCondensedMark = preferCondensedMark;
            progress(new("魔法师手册", "点击挑战页", "学院作业"));
            ChallengeStarted.TrySetResult();
            RunCounts.Add(runCount);
            if (Stalls-- > 0)
                throw new RocoPilot.Services.IndependentTasks.Engine.TaskStalledException("测试卡住") { CompletedRuns = 2 };
            if (Failure is not null) throw new InvalidOperationException(Failure);
            if (Hold) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        public bool AtTargetLocation;
        public bool PreferCondensedMark;

        public async Task<IReadOnlyList<FlowerSeedOption>> ScanAsync(RuntimeTaskState state,
            Action<IndependentTaskProgress> progress, CancellationToken cancellationToken)
        {
            Assert.IsTrue(runtime.IsSuspended && runtime.Drained);
            Assert.AreSame(runtime.CurrentState, state);
            progress(new("扫描花种", "向下滚动", "小皮球"));
            ScanStarted.TrySetResult();
            if (Failure is not null) throw new InvalidOperationException(Failure);
            if (Hold) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Options;
        }
    }

    private static EncounterSeasonConfig CreateS5Config() => new()
    {
        CurrentSeasonId = "S5",
        PermanentLegendaryTargets = ["圣羽翼王", "龙息帕尔", "机幕方舟"],
        Seasons =
        [
            new EncounterSeasonDefinition
            {
                Id = "S5",
                Name = "S5赛季",
                DateRange = "2026/11/5-2026/12/30",
                EncounterTypeName = "圣龙",
                LimitedLegendary = new LimitedLegendaryDefinition { Name = "冥古龙", StartDate = "2026/11/20" }
            }
        ]
    };

    private sealed class SeasonConfigStub(EncounterSeasonConfig config) : IEncounterSeasonConfigService
    {
        public EncounterSeasonConfig Config { get; } = config;
        public EncounterSeasonConfig Load() => Config;
        public EncounterSeasonDefinition? GetCurrentSeason() =>
            Config.Seasons.FirstOrDefault(season => season.Id == Config.CurrentSeasonId);
    }

    private sealed class NotificationStub : IAppNotificationService
    {
        public ConcurrentQueue<(string Title, string Message)> Payloads { get; } = new();
        public ConcurrentQueue<bool> OpenGame { get; } = new();
        public bool ShowSucceeds = true;
        public string? LastError => null;
        public bool IsEnabled { get; private set; } = true;
        public bool IsSoundEnabled { get; private set; } = true;
        public Task InitializeAsync() => Task.CompletedTask;
        public Task SetEnabledAsync(bool enabled) { IsEnabled = enabled; return Task.CompletedTask; }
        public Task SetSoundEnabledAsync(bool enabled) { IsSoundEnabled = enabled; return Task.CompletedTask; }
        public void Unregister() { }
        public Task<bool> ShowAsync(string title, string message, string? imagePath = null, bool openGame = false)
        {
            Payloads.Enqueue((title, message));
            OpenGame.Enqueue(openGame);
            return Task.FromResult(ShowSucceeds);
        }
    }
}
