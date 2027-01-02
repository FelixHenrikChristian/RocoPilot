using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;
using RocoPilot.Contracts.Services;
using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Input;
using RocoPilot.Models.Recognition;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.RuntimeTasks;

namespace RocoPilot.Tests;

[TestClass]
public sealed class AutoSkipTests
{
    private readonly InputRecorder _input = new();
    private readonly AutoSkipController _controller;
    private readonly CaptureTargetWindow _window = new();
    private readonly AutoBattleSettings _settings = AutoBattleSettings.CreateDefault();

    public AutoSkipTests()
    {
        _controller = new(new ImageMatchingService(), _input, _input, NullLogger.Instance);
    }

    [TestMethod]
    public async Task DisabledBackgroundAndEmptyFramesDoNotSendInput()
    {
        using var frame = new CapturedFrame(640, 360, new byte[640 * 360 * 4]);
        await Process(frame);
        _controller.Enabled = true;
        await Process(frame);
        await Process(frame);
        Assert.IsEmpty(_input.Actions);
    }

    [TestMethod]
    public async Task QuestPageDoesNotTriggerDialogueClicks()
    {
        using var frame = Load("quest");
        _controller.Enabled = true;
        await Process(frame);
        await Process(frame);
        Assert.IsEmpty(_input.Actions);
    }

    [TestMethod]
    public async Task RewardClicksOutsideThePanelOncePerAppearance()
    {
        using var reward = Load("reward", 12, 30);
        using var quest = Load("quest");
        _window.ClientWidth = 1344;
        _window.ClientHeight = 756;
        _window.ClientOffsetX = 12;
        _window.ClientOffsetY = 30;
        _controller.Enabled = true;
        await Process(reward);
        await Process(reward);
        CollectionAssert.AreEqual(new[] { "click" }, _input.Actions);
        Assert.IsTrue(_input.X > 0 && _input.X < 301);
        Assert.IsTrue(_input.Y > 243 && _input.Y < 515);
        _window.ClientWidth = 1728;
        _window.ClientHeight = 972;
        _window.ClientOffsetX = 0;
        _window.ClientOffsetY = 0;
        await Process(quest);
        _window.ClientWidth = 1344;
        _window.ClientHeight = 756;
        _window.ClientOffsetX = 12;
        _window.ClientOffsetY = 30;
        await Process(reward);
        CollectionAssert.AreEqual(new[] { "click", "click" }, _input.Actions);
    }

    [TestMethod]
    [DataRow("skip")]
    [DataRow("bright")]
    [DataRow("blue")]
    [DataRow("attic")]
    public async Task SkipRequiresNewConfirmationAndUsesClientCoordinates(string name)
    {
        using var skip = Load(name);
        using var confirm = Load("confirm", 12, 30);
        await Process(skip);
        _controller.Enabled = true;
        _input.Foreground = false;
        await Process(skip);
        _input.Foreground = true;
        await Process(confirm);
        Assert.IsEmpty(_input.Actions);
        await Process(skip);
        await Process(skip);
        CollectionAssert.AreEqual(new[] { "Esc" }, _input.Actions);
        _window.ClientWidth = 1920;
        _window.ClientHeight = 1080;
        _window.ClientOffsetX = 12;
        _window.ClientOffsetY = 30;
        await Process(confirm);
        await Process(confirm);
        CollectionAssert.AreEqual(new[] { "Esc", "click" }, _input.Actions);
        Assert.AreEqual(1114, _input.X, 4);
        Assert.AreEqual(889, _input.Y, 4);
    }

    [TestMethod]
    public async Task SkippedEscapeRetriesOnceThenAdvancesDialogue()
    {
        using var frame = Load("attic");
        _controller.Enabled = true;
        await Process(frame);
        await Process(frame);
        CollectionAssert.AreEqual(new[] { "Esc" }, _input.Actions);
        await Task.Delay(3050);
        using var retry = new CapturedFrame(frame.Width, frame.Height, frame.Pixels);
        await Process(retry);
        await Process(retry);
        CollectionAssert.AreEqual(new[] { "Esc", "Esc" }, _input.Actions);
        await Task.Delay(3050);
        using var fallback = new CapturedFrame(frame.Width, frame.Height, frame.Pixels);
        await Process(fallback);
        await Process(fallback);
        CollectionAssert.AreEqual(new[] { "Esc", "Esc", "current", "current" }, _input.Actions);
    }

