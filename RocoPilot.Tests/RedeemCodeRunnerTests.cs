using Microsoft.VisualStudio.TestTools.UnitTesting;

using OpenCvSharp;

using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Core.RedeemCodes;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Input;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.IndependentTasks;
using RocoPilot.Services.RedeemCodes;
using RocoPilot.Services.TextRecognition;
using RocoPilot.Services.TextRecognition.Backends;

namespace RocoPilot.Tests;

[TestClass]
[TestCategory("LocalScreenshots")]
public sealed class RedeemCodeRunnerTests
{
    private static readonly string ScreenshotDir = Path.Combine(
        SourceDirectory(), "LocalScreenshots", "2026-12-10", "redeem-code");

    private static readonly string DarkSettingsScreenshotPath = Path.Combine(
        SourceDirectory(), "LocalScreenshots", "2026-12-11", "redeem-code", "settings-dark-bg-stalled.jpg");

    private static readonly string LetterboxedCdKeyScreenshotPath = Path.Combine(
        SourceDirectory(), "LocalScreenshots", "2026-12-11", "redeem-code", "cdkey-letterboxed-stalled.jpg");

    [TestMethod]
    public async Task DetectsLetterboxedCdKeyPageLayout()
    {
        if (!File.Exists(LetterboxedCdKeyScreenshotPath))
        {
            Assert.Inconclusive($"缺少本地回放截图：{LetterboxedCdKeyScreenshotPath}");
        }

        using var frame = Replay.LoadScaledWithOffset(LetterboxedCdKeyScreenshotPath, 2048, 1152, 12, 30, null, cropTopPixels: 22);
        // 真实无损 WGC 截图中，黑边像素为精确 (0,0,0)，而非 JPEG 压缩残余值；模拟上下纯黑边。
        using (var mat = Mat.FromPixelData(frame.Height, frame.Width, MatType.CV_8UC4, frame.Pixels))
        {
            Cv2.Rectangle(mat, new Rect(12, 30 + 1152 - 90, 2048, 90), new Scalar(0, 0, 0, 255), -1);
            Cv2.Rectangle(mat, new Rect(12, 30 + 46, 2048, 82), new Scalar(0, 0, 0, 255), -1);
        }

        var window = new CaptureTargetWindow
        {
            Hwnd = Replay.CdKeyHwnd,
            Title = "CDKey兑换页",
            ClientWidth = 2048,
            ClientHeight = 1152,
            ClientOffsetX = 12,
            ClientOffsetY = 30
        };

        using var ocrBackend = new OnnxOcrSingleLineTextRecognitionBackend();
        var ocr = new TextRecognitionService([new OnnxOcrTextRecognitionBackend(ocrBackend)]);
        using var locator = new OnnxTextLocator(ocr);
        var layout = await RedeemCodeRunner.DetectCdKeyLayoutAsync(locator, new ImageMatchingService(), frame, window, CancellationToken.None);
        Assert.IsNotNull(layout, "应检测到带黑边的 CDKey 兑换页布局");
        Assert.IsNotNull(layout.InputBounds, "应直接定位到『请输入兑换码』输入框");
        Assert.AreEqual(1024, layout.ClaimClientX, 40, "领取按钮应位于窗口水平中心附近");
        Assert.IsTrue(layout.InputClientX is >= 560 and <= 1460, $"输入框点击 X ({layout.InputClientX}) 应落在输入栏内");
        Assert.IsTrue(layout.ClaimClientY > layout.InputClientY + 200, "领取按钮应位于输入框下方");
    }

