using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Contracts.Services.TextRecognition;
using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Input;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Models.TextRecognition;
using RocoPilot.Services.IndependentTasks;
using RocoPilot.Services.IndependentTasks.Engine;
using RocoPilot.Services.RuntimeTasks;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.TextRecognition;
using RocoPilot.Services.TextRecognition.Backends;

namespace RocoPilot.Tests;

[TestClass]
public sealed class FlowerSeedChallengeRunnerTests
{
    [TestMethod]
    public async Task LegendaryScanReadsListWithoutStartingAChallenge()
    {
        using var backend = new OnnxOcrSingleLineTextRecognitionBackend();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var capture = new LegendaryReplay();
        var keyboard = new Keyboard();
        var scrolls = 0;
        var mouse = new Mouse { DuringScroll = () => scrolls++ };
        var recognizer = new ManualChallengeScreenRecognizer(new ImageMatchingService(),
            new TextRecognitionService([new OnnxOcrTextRecognitionBackend(backend)]),
            new FlowerSeedScreenRecognizerTests.Catalog(), new FlowerSeedScreenRecognizerTests.Seasons(.55));
        var runner = new ManualChallengeRunner(capture, keyboard, mouse, recognizer,
            new BattleScreenRecognizer(new RuntimeFrameRecognizer(new ImageMatchingService(),
                new TextRecognitionService([new OnnxOcrTextRecognitionBackend(backend)]), new Overlay())),
            new AutoBattleInputExecutor(keyboard, NullLogger<AutoBattleInputExecutor>.Instance), new Overlay(),
            NullLogger<ManualChallengeRunner>.Instance);
        var state = new RuntimeTaskState(new CaptureTargetWindow { Hwnd = 1, ClientWidth = 1280, ClientHeight = 720 },
            new RecognitionRegionConfig(), new RuntimeTaskStartOptions(), DateTimeOffset.Now);

        var names = await runner.ScanLegendaryAsync(state, _ => { }, cancellation.Token);

        CollectionAssert.AreEqual(new[] { "圣羽翼王", "龙息帕尔" }, names.ToArray());
        Assert.AreEqual(4, scrolls);
        Assert.AreEqual(0, mouse.Clicks);
        Assert.HasCount(0, keyboard.Keys);
    }

