using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Statistics;
using RocoPilot.Contracts.Services.TextRecognition;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Overlay;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Models.Statistics;
using RocoPilot.Models.TextRecognition;
using RocoPilot.Services;
using RocoPilot.Services.Statistics;
using RocoPilot.ViewModels;

namespace RocoPilot.Tests;

[TestClass]
public sealed class RuntimeCoordinatorTests
{
    [TestMethod]
    public async Task StopsIndependentTaskBeforeRuntimeEvenWhenIndependentStopFails()
    {
        var calls = new List<string>();
        var runtime = new RuntimeStub(calls);
        var tasks = new IndependentStub(calls) { FailStop = true };
        var coordinator = new RuntimeCoordinator(runtime, tasks, CreateUidCoordinator(new DetectionStub()));
        try { await coordinator.StopAsync(); Assert.Fail("应报告独立任务停止失败。"); }
        catch (InvalidOperationException) { }
        CollectionAssert.AreEqual(new[] { "independent-stop", "runtime-stop" }, calls);
    }

    [TestMethod]
    public async Task PreparesUidOnceAndClearsPendingConfirmationOnStop()
    {
        var calls = new List<string>();
        var detection = new DetectionStub();
        var uid = CreateUidCoordinator(detection);
        var coordinator = new RuntimeCoordinator(new RuntimeStub(calls), new IndependentStub(calls), uid);
        var options = new RuntimeTaskStartOptions { EncounterStatisticsEnabled = true };
        Assert.IsTrue((await coordinator.StartAsync(options)).Success);
        Assert.IsNotNull(uid.PendingConfirmation);
        Assert.IsTrue((await coordinator.StartAsync(options)).Success);
        Assert.AreEqual(1, detection.Calls);
        await coordinator.StopAsync();
        Assert.IsNull(uid.PendingConfirmation);
    }

    [TestMethod]
    public async Task StopDuringUidPreparationWaitsAndThenStopsTheStartedRuntime()
    {
        var calls = new List<string>();
        var detection = new DetectionStub { Completion = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var coordinator = new RuntimeCoordinator(new RuntimeStub(calls), new IndependentStub(calls), CreateUidCoordinator(detection));
        var starting = coordinator.StartAsync(new RuntimeTaskStartOptions { EncounterStatisticsEnabled = true });
        await detection.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stopping = coordinator.StopAsync();
        Assert.IsFalse(stopping.IsCompleted);
        detection.Completion.SetResult(StatisticsUidDetectionResult.Failed("unavailable"));
        await Task.WhenAll(starting, stopping).WaitAsync(TimeSpan.FromSeconds(5));
        CollectionAssert.AreEqual(new[] { "runtime-start", "independent-stop", "runtime-stop" }, calls);
        Assert.IsFalse(coordinator.IsRunning);
    }

    [TestMethod]
    public async Task GameExitAutomaticallyStopsAllTasksClearsUidAndSyncsMainViewModel()
    {
        var calls = new List<string>();
        var runtime = new RuntimeStub(calls);
        var tasks = new IndependentStub(calls);
        var uid = CreateUidCoordinator(new DetectionStub());
        var gameWindow = new GameWindowExitStub();
        var coordinator = new RuntimeCoordinator(runtime, tasks, uid, gameWindow);
        var mainViewModel = new MainViewModel(
            coordinator,
            tasks,
            new RedeemCodeStub(),
            new AnnouncementStub(),
            new InfoOverlayStub(),
            new TextRecognitionStub(),
            NullLogger<MainViewModel>.Instance);

        var events = new List<(bool IsRunning, RuntimeStopReason Reason)>();
        var stoppedDueToGameExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.StateChanged += (_, args) =>
        {
            events.Add((args.IsRunning, args.StopReason));
            if (!args.IsRunning && args.StopReason == RuntimeStopReason.GameExited)
            {
                stoppedDueToGameExit.TrySetResult();
            }
        };

        Assert.IsTrue((await coordinator.StartAsync(new RuntimeTaskStartOptions { EncounterStatisticsEnabled = true })).Success);
        await gameWindow.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(coordinator.IsRunning);
        Assert.IsTrue(mainViewModel.IsRealtimeCaptureRunning);
        Assert.IsNotNull(uid.PendingConfirmation);

        gameWindow.SignalGameExited();
        await stoppedDueToGameExit.Task.WaitAsync(TimeSpan.FromSeconds(5));

        CollectionAssert.AreEqual(new[] { "runtime-start", "independent-stop", "runtime-stop" }, calls);
        Assert.IsFalse(coordinator.IsRunning);
        Assert.IsFalse(mainViewModel.IsRealtimeCaptureRunning);
        Assert.AreEqual("启动", mainViewModel.StartStopButtonText);
        Assert.IsTrue(mainViewModel.IsLaunchConfigurationEnabled);
        Assert.IsNull(uid.PendingConfirmation);
        CollectionAssert.AreEqual(
            new[] { (true, RuntimeStopReason.None), (false, RuntimeStopReason.GameExited) },
            events);
    }

    [TestMethod]
    public async Task ManualStopCancelsGameExitMonitorWithoutTriggeringGameExitStop()
    {
        var calls = new List<string>();
        var gameWindow = new GameWindowExitStub();
        var coordinator = new RuntimeCoordinator(
            new RuntimeStub(calls),
            new IndependentStub(calls),
            CreateUidCoordinator(new DetectionStub()),
            gameWindow);

        var events = new List<(bool IsRunning, RuntimeStopReason Reason)>();
        coordinator.StateChanged += (_, args) => events.Add((args.IsRunning, args.StopReason));

        Assert.IsTrue((await coordinator.StartAsync(new RuntimeTaskStartOptions())).Success);
        await gameWindow.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await coordinator.StopAsync();
        await gameWindow.WaitCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));