    [TestMethod]
    [DataRow(1600, 1200, 0.92)] // 4:3 + 上下大黑边
    [DataRow(2560, 1080, 1.00)] // 21:9 超宽 + 左右大黑边
    [DataRow(1920, 1200, 0.75)] // 16:10 + 0.75x 偏小缩放
    [DataRow(1280, 720, 1.22)]  // 720p + 1.22x 偏大 DPI 缩放
    public async Task DetectsCdKeyLayoutAcrossAspectRatiosAndScales(int clientWidth, int clientHeight, double contentZoom)
    {
        if (!File.Exists(LetterboxedCdKeyScreenshotPath))
        {
            Assert.Inconclusive($"缺少本地回放截图：{LetterboxedCdKeyScreenshotPath}");
        }

        using var frame = BuildSyntheticCdKeyWindowFrame(LetterboxedCdKeyScreenshotPath, clientWidth, clientHeight, contentZoom);
        var window = new CaptureTargetWindow
        {
            Hwnd = Replay.CdKeyHwnd,
            Title = "CDKey兑换页",
            ClientWidth = clientWidth,
            ClientHeight = clientHeight,
            ClientOffsetX = 12,
            ClientOffsetY = 30
        };

        using var ocrBackend = new OnnxOcrSingleLineTextRecognitionBackend();
        var ocr = new TextRecognitionService([new OnnxOcrTextRecognitionBackend(ocrBackend)]);
        using var locator = new OnnxTextLocator(ocr);
        var layout = await RedeemCodeRunner.DetectCdKeyLayoutAsync(locator, new ImageMatchingService(), frame, window, CancellationToken.None);

        Assert.IsNotNull(layout, $"应在 {clientWidth}x{clientHeight} (zoom={contentZoom}) 下成功定位 CDKey 兑换页");
        Assert.IsNotNull(layout.InputBounds, "空输入框时应直接定位到『请输入兑换码』输入框");
        Assert.AreEqual(clientWidth / 2d, layout.ClaimClientX, 40, "领取按钮应位于窗口水平中心附近");
        Assert.IsTrue(layout.ClaimClientY > layout.InputClientY, "领取按钮应位于输入框下方");
        Assert.IsTrue(layout.InputBounds.Y > layout.TitleBounds.Y, "输入框应位于兑换码标题下方");
    }

    private static CapturedFrame BuildSyntheticCdKeyWindowFrame(string path, int clientWidth, int clientHeight, double contentZoom)
    {
        using var raw = Cv2.ImRead(path, ImreadModes.Color);
        // 裁去原图顶部 85px（标题栏+工具栏+上黑边）和底部 41px（下黑边），得到纯净 HTML 内容。
        using var content = new Mat(raw, new Rect(0, 85, raw.Width, raw.Height - 85 - 41));
        var toolbarHeight = Math.Max(24, (int)Math.Round(clientHeight * 0.04));
        var availHeight = clientHeight - toolbarHeight;

        var fitScale = Math.Min(clientWidth / (double)content.Width, availHeight / (double)content.Height) * contentZoom;
        var drawW = Math.Clamp((int)Math.Round(content.Width * fitScale), 200, clientWidth);
        var drawH = Math.Clamp((int)Math.Round(content.Height * fitScale), 120, availHeight);
        using var resized = new Mat();
        Cv2.Resize(content, resized, new Size(drawW, drawH), 0, 0, InterpolationFlags.Area);
        using var bgra = new Mat();
        Cv2.CvtColor(resized, bgra, ColorConversionCodes.BGR2BGRA);

        const int offsetX = 12;
        const int offsetY = 30;
        var frameWidth = clientWidth + offsetX * 2;
        var frameHeight = clientHeight + offsetY + 12;
        var frame = CapturedFrame.RentBgra32(frameWidth, frameHeight);
        using var canvas = Mat.FromPixelData(frameHeight, frameWidth, MatType.CV_8UC4, frame.Pixels);
        canvas.SetTo(new Scalar(0, 0, 0, 255));
        // 顶部浅灰浏览器导航栏
        Cv2.Rectangle(canvas, new Rect(offsetX, offsetY, clientWidth, toolbarHeight), new Scalar(228, 228, 228, 255), -1);
        var dstX = offsetX + (clientWidth - drawW) / 2;
        var dstY = offsetY + toolbarHeight + (availHeight - drawH) / 2;
        using var roi = new Mat(canvas, new Rect(dstX, dstY, drawW, drawH));
        bgra.CopyTo(roi);
        return frame;
    }

