using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Configuration;
using RocoPilot.Models.Encounters;
using RocoPilot.Models.Statistics;
using RocoPilot.Services.Statistics;
using RocoPilot.Tests.TestDoubles;
using RocoPilot.ViewModels;

namespace RocoPilot.Tests;

[TestClass]
public sealed class StatisticsViewModelTests
{
    [TestMethod]
    [DataRow("add-account")]
    [DataRow("delete-account")]
    [DataRow("clear")]
    [DataRow("add-encounter")]
    [DataRow("add-shiny")]
    [DataRow("confirm-shiny")]
    [DataRow("discard-shiny")]
    public async Task PageOperationsReportSaveFailuresAndCanBeRetried(string operation)
    {
        var (service, store) = await CreateServiceAsync();
        var viewModel = CreateViewModel(service);
        viewModel.Overview.PendingEditor.EncounterCount = 35;
        var before = JsonSerializer.Serialize(service.CurrentDocument);
        Func<Task> action = operation switch
        {
            "add-account" => async () => { await viewModel.AddAccountAsync("300"); },
            "delete-account" => () => viewModel.DeleteAccountAsync("100"),
            "clear" => viewModel.ClearAllAsync,
            "add-encounter" => async () => { await viewModel.AddEncounterAsync("S1", "精灵", 1); },
            "add-shiny" => async () => { await viewModel.AddShinyAsync("S1", "精灵", 1); },
            "confirm-shiny" => viewModel.ConfirmLatestPendingShinyAsync,
            "discard-shiny" => viewModel.DiscardLatestPendingShinyAsync,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        store.BeforeSave = _ => throw new IOException("save failed");

        await viewModel.RunOperationAsync("操作失败", action);

        Assert.IsTrue(viewModel.IsNotificationOpen);
        Assert.AreEqual(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error, viewModel.NotificationSeverity);
        Assert.AreEqual("操作失败", viewModel.NotificationTitle);
        Assert.AreEqual("save failed", viewModel.NotificationMessage);
        Assert.AreEqual("100", service.SelectedAccountUid);
        Assert.AreEqual(before, JsonSerializer.Serialize(service.CurrentDocument));
        Assert.AreEqual(8, service.CurrentDocument.Accounts[0].Seasons.Single(s => s.Id == "S1").Encounters.Single().Count);
        Assert.AreEqual(1, viewModel.Overview.PendingShinyCount);
        Assert.AreEqual(35d, viewModel.Overview.PendingEditor.EncounterCount);

        store.BeforeSave = null;
        await viewModel.RunOperationAsync("操作失败", action);
        Assert.AreNotEqual(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error, viewModel.NotificationSeverity);
        Assert.AreNotEqual(before, JsonSerializer.Serialize(service.CurrentDocument));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task DetailOperationKeepsOriginalAccountAfterSelectionChanges(bool shiny, bool delete)
    {
        var (service, _) = await CreateServiceAsync();
        var document = service.CurrentDocument;
        document.Accounts[1].Seasons.Add(new()
        {
            Id = "S1",
            Encounters = [new() { Name = "精灵", Count = 8, Season = "S1" }]
        });
        foreach (var account in document.Accounts)
            account.Seasons.Single(s => s.Id == "S1").ShinyCaptures.Add(new()
            {
                Id = "shared-id", Name = "精灵", Season = "S1", CapturedAt = DateTimeOffset.Now
            });
        await service.ReplaceAsync(document);
        var viewModel = CreateViewModel(service);
        var originalUid = viewModel.Overview.SelectedAccount!.Uid;
        var encounter = viewModel.Overview.Seasons.Single(s => s.Id == "S1").PollutionCounts.Single();
        var capture = new ShinyCaptureDetailItem("shared-id", "精灵", "S1", DateTimeOffset.Now, 0, 1, 1);
        service.SetSelectedAccountUid("200");

        if (shiny)
        {
            if (delete) await viewModel.DeleteShinyCaptureAsync(originalUid, capture);
            else await viewModel.EditShinyCaptureAsync(originalUid, capture, "改名", 12, capture.CapturedAt);
        }
        else
        {
            if (delete) await viewModel.DeleteEncounterAsync(originalUid, "S1", encounter);
            else await viewModel.EditEncounterAsync(originalUid, "S1", encounter, "改名", 12);
        }

        var accounts = service.CurrentDocument.Accounts;
        var original = accounts.Single(a => a.Uid == "100").Seasons.Single(s => s.Id == "S1");
        var selected = accounts.Single(a => a.Uid == "200").Seasons.Single(s => s.Id == "S1");
        Assert.AreEqual("精灵", selected.Encounters.Single().Name);
        Assert.AreEqual(8, selected.Encounters.Single().Count);
        Assert.AreEqual("精灵", selected.ShinyCaptures.Single().Name);
        if (shiny)
        {
            Assert.AreEqual(delete ? 0 : 1, original.ShinyCaptures.Count);
            if (!delete) Assert.AreEqual("改名", original.ShinyCaptures.Single().Name);
        }
        else
        {
            Assert.AreEqual(delete ? 0 : 1, original.Encounters.Count);
            if (!delete) Assert.AreEqual(12, original.Encounters.Single().Count);
        }
        Assert.AreEqual("200", viewModel.Overview.SelectedAccount!.Uid);
    }

    [TestMethod]
    public async Task DetailOperationFailsIfOriginalAccountWasDeleted()
    {
        var (service, store) = await CreateServiceAsync();
        var viewModel = CreateViewModel(service);
        var uid = viewModel.Overview.SelectedAccount!.Uid;
        var encounter = viewModel.Overview.Seasons.Single(s => s.Id == "S1").PollutionCounts.Single();
        await service.DeleteAccountAsync(uid);
        var saves = store.SaveCount;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            viewModel.EditEncounterAsync(uid, "S1", encounter, "改名", 12));

        Assert.AreEqual(saves, store.SaveCount);
        Assert.AreEqual("200", service.CurrentDocument.Accounts.Single().Uid);
        Assert.AreEqual(0, service.CurrentDocument.Accounts.Single().Seasons.Count);
    }

    [TestMethod]
    public async Task OldEventAndOperationResultCannotRollBackNewerDocument()
    {
        var (service, _) = await CreateServiceAsync();
        var nestedWrite = false;
        service.DocumentChanged += (_, _) =>
        {
            if (nestedWrite) return;
            nestedWrite = true;
            // 第二次提交先于第一次通知送达 ViewModel。
            service.EditEncounterAsync("100", "S1", "精灵", "精灵", 25, DateTimeOffset.Now).GetAwaiter().GetResult();
        };
        var viewModel = CreateViewModel(service);

        await viewModel.AddEncounterAsync("S1", "精灵", 10);

        Assert.AreEqual(25, viewModel.Overview.Seasons.Single(item => item.Id == "S1").PollutionTotal);
    }

    [TestMethod]
    public async Task BackgroundEventsShareOneRefreshAndUseLatestAccountSelection()
    {
        var (service, _) = await CreateServiceAsync();
        var queue = new ConcurrentQueue<Action>();
        var viewModel = CreateViewModel(service, dispatch: queue.Enqueue);
        service.SetSelectedAccountUid("200");
        service.SetSelectedAccountUid("100");
        await service.UpsertEncounterAsync("S1", "精灵", 12, DateTimeOffset.Now);
        await service.UpsertEncounterAsync("S1", "精灵", 13, DateTimeOffset.Now);

        Assert.AreEqual(1, queue.Count);
        queue.TryDequeue(out var refresh);
        refresh!();

        Assert.AreEqual("100", viewModel.Overview.SelectedAccount?.Uid);
        Assert.AreEqual(33, viewModel.Overview.Seasons.Single(item => item.Id == "S1").PollutionTotal);
    }

    [TestMethod]
    public async Task LocalOperationRefreshesOnceThroughServiceEvent()
    {
        var (service, _) = await CreateServiceAsync();
        var viewModel = CreateViewModel(service);
        var refreshCount = 0;
        viewModel.Overview.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(StatisticsOverviewViewModel.Seasons)) refreshCount++;
        };

