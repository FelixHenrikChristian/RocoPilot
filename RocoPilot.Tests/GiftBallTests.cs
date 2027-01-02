using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.IndependentTasks;
using RocoPilot.Services.TextRecognition.Backends;
using RocoPilot.ViewModels;

namespace RocoPilot.Tests;

[TestClass]
public sealed class GiftBallTests
{
    [TestMethod]
    public void SettingsKeepTheChosenSlotQuantityAndUnlimitedRounds()
    {
        var settings = new IndependentTaskSettings { GiftBallSlot = 9, GiftBallQuantity = 37, GiftBallRounds = 0 };
        var actual = settings.Normalize().Clone();
        Assert.AreEqual(9, actual.GiftBallSlot);
        Assert.AreEqual(37, actual.GiftBallQuantity);
        Assert.AreEqual(0, actual.GiftBallRounds);
    }

    [TestMethod]
    public void AValueRoundedPastTheIntegerLimitDoesNotBecomeUnlimited()
    {
        var rounds = TasksViewModel.ToRunCount(2147483648d, 1);
        Assert.AreEqual(int.MaxValue, new IndependentTaskSettings { GiftBallRounds = rounds }.Normalize().GiftBallRounds);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    [DataRow("ready", 1920)]
    [DataRow("plaza", 1344)]
    [DataRow("house", 1152)]
    public async Task ReadyActionAndItsShortcutSurviveDifferentBackgrounds(string name, int width)
    {
        using var frame = Load(name, width);
        using var ocr = new OnnxOcrSingleLineTextRecognitionBackend();
        var screen = new GiftBallScreen(frame, Window(width), new ImageMatchingService(), ocr);
        Assert.IsNotNull(await screen.MenuAsync(CancellationToken.None));
        var action = await screen.ActionAsync(false, CancellationToken.None);
        Assert.IsNotNull(action);
        Assert.AreEqual("F1", await screen.ShortcutAsync(action, CancellationToken.None));
        Assert.IsNull(await screen.ActionAsync(true, CancellationToken.None));
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    [DataRow(1344)]
    [DataRow(1920)]
    public async Task OfferScreenVerifiesTheActiveSlotAndQuantity(int width)
    {
        using var frame = Load("bag", width);
        using var ocr = new OnnxOcrSingleLineTextRecognitionBackend();
        var screen = new GiftBallScreen(frame, Window(width), new ImageMatchingService(), ocr);
        Assert.IsNotNull(await screen.OfferAsync(CancellationToken.None));
        Assert.AreEqual((true, false), (screen.Slot(1).Exists, screen.Slot(1).Selected));
        Assert.IsTrue(screen.Slot(2).Selected);
        Assert.IsFalse(screen.Slot(12).Exists);
        Assert.AreEqual(1, await screen.QuantityAsync(false, CancellationToken.None));
        Assert.AreEqual("网兜球", await screen.BallNameAsync(CancellationToken.None));
        Assert.IsNotNull(await screen.AdjustQuantityAsync(1, 2, CancellationToken.None));
        Assert.IsNotNull(await screen.AdjustQuantityAsync(1, 50, CancellationToken.None));
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    [DataRow(1920)]
    [DataRow(1344)]
    public async Task VisibleConfirmationAndActiveActionAreDistinctFromTheBag(int width)
    {
        using var confirmation = Load("confirm", width);
        using var active = Load("active", width);
        using var ocr = new OnnxOcrSingleLineTextRecognitionBackend();
        var images = new ImageMatchingService();
        var dialog = new GiftBallScreen(confirmation, Window(width), images, ocr);
        var action = new GiftBallScreen(active, Window(width), images, ocr);
        Assert.IsTrue(await dialog.IsConfirmationAsync(CancellationToken.None));
        Assert.IsNotNull(await dialog.ConfirmButtonAsync(CancellationToken.None));
        Assert.AreEqual(50, await dialog.QuantityAsync(true, CancellationToken.None));
        Assert.IsNull(await dialog.OfferAsync(CancellationToken.None));
        Assert.IsNotNull(await action.MenuAsync(CancellationToken.None));
        Assert.IsNotNull(await action.ActionAsync(true, CancellationToken.None));
        Assert.IsNull(await action.ActionAsync(false, CancellationToken.None));
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    public async Task RoundIsCountedOnlyAfterTheOrangeActionReturnsToNormal()
    {
        var input = new AutoSkipTests.InputRecorder();
        var framesAfterConfirmation = 0;
        var replay = new Replay(() =>
        {
            switch (input.Actions.Count % 4)
            {
                case 1:
                    framesAfterConfirmation = 0;
                    return Load("bag", 1344);
                case 2:
                    Assert.AreEqual(1231, input.X, 5);
                    Assert.AreEqual(665, input.Y, 5);
                    return Load("bag", 1344, image => ShowAmount(image, 50));
                case 3:
                    Assert.AreEqual(1074, input.X, 9);
                    Assert.AreEqual(711, input.Y, 5);
                    return Load("confirm", 1344);
                default:
                    if (input.Actions.Count == 0) return Load("ready", 1344);
                    Assert.AreEqual(778, input.X, 6);
                    Assert.AreEqual(623, input.Y, 5);
                    // 弹窗消失后先回到灰色图标。只有实际出现过橙色才能算一轮。
                    return Load(++framesAfterConfirmation is >= 4 and <= 8 ? "active" : "ready", 1344);
            }
        });

        using var ocr = new OnnxOcrSingleLineTextRecognitionBackend();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var runner = new GiftBallRunner(replay, new ImageMatchingService(), input, input, ocr, NullLogger<GiftBallRunner>.Instance);
        var settings = new IndependentTaskSettings { GiftBallSlot = 2, GiftBallQuantity = 50, GiftBallRounds = 2 };
        var result = await runner.RunAsync(new(Window(1344), new(), new(), DateTimeOffset.UtcNow), settings, _ => { }, timeout.Token);

        StringAssert.Contains(result, "已赠送 2 轮");
        CollectionAssert.AreEqual(new[] { "F1", "click", "click", "click", "F1", "click", "click", "click" }, input.Actions);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    public async Task QuantityAdjustmentCorrectsMissedClicksInTheNextBatch()
    {
        var input = new AutoSkipTests.InputRecorder();
        var replay = new Replay(() =>
        {
            switch (input.Actions.Count)
            {
                case 0:
                    return Load("bag", 1344);
                case 10:
                case 12:
                    Assert.AreEqual(1187, input.X, 5);
                    Assert.AreEqual(665, input.Y, 5);
                    // 第一批发送了十次加号，游戏只处理九次，数量从 1 变成 10。
                    return Load("bag", 1344, image => ShowAmount(image, input.Actions.Count));
                case 13:
                    return Load("confirm", 1344);
                default:
                    throw new AssertFailedException($"在第 {input.Actions.Count} 次点击后过早取帧。");
            }
        });

        using var ocr = new OnnxOcrSingleLineTextRecognitionBackend();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var runner = new GiftBallRunner(replay, new ImageMatchingService(), input, input, ocr, NullLogger<GiftBallRunner>.Instance);
        var state = new RuntimeTaskState(Window(1344), new(), new(), DateTimeOffset.UtcNow);
        var settings = new IndependentTaskSettings { GiftBallSlot = 2, GiftBallQuantity = 12 };
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => runner.RunAsync(state, settings, _ => { }, timeout.Token));
        StringAssert.Contains(error.Message, "确认弹窗显示 50 个，设置为 12 个");
        Assert.HasCount(13, input.Actions);
        Assert.AreEqual(1074, input.X, 9);
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    public async Task MismatchedQuantityLeavesTheConfirmationForThePlayer()
    {
        var input = new AutoSkipTests.InputRecorder();
        var replay = new Replay(() => Load(input.Actions.Count == 0 ? "bag" : "confirm", 1344));
        using var ocr = new OnnxOcrSingleLineTextRecognitionBackend();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var runner = new GiftBallRunner(replay, new ImageMatchingService(), input, input, ocr, NullLogger<GiftBallRunner>.Instance);
        var state = new RuntimeTaskState(Window(1344), new(), new(), DateTimeOffset.UtcNow);
        var settings = new IndependentTaskSettings { GiftBallSlot = 2, GiftBallQuantity = 1 };
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => runner.RunAsync(state, settings, _ => { }, timeout.Token));
        StringAssert.Contains(error.Message, "确认弹窗显示 50 个");
        CollectionAssert.AreEqual(new[] { "click" }, input.Actions);
        Assert.AreEqual(1074, input.X, 9);
    }

    private static CaptureTargetWindow Window(int width) => new()
    {
        Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30
    };

    private static void ShowAmount(Mat image, int amount)
    {
        Cv2.Rectangle(image, new Rect(1098, 626, 35, 22), new Scalar(37, 40, 41), -1);
        Cv2.PutText(image, amount.ToString(System.Globalization.CultureInfo.InvariantCulture), new Point(1098, 643),
            HersheyFonts.HersheySimplex, .55, new Scalar(141, 143, 143), 1, LineTypes.AntiAlias);
    }

    private static CapturedFrame Load(string name, int width, Action<Mat>? transform = null, [CallerFilePath] string file = "") =>
        FlowerSeedScreenRecognizerTests.LoadFixture(
            Path.Combine(Path.GetDirectoryName(file)!, "LocalScreenshots", "2027-01-02", "gift-ball", name + ".png"),
            width, width * 9 / 16, 12, 30, transform);

    private sealed class Replay(Func<CapturedFrame> next) : IScreenCaptureService
    {
        public CapturedFrame Capture(CaptureTargetWindow targetWindow, CaptureMethod method) => next();
        public void Release(CaptureTargetWindow targetWindow, CaptureMethod method) { }
    }
}