    [TestMethod]
    [DataRow(2048, false, true, false)]
    [DataRow(1600, true, false, false)]
    [DataRow(1280, true, true, false)]
    [DataRow(960, false, false, false)]
    [DataRow(1280, false, false, true)]
    public async Task RedeemsMultipleCodesThroughSettingsAndCdKeyWindowThenReturnsToWorld(
        int width,
        bool menuSettingsBadge,
        bool userTabBadge,
        bool useDarkSettingsBackground)
    {
        EnsureScreenshotsExist(useDarkSettingsBackground);

        using var game = new Replay(width, menuSettingsBadge, userTabBadge, useDarkSettingsBackground);
        using var ocrBackend = new OnnxOcrSingleLineTextRecognitionBackend();
        var ocr = new TextRecognitionService([new OnnxOcrTextRecognitionBackend(ocrBackend)]);
        using var textLocator = new OnnxTextLocator(ocr);
        var runner = new RedeemCodeRunner(
            game,
            new ImageMatchingService(),
            game,
            game,
            ocr,
            textLocator,
            game,
            game)
        {
            InputActionDelayMs = 10,
            ToastPollDelayMs = 20,
            BetweenCodesDelayMs = 10
        };

        var gameWindow = new CaptureTargetWindow
        {
            Hwnd = Replay.GameHwnd,
            ClientWidth = width,
            ClientHeight = width * 9 / 16,
            ClientOffsetX = 12,
            ClientOffsetY = 30
        };

        IReadOnlyList<RedeemCodeEntry> codes =
        [
            new() { Id = "24", Code = "魔方16岁生日快乐", Reward = "方块炫彩蛋*1" },
            new() { Id = "22", Code = "魔方生快", Reward = "魔方16周年生快定制名片" }
        ];

        var processed = new List<(string Id, RedeemCodeToastOutcome Outcome, string? Raw)>();
        var progress = new List<IndependentTaskProgress>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var result = await runner.RunAsync(
            new(gameWindow, new(), new(), DateTimeOffset.Now),
            codes,
            progress.Add,
            (entry, outcome, raw) =>
            {
                processed.Add((entry.Id, outcome, raw));
                return Task.CompletedTask;
            },
            timeout.Token);

        Assert.AreEqual("done", game.Scene);
        CollectionAssert.Contains(progress, new IndependentTaskProgress("兑换中", "正在兑换 1/2", codes[0].Code));
        CollectionAssert.Contains(progress, new IndependentTaskProgress("兑换中", "正在兑换 2/2", codes[1].Code));
        Assert.IsFalse(progress.Any(update => update.Stage == "兑换码领取"));
        Assert.AreEqual(2, processed.Count);
        Assert.AreEqual(("24", RedeemCodeToastOutcome.Succeeded), (processed[0].Id, processed[0].Outcome));
        Assert.AreEqual(("22", RedeemCodeToastOutcome.AlreadyRedeemed), (processed[1].Id, processed[1].Outcome));
        StringAssert.Contains(result, "成功 1 个");
        StringAssert.Contains(result, "已领取/限量 1 个");
        CollectionAssert.AreEqual(new[] { "魔方16岁生日快乐", "魔方生快" }, game.SubmittedCodes);
        Assert.AreEqual("用户原剪贴板内容", game.ClipboardText, "兑换结束后应恢复原有剪贴板文本");
    }

