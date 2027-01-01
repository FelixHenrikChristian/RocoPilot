using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;
using RocoPilot.Contracts.Services;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Input;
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
    [DataRow("narration", "current")]
    [DataRow("chapel", "current")]
    [DataRow("choice", "1")]
    [DataRow("review", "1")]
    [DataRow("review-full", "1")]
    public async Task DialogueUsesTheExpectedInput(string name, string action)
    {
        using var frame = Load(name);
        _controller.Enabled = true;
        await Process(frame);
        await Process(frame);
        CollectionAssert.AreEqual(action == "1" ? new[] { "1" } : new[] { "current", "current" }, _input.Actions);
    }

    [TestMethod]
    [DataRow("alchemy")]
    [DataRow("time")]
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
        var path = Path.Combine(new ImageMatchingService().TemplateDirectory, "2048x1152", "auto-skip", name + ".png");
        using var source = Cv2.ImRead(path);
        using var icon = new Mat();
        Cv2.CvtColor(source, icon, ColorConversionCodes.BGR2BGRA);
        using var frame = new CapturedFrame(2048, 1152, new byte[2048 * 1152 * 4]);
        var height = icon.Height;
        var rowBytes = icon.Width * 4;
        for (var y = 0; y < height; y++)
        {
            Marshal.Copy(icon.Ptr(y), frame.Pixels, ((y + 30) * frame.Width + x) * 4, rowBytes);
        }
        _controller.Enabled = true;
        await Process(frame);
        CollectionAssert.AreEqual(new[] { "current" }, _input.Actions);
    }

    private Task Process(CapturedFrame frame) => _controller.ProcessAsync(_window, frame, _settings, CancellationToken.None);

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

    private sealed class InputRecorder : IKeyboardInputService, IMouseInputService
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