    [TestMethod]
    public async Task TurningOffWhileWaitingCancelsConfirmation()
    {
        using var skip = Load("skip");
        using var confirm = Load("confirm");
        _controller.Enabled = true;
        await Process(skip);
        _controller.Enabled = false;
        await Process(confirm);
        CollectionAssert.AreEqual(new[] { "Esc" }, _input.Actions);
    }

    [TestMethod]
    public async Task StableBlackNarrationClicksOnceAtCurrentPosition()
    {
        using var black = Load("black");
        _controller.Enabled = true;
        await Process(black);
        Assert.IsEmpty(_input.Actions);
        await Process(black);
        await Process(black);
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
    }

    [TestMethod]
    public async Task PersistentBlackNarrationRetriesAtCurrentPositionAfterDelay()
    {
        using var frame = Load("crystal");
        _controller.Enabled = true;
        await Process(frame);
        await Process(frame);
        await Process(frame);
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
        await Task.Delay(1550);
        using var retry = new CapturedFrame(frame.Width, frame.Height, frame.Pixels);
        await Process(retry);
        await Process(retry);
        CollectionAssert.AreEqual(new[] { "current", "current" }, _input.Actions);
        using var blank = new CapturedFrame(frame.Width, frame.Height, new byte[frame.PixelByteLength]);
        await Process(blank);
        Assert.HasCount(2, _input.Actions);
    }

    [TestMethod]
    public async Task ConsecutiveBlackNarrationsClickOncePerPageWithoutAnInterveningScene()
    {
        using var first = Load("black");
        using var next = Load("black-next");
        _controller.Enabled = true;
        await Process(first);
        await Process(first);
        await Process(next);
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
        await Process(next);
        await Process(next);
        CollectionAssert.AreEqual(new[] { "current", "current" }, _input.Actions);
    }

    [TestMethod]
    [DataRow("dialogue", "current")]
    [DataRow("short-dialogue", "current")]
    [DataRow("star-dialogue", "current")]
    [DataRow("narration", "current")]
    [DataRow("chapel", "current")]
    [DataRow("choice", "1")]
    public async Task DialogueUsesTheExpectedInput(string name, string action)
    {
        using var frame = Load(name);
        _controller.Enabled = true;
        await Process(frame);
        await Process(frame);
        CollectionAssert.AreEqual(action == "1" ? new[] { "1" } : new[] { "current", "current" }, _input.Actions);
    }

    [TestMethod]
    public async Task StarDialogueRequiresThePanelAndStopsWhenTheStarDisappears()
    {
        using var frame = FrameWithTemplates(("dialogue-star", 1563, 1022));
        _controller.Enabled = true;
        await Process(frame);
        Assert.IsEmpty(_input.Actions);

        FillCreamPanel(frame, 540, 1015, 940, 60);
        await Process(frame);
        await Process(frame);
        CollectionAssert.AreEqual(new[] { "current", "current" }, _input.Actions);

        FillCreamPanel(frame, 1510, 990, 155, 112);
        await Process(frame);
        CollectionAssert.AreEqual(new[] { "current", "current" }, _input.Actions);

        static void FillCreamPanel(CapturedFrame frame, int x, int y, int width, int height)
        {
            const uint cream = 0xFFF4EEE1;
            var pixels = MemoryMarshal.Cast<byte, uint>(frame.Pixels.AsSpan());
            for (var row = y; row < y + height; row++)
                pixels.Slice(row * frame.Width + x, width).Fill(cream);
        }
    }

    [TestMethod]
    [DataRow("alchemy")]
    [DataRow("time")]
    [DataRow("review")]
    [DataRow("review-full")]
    public async Task InteractionMenusWaitForManualSelection(string name)
    {
        using var menu = Load(name);
        using var choice = Load("choice");
        _controller.Enabled = true;
        await Process(menu);
        await Process(menu);
        Assert.IsEmpty(_input.Actions);
        await Process(choice);
        CollectionAssert.AreEqual(new[] { "1" }, _input.Actions);
    }

    [TestMethod]
    public async Task LuluChoiceWaitsForThePlayerEvenWithAChatBubble()
    {
        _controller.Enabled = true;
        using var menu = FrameWithTemplates(("lulu-name", 561, 876), ("choice-1", 1420, 730), ("choice-bubble", 1475, 736));
        using var choice = FrameWithTemplates(("choice-1", 1420, 730), ("choice-bubble", 1475, 736));
        await Process(menu);
        await Process(menu);
        Assert.IsEmpty(_input.Actions);

        await Process(choice);
        CollectionAssert.AreEqual(new[] { "1" }, _input.Actions);
    }