    private static void EnsureScreenshotsExist(bool useDarkSettingsBackground)
    {
        string[] required =
        [
            "world.jpg",
            "menu-settings.jpg",
            "settings-graphics-user-badge.jpg",
            "settings-user.jpg",
            "cdkey-page-empty.jpg",
            "cdkey-page-success.jpg",
            "cdkey-page-failed-limit.jpg"
        ];

        foreach (var file in required)
        {
            var path = Path.Combine(ScreenshotDir, file);
            if (!File.Exists(path))
            {
                Assert.Inconclusive($"缺少本地回放截图：{path}");
            }
        }

        if (useDarkSettingsBackground && !File.Exists(DarkSettingsScreenshotPath))
        {
            Assert.Inconclusive($"缺少本地回放截图：{DarkSettingsScreenshotPath}");
        }
    }

    private sealed class Replay(int width, bool menuSettingsBadge, bool userTabBadge, bool useDarkSettingsBackground)
        : IScreenCaptureService, IMouseInputService, IKeyboardInputService, IClipboardTextService, IRedeemWindowFinder, IDisposable
    {
        public const nint GameHwnd = 1;
        public const nint CdKeyHwnd = 2;

        public string Scene = "world";
        public string ClipboardText = "用户原剪贴板内容";
        public List<string> SubmittedCodes { get; } = [];

        private string _inputBuffer = string.Empty;
        private bool _inputFocused;
        private string? _cdKeyToast;
        private int _toastFramesRemaining;
        private string? _frameKey;
        private CapturedFrame? _frame;

        public CaptureTargetWindow? FindRedeemWindow()
        {
            if (Scene != "cdkey")
            {
                return null;
            }

            var cdKeyHeight = (int)Math.Round(width * 576d / 1024d);
            return new CaptureTargetWindow
            {
                Hwnd = CdKeyHwnd,
                Title = "CDKey兑换页",
                Width = width + 24,
                Height = cdKeyHeight + 45,
                ClientWidth = width,
                ClientHeight = cdKeyHeight,
                ClientOffsetX = 12,
                ClientOffsetY = 30
            };
        }

        public Task ClickWindowCloseButtonAsync(nint hwnd, KeyboardInputMethod method, CancellationToken token)
        {
            Assert.AreEqual(CdKeyHwnd, hwnd, "关闭操作应命中独立 CDKey 兑换页窗口句柄");
            Assert.AreEqual("cdkey", Scene);
            Scene = "exit-settings";
            return Task.CompletedTask;
        }

        public CapturedFrame Capture(CaptureTargetWindow window, CaptureMethod method)
        {
            if (Scene == "cdkey" && window.Hwnd == CdKeyHwnd)
            {
                var key = $"cdkey:{_cdKeyToast ?? "empty"}";
                if (_cdKeyToast is not null && --_toastFramesRemaining <= 0)
                {
                    _cdKeyToast = null;
                }

                return GetOrLoadFrame(key, () =>
                {
                    var file = key switch
                    {
                        "cdkey:success" => "cdkey-page-success.jpg",
                        "cdkey:limit" => "cdkey-page-failed-limit.jpg",
                        _ => "cdkey-page-empty.jpg"
                    };
                    var cdKeyHeight = (int)Math.Round(width * 576d / 1024d);
                    return LoadScaledWithOffset(Path.Combine(ScreenshotDir, file), width, cdKeyHeight, 12, 30, null, cropTopPixels: 15);
                });
            }

            var sceneKey = Scene;
            return GetOrLoadFrame(sceneKey, () =>
            {
                var height = width * 9 / 16;
                var file = Scene switch
                {
                    "world" or "done" => "world.jpg",
                    "menu" or "exit-menu" => "menu-settings.jpg",
                    "settings" => "settings-graphics-user-badge.jpg",
                    "user-tab" or "exit-settings" => "settings-user.jpg",
                    _ => "world.jpg"
                };

                var path = Scene == "settings" && useDarkSettingsBackground
                    ? DarkSettingsScreenshotPath
                    : Path.Combine(ScreenshotDir, file);

                return LoadScaledWithOffset(path, width, height, 12, 30, image =>
                {
                    if (file == "menu-settings.jpg" && menuSettingsBadge)
                    {
                        // 在设置齿轮右上角合成红点，验证红点屏蔽有效。
                        Cv2.Circle(image, new Point(248, 533), 4, new Scalar(48, 54, 228), -1);
                    }
                    else if (file == "settings-graphics-user-badge.jpg" && !useDarkSettingsBackground && !userTabBadge)
                    {
                        // 抹去第 4 个用户页签右上角红点，验证无红点时同样稳定命中。
                        Cv2.Rectangle(image, new Rect(102, 242, 10, 10), new Scalar(68, 72, 74), -1);
                    }
                });
            });
        }

        private CapturedFrame GetOrLoadFrame(string key, Func<CapturedFrame> loader)
        {
            if (_frameKey == key && _frame is not null)
            {
                return _frame.AddReference();
            }

            var loaded = loader();
            _frame?.Dispose();
            _frameKey = key;
            _frame = loaded;
            return _frame.AddReference();
        }

        public static CapturedFrame LoadScaledWithOffset(
            string path,
            int targetWidth,
            int targetHeight,
            int offsetX,
            int offsetY,
            Action<Mat>? mutateSource,
            int cropTopPixels = 0)
        {
            using var raw = Cv2.ImRead(path, ImreadModes.Color);
            using var source = cropTopPixels > 0
                ? new Mat(raw, new Rect(0, cropTopPixels, raw.Width, raw.Height - cropTopPixels)).Clone()
                : raw.Clone();
            mutateSource?.Invoke(source);

            using var resized = new Mat();
            Cv2.Resize(source, resized, new Size(targetWidth, targetHeight), 0, 0, InterpolationFlags.Area);
            using var bgra = new Mat();
            Cv2.CvtColor(resized, bgra, ColorConversionCodes.BGR2BGRA);

            var frameWidth = targetWidth + offsetX * 2;
            var frameHeight = targetHeight + offsetY + 12;
            var frame = CapturedFrame.RentBgra32(frameWidth, frameHeight);
            using var canvas = Mat.FromPixelData(frameHeight, frameWidth, MatType.CV_8UC4, frame.Pixels);
            canvas.SetTo(Scalar.Black);
            using var roi = new Mat(canvas, new Rect(offsetX, offsetY, targetWidth, targetHeight));
            bgra.CopyTo(roi);
            return frame;
        }

        public Task ClickAsync(nint hwnd, int x, int y, KeyboardInputMethod method, CancellationToken token)
        {
            var rx = x * 2048d / width;
            var ry = y * 2048d / width;

            if (Scene == "cdkey")
            {
                Assert.AreEqual(CdKeyHwnd, hwnd, "CDKey 兑换页操作应命中独立兑换页窗口句柄");
                // 右上角返回箭头 (1024: ~951, 53 after 15px titlebar crop -> 2048: ~1902, 106)
                if (rx > 1750 && ry < 260)
                {
                    Scene = "exit-settings";
                    return Task.CompletedTask;
                }

                // 输入框区域 (2048: x ~ 560..1460, y ~ 580..720)
                if (rx is >= 560 and <= 1460 && ry is >= 570 and <= 730)
                {
                    _inputFocused = true;
                    return Task.CompletedTask;
                }

                // 领取按钮 (2048: x ~ 908..1136, y ~ 1044..1118 after 15px crop)
                if (rx is >= 900 and <= 1140 && ry is >= 1030 and <= 1130)
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(_inputBuffer), "点击领取前输入框应已粘贴兑换码");
                    SubmittedCodes.Add(_inputBuffer);
                    _cdKeyToast = SubmittedCodes.Count == 1 ? "success" : "limit";
                    _toastFramesRemaining = 2;
                    return Task.CompletedTask;
                }

                throw new AssertFailedException($"CDKey 页面意外点击 2048 坐标 ({rx:F1}, {ry:F1})");
            }