        await viewModel.AddEncounterAsync("S1", "精灵", 10);

        Assert.AreEqual(1, refreshCount);
    }

    [TestMethod]
    public async Task DisplayingAndRefreshingAccountDoesNotConfirmActiveAccount()
    {
        var (service, _) = await CreateServiceAsync();
        service.RequireActiveAccountSelection();
        var viewModel = CreateViewModel(service);
        await service.UpsertEncounterAsync("S1", "精灵", 10, DateTimeOffset.Now);

        Assert.IsTrue(service.IsActiveAccountSelectionRequired);
        Assert.IsNull(service.ActiveAccountUid);
        Assert.AreEqual("100", viewModel.Overview.SelectedAccount?.Uid);

        // 再次点击当前展示账号也属于明确选择。
        viewModel.SelectAccount(viewModel.Overview.SelectedAccount!);
        Assert.AreEqual("100", service.ActiveAccountUid);
        Assert.IsFalse(service.IsActiveAccountSelectionRequired);
    }

    [TestMethod]
    public async Task LoadRetriesAfterReadFailureAndCoalescesConcurrentLoads()
    {
        var store = new ControlledSettingsStore();
        store.Seed(SettingsKeys.StatisticsData, StatisticsOverviewViewModelTests.Document());
        store.BeforeRead = _ => throw new IOException("read failed");
        var service = new StatisticsService(store, NullLogger<StatisticsService>.Instance);
        var catalog = new StatisticsSpiritCatalogStub();
        var viewModel = CreateViewModel(service, catalog: catalog);
        await viewModel.LoadAsync();
        Assert.AreEqual(0, viewModel.Overview.Accounts.Count);

        store.BeforeRead = null;
        using var pause = new AsyncPause();
        catalog.BeforeLoad = () => pause.PauseAsync(string.Empty);
        var loading = viewModel.LoadAsync();
        await pause.WaitUntilEnteredAsync();
        Assert.AreEqual(2, viewModel.Overview.Accounts.Count);
        var sameLoading = viewModel.LoadAsync();
        Assert.AreSame(loading, sameLoading);
        pause.Dispose();
        await Task.WhenAll(loading, sameLoading);

        Assert.AreEqual(2, viewModel.Overview.Accounts.Count);
        Assert.AreEqual(3, store.ReadCount);
        Assert.AreEqual(2, catalog.LoadCount);
    }

    [TestMethod]
    public async Task AutomaticRecordsDoNotReloadSeasonConfiguration()
    {
        var (service, _) = await CreateServiceAsync();
        var config = new StatisticsSeasonConfigStub();
        var viewModel = CreateViewModel(service, config: config);
        await viewModel.LoadAsync();
        Assert.AreEqual(1, config.LoadCount);

        await service.RecordEncounterAsync(new EncounterSeasonDefinition { Id = "S1" }, "精灵", DateTimeOffset.Now);
        await service.RecordEncounterAsync(new EncounterSeasonDefinition { Id = "S1" }, "精灵", DateTimeOffset.Now);

        Assert.AreEqual(1, config.LoadCount);
        await viewModel.LoadAsync();
        Assert.AreEqual(2, config.LoadCount);
    }

    [TestMethod]
    public async Task ExportUsesCommittedDataEvenBeforeQueuedRefresh()
    {
        var (service, _) = await CreateServiceAsync();
        var queue = new ConcurrentQueue<Action>();
        var viewModel = CreateViewModel(service, dispatch: queue.Enqueue);
        await service.UpsertEncounterAsync("S1", "精灵", 30, DateTimeOffset.Now);

        var exported = JsonSerializer.Deserialize<StatisticsDocument>(viewModel.ExportToJson(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.AreEqual(38, exported.Accounts[0].Seasons.Single(item => item.Id == "S1").Encounters.Single().Count);
        Assert.AreEqual(StatisticsDocumentFormats.RocoPilotStatistics, exported.Info.Format);
    }

    [TestMethod]
    public async Task SyncIconReflectsFailureIncompleteConfigurationAndRecovery()
    {
        var (service, _) = await CreateServiceAsync();
        var sync = new StatisticsSyncStub();
        var viewModel = CreateViewModel(service, sync: sync);
        var notified = new List<string?>();
        viewModel.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        sync.SetStatus(new StatisticsSyncStatus { IsEnabled = true, IsConfigured = true });
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Visible, viewModel.SyncNormalIconVisibility);
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.SyncDisabledIconVisibility);

        sync.SetStatus(new StatisticsSyncStatus
        {
            IsEnabled = true, IsConfigured = true, HasError = true,
            ErrorMessage = "自动上传统计失败：网络中断\n请稍后重试"
        });
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Visible, viewModel.SyncErrorIconVisibility);
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.SyncNormalIconVisibility);
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.SyncWarningIconVisibility);
        StringAssert.Contains(viewModel.SyncStatusToolTip, "自动上传统计失败：网络中断\n请稍后重试");
        CollectionAssert.Contains(notified, nameof(viewModel.SyncErrorIconVisibility));

        sync.SetStatus(new StatisticsSyncStatus
        {
            IsEnabled = true, IsConfigured = true, HasPendingChanges = true,
            RemoteLastModifiedAt = DateTimeOffset.Now
        });
        Assert.IsTrue(viewModel.HasPendingSyncChanges);
        Assert.IsFalse(viewModel.HasSyncError);
        StringAssert.Contains(viewModel.SyncStatusToolTip, "有本地修改等待上传");

        sync.SetStatus(new StatisticsSyncStatus { IsEnabled = true, IsConfigured = false });
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Visible, viewModel.SyncWarningIconVisibility);
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.SyncErrorIconVisibility);
        StringAssert.Contains(viewModel.SyncStatusToolTip, "配置不完整");

        sync.SetStatus(new StatisticsSyncStatus { IsEnabled = false });
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Visible, viewModel.SyncDisabledIconVisibility);
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.SyncNormalIconVisibility);
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.SyncWarningIconVisibility);
        StringAssert.Contains(viewModel.SyncStatusToolTip, "未启用");

        sync.SetStatus(new StatisticsSyncStatus { IsEnabled = true, IsConfigured = true, Message = "已自动上传统计数据" });
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Visible, viewModel.SyncNormalIconVisibility);
        StringAssert.Contains(viewModel.SyncStatusToolTip, "已自动上传统计数据");
        Assert.IsFalse(viewModel.SyncStatusToolTip.Contains("网络中断", StringComparison.Ordinal));
        StringAssert.StartsWith(viewModel.SyncStatusToolTip, "云同步：已启用\n");

        sync.SetStatus(new StatisticsSyncStatus
        {
            IsEnabled = true, IsConfigured = true, ProviderName = "Cloudflare R2",
            Message = "已自动上传统计数据", RemoteLastModifiedAt = DateTimeOffset.Now
        });
        StringAssert.StartsWith(viewModel.SyncStatusToolTip, "云同步：已启用\nCloudflare R2 · 云端 ");
        Assert.AreEqual(2, viewModel.SyncStatusToolTip.Split('\n').Length);

        sync.SetStatus(new StatisticsSyncStatus
        {
            IsEnabled = true, IsConfigured = true, IsBusy = true, ProviderName = "Cloudflare R2",
            Message = "正在自动上传统计数据", RemoteLastModifiedAt = DateTimeOffset.Now
        });
        Assert.AreEqual("云同步：已启用\nCloudflare R2 · 正在自动上传统计数据", viewModel.SyncStatusToolTip);
    }

    [TestMethod]
    public async Task QueuedSyncEventsShowLatestFailureAndKeepDetailsWhileRetrying()
    {
        var (service, _) = await CreateServiceAsync();
        var queue = new ConcurrentQueue<Action>();
        var sync = new StatisticsSyncStub();
        var viewModel = CreateViewModel(service, dispatch: queue.Enqueue, sync: sync);
        sync.SetStatus(new StatisticsSyncStatus { IsBusy = true, Message = "正在自动上传" });
        sync.SetStatus(new StatisticsSyncStatus { HasError = true, ErrorMessage = "自动上传失败" });
        foreach (var action in queue.ToArray().Reverse()) action();
        Assert.AreEqual(Microsoft.UI.Xaml.Visibility.Visible, viewModel.SyncErrorIconVisibility);
        StringAssert.Contains(viewModel.SyncStatusToolTip, "自动上传失败");

        sync.SetStatus(new StatisticsSyncStatus
        {
            IsBusy = true, HasError = true, Message = "正在测试连接", ErrorMessage = "自动上传失败"
        });
        queue.Last()();
        StringAssert.Contains(viewModel.SyncStatusToolTip, "正在测试连接");
        StringAssert.Contains(viewModel.SyncStatusToolTip, "上次失败：自动上传失败");
    }

    [TestMethod]
    public async Task DelayedSyncEventCannotRestoreOldBusyStatus()
    {
        var (service, _) = await CreateServiceAsync();
        var queue = new ConcurrentQueue<Action>();
        var sync = new StatisticsSyncStub();
        var viewModel = CreateViewModel(service, dispatch: queue.Enqueue, sync: sync);
        sync.SetStatus(new StatisticsSyncStatus { IsBusy = true });
        sync.SetStatus(new StatisticsSyncStatus { IsBusy = false });
        var pending = queue.ToArray();

        pending[1]();
        pending[0]();

        Assert.IsFalse(viewModel.IsSyncBusy);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DeferSurvivesRestartWithoutChangingStatisticsUntilReviewed(bool confirm)
    {
        var (service, store) = await CreateServiceAsync();
        var viewModel = CreateViewModel(service, settings: store);
        await viewModel.LoadAsync();
        var before = JsonSerializer.Serialize(service.CurrentDocument);
        await viewModel.DeferPendingShiniesAsync();
        await viewModel.ConfirmLatestPendingShinyAsync();
        await viewModel.DiscardLatestPendingShinyAsync();
        Assert.AreEqual(before, JsonSerializer.Serialize(service.CurrentDocument));

        var restarted = new StatisticsService(store, NullLogger<StatisticsService>.Instance);
        var restored = CreateViewModel(restarted, settings: store);
        await restored.LoadAsync();
        restarted.SetSelectedAccountUid("100");
        var overview = restored.Overview;
        Assert.AreEqual(1, overview.PendingShinyCount);
        Assert.AreEqual(Visibility.Collapsed, overview.PendingShinyConfirmationVisibility);
        Assert.AreEqual(Visibility.Visible, overview.PendingShinyBadgeVisibility);
        overview.ReviewPendingShinies();
        Assert.AreEqual(Visibility.Visible, overview.PendingShinyConfirmationVisibility);
        Assert.AreEqual(8d, overview.PendingEditor.EncounterCount);
        if (confirm) await restored.ConfirmLatestPendingShinyAsync();
        else await restored.DiscardLatestPendingShinyAsync();

        Assert.AreEqual(Visibility.Collapsed, overview.PendingShinyBadgeVisibility);
        Assert.AreEqual(Visibility.Collapsed, overview.PendingShinyConfirmationVisibility);
        var season = restarted.CurrentDocument.Accounts.Single(item => item.Uid == "100")
            .Seasons.Single(item => item.Id == "S1");
        Assert.AreEqual(confirm ? 1 : 0, season.ShinyCaptures.Count);
        Assert.AreEqual(confirm ? 0 : 8, season.Encounters.Sum(item => item.Count));
    }

    [TestMethod]
    public async Task FailedPendingConfirmationKeepsDraftAndCanBeRetried()
    {
        var (service, store) = await CreateServiceAsync();
        var viewModel = CreateViewModel(service);
        viewModel.Overview.PendingEditor.EncounterCount = 35;
        store.BeforeSave = _ => throw new IOException("save failed");

        await Assert.ThrowsExactlyAsync<IOException>(() => viewModel.ConfirmLatestPendingShinyAsync());

        Assert.AreEqual(1, viewModel.Overview.PendingShinyCount);
        Assert.AreEqual(35d, viewModel.Overview.PendingEditor.EncounterCount);
        store.BeforeSave = null;
        await viewModel.ConfirmLatestPendingShinyAsync();
        Assert.AreEqual(0, viewModel.Overview.PendingShinyCount);
        var capture = service.CurrentDocument.Accounts[0].Seasons.Single(item => item.Id == "S1").ShinyCaptures.Single();
        Assert.AreEqual(35, capture.EncounterCountBeforeCapture);
    }

    private static async Task<(StatisticsService, ControlledSettingsStore)> CreateServiceAsync()
    {
        var store = new ControlledSettingsStore();
        store.Seed(SettingsKeys.StatisticsData, StatisticsOverviewViewModelTests.Document());
        var service = new StatisticsService(store, NullLogger<StatisticsService>.Instance);
        await service.LoadAsync();
        service.SetSelectedAccountUid("100");
        return (service, store);
    }

    private static StatisticsViewModel CreateViewModel(
        StatisticsService service,
        Action<Action>? dispatch = null,
        StatisticsSeasonConfigStub? config = null,
        StatisticsSpiritCatalogStub? catalog = null,
        StatisticsSyncStub? sync = null,
        ControlledSettingsStore? settings = null) => new(
            service,
            new StatisticsUidCoordinatorStub(),
            sync ?? new StatisticsSyncStub(),
            config ?? new StatisticsSeasonConfigStub(),
            catalog ?? new StatisticsSpiritCatalogStub(),
            settings ?? new ControlledSettingsStore(),
            NullLogger<StatisticsViewModel>.Instance,
            dispatch ?? (action => action()));
}