    [TestMethod]
    [DataRow(true, false, 1, "insufficient", false)]
    [DataRow(false, false, 2, "insufficient", false)]
    [DataRow(true, true, 3, "insufficient", false)]
    [DataRow(false, false, 1, "exhausted", false)]
    [DataRow(true, false, 3, "exhausted", false)]
    [DataRow(true, false, 3, "insufficient", true)]
    [DataRow(false, false, 3, "insufficient", true)]
    [DataRow(true, false, 3, "missing-mark", true)]
    [DataRow(false, false, 3, "missing-mark", true)]
    [DataRow(true, false, 3, "contract-only", false)]
    [DataRow(false, false, 3, "contract-only", false)]
    [DataRow(false, false, 3, "underfilled-insufficient", false)]
    [DataRow(true, false, 3, "underfilled-contract-only", false)]
    public async Task LegendaryScreenshotReplayCompletesOrStopsAccordingToMarkSetting(
        bool allowMarks, bool switchPet, int difficulty, string shortage, bool directTeleport)
    {
        // 在异常断言之外检查素材，避免将缺图的跳过结果当成挑战异常。
        var firstImage = directTeleport ? "legendary-list-season4.png" : "legendary-list.png";
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "Fixtures", firstImage)))
            Assert.Inconclusive("缺少本地截图素材，请按 SCREENSHOT_TESTING.md 放置素材后重新构建。");
        using var backend = new OnnxOcrSingleLineTextRecognitionBackend();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var underfilled = shortage.StartsWith("underfilled-", StringComparison.Ordinal);
        if (underfilled) shortage = shortage["underfilled-".Length..];
        var capture = new LegendaryReplay(switchPet, difficulty, shortage, directTeleport, underfilled);
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        List<IndependentTaskProgress> updates = [];
        var mouse = new Mouse { DuringClick = (x, y) =>
        {
            if (capture.Scene == "confirmation" && x < 200)
                Assert.AreEqual($"选择难度 {new string('I', difficulty)}", updates[^1].Operation);
            capture.OnClick(x, y);
        } };
        var recognizer = new ManualChallengeScreenRecognizer(new ImageMatchingService(),
            new TextRecognitionService([new OnnxOcrTextRecognitionBackend(backend)]),
            new FlowerSeedScreenRecognizerTests.Catalog(), new FlowerSeedScreenRecognizerTests.Seasons(.55));
        var runner = new ManualChallengeRunner(capture, keyboard, mouse, recognizer,
            new BattleScreenRecognizer(new RuntimeFrameRecognizer(new ImageMatchingService(),
                new TextRecognitionService([new OnnxOcrTextRecognitionBackend(backend)]), new Overlay())),
            new AutoBattleInputExecutor(keyboard, NullLogger<AutoBattleInputExecutor>.Instance), new Overlay(),
            NullLogger<ManualChallengeRunner>.Instance);
        var state = new RuntimeTaskState(new CaptureTargetWindow { Hwnd = 1, ClientWidth = 1280, ClientHeight = 720 },
            new RecognitionRegionConfig(), new RuntimeTaskStartOptions(), DateTimeOffset.Now);
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("2")];
        state.Options.AutoBattleSettings.LegendaryReleaseSequence =
            [AutoBattleReleaseStep.CreateSkill("4"), AutoBattleReleaseStep.CreateSkill("2")];
        var run = runner.RunLegendaryAsync(state, directTeleport ? "银月狼王" : "圣羽翼王", 2, difficulty, allowMarks,
            false, state.Options.AutoBattleSettings, updates.Add, cancellation.Token);
        if (shortage == "contract-only" || allowMarks && shortage != "missing-mark")
        {
            await run;
            var expected = switchPet
                ? new[] { "W", "F", "Esc", "4", "1", "Space", "2", "Space", "2", "Esc", "1, Space",
                    "Esc", "4", "1", "Space", "2", "Space", "2", "Esc", "1, Space" }
                : new[] { "W", "F", "Esc", "4", "Esc", "1, Space", "Esc", "4", "Esc", "1, Space" };
            CollectionAssert.AreEqual(directTeleport ? expected.Skip(1).ToArray() : expected,
                keyboard.Keys.Select(key => key.Key).ToArray());
            Assert.AreEqual(2, capture.Captures);
            if (directTeleport) Assert.IsTrue(updates.Any(update => update.Operation.Contains("等待识别选中状态")));
            Assert.IsTrue(updates.Any(update => update.Operation == "按Esc跳过动画"));
            Assert.AreEqual("挑战完成，成功2次，已返回大世界", updates[^1].Operation);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => run);
            StringAssert.Contains(error.Message, shortage == "missing-mark" ? "银月狼王缺少可用专属印记" : "契约印记");
            CollectionAssert.AreEqual(directTeleport ? new[] { "F", "Esc" } : new[] { "W", "F", "Esc" },
                keyboard.Keys.Select(key => key.Key).ToArray());
            Assert.AreEqual(0, capture.Captures);
        }
        Assert.AreEqual("world", capture.Scene);
        Assert.AreEqual(underfilled ? 2 : 0, capture.HelperConfirmClicks);
        if (underfilled) Assert.IsTrue(updates.Any(update => update.Operation.Contains("等待确认弹窗状态")));
        if (shortage == "missing-mark") Assert.AreEqual(2, capture.CancelClicks);
        Assert.AreEqual(difficulty == 3 ? 0 : 2, capture.DifficultyClicks);
    }

    private sealed class LegendaryReplay(bool switchPet = false, int difficulty = 3, string shortage = "insufficient",
        bool directTeleport = false, bool underfilled = false) : IScreenCaptureService
    {
        private string _selectedSlot = "";
        private int _uncertainFrames;
        private bool _lastFrameUncertain;
        private bool _hideHelperButton;
        private readonly Dictionary<string, byte[]> _pixels = [];
        public string Scene = "list";
        public int Captures;
        public int DifficultyClicks;
        public int CancelClicks;
        public int HelperConfirmClicks;
        public CapturedFrame Capture(CaptureTargetWindow targetWindow, CaptureMethod method)
        {
            if (!_pixels.TryGetValue(Scene, out var pixels))
            {
                var fixture = Scene == "insufficient" ? shortage
                    : Scene == "underfilled-team" ? "local/multiplayer-underfilled-team"
                    : Scene == "capture-contract" && shortage == "contract-only" ? "local/capture-contract-only"
                    : directTeleport && Scene == "capture-legendary" ? "local/capture-wolf"
                    : directTeleport && Scene == "list" ? "list-season4" : Scene;
                using var frame = FlowerSeedScreenRecognizerTests.LoadFixture($"legendary-{fixture}.png", 1280, 720,
                    transform: source =>
                    {
                        if (fixture is not ("list-season4" or "wolf-interaction")) return;
                        // 用户截图包含窗口边框；回放使用实际客户区。
                        using var client = new OpenCvSharp.Mat(source, new OpenCvSharp.Rect(1, 44, 2048, 1152)).Clone();
                        client.CopyTo(source);
                    });
                _pixels[Scene] = pixels = frame.Pixels;
            }
            _lastFrameUncertain = _uncertainFrames > 0;
            if (_lastFrameUncertain)
            {
                _uncertainFrames--;
                pixels = (byte[])pixels.Clone();
                // 切换后短暂无法识别左侧卡片，不能提前确认或点击无效坐标。
                for (var y = 322; y < 422; y++) Array.Clear(pixels, (y * 1280 + 537) * 4, 104 * 4);
            }
            if (Scene == "underfilled-team" && _hideHelperButton)
            {
                _hideHelperButton = false;
                pixels = (byte[])pixels.Clone();
                for (var y = 555; y < 635; y++) Array.Clear(pixels, (y * 1280 + 660) * 4, 170 * 4);
            }
            return new(1280, 720, pixels);
        }
        public void OnKey(string sequence)
        {
            if (Scene == "pet-switching")
            {
                Assert.IsTrue(sequence is "1" or "2");
                _selectedSlot = sequence;
                Scene = "pet-confirmation";
                return;
            }
            if (Scene == "pet-confirmation")
            {
                Assert.AreEqual("Space", sequence);
                // 第一只无法出战；第二只按 Space 确认后离开切换界面。
                Scene = _selectedSlot == "1" ? "pet-switching" : "battle";
                return;
            }
            if (Scene == "capture" && sequence == "1, Space") Captures++;
            Scene = (Scene, sequence) switch
            {
                ("message", "W") => "interaction-gold",
                ("interaction-gold", "F") => "confirmation",
                ("wolf-interaction", "F") => "confirmation",
                ("skip", "Esc") => "battle",
                ("confirmation" or "difficulty-1" or "difficulty-2", "Esc") => "world",
                ("battle", "4") => switchPet ? "pet-switching" : "capture-contract",
                ("battle", "2") when switchPet => "capture-contract",
                ("rewards", "Esc") => "capture",
                ("capture", "1, Space") => "result",
                _ => throw new AssertFailedException($"{Scene} 收到未预期按键：{sequence}")
            };
        }
        public void OnClick(int x, int y)
        {
            Assert.IsFalse(_lastFrameUncertain, "选中状态不明确时必须等待，不能点击。");
            if (Scene == "underfilled-team")
            {
                Assert.IsTrue(x is > 720 and < 760 && y is > 575 and < 610, "队伍不足时只点击右侧的‘是’。");
                // 第一次点击未生效，且复查时按钮暂时不可见。恢复后应重试同一个按钮。
                if (++HelperConfirmClicks == 1) _hideHelperButton = true;
                else Scene = shortage == "contract-only" ? "preparation" : "insufficient";
                return;
            }
            if (Scene == "insufficient" && shortage == "missing-mark")
            {
                Assert.IsTrue(x < 650, "无法捕捉时只能点击取消。");
                // 第一次取消未生效时，应复查并重试，不能直接按 ESC 或重新开始挑战。
                if (++CancelClicks == 1) return;
            }
            if (Scene == "confirmation" && x < 200)
            {
                Assert.AreEqual((int)Math.Round((194 + (difficulty - 1) * 110) * 720d / 1152), y, 3);
                // 第一次点击丢失；必须复查并重试，不能直接开始挑战。
                if (++DifficultyClicks == 2) Scene = $"difficulty-{difficulty}";
                return;
            }
            Scene = Scene switch
            {
                "list" => directTeleport ? "wolf-interaction" : "map",
                "map" => "message",
                "confirmation" when difficulty == 3 => underfilled ? "underfilled-team"
                    : shortage == "contract-only" ? "preparation" : "insufficient",
                "difficulty-1" or "difficulty-2" => "insufficient",
                "insufficient" when x > 650 => "preparation",
                "insufficient" when x < 650 => "confirmation",
                "preparation" => "skip",
                "capture-contract" when shortage == "contract-only" && x > 650 && y > 550 => "rewards",
                "capture-contract" when shortage != "contract-only" && x is > 640 and < 750 && y < 450 => "capture-legendary",
                "capture-legendary" when y > 550 => "rewards",
                "result" when Captures < 2 && x > 650 => shortage == "contract-only" ? "preparation" : "insufficient",
                "result" when Captures == 2 && x < 650 => "world",
                _ => throw new AssertFailedException($"{Scene} 收到未预期点击：{x},{y}")
            };
            if (directTeleport && Scene == "capture-legendary") _uncertainFrames = 2;
        }
        public void Release(CaptureTargetWindow targetWindow, CaptureMethod method) { }
    }

    [TestMethod]
    [DataRow((byte)0)]
    [DataRow((byte)3)]
    public async Task F3IsNotRepeatedWhenAnOldWorldObservationTakesLongerThanTheRetryInterval(byte initialScene)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var capture = new CaptureStub(cancellation, initialScene);
        var images = new Images();
        var delayed = false;
        var keyboard = new Keyboard { DuringSequence = _ =>
        {
            capture.NextScene = initialScene; // 按键完成后仍有一张大世界过渡帧。
            images.BeforeWorldMatch = () =>
            {
                if (delayed) return;
                delayed = true;
                capture.NextScene = 1; // 识别旧画面时，游戏已经进入手册。
                Thread.Sleep(850);
            };
        } };
        var mouse = new Mouse { DuringClick = (_, _) => cancellation.Cancel() };
        var runner = CreateRunner(capture, images, keyboard, mouse);

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.ScanAsync(CreateState(), _ => { }, cancellation.Token));

        Assert.IsTrue(delayed);
        CollectionAssert.AreEqual(new[] { "F3" }, keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.AreEqual(1, mouse.Clicks); // 消失帧直接交给下一步，静止手册没有新帧也能点击。
        Assert.AreEqual(2, images.FramesRead); // 等待期间只查 HUD，不重复识别整套场景。
    }

    [TestMethod]
    public async Task F3TimesOutWithoutTogglingAgainWhenWorldHudNeverDisappears()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var keyboard = new Keyboard();
        var mouse = new Mouse();
        var runner = CreateRunner(new FreshListCapture { Scene = 0 }, new Images(), keyboard, mouse);

        var error = await Assert.ThrowsAsync<TimeoutException>(() => runner.ScanAsync(CreateState(), _ => { }, cancellation.Token));

        StringAssert.Contains(error.Message, "F3");
        CollectionAssert.AreEqual(new[] { "F3" }, keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.AreEqual(0, mouse.Clicks);
    }

    [TestMethod]
    public async Task FlowerSeedCheckAcceptsAStaticListAndNeverScrollsDownOrTeleports()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var capture = new CaptureStub(cancellation, 4);
        capture.Show(4); // 手册已打开，WGC 一直返回启动前的同一帧。
        var keyboard = new Keyboard();
        var mouse = new Mouse();
        var runner = CreateRunner(capture, new Images(), keyboard, mouse);
        var found = await runner.CheckFlowerSeedsAsync(CreateState(), _ => { }, cancellation.Token);
        using var preview = runner.TakeResultFrame();
        Assert.IsNotNull(preview);
        CollectionAssert.AreEqual(new[] { new FlowerSeedOption(1, string.Empty) }, found.ToArray());
        CollectionAssert.AreEqual(new[] { 3600, 3600 }, mouse.ScrollDeltas);
        Assert.AreEqual(0, mouse.Clicks);
        Assert.HasCount(0, keyboard.Keys);
    }

    [TestMethod]
    public async Task ScanRechecksTheScreenAfterAMissedClickAndDoesNotCountFailedScrolls()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var capture = new FreshListCapture { Scene = 1 };
        var mouse = new Mouse();
        mouse.DuringClick = (_, _) =>
        {
            // 光标移到手册按钮前画面已经切换，不能再点击旧位置。
            capture.Scene = 6;
            throw new InvalidOperationException("鼠标未到达目标");
        };
        mouse.DuringScroll = () =>
        {
            if (mouse.ScrollDeltas.Count is 1 or 4 or 6)
                throw new InvalidOperationException("鼠标未到达目标");
            if (mouse.ScrollDeltas.Count == 5) capture.Scene = 7;
        };
        var runner = CreateRunner(capture, new Images(), new Keyboard(), mouse);

        var options = await runner.ScanAsync(CreateState(), _ => { }, cancellation.Token);

        Assert.AreEqual(1, mouse.Clicks);
        CollectionAssert.AreEqual(new[] { 3600, 3600, 3600, -720, -720, -720, -720, -720 }, mouse.ScrollDeltas);
        Assert.HasCount(3, options);
    }

    [TestMethod]
    public async Task ScanReportsAStallAfterRepeatedPointerFailures()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var failure = new InvalidOperationException("鼠标未到达目标");
        var mouse = new Mouse { DuringScroll = () => throw failure };
        var runner = CreateRunner(new FreshListCapture(), new Images(), new Keyboard(), mouse);

        var error = await Assert.ThrowsExactlyAsync<TaskStalledException>(
            () => runner.ScanAsync(CreateState(), _ => { }, cancellation.Token));

        Assert.AreSame(failure, error.InnerException);
        Assert.HasCount(TaskPacing.MaxInputFailures, mouse.ScrollDeltas);
        Assert.IsTrue(mouse.ScrollDeltas.All(delta => delta > 0));
    }

    [TestMethod]
    public async Task ScanningProgressUsesNumberedFlowersAndStableOperations()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var capture = new FreshListCapture();
        var scrolls = 0;
        var mouse = new Mouse { DuringScroll = () => { if (++scrolls >= 3) capture.Scene = 7; } };
        var runner = CreateRunner(capture, new Images(), new Keyboard(), mouse,
            ocr: new InteractionOcr { Text = string.Empty });
        List<IndependentTaskProgress> updates = [];

        var options = await runner.ScanAsync(CreateState(), updates.Add, cancellation.Token);

        Assert.HasCount(3, options);
        Assert.IsTrue(updates.Any(update => update.Recognition == "正在定位列表顶部"));
        Assert.IsTrue(updates.Any(update => update.Recognition == "当前花种：1. 未识别名称、2. 未识别名称"));
        Assert.IsTrue(updates.Any(update => update.Recognition == "当前花种：2. 未识别名称、3. 未识别名称"));
        Assert.IsTrue(updates.All(update => !update.Recognition.Contains("OCR", StringComparison.Ordinal)));
        Assert.IsTrue(updates.All(update => update.Operation is "回到花种列表顶部" or "向下滚动花种列表" or "扫描完成，共3个花种"));
        Assert.AreEqual("扫描完成，共3个花种", updates[^1].Operation);
    }

    [TestMethod]
    public async Task RepeatedWgcFrameIsRecognizedOnlyOnce()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var capture = new CaptureStub(cancellation, 2);
        var images = new Images();
        var keyboard = new Keyboard();
        var mouse = new Mouse();
        var runner = CreateRunner(capture, images, keyboard, mouse);

        var state = CreateState();
        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"),
            6, false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token));

        Assert.AreEqual(1, images.FramesRead);
        Assert.AreEqual(0, keyboard.Keys.Count);
        Assert.AreEqual(0, mouse.Clicks);
    }

    [TestMethod]
    public async Task FrameCapturedDuringInputCannotTriggerTheNextClickAndKeyboardUsesConfiguredHold()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var capture = new CaptureStub(cancellation, 0);
        var images = new Images();
        var keyboard = new Keyboard { DuringKey = () => capture.Show(1) };
        var mouse = new Mouse();
        var runner = CreateRunner(capture, images, keyboard, mouse);

        var state = CreateState();
        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"),
            6, false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token));

        CollectionAssert.AreEqual(new[] { "F3" }, keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.AreEqual(175, keyboard.Keys[0].Options.HoldDurationMs);
        Assert.AreEqual(KeyboardInputMethod.Interception, keyboard.Keys[0].Options.Method);
        Assert.AreEqual(1, images.FramesRead);
        Assert.AreEqual(0, mouse.Clicks);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task OcrOverlayUsesClientRelativeRegionsAndOnlyPublishesWhenEnabled(bool enabled)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var capture = new CaptureStub(cancellation, 3, 108, 76);
        var overlay = new Overlay();
        var ocr = new InteractionOcr();
        var runner = CreateRunner(capture, new Images(), new Keyboard(), new Mouse(), overlay, ocr);

        var state = CreateState(enabled, hasBorder: true);
        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunAsync(
            state, new FlowerSeedOption(1, "友爱星飞"), 6, false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token));

        Assert.AreEqual(1, ocr.Calls);
        Assert.AreEqual(1, overlay.Hides);
        if (!enabled)
        {
            Assert.HasCount(0, overlay.Shown);
            Assert.HasCount(0, overlay.Results);
            return;
        }
        Assert.HasCount(2, overlay.Shown);
        Assert.HasCount(1, overlay.Results);
        var config = overlay.Shown[0];
        Assert.AreEqual((96, 54), (config.ResolutionWidth, config.ResolutionHeight));
        Assert.HasCount(1, config.Regions);
        var region = config.Regions[0];
        Assert.AreEqual((49, 20, 7, 2), (region.X, region.Y, region.Width, region.Height));
        Assert.AreEqual(("花种交互选项", "OCR：你好"), overlay.Results[0]);
        Assert.AreEqual(region.Id, overlay.Results[0].Id);
        Assert.HasCount(0, overlay.Shown[1].Regions);
        Assert.AreEqual((96, 54), (overlay.Shown[1].ResolutionWidth, overlay.Shown[1].ResolutionHeight));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ScrollingClearsThePreviousOcrOverlayAndKeepsGlobalNumbersWhenDisplayWasDisabled(bool initiallyEnabled)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var capture = new FreshListCapture();
        var state = CreateState(overlayEnabled: initiallyEnabled);
        var images = new Images();
        var overlay = new Overlay();
        var ocr = new InteractionOcr { Text = string.Empty };
        var scrolls = 0;
        var mouse = new Mouse
        {
            DuringScroll = () =>
            {
                scrolls++;
                if (state.Options.RecognitionOverlayEnabled)
                    Assert.HasCount(0, overlay.Shown[^1].Regions);
                if (scrolls < 3) return;
                capture.Scene = 7;
                state.Options.RecognitionOverlayEnabled = true;
            }
        };
        overlay.DuringShow = config =>
        {
            if (config.Regions.Count > 0 && config.Regions[0].Y == 28) cancellation.Cancel();
        };
        var runner = CreateRunner(capture, images, new Keyboard(), mouse, overlay, ocr);

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.ScanAsync(state, _ => { }, cancellation.Token));

        Assert.AreEqual(3, scrolls);
        Assert.AreEqual(images.FramesRead * 2, ocr.Calls);
        var visible = overlay.Shown.Where(config => config.Regions.Count > 0).ToArray();
        Assert.HasCount(initiallyEnabled ? 2 : 1, visible);
        if (initiallyEnabled)
        {
            CollectionAssert.AreEqual(new[] { "花种 1", "花种 2" }, visible[0].Regions.Select(region => region.Id).ToArray());
            CollectionAssert.AreEqual(new[] { 19, 32 }, visible[0].Regions.Select(region => region.Y).ToArray());
        }
        CollectionAssert.AreEqual(new[] { "花种 2", "花种 3" }, visible[^1].Regions.Select(region => region.Id).ToArray());
        CollectionAssert.AreEqual(new[] { 28, 41 }, visible[^1].Regions.Select(region => region.Y).ToArray());
        Assert.IsTrue(visible[^1].Regions.All(region => !region.IsMatched));
        Assert.IsTrue(overlay.Results.All(result => result.Text == "OCR：无文本 → 图鉴：未匹配"));
        Assert.AreEqual(1, overlay.Hides);
    }

    [TestMethod]
    public async Task DisablingOcrOverlayDuringRecognitionStopsPublishing()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var capture = new CaptureStub(cancellation, 3, 108, 76);
        var state = CreateState(overlayEnabled: true, hasBorder: true);
        var overlay = new Overlay();
        var ocr = new InteractionOcr { DuringRead = () => state.Options.RecognitionOverlayEnabled = false };
        var runner = CreateRunner(capture, new Images(), new Keyboard(), new Mouse(), overlay, ocr);

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunAsync(
            state, new FlowerSeedOption(1, "友爱星飞"), 6, false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token));

        Assert.AreEqual(1, ocr.Calls);
        Assert.HasCount(0, overlay.Shown);
        Assert.HasCount(0, overlay.Results);
        Assert.AreEqual(1, overlay.Hides);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task ChallengeUsesDedicatedSkillsAndExclusiveCaptureThenRepeatsAndExits(bool medalConfirmation, bool atTargetLocation)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var capture = new ChallengeCapture(medalConfirmation, atTargetLocation: atTargetLocation);
        var state = CreateState();
        state.Options.AutoBattleSettings.IsEnabled = false;
        state.Options.AutoBattleSettings.TurnSequence = "R, {skill}";
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence =
            [AutoBattleReleaseStep.CreateSkill("4"), AutoBattleReleaseStep.CreateSkill("2")];
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        var mouse = new Mouse { DuringClick = capture.OnClick };
        var overlay = new Overlay();
        var runner = CreateRunner(capture, new Images(), keyboard, mouse, overlay,
            new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });
        List<IndependentTaskProgress> updates = [];

        await runner.RunAsync(state, atTargetLocation ? null : new FlowerSeedOption(1, "友爱星飞"), 2,
            atTargetLocation, false, state.Options.AutoBattleSettings, updates.Add, cancellation.Token);

        CollectionAssert.AreEqual(new[] { "F", "4", "1, Space", "4", "1, Space" },
            keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.IsFalse(state.Options.AutoBattleSettings.IsEnabled);
        Assert.IsTrue(keyboard.Keys.All(key => key.Options.HoldDurationMs == 175
            && key.Options.Method == KeyboardInputMethod.Interception));
        Assert.IsTrue(keyboard.Keys.Where(key => key.Key == "1, Space")
            .All(key => key.Options.IntervalMs == state.Options.AutoBattleSettings.CaptureKeyboardIntervalMs));
        Assert.AreEqual(2, capture.BattlesStarted);
        Assert.AreEqual(atTargetLocation ? 0 : 1, capture.Teleports);
        Assert.AreEqual(1, capture.Retries);
        Assert.AreEqual(1, capture.Exits);
        Assert.AreEqual(4, capture.AnimationFrames);
        Assert.AreEqual(4, capture.CaptureTransitionFrames);
        Assert.AreEqual(2, capture.RewardsClosed);
        Assert.AreEqual(medalConfirmation ? 1 : 0, capture.MedalStarts);
        Assert.IsTrue(updates.Any(update => update.Recognition.Contains("正在确认当前界面", StringComparison.Ordinal)));
        Assert.IsTrue(updates.Any(update => update.Operation == "技能 4"));
        Assert.IsTrue(updates.Any(update => update.Operation == "捕捉"));
        Assert.IsTrue(updates.All(update => update.CreatureName == (atTargetLocation ? string.Empty : "友爱星飞")));
        Assert.IsFalse(updates.Any(update => update.Operation.Contains('（') || update.Operation.Contains("已发送", StringComparison.Ordinal)));
        Assert.AreEqual("挑战完成，成功2次，已返回大世界", updates[^1].Operation);
        Assert.AreEqual(1, overlay.Hides);
    }

    [TestMethod]
    public async Task ShortageAfterCaptureSwitchesToContractMarkBeforeRetry()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var capture = new ChallengeCapture();
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        var purpleClicked = false;
        var blueClicked = false;
        var purpleFrames = 0;
        var shortage = false;
        var images = new Images { MarkMatches = template => template switch
        {
            "condensed-selected" => purpleClicked && !blueClicked && ++purpleFrames >= 3,
            "condensed-insufficient" => shortage && !blueClicked,
            _ => false
        } };
        var keyboard = new Keyboard { DuringSequence = sequence =>
        {
            if (sequence == "1, Space" && !blueClicked)
            {
                Assert.IsTrue(purpleFrames >= 3 && !shortage);
                shortage = true;
            }
            else capture.OnKey(sequence);
        } };
        var mouse = new Mouse { DuringClick = (x, y) =>
        {
            if (capture.Scene != 15) capture.OnClick(x, y);
            else if (x == 92 && !purpleClicked) purpleClicked = true;
            else if (x == 86 && shortage) blueClicked = true;
            else Assert.Fail($"意外的印记点击 ({x},{y})");
        } };
        var runner = CreateRunner(capture, images, keyboard, mouse,
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });
        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1, false, true,
            state.Options.AutoBattleSettings, _ => { }, cancellation.Token);
        Assert.IsTrue(blueClicked);
        Assert.AreEqual(2, keyboard.Keys.Count(key => key.Key == "1, Space"));
        Assert.AreEqual(1, capture.RewardsClosed);
    }

    [TestMethod]
    public async Task MissingHeadSkipArrowStopsChallenge()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var state = CreateState();
        state.RecognitionRegionConfig.Regions.Add(new RecognitionRegion { Id = RocoPilot.Configuration.RecognitionRegionIds.BattleSkillTurnArrowMine, Enabled = true });
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence =
            [AutoBattleReleaseStep.CreateSkill("S"), AutoBattleReleaseStep.CreateSkill("4")];
        var capture = new ChallengeCapture();
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        var runner = CreateRunner(capture, new Images(), keyboard, new Mouse { DuringClick = capture.OnClick },
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });
        var error = await Assert.ThrowsAsync<TimeoutException>(() => runner.RunAsync(state,
            new FlowerSeedOption(1, "友爱星飞"), 1, false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token));
        StringAssert.Contains(error.Message, "未识别到顺延箭头");
        Assert.IsFalse(keyboard.Keys.Any(key => key.Key == "4"));
    }

    [TestMethod]
    public async Task SlowSkillResponseDoesNotSendRecoveryOrChangeOverlayToRecovery()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var capture = new ChallengeCapture();
        var state = CreateState();
        state.Options.AutoBattleSettings.SkillSelectionRetryDelayMs = 4000;
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        Task? delayedSkill = null;
        var keyboard = new Keyboard { DuringSequence = sequence =>
        {
            if (sequence == "4") delayedSkill = Task.Run(async () =>
            {
                await Task.Delay(1500, cancellation.Token);
                capture.OnKey(sequence);
            });
            else capture.OnKey(sequence);
        } };
        var runner = CreateRunner(capture, new Images(), keyboard, new Mouse { DuringClick = capture.OnClick },
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });
        List<IndependentTaskProgress> updates = [];
        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1,
            false, false, state.Options.AutoBattleSettings, updates.Add, cancellation.Token);
        Assert.IsNotNull(delayedSkill);
        await delayedSkill;
        CollectionAssert.AreEqual(new[] { "F", "4", "1, Space" }, keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.IsFalse(updates.Any(update => update.Operation.Contains("回能")));
    }

    [TestMethod]
    public async Task ChallengeContinuesTheConfiguredSkillOrderUntilTheOpponentIsDefeated()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var capture = new ChallengeCapture(skillTurns: 2);
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence =
            [AutoBattleReleaseStep.CreateSkill("4"), AutoBattleReleaseStep.CreateSkill("2")];
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        var runner = CreateRunner(capture, new Images(), keyboard, new Mouse { DuringClick = capture.OnClick },
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });

        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1,
            false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token);

        CollectionAssert.AreEqual(new[] { "F", "4", "2", "1, Space" }, keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.AreEqual(1, capture.BattlesStarted);
        Assert.AreEqual(1, capture.Exits);
    }

    [TestMethod]
    public async Task FlowerSeedChallengeSwitchesPetAfterDefeatAndContinuesConfiguredSkillOrder()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var capture = new ChallengeCapture(skillTurns: 2, switchPetAfterFirstSkill: true);
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence =
            [AutoBattleReleaseStep.CreateSkill("4"), AutoBattleReleaseStep.CreateSkill("2")];
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        var runner = CreateRunner(capture, new Images(), keyboard, new Mouse { DuringClick = capture.OnClick },
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });

        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1,
            false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token);

        CollectionAssert.AreEqual(new[] { "F", "4", "1", "Space", "2", "1, Space" },
            keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.AreEqual(1, capture.BattlesStarted);
        Assert.AreEqual(1, capture.Exits);
    }

    [TestMethod]
    public async Task FailedClickRetriesTheOriginalButtonAtItsNewPositionWithoutRequiringThePageHeader()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var capture = new ChallengeCapture();
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        var images = new Images();
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        List<(int X, int Y)> mapClicks = [];
        var mouse = new Mouse { DuringClick = (x, y) =>
        {
            if (capture.Scene == 8)
            {
                mapClicks.Add((x, y));
                Assert.AreEqual(0, keyboard.Keys.Count);
                if (mapClicks.Count == 1)
                {
                    images.HideMapHeader = true;
                    images.MapButtonX = 65;
                    return; // 模拟点击被干扰，按钮移位，场景标题暂时无法识别。
                }
            }
            capture.OnClick(x, y);
        } };
        var runner = CreateRunner(capture, images, keyboard, mouse,
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });

        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1,
            false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token);

        CollectionAssert.AreEqual(new[] { (60, 50), (70, 50) }, mapClicks.ToArray());
        Assert.AreEqual(1, capture.Teleports);
        Assert.AreEqual(1, capture.Exits);
    }

    [TestMethod]
    public async Task ClickWaitRejectsFramesCapturedDuringInput()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var capture = new CaptureStub(cancellation, 1);
        var images = new Images();
        var mouse = new Mouse { DuringClick = (_, _) => capture.Show(1) };
        var runner = CreateRunner(capture, images, new Keyboard(), mouse);

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.ScanAsync(CreateState(), _ => { }, cancellation.Token));

        Assert.AreEqual(1, mouse.Clicks);
        Assert.AreEqual(1, images.FramesRead);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DisappearanceFrameIsAvailableToTheNextActionWhenWgcHasNoNewFrame(bool missFirstClick)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var capture = new CaptureStub(cancellation, 1);
        var scrolls = 0;
        var clicks = 0;
        var mouse = new Mouse
        {
            DuringClick = (_, _) =>
            {
                if (++clicks == 1 && missFirstClick) throw new InvalidOperationException("鼠标未到达目标");
                capture.NextScene = 4;
            },
            DuringScroll = () => scrolls++
        };
        var runner = CreateRunner(capture, new Images(), new Keyboard(), mouse);

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.ScanAsync(CreateState(), _ => { }, cancellation.Token));

        Assert.AreEqual(missFirstClick ? 2 : 1, mouse.Clicks);
        Assert.AreEqual(1, scrolls);
    }

    [TestMethod]
    public async Task ButtonThatNeverDisappearsTimesOutWithoutSendingTheNextAction()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var capture = new ChallengeCapture();
        var images = new Images();
        var keyboard = new Keyboard();
        var mapClicks = 0;
        var mouse = new Mouse { DuringClick = (x, y) =>
        {
            if (capture.Scene == 8)
            {
                mapClicks++;
                images.HideMapHeader = true;
                return;
            }
            capture.OnClick(x, y);
        } };
        var runner = CreateRunner(capture, images, keyboard, mouse);
        var state = CreateState();

        var error = await Assert.ThrowsAsync<TimeoutException>(() => runner.RunAsync(state,
            new FlowerSeedOption(1, "友爱星飞"), 1, false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token));

        Assert.IsTrue(error.Message.Contains("map-teleport", StringComparison.Ordinal));
        Assert.IsTrue(mapClicks >= 2);
        Assert.AreEqual(0, keyboard.Keys.Count);
        Assert.AreEqual(0, capture.BattlesStarted);
    }

    [TestMethod]
    public async Task LosingForegroundWhileRetryingAClickPausesUntilTheUserReturns()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var capture = new ChallengeCapture();
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        var interrupted = false;
        var mouse = new Mouse { DuringClick = (x, y) =>
        {
            if (capture.Scene == 8 && !interrupted)
            {
                interrupted = true;
                keyboard.Foreground = false;
                return;
            }
            capture.OnClick(x, y);
        } };
        var runner = CreateRunner(capture, new Images(), keyboard, mouse,
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });
        Task? userReturn = null;

        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1, false, false, state.Options.AutoBattleSettings, update =>
        {
            if (update.Operation != "已暂停，等待切回游戏" || userReturn is not null) return;
            userReturn = Task.Run(async () =>
            {
                var clicks = mouse.Clicks;
                var frames = capture.Frames;
                await Task.Delay(800);
                Assert.AreEqual(clicks, mouse.Clicks);
                Assert.AreEqual(frames, capture.Frames);
                keyboard.Foreground = true;
            });
        }, cancellation.Token);

        Assert.IsNotNull(userReturn);
        await userReturn;
        Assert.AreEqual(1, capture.Teleports);
        Assert.AreEqual(1, capture.Exits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LosingForegroundPausesInputUntilTheUserReturnsToTheGame(bool duringRecognition)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var capture = new ChallengeCapture();
        var state = CreateState();
        state.Options.AutoBattleSettings.KeyboardInputMethod = KeyboardInputMethod.PostMessage;
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        var keyboard = new Keyboard();
        var mouse = new Mouse { DuringClick = capture.OnClick };
        var foregroundLost = false;
        keyboard.DuringSequence = sequence =>
        {
            capture.OnKey(sequence);
            if (!duringRecognition && sequence == "4") keyboard.Foreground = false;
        };
        var runner = CreateRunner(capture, new Images(), keyboard, mouse,
            ocr: new InteractionOcr
            {
                ReadText = frame =>
                {
                    if (frame.Pixels[0] != 3) return string.Empty;
                    if (duringRecognition && !foregroundLost)
                    {
                        foregroundLost = true;
                        keyboard.Foreground = false;
                    }
                    return "挑战";
                }
            });
        Task? userReturn = null;
        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1, false, false, state.Options.AutoBattleSettings, update =>
        {
            if (update.Operation != "已暂停，等待切回游戏" || userReturn is not null) return;
            Assert.AreEqual(duringRecognition ? 0 : 2, keyboard.Keys.Count);
            userReturn = Task.Run(async () =>
            {
                var frames = capture.Frames;
                var inputs = keyboard.Keys.Count;
                var clicks = mouse.Clicks;
                await Task.Delay(650);
                Assert.AreEqual(frames, capture.Frames);
                Assert.AreEqual(inputs, keyboard.Keys.Count);
                Assert.AreEqual(clicks, mouse.Clicks);
                keyboard.Foreground = true;
            });
        }, cancellation.Token);

        Assert.IsNotNull(userReturn);
        await userReturn;
        CollectionAssert.AreEqual(new[] { "F", "4", "1, Space" }, keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.AreEqual(1, capture.Exits);
    }

    [TestMethod]
    public async Task IntermittentUnrecognizedSkillFramesDoNotRestartTheActionDelay()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var capture = new ChallengeCapture();
        var images = new Images { IntermittentSkills = true };
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        var runner = CreateRunner(capture, images, keyboard, new Mouse { DuringClick = capture.OnClick },
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });

        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1,
            false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token);

        CollectionAssert.AreEqual(new[] { "F", "4", "1, Space" }, keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.IsTrue(images.SkillFrames >= 4);
        Assert.AreEqual(1, capture.Exits);
    }

    [TestMethod]
    public async Task FailedChallengeRetriesWithFAtTheSameFlowerAndRestartsTheFirstSkill()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var capture = new ChallengeCapture(failFirstBattle: true);
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence =
            [AutoBattleReleaseStep.CreateSkill("4"), AutoBattleReleaseStep.CreateSkill("2")];
        var keyboard = new Keyboard { DuringSequence = capture.OnKey };
        var mouse = new Mouse { DuringClick = capture.OnClick };
        var runner = CreateRunner(capture, new Images(), keyboard, mouse,
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });
        List<IndependentTaskProgress> updates = [];

        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1,
            false, false, state.Options.AutoBattleSettings, updates.Add, cancellation.Token);

        CollectionAssert.AreEqual(new[] { "F", "4", "F", "4", "1, Space" },
            keyboard.Keys.Select(key => key.Key).ToArray());
        Assert.AreEqual(1, capture.Teleports);
        Assert.AreEqual(2, capture.BattlesStarted);
        Assert.AreEqual(0, capture.Retries);
        Assert.AreEqual(1, capture.Exits);
        Assert.AreEqual(2, capture.CaptureTransitionFrames);
        Assert.AreEqual("挑战完成，成功1次，已返回大世界", updates[^1].Operation);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(false, false)]
    public async Task StaticRewardPopupClosesAfterCapture(bool earlyShortage, bool headerVisible)
    {
        // WGC 在奖励弹窗静止时反复返回相同时间戳；标题缺失时模拟首次点击无效。
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var capture = new ChallengeCapture(staticReward: true);
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];
        var shortage = false;
        var images = new Images { RewardHeaderVisible = headerVisible, MarkMatches = template => template switch
        {
            "condensed-selected" => true,
            "condensed-insufficient" => shortage,
            _ => false
        } };
        var keyboard = new Keyboard { DuringSequence = sequence =>
        {
            capture.OnKey(sequence);
            if (sequence == "1, Space") shortage = earlyShortage;
        } };
        var rewardClicks = 0;
        var mouse = new Mouse { DuringClick = (x, y) =>
        {
            if (capture.Scene == 16)
            {
                rewardClicks++;
                if (!headerVisible && rewardClicks == 1) return;
            }
            capture.OnClick(x, y);
        } };
        var runner = CreateRunner(capture, images, keyboard, mouse,
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });

        await runner.RunAsync(state, new FlowerSeedOption(1, "友爱星飞"), 1, false, true,
            state.Options.AutoBattleSettings, _ => { }, cancellation.Token);

        Assert.AreEqual(headerVisible ? 1 : 2, rewardClicks);
        Assert.AreEqual(1, capture.RewardsClosed);
        Assert.AreEqual(1, capture.Exits);
        Assert.AreEqual(1, keyboard.Keys.Count(key => key.Key == "1, Space"));
    }

    [TestMethod]
    public async Task CancellationDuringCaptureSettlementDoesNotClickRewards()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var capture = new ChallengeCapture();
        var keyboard = new Keyboard { DuringSequence = sequence =>
        {
            capture.OnKey(sequence);
            if (sequence == "1, Space") cancellation.CancelAfter(100);
        } };
        var mouse = new Mouse { DuringClick = capture.OnClick };
        var runner = CreateRunner(capture, new Images(), keyboard, mouse,
            ocr: new InteractionOcr { ReadText = frame => frame.Pixels[0] == 3 ? "挑战" : string.Empty });
        var state = CreateState();
        state.Options.AutoBattleSettings.FlowerSeedReleaseSequence = [AutoBattleReleaseStep.CreateSkill("4")];

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunAsync(state,
            new FlowerSeedOption(1, "友爱星飞"), 1, false, false, state.Options.AutoBattleSettings, _ => { }, cancellation.Token));

        Assert.AreEqual(0, capture.RewardsClosed);
        Assert.AreEqual(0, capture.Retries);
        Assert.AreEqual(0, capture.Exits);
        Assert.AreEqual(1, keyboard.Keys.Count(key => key.Key == "1, Space"));
    }

    private static ManualChallengeRunner CreateRunner(IScreenCaptureService capture, Images images, Keyboard keyboard, Mouse mouse,
        Overlay? overlay = null, ITextRecognitionService? ocr = null)
        => new(capture, keyboard, mouse,
            new ManualChallengeScreenRecognizer(images, ocr ?? new InteractionOcr { Text = string.Empty }, null!, null!),
            new BattleScreenRecognizer(new RuntimeFrameRecognizer(images, ocr ?? new InteractionOcr { Text = string.Empty }, overlay ?? new Overlay())),
            new AutoBattleInputExecutor(keyboard, NullLogger<AutoBattleInputExecutor>.Instance),
            overlay ?? new Overlay(),
            NullLogger<ManualChallengeRunner>.Instance);

    private static RuntimeTaskState CreateState(bool overlayEnabled = false, bool hasBorder = false) => new(new CaptureTargetWindow
    {
        Hwnd = (nint)1, ClientWidth = 96, ClientHeight = 54,
        Width = hasBorder ? 108 : 96, Height = hasBorder ? 76 : 54,
        WindowClientOffsetX = hasBorder ? 6 : 0, WindowClientOffsetY = hasBorder ? 22 : 0
    }, new RecognitionRegionConfig(), new RuntimeTaskStartOptions
    {
        CaptureMethod = CaptureMethod.WindowsGraphicsCapture,
        RecognitionOverlayEnabled = overlayEnabled,
        AutoBattleSettings = new() { KeyboardInputMethod = KeyboardInputMethod.Interception, KeyboardHoldDurationMs = 175 }
    }, DateTimeOffset.UtcNow);

    private sealed class CaptureStub(CancellationTokenSource cancellation, byte initialScene, int width = 96, int height = 54)
        : IScreenCaptureService, IDisposable
    {
        private CapturedFrame? _cached;
        private int _calls;
        public byte? NextScene;
        public CapturedFrame? Capture(CaptureTargetWindow targetWindow, CaptureMethod method)
        {
            if (_cached is null) Show(initialScene);
            if (NextScene is { } scene)
            {
                Show(scene);
                NextScene = null;
            }
            if (++_calls >= 4) cancellation.Cancel();
            return _cached!.AddReference();
        }
        public void Show(byte scene)
        {
            _cached?.Dispose();
            var pixels = new byte[width * height * 4];
            if (scene is 3 or 4 or 5) Array.Fill(pixels, (byte)245);
            pixels[0] = scene;
            _cached = new CapturedFrame(width, height, pixels);
        }
        public void Release(CaptureTargetWindow targetWindow, CaptureMethod method) { }
        public void Dispose() => _cached?.Dispose();
    }

    internal sealed class FreshListCapture : IScreenCaptureService
    {
        public byte Scene = 6;
        public CapturedFrame Capture(CaptureTargetWindow targetWindow, CaptureMethod method)
        {
            var pixels = new byte[96 * 54 * 4];
            Array.Fill(pixels, (byte)245);
            pixels[0] = Scene;
            return new(96, 54, pixels);
        }
        public void Release(CaptureTargetWindow targetWindow, CaptureMethod method) { }
    }

    // 捕捉后的过渡画面会短暂命中大世界与交互 HUD。
    private sealed class ChallengeCapture(bool medalConfirmation = false, bool failFirstBattle = false, int skillTurns = 1,
        bool staticReward = false, bool atTargetLocation = false, bool switchPetAfterFirstSkill = false) : IScreenCaptureService
    {
        private byte _scene = atTargetLocation ? (byte)3 : (byte)6;
        private CapturedFrame? _rewardFrame;
        private int _animationFramesLeft;
        private int _skillsUsed;
        private bool _petSwitched;
        private DateTimeOffset _captureStartedAt;
        public byte Scene => _scene;
        public int BattlesStarted;
        public int Retries;
        public int Exits;
        public int Teleports;
        public int MedalStarts;
        public int AnimationFrames;
        public int CaptureTransitionFrames;
        public int RewardsClosed;
        public int Frames;

        public CapturedFrame Capture(CaptureTargetWindow targetWindow, CaptureMethod method)
        {
            Frames++;
            if (_scene == 16 && _rewardFrame is not null) return _rewardFrame.AddReference();
            var scene = _scene;
            if (scene == 2)
            {
                AnimationFrames++;
                if (--_animationFramesLeft == 0)
                    _scene = _skillsUsed >= skillTurns ? (byte)15
                        : switchPetAfterFirstSkill && !_petSwitched ? (byte)14 : (byte)12;
                if (_skillsUsed < skillTurns) scene = 13;
            }
            else if (scene is 18 or 19)
            {
                CaptureTransitionFrames++;
                _scene = scene == 18 ? (byte)19 : (byte)16;
                scene = scene == 18 ? (byte)0 : (byte)3;
            }
            var pixels = new byte[96 * 54 * 4];
            Array.Fill(pixels, (byte)245);
            pixels[0] = scene;
            var frame = new CapturedFrame(96, 54, pixels);
            if (scene == 16 && staticReward) _rewardFrame = frame.AddReference();
            return frame;
        }

        public void OnKey(string sequence)
        {
            switch ((_scene, sequence))
            {
                case (3, "F"):
                    _scene = 9;
                    break;
                case (12, "4" or "2"):
                    _skillsUsed++;
                    if (failFirstBattle && BattlesStarted == 1) _scene = 3;
                    else
                    {
                        _scene = 2;
                        _animationFramesLeft = 2;
                    }
                    break;
                case (14, "1"):
                    _scene = 141;
                    break;
                case (141, "Space"):
                    _petSwitched = true;
                    _scene = 12;
                    break;
                case (15, "1, Space"):
                    _captureStartedAt = DateTimeOffset.UtcNow;
                    _scene = 18;
                    break;
                default:
                    Assert.Fail($"场景 {_scene} 收到未预期按键：{sequence}");
                    break;
            }
        }

        public void OnClick(int x, int y)
        {
            switch (_scene)
            {
                case 6:
                    _scene = 8;
                    break;
                case 8:
                    Teleports++;
                    _scene = 3;
                    break;
                case 9:
                    _scene = 10;
                    break;
                case 10 when medalConfirmation && BattlesStarted == 0:
                    _scene = 11;
                    break;
                case 10:
                    StartBattle();
                    break;
                case 11:
                    MedalStarts++;
                    StartBattle();
                    break;
                case 19: // 捕捉动画尚未结束，关闭点击暂不生效。
                    Assert.IsTrue(DateTimeOffset.UtcNow - _captureStartedAt >= TimeSpan.FromSeconds(3));
                    break;
                case 16:
                    _rewardFrame?.Dispose();
                    _rewardFrame = null;
                    if (!staticReward)
                        Assert.IsTrue(DateTimeOffset.UtcNow - _captureStartedAt >= TimeSpan.FromSeconds(3));
                    Assert.AreEqual(48, x);
                    Assert.AreEqual(49, y);
                    RewardsClosed++;
                    _scene = 17;
                    break;
                case 17 when x == 60:
                    Retries++;
                    StartBattle();
                    break;
                case 17 when x == 41:
                    Exits++;
                    _scene = 0;
                    break;
                default:
                    Assert.Fail($"场景 {_scene} 收到未预期点击：({x}, {y})");
                    break;
            }
        }

        private void StartBattle()
        {
            BattlesStarted++;
            _skillsUsed = 0;
            _scene = 12;
        }

        public void Release(CaptureTargetWindow targetWindow, CaptureMethod method) { }
    }

    internal sealed class Images : IImageMatchingService
    {
        public Action? BeforeWorldMatch;
        public int FramesRead;
        public bool IntermittentSkills;
        public int SkillFrames;
        public bool HideMapHeader;
        public bool RewardHeaderVisible = true;
        public Func<string, bool>? MarkMatches;
        public int MapButtonX = 55;
        public ImageMatchAlgorithm DefaultAlgorithm => ImageMatchAlgorithm.OpenCvSqDiffNormalized;
        public string TemplateDirectory => "";
        public Task<ImageMatchResult> MatchAsync(CapturedFrame frame, RecognitionRegion region, string templatePath,
            ImageMatchOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (frame.Pixels[0] is 0 or 3 && templatePath.EndsWith("/magic-point.png", StringComparison.Ordinal))
                BeforeWorldMatch?.Invoke();
            if (templatePath.EndsWith("/flower-tab.png", StringComparison.Ordinal))
            {
                FramesRead++;
                if (frame.Pixels[0] == 12) SkillFrames++;
            }
            if (IntermittentSkills && frame.Pixels[0] == 12 && SkillFrames % 2 == 0)
                return Task.FromResult(ImageMatchResult.NoMatch(0, templatePath));
            if (HideMapHeader && templatePath.EndsWith("/map-header.png", StringComparison.Ordinal))
                return Task.FromResult(ImageMatchResult.NoMatch(0, templatePath));
            if (frame.Pixels[0] is 6 or 7 && templatePath.EndsWith("/list-teleport.png", StringComparison.Ordinal))
                return Task.FromResult(new ImageMatchResult(true, 1, 80, frame.Pixels[0] == 6 ? 20 : 29, 10, 4, templatePath));
            if (frame.Pixels[0] is 4 or 5 or 6 or 7 && templatePath.EndsWith("/flower-tab.png", StringComparison.Ordinal))
                return Task.FromResult(new ImageMatchResult(true, 1, 24, 3, 6, 2, templatePath));
            if (frame.Pixels[0] == 3 && templatePath.EndsWith("/interaction-f.png", StringComparison.Ordinal))
                return Task.FromResult(new ImageMatchResult(true, 1, 51, 42, 2, 2, templatePath));
            var scenarioMatch = (frame.Pixels[0], Path.GetFileNameWithoutExtension(templatePath)) switch
            {
                (8, "map-header" or "map-teleport") => true,
                (9, "confirmation-header" or "confirmation-challenge" or "confirmation-cancel") => true,
                (10, "preparation" or "start") => true,
                (11, "medal-confirmation" or "start") => true,
                (12, "battle-button-skill") => true,
                (13, "battle-chat") => true,
                (14 or 141, "battle-button-skill-inactive" or "battle-chat") => true,
                (15, "capture-exclusive" or "capture-button") => true,
                (0 or 15, "condensed-selected" or "condensed-insufficient") => MarkMatches?.Invoke(Path.GetFileNameWithoutExtension(templatePath)) == true,
                (16, "rewards") => RewardHeaderVisible,
                (17, "result-retry" or "result-exit") => true,
                _ => false
            };
            if (scenarioMatch)
                return Task.FromResult(new ImageMatchResult(true, 1,
                    templatePath.EndsWith("/result-exit.png", StringComparison.Ordinal) ? 36
                        : templatePath.EndsWith("/map-teleport.png", StringComparison.Ordinal) ? MapButtonX : 55,
                    48, 10, 4, templatePath));
            var matched = frame.Pixels[0] is 0 or 3 && templatePath.EndsWith("/magic-point.png", StringComparison.Ordinal)
                || frame.Pixels[0] == 1 && Path.GetFileNameWithoutExtension(templatePath) is "manual-header" or "manual-challenge";
            return Task.FromResult(matched ? new ImageMatchResult(true, 1, 10, 1, 2, 2, templatePath) : ImageMatchResult.NoMatch(0, templatePath));
        }
        public Task<ImageMatchCollectionResult> FindMatchesAsync(CapturedFrame frame, RecognitionRegion region,
            string templatePath, int maximumMatches, ImageMatchOptions? options = null,
            double maximumOverlapRatio = .5, CancellationToken cancellationToken = default)
            => Task.FromResult(frame.Pixels[0] switch
            {
                4 when templatePath.EndsWith("/list-shiny.png", StringComparison.Ordinal)
                    => new ImageMatchCollectionResult([new(true, 1, 28, 11, 2, 1, templatePath)], 1, templatePath),
                4 or 5 => new ImageMatchCollectionResult([new(true, 1, 80, frame.Pixels[0] == 4 ? 20 : 26, 10, 4, templatePath)], 1, templatePath),
                6 or 7 => new ImageMatchCollectionResult(Enumerable.Range(0, 2).Select(index => new ImageMatchResult(
                    true, 1, 80, (frame.Pixels[0] == 6 ? 20 : 29) + index * 13, 10, 4, templatePath)).ToArray(), 1, templatePath),
                _ => ImageMatchCollectionResult.NoMatch(0, templatePath)
            });
    }

    [TestMethod]
    [DataRow("W")]
    [DataRow("A")]
    [DataRow("S")]
    [DataRow("D")]
    public async Task FreshApproachFramesKeepOneContinuousKeyDown(string direction)
    {
        var keyboard = new Keyboard { SimulateHold = true };
        await using var walk = new ForwardWalk(keyboard, 1, KeyboardInputMethod.SendInput, CancellationToken.None);
        for (var i = 0; i < 4; i++)
        {
            await walk.AdvanceAsync(DateTimeOffset.UtcNow.AddMilliseconds(-1000), direction);
            await Task.Delay(850);
        }
        Assert.HasCount(1, keyboard.Keys);
        Assert.AreEqual(direction, keyboard.Keys[0].Key);
        Assert.IsFalse(keyboard.Released.Task.IsCompleted);
        await walk.StopAsync();
        Assert.IsTrue(keyboard.Released.Task.IsCompleted);
    }

    [TestMethod]
    public async Task ChangingWalkDirectionReleasesPreviousKeyBeforePressingNext()
    {
        var keyboard = new Keyboard { SimulateHold = true };
        await using var walk = new ForwardWalk(keyboard, 1, KeyboardInputMethod.SendInput, CancellationToken.None);
        await walk.AdvanceAsync(DateTimeOffset.UtcNow, "D");
        keyboard.DuringSequence = _ => Assert.IsTrue(keyboard.Released.Task.IsCompleted);
        await walk.AdvanceAsync(DateTimeOffset.UtcNow, "S");
        CollectionAssert.AreEqual(new[] { "D", "S" }, keyboard.Keys.Select(key => key.Key).ToArray());
        await walk.StopAsync();
    }

    [TestMethod]
    [DataRow("interaction")]
    [DataRow("stale")]
    [DataRow("focus")]
    [DataRow("cancel")]
    public async Task ContinuousApproachReleasesW(string reason)
    {
        using var cancel = new CancellationTokenSource();
        var keyboard = new Keyboard { SimulateHold = true };
        await using var walk = new ForwardWalk(keyboard, 1, KeyboardInputMethod.SendInput, cancel.Token);
        await walk.AdvanceAsync(DateTimeOffset.UtcNow.AddSeconds(-4));
        Assert.IsEmpty(keyboard.Keys);
        await walk.AdvanceAsync(DateTimeOffset.UtcNow);
        await walk.AdvanceAsync(DateTimeOffset.UtcNow);
        Assert.HasCount(1, keyboard.Keys);
        Assert.IsFalse(keyboard.Released.Task.IsCompleted);
        switch (reason)
        {
            case "interaction": await walk.StopAsync(); break;
            case "focus": keyboard.Foreground = false; break;
            case "cancel": cancel.Cancel(); break;
            // No further capture: W must go up independently of the recognition loop.
        }
        await keyboard.Released.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public async Task CustomFrameDeadlineReleasesKeyPromptlyWhenFramesStall()
    {
        var keyboard = new Keyboard { SimulateHold = true };
        await using var walk = new ForwardWalk(keyboard, 1, KeyboardInputMethod.SendInput, CancellationToken.None, frameDeadlineMs: 250);
        await walk.AdvanceAsync(DateTimeOffset.UtcNow, "D");
        Assert.HasCount(1, keyboard.Keys);
        await keyboard.Released.Task.WaitAsync(TimeSpan.FromSeconds(1.5));
    }

    internal sealed class Keyboard : IKeyboardInputService
    {
        public bool SimulateHold;
        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action? DuringKey;
        public Action<string>? DuringSequence;
        public List<(string Key, KeyboardInputOptions Options)> Keys { get; } = [];
        public volatile bool Foreground = true;
        public bool IsWindowAvailable(nint hwnd) => true;
        public bool IsWindowForeground(nint hwnd) => Foreground;
        public bool RequiresForeground(KeyboardInputMethod method) => method != KeyboardInputMethod.PostMessage;
        public void EnsureReady(KeyboardInputMethod method) { }
        public bool TryParseSequence(string sequence, out IReadOnlyList<KeyStroke> keyStrokes, out string error)
        {
            keyStrokes = sequence.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(key => new KeyStroke([], new KeyDefinition(key, 0))).ToArray();
            error = "";
            return keyStrokes.Count > 0;
        }
        public async Task SendSequenceAsync(nint hwnd, string sequence, KeyboardInputOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Keys.Add((sequence, options!));
            DuringKey?.Invoke();
            DuringSequence?.Invoke(sequence);
            try { await Task.Delay(SimulateHold ? options!.HoldDurationMs : 10, cancellationToken); }
            finally { Released.TrySetResult(); }
        }
        public Task SendSequenceAsync(nint hwnd, IReadOnlyList<KeyStroke> keyStrokes, KeyboardInputOptions? options = null,
            CancellationToken cancellationToken = default)
            => SendSequenceAsync(hwnd, string.Join(", ", keyStrokes.Select(key => key.DisplayText)), options, cancellationToken);
    }

    private sealed class Mouse : IMouseInputService
    {
        public Task PressAtCurrentPositionAsync(nint hwnd, int holdMs, KeyboardInputMethod method, CancellationToken token, int lookDownDistance = 0) => throw new NotSupportedException();
        public Task MoveVerticallyAsync(nint hwnd, int distance, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task DragAsync(nint hwnd, int x, int y, int endX, int endY, KeyboardInputMethod method,
            CancellationToken cancellationToken) => throw new NotSupportedException();
        public int Clicks;
        public List<int> ScrollDeltas { get; } = [];
        public Action? DuringScroll;
        public Action<int, int>? DuringClick;
        public Task ClickAsync(nint hwnd, int x, int y, KeyboardInputMethod method = KeyboardInputMethod.SendInput,
            CancellationToken cancellationToken = default) { Clicks++; DuringClick?.Invoke(x, y); return Task.CompletedTask; }
        public Task ScrollAsync(nint hwnd, int x, int y, int delta, KeyboardInputMethod method = KeyboardInputMethod.SendInput,
            CancellationToken cancellationToken = default)
        {
            ScrollDeltas.Add(delta);
            DuringScroll?.Invoke();
            return Task.CompletedTask;
        }
        public Task ScrollAtCurrentPositionAsync(nint hwnd, int delta, KeyboardInputMethod method = KeyboardInputMethod.SendInput,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Overlay : IRecognitionOverlayService
    {
        public List<RecognitionRegionConfig> Shown { get; } = [];
        public List<(string Id, string Text)> Results { get; } = [];
        public int Hides;
        public Action<RecognitionRegionConfig>? DuringShow;
        public void Show(RuntimeTaskState state, RecognitionRegionConfig? regionConfig = null)
        {
            Shown.Add(regionConfig!);
            DuringShow?.Invoke(regionConfig!);
        }
        public void ShowOcrResult(string regionId, string text) => Results.Add((regionId, text));
        public void ShowImageMatchResult(string regionId, double score) => throw new NotSupportedException();
        public void Hide() => Hides++;
    }

    private sealed class InteractionOcr : ITextRecognitionService
    {
        public int Calls;
        public string Text = "你好";
        public Action? DuringRead;
        public Func<CapturedFrame, string>? ReadText;
        public IReadOnlyList<TextRecognitionMethodOption> GetMethods() => [];
        public TextRecognitionMethodOption? GetDefaultMethod() => null;
        public Task<TextRecognitionResult> RecognizeAsync(byte[] imageBytes, TextRecognitionMethod method,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TextRecognitionResult> RecognizeAsync(CapturedFrame frame, RecognitionRegion region,
            TextRecognitionMethod method, CancellationToken cancellationToken = default)
        {
            Calls++;
            DuringRead?.Invoke();
            return Task.FromResult(new TextRecognitionResult(method, "ONNX", null, [ReadText?.Invoke(frame) ?? Text], 1));
        }
    }

}