            Assert.AreEqual(GameHwnd, hwnd);
            switch (Scene)
            {
                case "menu":
                    Assert.AreEqual(478, rx, 24, "应点击设置齿轮");
                    Assert.AreEqual(1083, ry, 24, "应点击设置齿轮");
                    Scene = "settings";
                    break;

                case "settings":
                    Assert.AreEqual(167, rx, 24, "应点击左侧第 4 个用户页签");
                    Assert.AreEqual(520, ry, 28, "应点击左侧第 4 个用户页签");
                    Scene = "user-tab";
                    break;

                case "user-tab":
                    Assert.AreEqual(1786, rx, 50, "应点击兑换码同行前往按钮");
                    Assert.AreEqual(490, ry, 24, "不得误点下方客服前往按钮");
                    Scene = "cdkey";
                    break;

                default:
                    throw new AssertFailedException($"{Scene} 意外点击 ({rx:F1}, {ry:F1})");
            }

            return Task.CompletedTask;
        }

        public Task SendSequenceAsync(nint hwnd, string sequence, KeyboardInputOptions? options, CancellationToken token)
        {
            if (Scene == "cdkey")
            {
                Assert.AreEqual(CdKeyHwnd, hwnd);
                switch (sequence)
                {
                    case "Ctrl+A":
                        Assert.IsTrue(_inputFocused);
                        break;
                    case "Backspace":
                        Assert.IsTrue(_inputFocused);
                        _inputBuffer = string.Empty;
                        break;
                    case "Ctrl+V":
                        Assert.IsTrue(_inputFocused);
                        _inputBuffer = ClipboardText;
                        break;
                    default:
                        throw new AssertFailedException($"CDKey 页面意外按键：{sequence}");
                }

                return Task.CompletedTask;
            }

            Assert.AreEqual(GameHwnd, hwnd);
            Assert.AreEqual("Esc", sequence);
            Scene = Scene switch
            {
                "world" => "menu",
                "exit-settings" => "exit-menu",
                "exit-menu" => "done",
                _ => throw new AssertFailedException($"{Scene} 意外按下 Esc")
            };
            return Task.CompletedTask;
        }

        public bool TryGetText(out string? text) { text = ClipboardText; return true; }
        public bool TrySetText(string text) { ClipboardText = text; return true; }
        public bool IsWindowAvailable(nint hwnd) => hwnd == GameHwnd || (hwnd == CdKeyHwnd && Scene == "cdkey");
        public bool IsWindowForeground(nint hwnd) => Scene == "cdkey" ? hwnd == CdKeyHwnd : hwnd == GameHwnd;
        public bool RequiresForeground(KeyboardInputMethod method) => true;
        public void EnsureReady(KeyboardInputMethod method) { }
        public void Release(CaptureTargetWindow window, CaptureMethod method) { }
        public void Dispose() => _frame?.Dispose();
        public Task PressAtCurrentPositionAsync(nint hwnd, int holdMs, KeyboardInputMethod method, CancellationToken token, int lookDownDistance = 0) => throw new NotSupportedException();
        public Task MoveVerticallyAsync(nint hwnd, int distance, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task DragAsync(nint hwnd, int x, int y, int endX, int endY, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task ScrollAsync(nint hwnd, int x, int y, int delta, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task ScrollAtCurrentPositionAsync(nint hwnd, int delta, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public bool TryParseSequence(string sequence, out IReadOnlyList<KeyStroke> keys, out string error) => throw new NotSupportedException();
        public Task SendSequenceAsync(nint hwnd, IReadOnlyList<KeyStroke> keys, KeyboardInputOptions? options, CancellationToken token) => throw new NotSupportedException();
    }

    private static string SourceDirectory([System.Runtime.CompilerServices.CallerFilePath] string path = "")
        => Path.GetDirectoryName(path)!;
}