    [TestMethod]
    public async Task NarrationContinuesBeyondTwoClicksAndStopsWhenPromptDisappears()
    {
        using var frame = Load("chapel");
        using var world = Load("world");
        _controller.Enabled = true;
        await Process(frame);
        await Process(frame);
        await Process(frame);
        await Process(world);
        CollectionAssert.AreEqual(new[] { "current", "current", "current" }, _input.Actions);
    }

    [TestMethod]
    [DataRow("play", 105)]
    [DataRow("pause", 105)]
    [DataRow("play", 1760)]
    [DataRow("pause", 1760)]
    public async Task PlaybackControlsWorkInEitherCorner(string name, int x)
    {
        using var frame = FrameWithTemplates((name, x, 30));
        _controller.Enabled = true;
        await Process(frame);
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
    }

    [TestMethod]
    public async Task CachedFrameCannotRepeatDialogueClicks()
    {
        _controller.Enabled = true;
        using var frame = FrameWithTemplates(("play", 105, 30));
        for (var scan = 0; scan < 3; scan++)
        {
            using var cached = frame.AddReference();
            await _controller.ProcessAsync(_window, cached, _settings, CancellationToken.None);
        }
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
        await Process(frame);
        CollectionAssert.AreEqual(new[] { "current", "current" }, _input.Actions);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    [DataRow(2048)]
    [DataRow(1536)]
    [DataRow(1280)]
    [DataRow(1024)]
    public async Task AlchemyDialogueCanAdvanceButOptionsWaitForThePlayer(int width)
    {
        static string Folder([CallerFilePath] string file = "") =>
            Path.Combine(Path.GetDirectoryName(file)!, "LocalScreenshots", "2026-11-18", "stamina-crafting");

        _controller.Enabled = true;
        _window.ClientWidth = width;
        _window.ClientHeight = width * 9 / 16;
        _window.ClientOffsetX = 12;
        _window.ClientOffsetY = 30;
        using var dialogue = FlowerSeedScreenRecognizerTests.LoadFixture(
            Path.Combine(Folder(), "dialogue-before-choices.png"), width, _window.ClientHeight, 12, 30);
        using var options = FlowerSeedScreenRecognizerTests.LoadFixture(
            Path.Combine(Folder(), "choices.png"), width, _window.ClientHeight, 12, 30);
        await Process(dialogue);
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
        await Process(options);
        await Process(options);
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
    }

    [TestMethod]
    public async Task BubbleOnSecondRowDoesNotAuthorizeTheFirstOption()
    {
        _controller.Enabled = true;
        using var menu = FrameWithTemplates(("pause", 1760, 30), ("choice-1", 1420, 730),
            ("choice-number-2", 1429, 812), ("choice-bubble", 1475, 813));
        await Process(menu);
        Assert.IsEmpty(_input.Actions);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    [DataRow(2048)]
    [DataRow(1152)]
    [DataRow(1024)]
    public async Task RecordedChoicesOnlySelectTheFirstDialogueBubble(int width)
    {
        _controller.Enabled = true;
        using var menu = LoadLocal("2026-12-31/crop-sale/sam-dialogue-stalled.jpg", width);
        using var covered = LoadLocal("2027-01-02/auto-skip/choice-behind-confirm.png", width);
        using var options = LoadLocal("2027-01-02/auto-skip/choices-long.png", width);
        await Process(menu);
        await Process(covered);
        Assert.IsEmpty(_input.Actions);
        await Process(options);
        await Process(options);
        CollectionAssert.AreEqual(new[] { "1" }, _input.Actions);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    [DataRow("choice-single")]
    [DataRow("choice-single-bright")]
    public async Task SingleChoiceWorksWithCountdownAndCursorTrail(string name)
    {
        _controller.Enabled = true;
        using var choice = LoadLocal($"2027-01-02/auto-skip/{name}.png");
        await Process(choice);
        await Process(choice);
        CollectionAssert.AreEqual(new[] { "1" }, _input.Actions);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    public async Task ScaledCinematicSkipsAndConfirmsOnlyOnce()
    {
        _controller.Enabled = true;
        using var skip = LoadLocal("2027-01-02/auto-skip/cinematic-before-confirm.png", 1152);
        using var confirm = LoadLocal("2027-01-02/auto-skip/cinematic-confirm.png", 1152);
        await Process(skip);
        await Process(confirm);
        await Process(confirm);
        CollectionAssert.AreEqual(new[] { "Esc", "click" }, _input.Actions);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    [DataRow(2048)]
    [DataRow(854)]
    public async Task SimilarLengthBlackNarrationsAdvanceOnEachNewPage(int width)
    {
        _controller.Enabled = true;
        foreach (var page in new[] { "two", "three" })
        {
            using var start = LoadLocal($"2027-01-02/auto-skip/black-page-{page}.png", width);
            using var stable = LoadLocal($"2027-01-02/auto-skip/black-page-{page}-stable.png", width);
            await Process(start);
            await Process(stable);
        }
        CollectionAssert.AreEqual(new[] { "current", "current" }, _input.Actions);
    }

    private static CapturedFrame LoadLocal(string path, int width = 0, [CallerFilePath] string file = "") =>
        FlowerSeedScreenRecognizerTests.LoadFixture(
            Path.Combine(Path.GetDirectoryName(file)!, "LocalScreenshots", path), width, width * 9 / 16);

    [TestMethod]
    public async Task RewardClearsThePreviousChoice()
    {
        _controller.Enabled = true;
        using var first = FrameWithTemplates(("choice-1", 1420, 730), ("choice-bubble", 1475, 736));
        using var reward = FrameWithTemplates(("reward", 890, 390));
        using var next = FrameWithTemplates(("choice-1", 1420, 600), ("choice-bubble", 1475, 606));
        await Process(first);
        await Process(first);
        await Process(reward);
        await Process(reward);
        await Process(next);
        CollectionAssert.AreEqual(new[] { "1", "click", "1" }, _input.Actions);
    }

    [TestMethod]
    public async Task RewardCancelsPendingSkipConfirmation()
    {
        _controller.Enabled = true;
        using var skip = FrameWithTemplates(("skip-icon", 105, 30), ("esc-text", 105, 80));
        using var reward = FrameWithTemplates(("reward", 890, 390));
        using var confirm = FrameWithTemplates(("title", 900, 390), ("confirm", 1100, 900));
        await Process(skip);
        await Process(reward);
        await Process(confirm);
        CollectionAssert.AreEqual(new[] { "Esc", "click" }, _input.Actions);
        Assert.AreEqual(260, _input.X);
        await Process(skip);
        await Process(confirm);
        CollectionAssert.AreEqual(new[] { "Esc", "click", "Esc", "click" }, _input.Actions);
        Assert.AreEqual(1148, _input.X);
    }

    [TestMethod]
    [DataRow("play")]
    [DataRow("pause")]
    [DataRow("tab")]
    [DataRow("tab-light")]
    [DataRow("skip")]
    [DataRow("skip-icon")]
    [DataRow("esc")]
    [DataRow("choice-bubble")]
    [DataRow("choice-1")]
    public async Task MaskedTemplatesIgnoreChangingScenery(string name)
    {
        var matching = new ImageMatchingService();
        var path = Path.Combine(matching.TemplateDirectory, "2048x1152", "auto-skip", name + ".png");
        using var source = Cv2.ImRead(path, ImreadModes.Unchanged);
        Assert.AreEqual(4, source.Channels());
        using var alpha = source.ExtractChannel(3);
        Assert.IsTrue(Cv2.CountNonZero(alpha) < source.Width * source.Height);
        var options = new ImageMatchOptions
        {
            Algorithm = name == "esc"
                ? ImageMatchAlgorithm.OpenCvSqDiffNormalized : ImageMatchAlgorithm.OpenCvCCoeffNormalized,
            MinimumScore = name switch { "esc" or "choice-1" => .90, "choice-bubble" => .86, _ => .82 },
            AlphaThreshold = AutoSkipController.TemplateAlphaThreshold,
            ScaleTolerance = 0
        };
        foreach (var scale in new[] { 1.0, .75, .5 })
        {
            options.TemplateScaleX = options.TemplateScaleY = scale;
            var width = (int)Math.Round(source.Width * scale);
            var height = (int)Math.Round(source.Height * scale);
            var area = new RecognitionRegion { Width = width, Height = height };
            foreach (var color in new[] { new Scalar(5, 10, 15, 255), new Scalar(245, 235, 210, 255) })
            {
                using var canvas = new Mat(source.Size(), source.Type(), color);
                source.CopyTo(canvas, alpha);
                using var scaled = new Mat();
                Cv2.Resize(canvas, scaled, new Size(width, height), interpolation: InterpolationFlags.Area);
                using var frame = CapturedFrame.RentBgra32(width, height);
                Marshal.Copy(scaled.Data, frame.Pixels, 0, frame.PixelByteLength);
                var result = await matching.MatchAsync(frame, area, path, options);
                Assert.IsTrue(result.IsMatch, $"{name} × {scale}，背景 {color}，得分 {result.Score:F3}");
            }
            using var blank = CapturedFrame.RentBgra32(width, height);
            Array.Fill(blank.Pixels, (byte)240);
            var background = await matching.MatchAsync(blank, area, path, options);
            Assert.IsFalse(background.IsMatch, $"{name} × {scale}，纯色误匹配 {background.Score:F3}");
        }
    }

    private static CapturedFrame FrameWithTemplates(params (string Name, int X, int Y)[] templates)
    {
        using var canvas = new Mat(1152, 2048, MatType.CV_8UC4, new Scalar(30, 35, 40, 255));
        var directory = Path.Combine(new ImageMatchingService().TemplateDirectory, "2048x1152", "auto-skip");
        foreach (var (name, x, y) in templates)
        {
            using var source = Cv2.ImRead(Path.Combine(directory, name + ".png"), ImreadModes.Unchanged);
            using var region = new Mat(canvas, new Rect(x, y, source.Width, source.Height));
            if (source.Channels() == 4)
            {
                using var alpha = source.ExtractChannel(3);
                source.CopyTo(region, alpha);
            }
            else Cv2.CvtColor(source, region, ColorConversionCodes.BGR2BGRA);
        }
        var frame = CapturedFrame.RentBgra32(canvas.Width, canvas.Height);
        Marshal.Copy(canvas.Data, frame.Pixels, 0, frame.PixelByteLength);
        return frame;
    }

    // 同一张素材可以模拟游戏连续输出的新帧。缓存帧测试直接传入 AddReference。
    private async Task Process(CapturedFrame frame)
    {
        using var next = new CapturedFrame(frame.Width, frame.Height, frame.Pixels);
        await _controller.ProcessAsync(_window, next, _settings, CancellationToken.None);
    }

    private static CapturedFrame Load(string name, int left = 0, int top = 0)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", $"auto-skip-{name}.png");
        if (!File.Exists(path)) Assert.Inconclusive("缺少本地截图素材，请按 SCREENSHOT_TESTING.md 放置素材。");
        using var image = Cv2.ImRead(path);
        using var bgra = new Mat();
        Cv2.CvtColor(image, bgra, ColorConversionCodes.BGR2BGRA);
        using var canvas = new Mat();
        Cv2.CopyMakeBorder(bgra, canvas, top, 0, left, 0, BorderTypes.Constant);
        var pixels = new byte[canvas.Width * canvas.Height * 4];
        Marshal.Copy(canvas.Data, pixels, 0, pixels.Length);
        return new CapturedFrame(canvas.Width, canvas.Height, pixels);
    }

    internal sealed class InputRecorder : IKeyboardInputService, IMouseInputService
    {
        public List<string> Actions { get; } = [];
        public bool Foreground { get; set; } = true;
        public int X { get; private set; }
        public int Y { get; private set; }

        public bool IsWindowForeground(nint hwnd) => Foreground;
        public Task SendSequenceAsync(nint hwnd, string sequence, KeyboardInputOptions? options, CancellationToken token)
        {
            Actions.Add(sequence);
            return Task.CompletedTask;
        }
        public Task ClickAsync(nint hwnd, int x, int y, KeyboardInputMethod method, CancellationToken token)
        {
            Actions.Add("click");
            X = x;
            Y = y;
            return Task.CompletedTask;
        }
        public Task<bool> TryClickAtCurrentPositionAsync(nint hwnd, KeyboardInputMethod method, CancellationToken token)
        {
            Actions.Add("current");
            return Task.FromResult(true);
        }

        public bool IsWindowAvailable(nint hwnd) => true;
        public bool RequiresForeground(KeyboardInputMethod method) => true;
        public void EnsureReady(KeyboardInputMethod method) { }
        public bool TryParseSequence(string sequence, out IReadOnlyList<KeyStroke> keys, out string error) => throw new NotSupportedException();
        public Task SendSequenceAsync(nint hwnd, IReadOnlyList<KeyStroke> keys, KeyboardInputOptions? options, CancellationToken token) => throw new NotSupportedException();
        public Task PressAtCurrentPositionAsync(nint hwnd, int holdMs, KeyboardInputMethod method, CancellationToken token, int lookDownDistance = 0) => throw new NotSupportedException();
        public Task MoveVerticallyAsync(nint hwnd, int distance, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task DragAsync(nint hwnd, int x, int y, int endX, int endY, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task ScrollAsync(nint hwnd, int x, int y, int delta, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task ScrollAtCurrentPositionAsync(nint hwnd, int delta, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
    }
}