        CollectionAssert.AreEqual(new[] { "runtime-start", "independent-stop", "runtime-stop" }, calls);
        CollectionAssert.AreEqual(
            new[] { (true, RuntimeStopReason.None), (false, RuntimeStopReason.Manual) },
            events);
    }

    [TestMethod]
    public async Task GameExitStillStopsRuntimeWhenIndependentTaskStopFails()
    {
        var calls = new List<string>();
        var uid = CreateUidCoordinator(new DetectionStub());
        var gameWindow = new GameWindowExitStub();
        var coordinator = new RuntimeCoordinator(
            new RuntimeStub(calls),
            new IndependentStub(calls) { FailStop = true },
            uid,
            gameWindow);

        var stoppedDueToGameExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.StateChanged += (_, args) =>
        {
            if (!args.IsRunning && args.StopReason == RuntimeStopReason.GameExited)
            {
                stoppedDueToGameExit.TrySetResult();
            }
        };

        Assert.IsTrue((await coordinator.StartAsync(new RuntimeTaskStartOptions { EncounterStatisticsEnabled = true })).Success);
        await gameWindow.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        gameWindow.SignalGameExited();
        await stoppedDueToGameExit.Task.WaitAsync(TimeSpan.FromSeconds(5));

        CollectionAssert.AreEqual(new[] { "runtime-start", "independent-stop", "runtime-stop" }, calls);
        Assert.IsFalse(coordinator.IsRunning);
        Assert.IsNull(uid.PendingConfirmation);
    }

    [TestMethod]
    public async Task StaleGameExitFromPreviousSessionDoesNotStopRestartedSession()
    {
        var calls = new List<string>();
        var gameWindow = new GameWindowExitStub { IgnoreCancellationOnFirstWait = true };
        var coordinator = new RuntimeCoordinator(
            new RuntimeStub(calls),
            new IndependentStub(calls),
            CreateUidCoordinator(new DetectionStub()),
            gameWindow);

        Assert.IsTrue((await coordinator.StartAsync(new RuntimeTaskStartOptions())).Success);
        await gameWindow.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await coordinator.StopAsync();
        Assert.IsTrue((await coordinator.StartAsync(new RuntimeTaskStartOptions())).Success);

        // 让已停止会话的旧退出信号完成，不能影响新启动的会话。
        gameWindow.SignalFirstWaitExited();
        await Task.Delay(100);

        Assert.IsTrue(coordinator.IsRunning);
        CollectionAssert.AreEqual(
            new[] { "runtime-start", "independent-stop", "runtime-stop", "runtime-start" },
            calls);

        await coordinator.StopAsync();
    }

    private static StatisticsUidCoordinatorService CreateUidCoordinator(DetectionStub detection) => new(
        detection, new StatisticsService(new MemorySettings(), NullLogger<StatisticsService>.Instance),
        new NoticeStub(), NullLogger<StatisticsUidCoordinatorService>.Instance);

    private sealed class DetectionStub : IStatisticsUidDetectionService
    {
        public int Calls;
        public TaskCompletionSource<StatisticsUidDetectionResult>? Completion;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<StatisticsUidDetectionResult> DetectAsync(CaptureMethod capture, TextRecognitionMethod ocr, CancellationToken cancellationToken = default)
        {
            Calls++;
            Started.TrySetResult();
            return Completion?.Task ?? Task.FromResult(StatisticsUidDetectionResult.Failed("unavailable"));
        }
    }

    private sealed class NoticeStub : IInfoOverlayNotificationService
    {
        public void UpdateUidNotice(InfoOverlayNotice? notice) { }
    }

    private sealed class AnnouncementStub : IAnnouncementService
    {
        public event EventHandler? StateChanged { add { } remove { } }
        public IReadOnlyList<RocoPilot.Core.Announcements.AnnouncementEntry> ActiveAnnouncements => [];
        public IReadOnlyList<RocoPilot.Core.Announcements.AnnouncementEntry> ArchivedAnnouncements => [];
        public bool HasUnreadActiveAnnouncements => false;
        public int UnreadActiveCount => 0;
        public RocoPilot.Core.Announcements.AnnouncementLevel HighestUnreadLevel => RocoPilot.Core.Announcements.AnnouncementLevel.Normal;
        public bool IsRefreshing => false;
        public DateTimeOffset? LastSyncedAtUtc => null;
        public DateTimeOffset? SourceUpdatedAtUtc => null;
        public string? LastError => null;
        public IReadOnlyCollection<string> GetUnreadActiveAnnouncementIds() => [];
        public IReadOnlyList<RocoPilot.Core.Announcements.AnnouncementEntry> GetPendingAutoPopupAnnouncements() => [];
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> RefreshAsync(bool notifyIfNew = true, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task MarkActiveAnnouncementsAsReadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MarkAnnouncementsAsReadAsync(IEnumerable<string> announcementIds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MarkAutoPopupShownAsync(IEnumerable<string> announcementIds, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class RedeemCodeStub : IRedeemCodeService
    {
        public event EventHandler? StateChanged { add { } remove { } }
        public IReadOnlyList<RocoPilot.Core.RedeemCodes.RedeemCodeEntry> ActiveCodes => [];
        public IReadOnlyList<RocoPilot.Core.RedeemCodes.RedeemCodeEntry> ExpiredCodes => [];
        public bool HasUnreadActiveCodes => false;
        public int UnreadActiveCount => 0;
        public bool IsRefreshing => false;
        public DateTimeOffset? LastSyncedAtUtc => null;
        public DateTimeOffset? SourceUpdatedAtUtc => null;
        public string? LastError => null;
        public bool IsRedeemed(string codeId) => false;
        public IReadOnlyCollection<string> GetUnreadActiveCodeIds() => [];
        public IReadOnlyList<RocoPilot.Core.RedeemCodes.RedeemCodeEntry> GetPendingRedeemCodes() => [];
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> RefreshAsync(bool notifyIfNew = true, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task MarkActiveCodesAsReadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MarkCodesRedeemedAsync(IEnumerable<string> codeIds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ToggleCodeRedeemedAsync(string codeId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class MemorySettings : ILocalSettingsService
    {
        public Task<T?> ReadSettingAsync<T>(string key) => Task.FromResult(default(T));
        public Task SaveSettingAsync<T>(string key, T value) => Task.CompletedTask;
        public Task ResetAllAsync() => Task.CompletedTask;
    }

    private sealed class IndependentStub(List<string> calls) : IIndependentTaskService
    {
        public bool FailStop;
        public event EventHandler? StateChanged { add { } remove { } }
        public bool IsRunning => false;
        public bool IsDailyRunning => false;
        public string StatusMessage => "就绪";
        public IndependentTaskKind? RunningTaskKind => null;
        public IndependentTaskSettings Settings => IndependentTaskSettings.CreateDefault();
        public IReadOnlyList<string> LegendaryTargets => IndependentTaskSettings.LegendaryTargets;
        public Task LoadSettingsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void SetSettings(IndependentTaskSettings settings) { }
        public Task<IndependentTaskStartResult> StartAsync(IndependentTaskKind kind, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IndependentTaskStartResult> StartDailyAsync(IReadOnlyList<IndependentTaskKind> tasks, IndependentTaskSettings challenges, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IndependentTaskStartResult> StartRedeemCodesAsync(IReadOnlyList<RocoPilot.Core.RedeemCodes.RedeemCodeEntry> codes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task StopAsync()
        {
            calls.Add("independent-stop");
            if (FailStop) throw new InvalidOperationException("stop failure");
            return Task.CompletedTask;
        }
    }

    private sealed class RuntimeStub(List<string> calls) : IRuntimeTaskService
    {
        public event EventHandler? SettingsChanged { add { } remove { } }
        public event EventHandler<RuntimeTaskStateChangedEventArgs>? StateChanged { add { } remove { } }
        public bool IsRunning => CurrentState is not null;
        public RuntimeTaskState? CurrentState { get; private set; }
        public bool EncounterStatisticsEnabled => true;
        public bool AutoSkipEnabled { get; private set; }
        public bool InfoOverlayEncounterPanelEnabled => true;
        public int InfoOverlayOpacityPercent => Models.Overlay.InfoOverlayAppearance.DefaultOpacityPercent;
        public InfoOverlayMaterial InfoOverlayMaterial => Models.Overlay.InfoOverlayAppearance.DefaultMaterial;
        public int InfoOverlayLiquidGlassTintPercent => Models.Overlay.InfoOverlayAppearance.DefaultLiquidGlassTintPercent;
        public double InfoOverlayLiquidGlassBlurPx => Models.Overlay.InfoOverlayAppearance.DefaultLiquidGlassBlurPx;
        public AutoBattleSettings AutoBattleSettings => AutoBattleSettings.CreateDefault();
        public Task<RuntimeTaskStartResult> StartAsync(RuntimeTaskStartOptions options, CancellationToken cancellationToken = default)
        {
            if (CurrentState is null)
            {
                calls.Add("runtime-start");
                CurrentState = new(new CaptureTargetWindow(), new RecognitionRegionConfig(), options, DateTimeOffset.Now);
            }
            return Task.FromResult(RuntimeTaskStartResult.Started(CurrentState));
        }
        public Task StopAsync() { calls.Add("runtime-stop"); CurrentState = null; return Task.CompletedTask; }
        public Task LoadSettingsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void SetEncounterStatisticsEnabled(bool isEnabled) { }
        public void SetAutoSkipEnabled(bool isEnabled) => AutoSkipEnabled = isEnabled;
        public void SetRecognitionOverlayEnabled(bool isEnabled) { }
        public void SetInfoOverlayEnabled(bool isEnabled) { }
        public void SetInfoOverlayLocked(bool isLocked) { }
        public void SetInfoOverlayEncounterPanelEnabled(bool isEnabled) { }
        public void SetInfoOverlayOpacityPercent(int opacityPercent) { }
        public void SetInfoOverlayMaterial(InfoOverlayMaterial material) { }
        public void SetInfoOverlayLiquidGlassTintPercent(int tintPercent) { }
        public void SetInfoOverlayLiquidGlassBlurPx(double blurPx) { }
        public void SetAutoBattleSettings(AutoBattleSettings settings) { }
    }

    private sealed class GameWindowExitStub : IGameWindowService
    {
        private readonly TaskCompletionSource _firstExit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _waitCalls;

        public bool IgnoreCancellationOnFirstWait;
        public TaskCompletionSource WaitStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WaitCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string TargetProcessName => "test-game.exe";
        public CaptureTargetWindow? FindGameWindow() => null;
        public bool TryBringGameWindowToForeground(CaptureTargetWindow window) => true;
        public bool IsGameWindowAlive(CaptureTargetWindow window) => !_firstExit.Task.IsCompleted;

        public void SignalGameExited() => _firstExit.TrySetResult();
        public void SignalFirstWaitExited() => _firstExit.TrySetResult();

        public async Task WaitForGameExitAsync(CaptureTargetWindow window, CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref _waitCalls);
            WaitStarted.TrySetResult();

            if (call == 1 && IgnoreCancellationOnFirstWait)
            {
                await _firstExit.Task;
                return;
            }

            if (call == 1)
            {
                try
                {
                    await _firstExit.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    WaitCancelled.TrySetResult();
                    throw;
                }
                return;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    private sealed class InfoOverlayStub : IInfoOverlayService
    {
        public void Show(RuntimeTaskState state) { }
        public void Hide() { }
        public void ResetPosition() { }
        public void SetLocked(bool isLocked) { }
        public void SetEncounterPanelVisible(bool isVisible) { }
        public void SetOpacity(int opacityPercent) { }
        public void SetMaterial(InfoOverlayMaterial material) { }
        public void SetLiquidGlassAppearance(int tintPercent, double blurPx) { }
        public void UpdateTaskIndicators(bool isEncounterStatisticsEnabled, bool isAutoBattleEnabled) { }
        public void UpdateSnapshot(InfoOverlaySnapshot snapshot) { }
    }

    private sealed class TextRecognitionStub : ITextRecognitionService
    {
        public IReadOnlyList<TextRecognitionMethodOption> GetMethods() => [];
        public TextRecognitionMethodOption? GetDefaultMethod() => null;
        public Task<TextRecognitionResult> RecognizeAsync(
            byte[] imageBytes,
            TextRecognitionMethod method,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TextRecognitionResult> RecognizeAsync(
            CapturedFrame frame,
            RecognitionRegion region,
            TextRecognitionMethod method,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
