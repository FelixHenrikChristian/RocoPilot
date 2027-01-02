using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Configuration;
using RocoPilot.Core.Battle;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Contracts.Services.Recognition;
using RocoPilot.Contracts.Services.TextRecognition;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Hotkeys;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Input;
using RocoPilot.Models.Overlay;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Models.Statistics;
using RocoPilot.Models.TextRecognition;
using RocoPilot.Services;
using RocoPilot.Services.Encounters;
using RocoPilot.Services.Recognition;
using RocoPilot.Services.RuntimeTasks;
using RocoPilot.Services.Spirits;
using RocoPilot.Services.Statistics;
using RocoPilot.Tests.TestDoubles;

namespace RocoPilot.Tests;

[TestClass]
public sealed class RuntimeTaskStartupTests
{
    [TestMethod]
    public async Task AutoSkipDefaultsOffAndPersistsIndependentlyOfAutoBattle()
    {
        var settings = new ControlledSettingsStore();
        using (var first = new StartupFixture(settings: settings))
        {
            await first.Runtime.LoadSettingsAsync();
            Assert.IsFalse(first.Runtime.AutoSkipEnabled);
            first.Runtime.SetAutoSkipEnabled(true);
        }

        using var restarted = new StartupFixture(settings: settings);
        Assert.IsTrue((await restarted.Runtime.StartAsync(Options(enabled: false))).Success);
        try
        {
            Assert.IsTrue(restarted.Runtime.AutoSkipEnabled);
            Assert.IsFalse(restarted.Runtime.AutoBattleSettings.IsEnabled);
            Assert.AreEqual(1, restarted.Window.ForegroundCalls);
            restarted.Runtime.SetAutoSkipEnabled(false);
            Assert.AreEqual(false, settings.ReadSaved<bool?>(SettingsKeys.AutoSkipEnabled));
        }
        finally { await restarted.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task EncounterPanelPreferenceSurvivesRestartAndCanChangeWhileRunning()
    {
        var settings = new ControlledSettingsStore();
        using (var first = new StartupFixture(settings: settings))
        {
            await first.Runtime.LoadSettingsAsync();
            Assert.IsTrue(first.Runtime.InfoOverlayEncounterPanelEnabled);
            first.Runtime.SetInfoOverlayEncounterPanelEnabled(false);
        }

        using var restarted = new StartupFixture(settings: settings);
        Assert.IsTrue((await restarted.Runtime.StartAsync(Options(enabled: false))).Success);
        try
        {
            Assert.IsFalse(restarted.Runtime.InfoOverlayEncounterPanelEnabled);
            Assert.IsFalse(restarted.Runtime.CurrentState!.Options.InfoOverlayEncounterPanelEnabled);
            restarted.Runtime.SetInfoOverlayEncounterPanelEnabled(true);
            Assert.AreEqual(true, restarted.Overlay.EncounterPanelVisible);
            Assert.IsTrue(restarted.Runtime.CurrentState.Options.InfoOverlayEncounterPanelEnabled);
            Assert.AreEqual(true, settings.ReadSaved<bool?>(SettingsKeys.InfoOverlayEncounterPanelEnabled));
        }
        finally { await restarted.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task OverlayOpacityPreferenceSurvivesRestartAndClampsWhileRunning()
    {
        var settings = new ControlledSettingsStore();
        using (var first = new StartupFixture(settings: settings))
        {
            await first.Runtime.LoadSettingsAsync();
            Assert.AreEqual(InfoOverlayAppearance.DefaultOpacityPercent, first.Runtime.InfoOverlayOpacityPercent);
            first.Runtime.SetInfoOverlayOpacityPercent(64);
        }

        using var restarted = new StartupFixture(settings: settings);
        Assert.IsTrue((await restarted.Runtime.StartAsync(Options(enabled: false))).Success);
        try
        {
            Assert.AreEqual(64, restarted.Runtime.InfoOverlayOpacityPercent);
            Assert.AreEqual(64, restarted.Runtime.CurrentState!.Options.InfoOverlayOpacityPercent);
            restarted.Runtime.SetInfoOverlayOpacityPercent(10);
            Assert.AreEqual(InfoOverlayAppearance.MinOpacityPercent, restarted.Overlay.OverlayOpacityPercent);
            Assert.AreEqual(InfoOverlayAppearance.MinOpacityPercent, restarted.Runtime.CurrentState.Options.InfoOverlayOpacityPercent);
            Assert.AreEqual(InfoOverlayAppearance.MinOpacityPercent, settings.ReadSaved<int?>(SettingsKeys.InfoOverlayOpacityPercent));
        }
        finally { await restarted.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task OverlayMaterialPreferenceSurvivesRestartAndSupportsHotSwitching()
    {
        var settings = new ControlledSettingsStore();
        using (var first = new StartupFixture(settings: settings))
        {
            await first.Runtime.LoadSettingsAsync();
            Assert.AreEqual(InfoOverlayMaterial.ClassicObsidian, InfoOverlayAppearance.DefaultMaterial);
            Assert.AreEqual(InfoOverlayAppearance.DefaultMaterial, first.Runtime.InfoOverlayMaterial);
            first.Runtime.SetInfoOverlayMaterial(InfoOverlayMaterial.LiquidGlass);
        }

        using var restarted = new StartupFixture(settings: settings);
        Assert.IsTrue((await restarted.Runtime.StartAsync(Options(enabled: false))).Success);
        try
        {
            Assert.AreEqual(InfoOverlayMaterial.LiquidGlass, restarted.Runtime.InfoOverlayMaterial);
            Assert.AreEqual(InfoOverlayMaterial.LiquidGlass, restarted.Runtime.CurrentState!.Options.InfoOverlayMaterial);

            restarted.Runtime.SetInfoOverlayMaterial(InfoOverlayMaterial.ClassicObsidian);
            Assert.AreEqual(InfoOverlayMaterial.ClassicObsidian, restarted.Overlay.OverlayMaterial);
            Assert.AreEqual(InfoOverlayMaterial.ClassicObsidian, restarted.Runtime.CurrentState.Options.InfoOverlayMaterial);
            Assert.AreEqual(nameof(InfoOverlayMaterial.ClassicObsidian), settings.ReadSaved<string?>(SettingsKeys.InfoOverlayMaterial));
            Assert.AreEqual(false, settings.ReadSaved<bool?>(SettingsKeys.InfoOverlayLiquidGlassEnabled));
        }
        finally { await restarted.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task LiquidGlassTintAndBlurSurviveRestartIndependentlyFromObsidianOpacity()
    {
        var settings = new ControlledSettingsStore();
        using (var first = new StartupFixture(settings: settings))
        {
            await first.Runtime.LoadSettingsAsync();
            Assert.AreEqual(InfoOverlayAppearance.DefaultLiquidGlassTintPercent, first.Runtime.InfoOverlayLiquidGlassTintPercent);
            Assert.AreEqual(InfoOverlayAppearance.DefaultLiquidGlassBlurPx, first.Runtime.InfoOverlayLiquidGlassBlurPx, 1e-6);
            first.Runtime.SetInfoOverlayOpacityPercent(76);
            first.Runtime.SetInfoOverlayLiquidGlassTintPercent(0);
            first.Runtime.SetInfoOverlayLiquidGlassBlurPx(3.5);
        }

        using var restarted = new StartupFixture(settings: settings);
        Assert.IsTrue((await restarted.Runtime.StartAsync(Options(enabled: false))).Success);
        try
        {
            Assert.AreEqual(76, restarted.Runtime.InfoOverlayOpacityPercent);
            Assert.AreEqual(0, restarted.Runtime.InfoOverlayLiquidGlassTintPercent);
            Assert.AreEqual(3.5, restarted.Runtime.InfoOverlayLiquidGlassBlurPx, 1e-6);

            restarted.Runtime.SetInfoOverlayLiquidGlassTintPercent(95);
            restarted.Runtime.SetInfoOverlayLiquidGlassBlurPx(8.0);
            Assert.AreEqual(InfoOverlayAppearance.MaxLiquidGlassTintPercent, restarted.Overlay.LiquidGlassTintPercent);
            Assert.AreEqual(InfoOverlayAppearance.MaxLiquidGlassBlurPx, restarted.Overlay.LiquidGlassBlurPx!.Value, 1e-6);
            Assert.AreEqual(76, restarted.Runtime.InfoOverlayOpacityPercent);
        }
        finally { await restarted.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task ScreenshotHotkeySavesClientAreaWithoutStartingRealtimeTask()
    {
        using var fixture = new StartupFixture();
        fixture.Window.Target = new()
        {
            Hwnd = 1, Width = 16, Height = 9, ClientWidth = 8, ClientHeight = 5,
            WindowClientOffsetX = 3, WindowClientOffsetY = 2
        };
        var directory = Path.Combine(AppContext.BaseDirectory, "Screenshots");
        var previous = Directory.Exists(directory) ? Directory.GetFiles(directory).ToHashSet() : [];
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Capture.OnRelease = () => finished.TrySetResult();
        string[] created = [];
        try
        {
            fixture.Hotkeys.Trigger(HotkeyAction.TakeScreenshot);
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            created = Directory.GetFiles(directory).Where(path => !previous.Contains(path)).ToArray();
            Assert.AreEqual(1, created.Length);
            using var file = File.OpenRead(created[0]);
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(file.AsRandomAccessStream());
            Assert.AreEqual(8u, decoder.PixelWidth);
            Assert.AreEqual(5u, decoder.PixelHeight);
            Assert.IsNull(fixture.Runtime.CurrentState);
            Assert.AreEqual(1, fixture.Capture.Releases);
            Assert.AreEqual(0, fixture.Keyboard.Sends);
        }
        finally
        {
            foreach (var path in created) File.Delete(path);
        }
    }

    [TestMethod]
    public async Task ScreenshotWithoutGameWindowDoesNotCreateAFile()
    {
        using var fixture = new StartupFixture();
        fixture.Window.Available = false;
        var screenshot = typeof(RuntimeTaskService).GetMethod("TakeScreenshotAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)screenshot.Invoke(fixture.Runtime, null)!;
        Assert.AreEqual(0, fixture.Capture.Calls);
        Assert.AreEqual(0, fixture.Capture.Releases);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task EnablingStatisticsPreparesUidThroughSettingsAndHotkeys(bool hotkey)
    {
        using var fixture = new StartupFixture();
        await fixture.Statistics.AddAccountAsync("100");
        fixture.Statistics.SetSelectedAccountUid("100");
        fixture.Statistics.SetActiveAccountUid("100");
        await fixture.Runtime.StartAsync(Options(enabled: false));
        var detection = new TaskCompletionSource<StatisticsUidDetectionResult>();
        fixture.Detection.Detect = () => detection.Task;
        try
        {
            if (hotkey) fixture.Hotkeys.Trigger(HotkeyAction.ToggleEncounterStatistics);
            else fixture.Runtime.SetEncounterStatisticsEnabled(true);

            Assert.IsTrue(fixture.Runtime.EncounterStatisticsEnabled);
            Assert.IsTrue(fixture.Statistics.IsActiveAccountSelectionRequired);
            Assert.IsNull(fixture.Statistics.ActiveAccountUid);
            Assert.AreEqual(1, fixture.Detection.Calls);
            fixture.Runtime.SetEncounterStatisticsEnabled(true);
            Assert.AreEqual(1, fixture.Detection.Calls, "相同开关值不重复识别。");

            var confirmed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Uid.PendingConfirmationChanged += (_, _) =>
            {
                if (fixture.Uid.PendingConfirmation is not null) confirmed.TrySetResult();
            };
            detection.SetResult(StatisticsUidDetectionResult.Detected("200"));
            await confirmed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual("200", fixture.Uid.PendingConfirmation?.SuggestedUid);
            Assert.IsTrue(fixture.Statistics.IsActiveAccountSelectionRequired);
            await fixture.Uid.ConfirmUidAsync("200");
            Assert.AreEqual("200", fixture.Statistics.ActiveAccountUid);

            fixture.Runtime.SetEncounterStatisticsEnabled(false);
            fixture.Detection.Detect = () => Task.FromResult(StatisticsUidDetectionResult.Failed("unavailable"));
            fixture.Runtime.SetEncounterStatisticsEnabled(true);
            Assert.IsNotNull(fixture.Uid.PendingConfirmation, "重新开启时应恢复账号确认入口。");
            Assert.IsTrue(fixture.Statistics.IsActiveAccountSelectionRequired);
        }
        finally { await fixture.Runtime.StopAsync(); }
        Assert.IsNull(fixture.Uid.PendingConfirmation);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DisabledOrStoppedRuntimeIgnoresPendingUidPreparation(bool stop)
    {
        using var fixture = new StartupFixture();
        await fixture.Runtime.StartAsync(Options(enabled: false));
        var detection = new TaskCompletionSource<StatisticsUidDetectionResult>();
        fixture.Detection.Detect = () => detection.Task;
        var preparing = fixture.Uid.PrepareEnabledStatisticsAsync(fixture.Runtime.CurrentState!.Options);
        if (stop)
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.TrackBackground(release.Task);
            var stopping = fixture.Runtime.StopAsync();
            try
            {
                Assert.IsFalse(stopping.IsCompleted);
                fixture.Detection.Detect = () => Task.FromResult(StatisticsUidDetectionResult.Failed("unavailable"));
                fixture.Runtime.SetEncounterStatisticsEnabled(true);
                Assert.IsNotNull(fixture.Uid.PendingConfirmation);
            }
            finally
            {
                release.TrySetResult();
                await stopping;
            }
        }
        else
        {
            fixture.Runtime.SetEncounterStatisticsEnabled(true);
            fixture.Runtime.SetEncounterStatisticsEnabled(false);
        }
        detection.SetResult(StatisticsUidDetectionResult.Detected("200"));
        await preparing;

        Assert.IsNull(fixture.Uid.PendingConfirmation);
        Assert.IsNull(fixture.Notice.Current);
        await fixture.Runtime.StopAsync();
    }

    [TestMethod]
    [DataRow("Interception 驱动未安装或尚未重启。")]
    [DataRow("Interception 初始化失败。")]
    [DataRow("Interception 未找到可用键盘设备。")]
    public async Task UnavailableInputFailsBeforeForegroundCaptureAndSession(string failure)
    {
        var fixture = new StartupFixture();
        fixture.Keyboard.Failure = failure;

        var result = await fixture.Runtime.StartAsync(Options());

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Message, failure);
        Assert.IsFalse(fixture.Runtime.IsRunning);
        Assert.IsNull(fixture.Runtime.CurrentState);
        Assert.AreEqual(0, fixture.Window.ForegroundCalls);
        Assert.AreEqual(0, fixture.Capture.Calls);
        Assert.AreEqual(0, fixture.Overlay.Shows);
        Assert.AreEqual(0, fixture.Keyboard.Sends);
    }

    [TestMethod]
    public async Task UnsupportedResolutionDoesNotBringGameToForeground()
    {
        var config = new RecognitionRegionConfigService(NullLogger<RecognitionRegionConfigService>.Instance);
        using var fixture = new StartupFixture(regionConfig: config);
        fixture.Window.Target.ClientWidth = 1680;
        fixture.Window.Target.ClientHeight = 1050;

        var result = await fixture.Runtime.StartAsync(Options());

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Message, "不支持的游戏分辨率");
        Assert.IsFalse(fixture.Runtime.IsRunning);
        Assert.AreEqual(0, fixture.Window.ForegroundCalls);
        Assert.AreEqual(0, fixture.Overlay.Shows);
        Assert.AreEqual(1, fixture.Capture.Releases);
    }

    [TestMethod]
    [DataRow(KeyboardInputMethod.Interception)]
    [DataRow(KeyboardInputMethod.SendInput)]
    [DataRow(KeyboardInputMethod.PostMessage)]
    public async Task ReadyInputStartsWithoutSendingKeys(KeyboardInputMethod method)
    {
        var fixture = new StartupFixture();
        try
        {
            var result = await fixture.Runtime.StartAsync(Options(method: method));
            Assert.IsTrue(result.Success, result.Message);
            Assert.IsTrue(fixture.Runtime.IsRunning);
            CollectionAssert.AreEqual(new[] { method }, fixture.Keyboard.CheckedMethods);
            Assert.AreEqual(method == KeyboardInputMethod.PostMessage ? 0 : 1, fixture.Window.ForegroundCalls);
            Assert.IsTrue(fixture.Capture.Calls > 0);
            Assert.AreEqual(2, fixture.Overlay.Shows);
            Assert.AreEqual(0, fixture.Keyboard.Sends);
        }
        finally { await fixture.Runtime.StopAsync(); }
        Assert.IsFalse(fixture.Runtime.IsRunning);
        Assert.AreEqual(1, fixture.Capture.Releases);
    }

    [TestMethod]
    public async Task DisabledAutoBattleDoesNotRequireInputDriver()
    {
        var fixture = new StartupFixture();
        fixture.Keyboard.Failure = "驱动不可用";
        try
        {
            var result = await fixture.Runtime.StartAsync(Options(enabled: false));
            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual(0, fixture.Keyboard.CheckedMethods.Count);
            Assert.AreEqual(0, fixture.Window.ForegroundCalls);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task MissingGameWindowSkipsInputPreparation()
    {
        var fixture = new StartupFixture();
        fixture.Window.Available = false;
        var result = await fixture.Runtime.StartAsync(Options());
        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Message, "未找到目标游戏窗口");
        Assert.AreEqual(0, fixture.Keyboard.CheckedMethods.Count);
    }

    [TestMethod]
    public async Task InputRecoveryAllowsRetryAfterFailedStart()
    {
        var fixture = new StartupFixture();
        fixture.Keyboard.Failure = "未找到可用键盘设备";
        Assert.IsFalse((await fixture.Runtime.StartAsync(Options())).Success);
        fixture.Keyboard.Failure = null;
        try
        {
            var result = await fixture.Runtime.StartAsync(Options());
            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual(2, fixture.Keyboard.CheckedMethods.Count);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task CancelDuringInputPreparationDoesNotStartSession()
    {
        var fixture = new StartupFixture();
        using var cancellation = new CancellationTokenSource();
        fixture.Keyboard.OnCheck = cancellation.Cancel;
        var result = await fixture.Runtime.StartAsync(Options(), cancellation.Token);
        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Message, "已取消");
        Assert.IsFalse(fixture.Runtime.IsRunning);
        Assert.AreEqual(0, fixture.Capture.Calls);
        Assert.AreEqual(0, fixture.Overlay.Shows);
    }

    [TestMethod]
    public void BuiltInInputMethodsNeedNoInterceptionInitialization()
    {
        var keyboard = new KeyboardInputService();
        keyboard.EnsureReady(KeyboardInputMethod.PostMessage);
        keyboard.EnsureReady(KeyboardInputMethod.SendInput);
        Assert.ThrowsExactly<InvalidOperationException>(() => keyboard.EnsureReady((KeyboardInputMethod)999));
    }

    [TestMethod]
    public void DefaultKeyboardInputMethodIsInterception()
    {
        Assert.AreEqual(KeyboardInputMethod.Interception, new AutoBattleSettings().KeyboardInputMethod);
        Assert.AreEqual(KeyboardInputMethod.Interception, AutoBattleSettings.CreateDefault().KeyboardInputMethod);
        Assert.AreEqual(KeyboardInputMethod.Interception, new KeyboardInputOptions().Method);

        var invalid = new AutoBattleSettings { KeyboardInputMethod = (KeyboardInputMethod)999 };
        var normalized = AutoBattleSettingsRules.Normalize(invalid);
        Assert.AreEqual(KeyboardInputMethod.Interception, normalized.KeyboardInputMethod);
    }

    [TestMethod]
    public void LegacyInputAccessDeniedProducesActionableMessage()
    {
        var postMessageError = KeyboardInputService.CreateLegacyInputFailureException(KeyboardInputMethod.PostMessage, 5);
        Assert.IsInstanceOfType<InvalidOperationException>(postMessageError);
        StringAssert.Contains(postMessageError.Message, "Interception");
        StringAssert.Contains(postMessageError.Message, "拒绝访问");

        var sendInputError = KeyboardInputService.CreateLegacyInputFailureException(KeyboardInputMethod.SendInput, 5);
        Assert.IsInstanceOfType<InvalidOperationException>(sendInputError);
        StringAssert.Contains(sendInputError.Message, "Interception");

        var otherError = KeyboardInputService.CreateLegacyInputFailureException(KeyboardInputMethod.PostMessage, 87);
        Assert.IsInstanceOfType<System.ComponentModel.Win32Exception>(otherError);
    }

    [TestMethod]
    public async Task DisabledAutoBattleStillRecognizesWorldAndBattleScenes()
    {
        using var fixture = new StartupFixture(sceneRecognition: true);
        try
        {
            Assert.IsTrue((await fixture.Runtime.StartAsync(Options(enabled: false))).Success);
            fixture.Matching.MagicPoints = 4;
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(InfoOverlayScene.World, fixture.Overlay.Snapshot!.Scene);
            Assert.AreEqual(4, fixture.Overlay.Snapshot.MagicPointCount);

            fixture.Matching.MagicPoints = 0;
            fixture.Matching.MatchedTemplate = "battle-chat.png";
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(InfoOverlayScene.Battle, fixture.Overlay.Snapshot.Scene);
            Assert.AreEqual("战斗中", fixture.Overlay.Snapshot.MainStatusText);
            Assert.AreEqual(0, fixture.Keyboard.Sends);
            Assert.AreEqual(0, fixture.Keyboard.CheckedMethods.Count);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task SkillSelectionThenUnmatchedMenuStopsBattleAndClearsItsTitle()
    {
        using var fixture = new StartupFixture(sceneRecognition: true);
        try
        {
            Assert.IsTrue((await fixture.Runtime.StartAsync(Options())).Success);
            fixture.Matching.MatchedTemplate = "battle-button-skill.png";
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(InfoOverlayScene.Battle, fixture.Overlay.Snapshot!.Scene);
            Assert.AreEqual("自动战斗中", fixture.Overlay.Snapshot.MainStatusText);
            Assert.AreEqual("战斗中 - 技能选择", fixture.Overlay.Snapshot.StatusText);
            Assert.IsNotNull(fixture.Battle.CurrentTurn);

            fixture.Matching.MatchedTemplate = null;
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(InfoOverlayScene.Unknown, fixture.Overlay.Snapshot.Scene);
            Assert.AreEqual("状态待识别", fixture.Overlay.Snapshot.MainStatusText);
            Assert.IsNull(fixture.Battle.CurrentTurn);

            fixture.SetField("_unrecognizedStateDetectedAt", DateTimeOffset.Now.AddSeconds(-3));
            await fixture.ProcessFrameAsync();
            Assert.AreEqual("状态未识别", fixture.Overlay.Snapshot.MainStatusText);
            Assert.AreEqual(0, fixture.Keyboard.Sends);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task UnknownAnimationKeepsBattleIdentityUntilConfirmedWorld()
    {
        using var fixture = new StartupFixture(sceneRecognition: true);
        try
        {
            Assert.IsTrue((await fixture.Runtime.StartAsync(Options(enabled: false))).Success);
            fixture.Matching.MatchedTemplate = "battle-chat.png";
            await fixture.ProcessFrameAsync();
            var battleId = fixture.Battle.BattleId;

            fixture.Matching.MatchedTemplate = null;
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(battleId, fixture.Battle.BattleId);
            Assert.AreEqual(InfoOverlayScene.Unknown, fixture.Overlay.Snapshot!.Scene);

            fixture.Matching.MagicPoints = 6;
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(InfoOverlayScene.World, fixture.Overlay.Snapshot.Scene);
            Assert.AreEqual("大世界", fixture.Overlay.Snapshot.MainStatusText);
            Assert.IsTrue(fixture.Battle.BattleId > battleId);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task UnknownSceneHidesShinyProtectionWithoutClearingBattleProtection()
    {
        using var fixture = new StartupFixture(sceneRecognition: true);
        try
        {
            Assert.IsTrue((await fixture.Runtime.StartAsync(Options())).Success);
            fixture.Matching.MatchedTemplate = "battle-chat.png";
            Assert.IsTrue(fixture.Battle.ObserveShiny(fixture.Battle.BattleId));
            await fixture.ProcessFrameAsync();
            Assert.AreEqual("异色保护", fixture.Overlay.Snapshot!.MainStatusText);
            Assert.IsTrue(fixture.Overlay.Snapshot.IsShinyProtectionActive);

            fixture.Matching.MatchedTemplate = null;
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(InfoOverlayScene.Unknown, fixture.Overlay.Snapshot.Scene);
            Assert.AreEqual("状态待识别", fixture.Overlay.Snapshot.MainStatusText);
            Assert.IsFalse(fixture.Overlay.Snapshot.IsShinyProtectionActive);
            Assert.IsTrue(fixture.Battle.IsSuspendedForShiny,
                "未识别场景不能解除本场战斗已经确认的异色保护。");
            Assert.AreEqual(0, fixture.Keyboard.Sends);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    [DataRow("skip-icon.png", false)]
    [DataRow("reward.png", true)]
    public async Task AutoSkipRespectsShinyProtectionUntilWorldReturns(string template, bool protectDuringMatch)
    {
        using var fixture = new StartupFixture(sceneRecognition: true);
        try
        {
            Assert.IsTrue((await fixture.Runtime.StartAsync(Options())).Success);
            fixture.Runtime.SetAutoSkipEnabled(true);
            fixture.Matching.MatchedTemplate = "battle-chat.png";
            await fixture.ProcessFrameAsync();

            var battleId = fixture.Battle.BattleId;
            if (protectDuringMatch)
                fixture.Matching.OnTemplateMatched = () => fixture.Battle.ObserveShiny(battleId);
            else
                Assert.IsTrue(fixture.Battle.ObserveShiny(battleId));

            fixture.Matching.MatchedTemplate = template;
            fixture.Matching.AdditionalTemplate = "esc-text.png";
            await fixture.ProcessFrameAsync(200);
            Assert.AreEqual(InfoOverlayScene.Unknown, fixture.Overlay.Snapshot!.Scene);
            Assert.IsTrue(fixture.Battle.IsSuspendedForShiny);
            Assert.IsEmpty(fixture.Keyboard.Sequences);
            Assert.IsEmpty(fixture.Mouse.Actions);

            fixture.Matching.OnTemplateMatched = null;
            fixture.Matching.MagicPoints = 6;
            await fixture.ProcessFrameAsync();
            Assert.IsFalse(fixture.Battle.IsSuspendedForShiny);

            // 同一组匹配结果在保护解除后应能正常触发输入。
            fixture.Matching.MagicPoints = 0;
            await fixture.ProcessFrameAsync(200);
            if (template == "skip-icon.png")
                CollectionAssert.AreEqual(new[] { "Esc" }, fixture.Keyboard.Sequences);
            else
                CollectionAssert.AreEqual(new[] { "click" }, fixture.Mouse.Actions);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    public async Task CaptureLoopPublishesOnlyConfirmedBattleFramesToOcr()
    {
        using var fixture = new StartupFixture(sceneRecognition: true);
        try
        {
            Assert.IsTrue((await fixture.Runtime.StartAsync(Options(enabled: false))).Success);
            fixture.Matching.MatchedTemplate = "battle-chat.png";
            Assert.IsTrue(await fixture.WaitForCapturedSceneAsync(InfoOverlayScene.Battle),
                "已确认的战斗截图应进入后台战斗 OCR 的帧缓存。");

            fixture.Matching.MatchedTemplate = null;
            Assert.IsFalse(await fixture.WaitForCapturedSceneAsync(InfoOverlayScene.Unknown),
                "未匹配的手册画面必须移除上一帧战斗截图，不能交给战斗 OCR。");

            fixture.Matching.MagicPoints = 4;
            Assert.IsFalse(await fixture.WaitForCapturedSceneAsync(InfoOverlayScene.World),
                "大世界截图不应进入后台战斗 OCR 的帧缓存。");
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("图鉴未收录的新精灵")]
    public async Task MissingCatalogNameOrBlankOcrDoesNotBlockOrdinaryBattle(string rawName)
    {
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true);
        fixture.Ocr.ReadName = () => Task.FromResult(rawName);
        try
        {
            await fixture.StartBattleAsync();
            await fixture.ProcessFrameAsync();
            await fixture.ScanOcrAsync();
            Assert.AreEqual(1, fixture.Ocr.NameCalls);
            Assert.AreEqual(string.Empty, fixture.Overlay.Snapshot!.BattleCreatureName);

            await fixture.ProcessFrameAsync();
            CollectionAssert.AreEqual(new[] { "1" }, fixture.Keyboard.Sequences);
            Assert.AreEqual(AutoBattleAction.Skill, fixture.Battle.CurrentTurn!.Action);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PendingNameOcrDoesNotBlockBattleAndLateDisplayCannotEnterNextBattle(bool endBattle)
    {
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true);
        var name = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Ocr.ReadName = () => name.Task;
        fixture.Catalog.Document.Spirits.Add(new() { Id = "1", Name = "小火苗" });
        Task? scan = null;
        try
        {
            await fixture.StartBattleAsync();
            await fixture.ProcessFrameAsync();
            scan = fixture.ScanOcrAsync();
            Assert.AreEqual(1, fixture.Ocr.NameCalls);
            Assert.IsFalse(scan.IsCompleted);
            await fixture.ProcessFrameAsync().WaitAsync(TimeSpan.FromSeconds(5));
            CollectionAssert.AreEqual(new[] { "1" }, fixture.Keyboard.Sequences);

            if (endBattle)
            {
                fixture.Matching.MatchedTemplate = null;
                fixture.Matching.MagicPoints = 4;
                await fixture.ProcessFrameAsync();
            }
            name.SetResult("小火苗");
            await scan.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(endBattle ? "" : "小火苗", fixture.Overlay.Snapshot!.BattleCreatureName);
        }
        finally
        {
            name.TrySetResult("");
            if (scan is not null) await scan.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.Runtime.StopAsync();
        }
    }

    [TestMethod]
    [DataRow("发现异色精灵")]
    [DataRow("随掷：稀有的异色精灵就藏在这局棋里～")]
    public async Task ShinyTipStopsBattleEvenWhileNameOcrIsPending(string shinyText)
    {
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true);
        await fixture.Notifications.SetEnabledAsync(false);
        var name = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Ocr.ReadName = () => name.Task;
        fixture.Ocr.ShinyText = shinyText;
        Task? scan = null;
        try
        {
            await fixture.StartBattleAsync();
            await fixture.ProcessFrameAsync();
            scan = fixture.ScanOcrAsync();
            Assert.IsFalse(scan.IsCompleted);
            await fixture.ScanShinyWithoutSeasonAsync();
            Assert.IsTrue(fixture.Battle.IsSuspendedForShiny);
            await fixture.ProcessFrameAsync();
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(0, fixture.Keyboard.Sends);
            Assert.IsTrue(fixture.Overlay.Snapshot!.IsShinyProtectionActive);
            name.SetResult("");
            await scan;
            Assert.IsTrue(fixture.Battle.IsSuspendedForShiny);
        }
        finally
        {
            name.TrySetResult("");
            if (scan is not null) await scan.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.Runtime.StopAsync();
        }
    }

    [TestMethod]
    public async Task BlacklistedEvolutionUsesSkillWithOverlayAndStatisticsOff()
    {
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true);
        fixture.Catalog.Document.Spirits.Add(new() { Id = "316", Name = "熔岩布丁" });
        fixture.Ocr.ReadName = () => Task.FromResult("熔岩布丁");
        var options = Options();
        options.AutoBattleSettings.SkillSelectionActionDelayMs = 0;
        options.AutoBattleSettings.EncounterRelievedAction = AutoBattleEncounterRelievedAction.Capture;
        options.AutoBattleSettings.SpiritCaptureFilter.Mode = SpiritCaptureListMode.Blacklist;
        options.AutoBattleSettings.SpiritCaptureFilter.Blacklist = [new() { Names = ["果冻", "熔岩布丁"] }];
        try
        {
            Assert.IsTrue((await fixture.Runtime.StartAsync(options)).Success);
            fixture.Matching.MatchedTemplate = "battle-button-skill.png";
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Disabled;
            await fixture.ProcessFrameAsync();
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Enabled;
            await fixture.ProcessFrameAsync();
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(0, fixture.Keyboard.Sends);
            await fixture.ScanOcrAsync();
            await fixture.ProcessFrameAsync();
            CollectionAssert.AreEqual(new[] { "1" }, fixture.Keyboard.Sequences);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    [DataRow(AutoBattleEncounterRelievedAction.NoAction, true, "")]
    [DataRow(AutoBattleEncounterRelievedAction.RecoverEnergy, true, "X")]
    [DataRow(AutoBattleEncounterRelievedAction.ReleaseSkill, true, "1")]
    [DataRow(AutoBattleEncounterRelievedAction.Capture, true, "W, 1, Space")]
    [DataRow(AutoBattleEncounterRelievedAction.Capture, false, "1")]
    public async Task CaptureButtonReliefUsesConfiguredActionAndBloodlineFilterWithoutSpiritName(
        AutoBattleEncounterRelievedAction action, bool captureUnrecognized, string expectedSequence)
    {
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true);
        try
        {
            await fixture.StartBattleAsync(action, captureUnrecognized);
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Disabled;
            await fixture.ProcessFrameAsync();

            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Enabled;
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(0, fixture.Keyboard.Sends, "捕捉按钮仅一帧可用时，仍须等待解除确认。");
            await fixture.ProcessFrameAsync();
            Assert.AreEqual(action != AutoBattleEncounterRelievedAction.ReleaseSkill, fixture.Battle.IsEncounterRelieved);
            CollectionAssert.AreEqual(expectedSequence.Length == 0 ? Array.Empty<string>() : new[] { expectedSequence },
                fixture.Keyboard.Sequences);
            var snapshot = fixture.Overlay.Snapshot!;
            var island = InfoOverlayIslandPresentation.Resolve(snapshot, null, snapshot.UpdatedAt);
            if (action == AutoBattleEncounterRelievedAction.NoAction)
                Assert.IsNull(island);
            else
                Assert.AreEqual("血脉未识别 · 已发送", island?.Description);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    [DataRow(false, null)]
    [DataRow(true, null)]
    [DataRow(true, 7)]
    public async Task FilteredEncounterKeepsBloodlineOnSkillTurnsOnlyUntilBattleEnds(bool statistics, int? correctedCount)
    {
        var config = new TemporarySeasonConfig { Seasons = [new() { Id = "test", Name = "测试赛季" }] };
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true, seasonConfig: config);
        if (statistics)
        {
            await fixture.Statistics.AddAccountAsync("100");
            await fixture.Statistics.UpsertEncounterAsync("test", "雪巨人", 2, DateTimeOffset.Now.AddDays(-1));
        }
        fixture.Catalog.Document.Spirits.Add(new() { Id = "1", Name = "雪巨人" });
        fixture.Ocr.ReadName = () => Task.FromResult("美好的记忆");
        try
        {
            await fixture.StartBattleAsync(AutoBattleEncounterRelievedAction.Capture, statistics: statistics);
            if (statistics) fixture.Statistics.SetActiveAccountUid("100");
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Disabled;
            await fixture.ProcessFrameAsync();
            await fixture.ProcessFrameAsync();
            Assert.AreEqual("", fixture.Overlay.Snapshot!.Activity!.Description, "破盾技能不显示血脉。");

            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Enabled;
            fixture.Ocr.ReadName = () => Task.FromResult("雪巨人");
            await fixture.ScanOcrAsync();
            foreach (var skill in new[] { "技能 2", "技能 3" })
            {
                fixture.Matching.MatchedTemplate = "battle-chat.png";
                await fixture.ProcessFrameAsync();
                fixture.Matching.MatchedTemplate = "battle-button-skill.png";
                await fixture.ProcessFrameAsync();
                await fixture.ProcessFrameAsync();
                // 实战中后台识别常在技能已发送后才完成奇遇入账。
                await fixture.ScanOcrAsync();
                var snapshot = fixture.Overlay.Snapshot!;
                if (statistics)
                {
                    Assert.AreEqual(3, fixture.Statistics.GetActiveAccountSeasonEncounters("test").Single().Count);
                    Assert.AreEqual(2, snapshot.Counters.Single().PollutionCount);
                }
                var island = InfoOverlayIslandPresentation.Resolve(snapshot, null, snapshot.UpdatedAt);
                Assert.AreEqual(skill, island?.Title);
                Assert.AreEqual("雪巨人 · 普通/混血血脉 · 已发送", island?.Description);
            }

            if (correctedCount.HasValue)
                await fixture.Statistics.EditEncounterAsync("100", "test", "雪巨人", "雪巨人", correctedCount.Value, DateTimeOffset.Now);
            fixture.Matching.MatchedTemplate = null;
            await fixture.ProcessFrameAsync();
            var transition = fixture.Overlay.Snapshot!;
            Assert.AreEqual(InfoOverlayScene.Unknown, transition.Scene);
            if (statistics) Assert.AreEqual(2, transition.Counters.Single().PollutionCount);
            Assert.IsNull(transition.Activity);

            fixture.Matching.MagicPoints = 4;
            await fixture.ProcessFrameAsync();
            var world = fixture.Overlay.Snapshot!;
            Assert.AreEqual(InfoOverlayScene.World, world.Scene);
            if (statistics)
            {
                var expectedCount = correctedCount ?? 3;
                Assert.AreEqual(expectedCount, world.Counters.Single().PollutionCount);
                var island = InfoOverlayIslandPresentation.Resolve(world, null, world.UpdatedAt);
                Assert.AreEqual($"奇遇 {expectedCount} 次", island?.Title);
                Assert.AreEqual("雪巨人 · 已记录", island?.Description);
                Assert.AreEqual(world.UpdatedAt.AddSeconds(4), world.Activity?.ExpiresAt);
            }
            else Assert.IsNull(world.Activity);

            await fixture.ProcessFrameAsync();
            Assert.AreSame(world.Activity, fixture.Overlay.Snapshot!.Activity, "大世界重复帧不重新计时。");
            fixture.Matching.MagicPoints = 0;
            await fixture.ProcessFrameAsync();
            Assert.AreSame(world.Activity, fixture.Overlay.Snapshot!.Activity, "短暂过场不打断统计提示。");
            fixture.Matching.MatchedTemplate = "battle-button-skill.png";
            await fixture.ProcessFrameAsync();
            Assert.IsNull(fixture.Overlay.Snapshot!.Activity, "进入下一场后不再显示上一场统计。");
            await fixture.ProcessFrameAsync();
            Assert.AreEqual("", fixture.Overlay.Snapshot!.Activity!.Description, "下一场普通战斗不应带上血脉。");
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ManualEncounterSavedAfterReturningToWorldDoesNotAnnounceInAnotherBattle(bool nextBattle)
    {
        var config = new TemporarySeasonConfig { Seasons = [new() { Id = "test", Name = "测试赛季" }] };
        var store = new ControlledSettingsStore();
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true,
            seasonConfig: config, settings: store);
        await fixture.Statistics.AddAccountAsync("100");
        fixture.Catalog.Document.Spirits.Add(new() { Id = "1", Name = "雪巨人" });
        fixture.Ocr.ReadName = () => Task.FromResult("雪巨人");
        try
        {
            var options = Options(enabled: false, statistics: true);
            options.InfoOverlayEnabled = true;
            Assert.IsTrue((await fixture.Runtime.StartAsync(options)).Success);
            fixture.Statistics.SetActiveAccountUid("100");
            fixture.Matching.MatchedTemplate = "battle-button-skill.png";
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Disabled;
            await fixture.ProcessFrameAsync();
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Enabled;
            await fixture.ProcessFrameAsync();
            await fixture.ProcessFrameAsync();

            Task scan;
            using (var pause = new AsyncPause())
            {
                store.BeforeSave = key => key == SettingsKeys.StatisticsData ? pause.PauseAsync(key) : Task.CompletedTask;
                scan = fixture.ScanOcrAsync();
                await pause.WaitUntilEnteredAsync();
                fixture.Matching.MatchedTemplate = null;
                fixture.Matching.MagicPoints = 4;
                await fixture.ProcessFrameAsync();
                await fixture.ProcessFrameAsync();
                Assert.AreEqual(0, fixture.Overlay.Snapshot!.Counters.Count);
                Assert.IsNull(fixture.Overlay.Snapshot.Activity);
                if (nextBattle)
                {
                    fixture.Matching.MagicPoints = 0;
                    fixture.Matching.MatchedTemplate = "battle-chat.png";
                    await fixture.ProcessFrameAsync();
                }
            }
            await scan;
            await fixture.ProcessFrameAsync();
            var snapshot = fixture.Overlay.Snapshot!;
            Assert.AreEqual(1, snapshot.Counters.Single().PollutionCount);
            if (nextBattle) Assert.IsNull(snapshot.Activity);
            else Assert.AreEqual("奇遇 1 次", snapshot.Activity?.Title);
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    [TestMethod]
    [DataRow(true)] [DataRow(false)]
    public async Task EncounterRuntimeOnlyStagesExpiredSeasonAndCompletesEmptyOcrOnce(bool expired)
    {
        var config = new TemporarySeasonConfig { Seasons = [new()
        {
            Id = "test", Name = "测试赛季", DateRange = $"2020/1/1-{DateTime.Today.AddDays(expired ? -1 : 1):yyyy/M/d}"
        }] };
        using var fixture = new StartupFixture(sceneRecognition: true, battleRecognition: true, seasonConfig: config);
        await fixture.Statistics.AddAccountAsync("100");
        try
        {
            await fixture.StartBattleAsync(AutoBattleEncounterRelievedAction.NoAction, statistics: true);
            fixture.Statistics.SetActiveAccountUid("100");
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Disabled;
            await fixture.ProcessFrameAsync(); await fixture.ScanOcrAsync();
            fixture.Matching.CaptureButtonState = EncounterCaptureButtonState.Enabled;
            await fixture.ProcessFrameAsync(); await fixture.ProcessFrameAsync();
            await fixture.ScanOcrAsync(); await fixture.ScanOcrAsync();
            var account = fixture.Statistics.CurrentDocument.Accounts.Single();
            Assert.AreEqual(expired ? 1 : 0, account.Temporary?.Encounters.Sum(x => x.Count) ?? 0);
            Assert.AreEqual(0, account.PendingEncounters.Count);
            fixture.Catalog.Document.Spirits.Add(new() { Id = "1", Name = "小火苗" });
            fixture.Ocr.ReadName = () => Task.FromResult(expired ? "图鉴尚未收录的新精灵" : "小火苗");
            await fixture.ScanOcrAsync(); await fixture.ScanOcrAsync();
            account = fixture.Statistics.CurrentDocument.Accounts.Single();
            if (expired)
            {
                Assert.AreEqual(1, account.Temporary!.Encounters.Single().Count);
                Assert.AreEqual("图鉴尚未收录的新精灵", account.Temporary.Encounters.Single().RawText);
                Assert.AreEqual("", account.Temporary.Encounters.Single().Name);
            }
            else
            {
                Assert.IsNull(account.Temporary);
                Assert.AreEqual(1, account.Seasons.Single().Encounters.Single().Count);
            }
        }
        finally { await fixture.Runtime.StopAsync(); }
    }

    private static RuntimeTaskStartOptions Options(bool enabled = true,
        KeyboardInputMethod method = KeyboardInputMethod.Interception, bool statistics = false) => new()
    {
        AutoBattleSettings = new() { IsEnabled = enabled, KeyboardInputMethod = method },
        EncounterStatisticsEnabled = statistics
    };

    private sealed class StartupFixture : IDisposable
    {
        public WindowStub Window { get; } = new();
        public KeyboardStub Keyboard { get; } = new();
        public AutoSkipTests.InputRecorder Mouse { get; } = new();
        public CaptureStub Capture { get; } = new();
        public OverlayStub Overlay { get; } = new();
        public MatchingStub Matching { get; }
        public RuntimeTaskService Runtime { get; }
        public StatisticsService Statistics { get; }
        public StatisticsUidCoordinatorService Uid { get; }
        public StatisticsUidCoordinatorTests.DetectionStub Detection { get; } = new();
        public StatisticsUidCoordinatorTests.NoticeStub Notice { get; } = new();
        public HotkeyStub Hotkeys { get; } = new();
        public TextRecognitionStub Ocr { get; } = new();
        public StatisticsSpiritCatalogStub Catalog { get; } = new();
        public AppNotificationStub Notifications { get; } = new();
        public AutoBattleController Battle => (AutoBattleController)GetField("_battle")!;

        public StartupFixture(bool sceneRecognition = false, bool battleRecognition = false,
            RocoPilot.Contracts.Services.Encounters.IEncounterSeasonConfigService? seasonConfig = null,
            ControlledSettingsStore? settings = null, IRecognitionRegionConfigService? regionConfig = null)
        {
            settings ??= new ControlledSettingsStore();
            Statistics = new(settings, NullLogger<StatisticsService>.Instance, seasonConfig);
            Uid = new(Detection, Statistics, Notice, NullLogger<StatisticsUidCoordinatorService>.Instance);
            Matching = new(sceneRecognition);
            Catalog.MatchName = (text, threshold) => new SpiritCatalogIndex(Catalog.Document).Match(text, threshold);
            var recognizer = new RuntimeFrameRecognizer(Matching, Ocr, Overlay);
            var battleScreen = new BattleScreenRecognizer(recognizer);
            Runtime = new(Window, Keyboard, Mouse, Capture,
                regionConfig ?? new RegionConfigStub(battleRecognition), Matching, recognizer,
                new GameSceneRecognizer(recognizer, Matching, Overlay, battleScreen), battleScreen,
                new AutoBattleInputExecutor(Keyboard, NullLogger<AutoBattleInputExecutor>.Instance),
                seasonConfig ?? (battleRecognition ? new EncounterSeasonConfigService(NullLogger<EncounterSeasonConfigService>.Instance)
                    : (RocoPilot.Contracts.Services.Encounters.IEncounterSeasonConfigService)new StatisticsSeasonConfigStub()), Catalog,
                Statistics, Uid, settings,
                Hotkeys, Overlay, Overlay,
                new ShinyEncounterNotification(Notifications, NullLogger<ShinyEncounterNotification>.Instance),
                NullLogger<RuntimeTaskService>.Instance);
            Capture.BeforeCapture = () =>
            {
                Assert.AreEqual(0, Overlay.Shows, "启动前截图必须发生在创建遮罩之前。");
            };
        }

        public async Task StartBattleAsync(AutoBattleEncounterRelievedAction action = AutoBattleEncounterRelievedAction.RecoverEnergy,
            bool captureUnrecognized = true, bool statistics = false)
        {
            var options = Options(statistics: statistics);
            options.InfoOverlayEnabled = true;
            options.AutoBattleSettings.SkillSelectionActionDelayMs = 0;
            options.AutoBattleSettings.EncounterRelievedAction = action;
            options.AutoBattleSettings.BloodlineCaptureFilter.CaptureUnrecognized = captureUnrecognized;
            Assert.IsTrue((await Runtime.StartAsync(options)).Success);
            Matching.MatchedTemplate = "battle-button-skill.png";
        }

        public async Task ScanShinyWithoutSeasonAsync()
        {
            using var frame = CapturedFrame.RentBgra32(16, 9);
            var scan = typeof(RuntimeTaskService).GetMethod("TryUpdateRuntimeShinyTipSignalAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)scan.Invoke(Runtime, [Runtime.CurrentState!, frame, null, Battle.BattleId, CancellationToken.None])!;
        }

        public async Task ScanOcrAsync()
        {
            using var frame = CapturedFrame.RentBgra32(16, 9);
            var scan = typeof(RuntimeTaskService).GetMethod("UpdateRuntimeEncounterOcrSignalsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)scan.Invoke(Runtime, [Runtime.CurrentState!, frame, Battle.BattleId, CancellationToken.None])!;
        }

        public async Task ProcessFrameAsync(byte pixel = 0)
        {
            using var frame = CapturedFrame.RentBgra32(16, 9);
            Array.Fill(frame.Pixels, pixel);
            var process = typeof(RuntimeTaskService).GetMethod("ProcessFrameAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)process.Invoke(Runtime, [Runtime.CurrentState!, frame, CancellationToken.None])!;
        }

        public async Task<bool> WaitForCapturedSceneAsync(InfoOverlayScene scene)
        {
            var processed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Capture.BeforeWorkerCapture = () =>
            {
                if (Overlay.Snapshot?.Scene != scene) return;
                var session = (RuntimeSession)GetField("_session")!;
                using var frame = session.RentFrame(Battle.BattleId);
                processed.TrySetResult(frame is not null);
            };
            Capture.ContinuousFrames = true;
            try { return await processed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
            finally { Capture.BeforeWorkerCapture = null; }
        }

        public void SetField(string name, object? value) =>
            typeof(RuntimeTaskService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Runtime, value);
        public void TrackBackground(Task task) => ((RuntimeSession)GetField("_session")!).Track(task);
        private object? GetField(string name) =>
            typeof(RuntimeTaskService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Runtime);
        public void Dispose() => Matching.Dispose();
    }

    private sealed class WindowStub : IGameWindowService
    {
        public bool Available = true;
        public CaptureTargetWindow Target = new() { Hwnd = 1 };
        public int ForegroundCalls;
        public string TargetProcessName => "test-game";
        public CaptureTargetWindow? FindGameWindow() => Available ? Target : null;
        public bool TryBringGameWindowToForeground(CaptureTargetWindow window) { ForegroundCalls++; return true; }
        public bool IsGameWindowAlive(CaptureTargetWindow window) => Available;
        public Task WaitForGameExitAsync(CaptureTargetWindow window, CancellationToken cancellationToken = default)
            => Task.Delay(Timeout.Infinite, cancellationToken);
    }

    private sealed class KeyboardStub : IKeyboardInputService
    {
        public string? Failure;
        public Action? OnCheck;
        public List<KeyboardInputMethod> CheckedMethods = [];
        public int Sends;
        public List<string> Sequences { get; } = [];
        public void EnsureReady(KeyboardInputMethod method)
        {
            CheckedMethods.Add(method);
            OnCheck?.Invoke();
            if (Failure is not null) throw new InvalidOperationException(Failure);
        }
        public bool IsWindowAvailable(nint hwnd) => true;
        public bool IsWindowForeground(nint hwnd) => true;
        public bool RequiresForeground(KeyboardInputMethod method) => method != KeyboardInputMethod.PostMessage;
        public bool TryParseSequence(string sequence, out IReadOnlyList<KeyStroke> keyStrokes, out string error)
        {
            keyStrokes = sequence.Split(',').Select(key => new KeyStroke([], KeyCatalog.DefinitionsByName[key.Trim()])).ToArray();
            error = "";
            return true;
        }
        public Task SendSequenceAsync(nint hwnd, string sequence, KeyboardInputOptions? options = null, CancellationToken cancellationToken = default)
        { Sends++; Sequences.Add(sequence); return Task.CompletedTask; }
        public Task SendSequenceAsync(nint hwnd, IReadOnlyList<KeyStroke> keyStrokes, KeyboardInputOptions? options = null, CancellationToken cancellationToken = default)
        { Sends++; Sequences.Add(string.Join(", ", keyStrokes.Select(stroke => stroke.DisplayText))); return Task.CompletedTask; }
    }

    private sealed class CaptureStub : IScreenCaptureService
    {
        public int Calls;
        public int Releases;
        public Action? OnRelease;
        public Action? BeforeCapture;
        public volatile Action? BeforeWorkerCapture;
        public volatile bool ContinuousFrames;
        public CapturedFrame? Capture(CaptureTargetWindow window, CaptureMethod method)
        {
            if (Interlocked.Increment(ref Calls) == 1)
            {
                BeforeCapture?.Invoke();
                return CapturedFrame.RentBgra32(16, 9);
            }
            BeforeWorkerCapture?.Invoke();
            return ContinuousFrames ? CapturedFrame.RentBgra32(16, 9) : null;
        }
        public void Release(CaptureTargetWindow window, CaptureMethod method)
        {
            Releases++;
            OnRelease?.Invoke();
        }
    }

    private sealed class RegionConfigStub(bool includeOcr = false) : IRecognitionRegionConfigService
    {
        public IReadOnlyList<string> ListConfigPaths() => [];
        public bool TryResolveConfigResolution(int width, int height, out int configWidth, out int configHeight)
        { configWidth = width; configHeight = height; return true; }
        public RecognitionRegionConfig LoadForResolution(int width, int height) => new()
        {
            LoadedFromFile = true, ResolutionWidth = width, ResolutionHeight = height,
            Regions = new[] { "magic-point", "battle-button-chat", "battle-button-skill", "battle-button-change", "battle-button-capture" }
                .Concat(includeOcr ? new[] { RecognitionRegionIds.BattleEnemyName, RecognitionRegionIds.BattleMessageTip,
                    RecognitionRegionIds.BattleShinyTip } : [])
                .Select(id => new RecognitionRegion { Id = id, Width = width, Height = height }).ToList()
        };
        public RecognitionRegionConfig LoadFromPath(string path) => throw new NotSupportedException();
        public void Save(RecognitionRegionConfig config) => throw new NotSupportedException();
        public string GetConfigPath(int width, int height) => "test";
    }

    private sealed class MatchingStub : IImageMatchingService, IDisposable
    {
        private readonly bool _temporaryTemplates;
        public ImageMatchAlgorithm DefaultAlgorithm => default;
        public string TemplateDirectory { get; }
        public volatile string? MatchedTemplate;
        public string? AdditionalTemplate;
        public Action? OnTemplateMatched;
        public volatile int MagicPoints;
        public EncounterCaptureButtonState CaptureButtonState;
        public MatchingStub(bool temporaryTemplates = false)
        {
            _temporaryTemplates = temporaryTemplates;
            TemplateDirectory = temporaryTemplates ? Path.Combine(Path.GetTempPath(), "RocoPilot.Tests", Guid.NewGuid().ToString("N")) : "test";
            if (!temporaryTemplates) return;
            var resolutionDirectory = Path.Combine(TemplateDirectory, "16x9");
            Directory.CreateDirectory(resolutionDirectory);
            foreach (var template in new[] { "magic-point.png", "battle-chat.png", "battle-button-skill.png", "battle-button-change.png",
                "battle-button-capture.png", "battle-button-capture-disabled.png", "battle-button-capture-disabled-marker.png" })
                File.WriteAllBytes(Path.Combine(resolutionDirectory, template), []);
        }
        public Task<ImageMatchResult> MatchAsync(CapturedFrame frame, RecognitionRegion region, string templatePath,
            ImageMatchOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (Path.GetFileName(templatePath).StartsWith("battle-button-capture", StringComparison.Ordinal))
            {
                var marker = templatePath.EndsWith("-marker.png", StringComparison.Ordinal);
                var score = (marker ? CaptureButtonState == EncounterCaptureButtonState.Disabled
                    : CaptureButtonState != EncounterCaptureButtonState.Unknown) ? 0.99 : 0.1;
                return Task.FromResult(new ImageMatchResult(score >= 0.85, score, 0, 0, 1, 1, templatePath));
            }
            var name = Path.GetFileName(templatePath);
            var matched = name == MatchedTemplate || name == AdditionalTemplate;
            if (matched) OnTemplateMatched?.Invoke();
            return Task.FromResult(new ImageMatchResult(matched, matched ? 0.99 : 0.1, 0, 0, 1, 1, templatePath));
        }
        public Task<ImageMatchCollectionResult> FindMatchesAsync(CapturedFrame frame, RecognitionRegion region, string templatePath,
            int maximumMatches, ImageMatchOptions? options = null, double maximumOverlapRatio = 0.5,
            CancellationToken cancellationToken = default) => Task.FromResult(new ImageMatchCollectionResult(
                Enumerable.Range(0, MagicPoints).Select(i => new ImageMatchResult(true, 0.99, i, 0, 1, 1, templatePath)).ToArray(),
                MagicPoints > 0 ? 0.99 : 0.1, templatePath));
        public void Dispose()
        {
            if (_temporaryTemplates) Directory.Delete(TemplateDirectory, recursive: true);
        }
    }

    private sealed class TextRecognitionStub : ITextRecognitionService
    {
        public Func<Task<string>> ReadName { get; set; } = () => Task.FromResult(string.Empty);
        public Func<Task<string>>? ReadShiny { get; set; }
        public byte? ShinyPixelMarker { get; set; }
        public string ShinyText { get; set; } = "";
        public int NameCalls { get; private set; }
        public IReadOnlyList<TextRecognitionMethodOption> GetMethods() => [GetDefaultMethod()];
        public TextRecognitionMethodOption GetDefaultMethod() => new(default, "test", "", true);
        public Task<TextRecognitionResult> RecognizeAsync(byte[] imageBytes, TextRecognitionMethod method,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<TextRecognitionResult> RecognizeAsync(CapturedFrame frame, RecognitionRegion region,
            TextRecognitionMethod method, CancellationToken cancellationToken = default)
        {
            var text = "";
            if (region.Id == RecognitionRegionIds.BattleEnemyName)
            {
                NameCalls++;
                text = await ReadName();
            }
            else if (region.Id == RecognitionRegionIds.BattleShinyTip
                && (ShinyPixelMarker is null || frame.Pixels[0] == ShinyPixelMarker))
            {
                text = ReadShiny is null ? ShinyText : await ReadShiny();
            }
            return new(method, "test", null, [text], text.Length);
        }
    }

    private sealed class HotkeyStub : IHotkeyService
    {
        public string? UnavailableReason => null;
        public void Dispose() { }
        public event EventHandler? SettingsChanged { add { } remove { } }
        public event EventHandler<HotkeyTriggeredEventArgs>? HotkeyTriggered;
        public void Trigger(HotkeyAction action) => HotkeyTriggered?.Invoke(this, new(action));
        public HotkeySettings Settings => new();
        public Task LoadSettingsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<HotkeyBindingUpdateResult> SetBindingAsync(HotkeyAction action, HotkeyBinding? binding,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class OverlayStub : IRecognitionOverlayService, IInfoOverlayService
    {
        public int Shows;
        public volatile InfoOverlaySnapshot? Snapshot;
        public void Show(RuntimeTaskState state) => Shows++;
        public void Show(RuntimeTaskState state, RecognitionRegionConfig? regionConfig = null) => Shows++;
        public void Hide() { }
        public void ResetPosition() { }
        public void SetLocked(bool isLocked) { }
        public bool? EncounterPanelVisible { get; private set; }
        public void SetEncounterPanelVisible(bool isVisible) => EncounterPanelVisible = isVisible;
        public int? OverlayOpacityPercent { get; private set; }
        public void SetOpacity(int opacityPercent) => OverlayOpacityPercent = opacityPercent;
        public InfoOverlayMaterial? OverlayMaterial { get; private set; }
        public void SetMaterial(InfoOverlayMaterial material) => OverlayMaterial = material;
        public int? LiquidGlassTintPercent { get; private set; }
        public double? LiquidGlassBlurPx { get; private set; }
        public void SetLiquidGlassAppearance(int tintPercent, double blurPx)
        {
            LiquidGlassTintPercent = tintPercent;
            LiquidGlassBlurPx = blurPx;
        }
        public void UpdateTaskIndicators(bool isEncounterStatisticsEnabled, bool isAutoBattleEnabled) { }
        public void UpdateSnapshot(InfoOverlaySnapshot snapshot) => Snapshot = snapshot;
        public void ShowOcrResult(string regionId, string text) { }
        public void ShowImageMatchResult(string regionId, double score) { }
    }
}
