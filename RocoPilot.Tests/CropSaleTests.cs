using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Input;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.IndependentTasks;
using RocoPilot.Services.TextRecognition;
using RocoPilot.Services.TextRecognition.Backends;

namespace RocoPilot.Tests;

[TestClass]
[TestCategory("LocalScreenshots")]
public sealed class CropSaleTests
{
    private static string Folder(string date = "2026-11-15", string feature = "crop-sale", [CallerFilePath] string file = "") =>
        Path.Combine(Path.GetDirectoryName(file)!, "LocalScreenshots", date, feature);

    private static CaptureTargetWindow Window(int width) => new()
    {
        Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30
    };

    private static CapturedFrame Load(string name, int width) => FlowerSeedScreenRecognizerTests.LoadFixture(
        Path.Combine(Folder(), name + ".png"), width, width * 9 / 16, 12, 30);

    private static CapturedFrame LoadReportedStation() => FlowerSeedScreenRecognizerTests.LoadFixture(
        Path.Combine(Folder("2026-11-28"), "crop-sale-sunflower-stalled.png"), clientX: 12, clientY: 30, transform: mat =>
        {
            using var client = new OpenCvSharp.Mat(mat, new OpenCvSharp.Rect(1, 31, 1600, 900));
            using var copy = client.Clone();
            copy.CopyTo(mat);
        });

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    public async Task ReadsOnlyTheExpectedIncomeAtTheBottom(int width)
    {
        using var backend = new OnnxOcrSingleLineTextRecognitionBackend();
        var ocr = new TextRecognitionService([new OnnxOcrTextRecognitionBackend(backend)]);
        var images = new ImageMatchingService();
        foreach (var amount in new long[] { 9000, 42000, 132000, 582000, 912000, 1182000, 2052000 })
        {
            using var frame = Load($"sunflower-income-{amount}", width);
            var screen = new DailyTaskScreen(frame, Window(width), images);
            Assert.AreEqual(amount, await CropSaleRunner.ReadIncomeAsync(frame, screen, ocr, default), $"{width} / {amount}");
        }
        using var empty = Load("flowers-top", width);
        Assert.IsNull(await CropSaleRunner.ReadIncomeAsync(empty, new DailyTaskScreen(empty, Window(width), images), ocr, default));
    }

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    [DataRow(1600, true)]
    public Task LocatesAllFlowersOnlyOnTheirOwnCards(int width, bool useReportedTop = false) =>
        CheckFlowerCardsAsync(width, useReportedTop, 1, 0, 0);

    [TestMethod]
    [DataRow(1600, 1d, 4, -4)]
    [DataRow(1600, 1d, -4, 4)]
    [DataRow(1600, .97, 0, 0)]
    [DataRow(1600, 1.03, 0, 0)]
    [DataRow(1600, 1.03, 4, -4)]
    public Task FlowerCardsTolerateSmallShiftsAndRescaling(int width, double zoom, int dx, int dy) =>
        CheckFlowerCardsAsync(width, false, zoom, dx, dy);

    [TestMethod]
    [DataRow("native-list-top", 0, 12, 95)]
    [DataRow("native-list-rows-2-to-4", 3, 9, 177)]
    [DataRow("native-list-rows-3-to-5", 6, 9, 149)]
    [DataRow("native-list-rows-4-to-6", 9, 9, 144)]
    [DataRow("native-list-rows-5-to-7", 12, 9, 146)]
    [DataRow("native-list-bottom", 15, 9, 229)]
    public async Task Native1600ScrollPositionsOnlyMatchTheirVisibleFlowers(string name, int first, int count, int top)
    {
        const int width = 1600;
        var path = Path.Combine(Folder("2026-11-28"), name + ".png");
        using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(path, clientX: 12, clientY: 30);
        Assert.AreEqual((1612, 930), (frame.Width, frame.Height), name);
        var screen = new DailyTaskScreen(frame, Window(width), new ImageMatchingService());
        var cards = await CropSaleRunner.FindFlowerCardsAsync(screen, default);
        Assert.HasCount(count, cards, name);
        for (var i = 0; i < count; i++)
        {
            var x = 93 + i % 3 * 164 + 6 * screen.Scale;
            var y = top + i / 3 * 191.5 + 3 * screen.Scale;
            var card = cards.Single(region => Math.Abs(screen.ClientX(region.X) - x) <= 4 &&
                Math.Abs(screen.ClientY(region.Y) - y) <= 4);
            await CheckCardContentsAsync(screen, card, first + i, true, name);
        }
    }

    private static async Task CheckFlowerCardsAsync(int width, bool useReportedTop, double zoom, int dx, int dy)
    {
        var images = new ImageMatchingService();
        var pages = new[] { "flowers-top", "flowers-middle", "flowers-bottom-selected" };
        var flowers = IndependentTaskSettings.SaleFlowers;
        var scale = width / 2048d;
        var shifted = zoom != 1 || dx != 0 || dy != 0;
        for (var page = 0; page < (useReportedTop ? 1 : pages.Length); page++)
        {
            using var frame = useReportedTop ? LoadReportedStation() : FlowerSeedScreenRecognizerTests.LoadFixture(
                Path.Combine(Folder(), pages[page] + ".png"), width, width * 9 / 16, 12, 30, shifted ? Transform : null);
            var screen = new DailyTaskScreen(frame, Window(width), images);
            var cards = await CropSaleRunner.FindFlowerCardsAsync(screen, default);
            var inspectedCards = 0;
            var baseline = page switch { 0 => 122, 1 => 185 - 3 * 245, _ => 488 - 6 * 245 };
            for (var i = 0; i < flowers.Count; i++)
            {
                var x = 120 + i % 3 * 210;
                var y = baseline + i / 3 * 245;
                if (y < 96 || y + 139 > 1020 || page == 2 && i == 17) continue;
                var expectedX = (420 + (x - 420) * zoom + 6) * scale + dx;
                var expectedY = (560 + (y - 560) * zoom + 3) * scale + dy;
                var located = cards.Where(card => Math.Abs(screen.ClientX(card.X) - expectedX) <= 5 &&
                    Math.Abs(screen.ClientY(card.Y) - expectedY) <= 5).ToArray();
                inspectedCards += located.Length;
                // 列表第四行在原图已贴近裁切边界，放大后可能只剩半张卡。
                var requireMatch = !shifted || page != 0 || i < 9;
                if (requireMatch) Assert.HasCount(1, located, $"{flowers[i]} 的卡片位置，页 {page}，宽度 {width}");
                foreach (var card in located)
                    await CheckCardContentsAsync(screen, card, i, requireMatch,
                        $"页 {page}，宽度 {width}，缩放 {zoom}，偏移 ({dx},{dy})");
            }
            Assert.AreEqual(cards.Count, inspectedCards, $"存在未归入实际卡片的搜索区域，页 {page}，宽度 {width}");
        }

        void Transform(Mat source)
        {
            using var affine = Cv2.GetRotationMatrix2D(new Point2f(420, 560), 0, zoom);
            affine.Set(0, 2, affine.At<double>(0, 2) + dx / scale);
            affine.Set(1, 2, affine.At<double>(1, 2) + dy / scale);
            Cv2.WarpAffine(source, source, affine, source.Size(), InterpolationFlags.Linear);
        }
    }

    private static async Task CheckCardContentsAsync(DailyTaskScreen screen, RocoPilot.Models.Recognition.RecognitionRegion card,
        int expectedFlower, bool requireMatch, string scenario)
    {
        var flowers = IndependentTaskSettings.SaleFlowers;
        for (var candidate = 0; candidate < flowers.Count; candidate++)
        {
            var match = await CropSaleRunner.MatchFlowerCardAsync(screen, card, flowers[candidate], default);
            var context = $"{scenario}，卡片 {flowers[expectedFlower]}，模板 {flowers[candidate]}";
            if (candidate != expectedFlower) Assert.IsNull(match, context);
            else if (requireMatch) Assert.IsNotNull(match, context);
        }
    }

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    public async Task InteractMatchesOldSamAcrossResolutionsAndRejectsPetPrompt(int width)
    {
        var images = new ImageMatchingService();
        using (var sam = Load("sam-prompt", width))
        {
            var screen = new DailyTaskScreen(sam, Window(width), images);
            Assert.IsNotNull(await CropSaleRunner.FindInteractAsync(screen, default), $"sam-prompt @ {width}");
        }

        using (var other = Load("arrival-other-prompt", width))
        {
            var screen = new DailyTaskScreen(other, Window(width), images);
            Assert.IsNull(await CropSaleRunner.FindInteractAsync(screen, default), $"arrival-other-prompt @ {width}");
        }
    }

    [TestMethod]
    [DataRow(2560)]
    [DataRow(2048)]
    [DataRow(2000)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    [DataRow(854)]
    public async Task DialogueMatchesOldSamAcrossResolutionsAndRejectsOtherOptions(int width)
    {
        var images = new ImageMatchingService();
        var height = width * 9 / 16;
        var window = Window(width);
        var reportedPath = Path.Combine(Folder("2026-12-31"), "sam-dialogue-stalled.jpg");
        var staminaChoicesPath = Path.Combine(Folder("2026-11-18", "stamina-crafting"), "choices.png");
        var staminaBeforePath = Path.Combine(Folder("2026-11-18", "stamina-crafting"), "dialogue-before-choices.png");

        async Task<(bool Matched, double Score)> EvalAsync(CapturedFrame frame)
        {
            var screen = new DailyTaskScreen(frame, window, images);
            var matched = await CropSaleRunner.FindDialogueAsync(screen, default);
            // 用 MinimumScore = 1.0 强制遍历全部 5 档缩放容差（±4%），拿到真实最高分。
            var region = screen.Region(1440, 710, 1950, 925);
            var raw = await images.MatchAsync(frame, region, "2048x1152/crop-sale/dialogue.png",
                new RocoPilot.Models.ImageMatching.ImageMatchOptions
                {
                    MinimumScore = 1.0,
                    ScaleTolerance = 0.04,
                    TemplateScaleX = screen.Scale,
                    TemplateScaleY = screen.Scale
                }, default);
            return (matched is not null, raw.Score);
        }

        // 正样本：2026-12-31 新界面老山姆对话 & 2026-11-15 旧界面老山姆对话
        using (var reported = FlowerSeedScreenRecognizerTests.LoadFixture(reportedPath, width, height, 12, 30))
        {
            var (matched, score) = await EvalAsync(reported);
            Console.WriteLine($"[{width}] POS new-sam-dialogue: {score:F4}");
            Assert.IsTrue(matched, $"new sam-dialogue @ {width}, score={score:F4}");
        }
        using (var legacy = Load("sam-dialogue", width))
        {
            var (matched, score) = await EvalAsync(legacy);
            Console.WriteLine($"[{width}] POS old-sam-dialogue: {score:F4}");
            Assert.IsTrue(matched, $"old sam-dialogue @ {width}, score={score:F4}");
        }

        // 反例 1：遮去「1 农作物出售站」，仅保留下方同样式「2 再见」选项
        using (var onlyGoodbye = FlowerSeedScreenRecognizerTests.LoadFixture(reportedPath, width, height, 12, 30, mat =>
        {
            var s = mat.Width / 2048d;
            Cv2.Rectangle(mat, new Rect((int)(1490 * s), (int)(796 * s), (int)(450 * s), (int)(56 * s)), new Scalar(38, 38, 38), -1);
        }))
        {
            var (matched, score) = await EvalAsync(onlyGoodbye);
            Console.WriteLine($"[{width}] NEG only-goodbye-option: {score:F4}");
            Assert.IsFalse(matched, $"only-goodbye @ {width}, score={score:F4}");
            Assert.IsLessThan(0.70, score, $"only-goodbye margin too tight @ {width}: {score:F4}");
        }

        // 反例 2：最坏情况——保留完全相同的购物篮图标，但文字置空或换成其他对话选项文字
        using (var sameBasketBlankText = FlowerSeedScreenRecognizerTests.LoadFixture(reportedPath, width, height, 12, 30, mat =>
        {
            var s = mat.Width / 2048d;
            Cv2.Rectangle(mat, new Rect((int)(1555 * s), (int)(800 * s), (int)(260 * s), (int)(48 * s)), new Scalar(38, 38, 38), -1);
        }))
        {
            var (matched, score) = await EvalAsync(sameBasketBlankText);
            Console.WriteLine($"[{width}] NEG same-basket-blank-text: {score:F4}");
            Assert.IsFalse(matched, $"same-basket-blank-text @ {width}, score={score:F4}");
            Assert.IsLessThan(0.70, score, $"same-basket-blank-text margin too tight @ {width}: {score:F4}");
        }

        // 反例 3：炼金锅其他文字选项（含「升级魔法」「《炼金魔法导论》」「离开」，以及下移进入选项 1 位置的「炼金造物」）
        using (var staminaChoices = FlowerSeedScreenRecognizerTests.LoadFixture(staminaChoicesPath, width, height, 12, 30))
        {
            var (matched, score) = await EvalAsync(staminaChoices);
            Console.WriteLine($"[{width}] NEG stamina-choices(2,3,4): {score:F4}");
            Assert.IsFalse(matched, $"stamina-choices @ {width}, score={score:F4}");
            Assert.IsLessThan(0.70, score, $"stamina-choices margin too tight @ {width}: {score:F4}");
        }
        using (var staminaShifted = FlowerSeedScreenRecognizerTests.LoadFixture(staminaChoicesPath, width, height, 12, 30, mat =>
        {
            // 把「1 炼金造物」（约 y=640..700）下移到选项 1 槽位（约 y=795..855）
            using var row1 = new Mat(mat, new Rect(1440, 640, 520, 62)).Clone();
            using var dest = new Mat(mat, new Rect(1440, 794, 520, 62));
            row1.CopyTo(dest);
        }))
        {
            var (matched, score) = await EvalAsync(staminaShifted);
            Console.WriteLine($"[{width}] NEG stamina-choice1-in-slot1: {score:F4}");
            Assert.IsFalse(matched, $"stamina-choice1-in-slot1 @ {width}, score={score:F4}");
            Assert.IsLessThan(0.70, score, $"stamina-choice1-in-slot1 margin too tight @ {width}: {score:F4}");
        }

        // 反例 4：保留相同购物篮图标，把右侧 6 字替换为「《炼金魔法导论》」
        using (var sameBasketOtherText = FlowerSeedScreenRecognizerTests.LoadFixture(reportedPath, width, height, 12, 30, mat =>
        {
            if (!File.Exists(staminaChoicesPath)) return;
            using var other = Cv2.ImRead(staminaChoicesPath, ImreadModes.Color);
            using var otherResized = new Mat();
            Cv2.Resize(other, otherResized, mat.Size(), interpolation: InterpolationFlags.Area);
            var s = mat.Width / 2048d;
            var textRect = new Rect((int)(1558 * s), (int)(804 * s), (int)(220 * s), (int)(40 * s));
            using var srcText = new Mat(otherResized, textRect);
            using var dstText = new Mat(mat, textRect);
            srcText.CopyTo(dstText);
        }))
        {
            var (matched, score) = await EvalAsync(sameBasketOtherText);
            Console.WriteLine($"[{width}] NEG same-basket-other-text: {score:F4}");
            Assert.IsFalse(matched, $"same-basket-other-text @ {width}, score={score:F4}");
            Assert.IsLessThan(0.70, score, $"same-basket-other-text margin too tight @ {width}: {score:F4}");
        }

        // 反例 5：无选项的对话页、交互提示页、出售站页
        foreach (var (label, frame) in new (string, CapturedFrame)[]
        {
            ("dialogue-before-choices", FlowerSeedScreenRecognizerTests.LoadFixture(staminaBeforePath, width, height, 12, 30)),
            ("sam-prompt", Load("sam-prompt", width)),
            ("arrival-other-prompt", Load("arrival-other-prompt", width)),
            ("flowers-top", Load("flowers-top", width))
        })
        {
            using (frame)
            {
                var (matched, score) = await EvalAsync(frame);
                Console.WriteLine($"[{width}] NEG {label}: {score:F4}");
                Assert.IsFalse(matched, $"{label} @ {width}, score={score:F4}");
                Assert.IsLessThan(0.70, score, $"{label} margin too tight @ {width}: {score:F4}");
            }
        }
    }

    [TestMethod]
    [DataRow(2000)]
    [DataRow(1280)]
    [DataRow(960)]
    public Task SellsOneFlowerFromReported20261231Dialogue(int width) =>
        AssertSaleAsync(width, 3, "紫晶菇", 3000, useReportedStation: false, useReportedDialogue: true);

    [TestMethod]
    [DataRow(2048, 36)]
    [DataRow(1280, 10)]
    [DataRow(960, 1)]
    public Task SellsOneFlowerWithConfiguredPressesAndReturnsToWorld(int width, int quantity) =>
        AssertSaleAsync(width, quantity, "紫晶菇", 3000, useReportedStation: false);

    [TestMethod]
    public Task SellsSunflowerFromReported1600By900Station() =>
        AssertSaleAsync(1600, 3, "向阳花", 9000, useReportedStation: true);

    private static async Task AssertSaleAsync(int width, int quantity, string flower, int income,
        bool useReportedStation, bool useReportedDialogue = false)
    {
        var game = new Replay(width, useReportedStation, useReportedDialogue);
        using var backend = new OnnxOcrSingleLineTextRecognitionBackend();
        var ocr = new TextRecognitionService([new OnnxOcrTextRecognitionBackend(backend)]);
        var runner = new CropSaleRunner(game, new ImageMatchingService(), game, game, ocr);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var outcome = await runner.RunAsync(new(Window(width), new(), new(), DateTimeOffset.Now), flower, quantity, progress => Console.WriteLine(progress), timeout.Token);
        Assert.AreEqual("done", game.Scene);
        Assert.AreEqual(quantity, game.FlowerClicks);
        // 连点前只定位一次；点完之后要看着出售按钮稳定一会儿才点，这期间会多看几帧。
        Assert.AreEqual(quantity == 1 ? 0 : 1, game.SelectedFramesAtLastFlowerClick, "选中后只定位一次连点位置，连点中途不重新识别");
        Assert.IsGreaterThan(game.SelectedFramesAtLastFlowerClick, game.SelectedFrames, "点完后要用新画面读取最终收入");
        if (game.FlowerClickIntervals.Count > 0)
            Console.WriteLine($"连续选花平均间隔 {game.FlowerClickIntervals.Average():F0} ms");
        StringAssert.Contains(outcome, $"已领取{flower}的出售奖励，预期收入 {income} 金币");
    }

    private sealed class Replay(int width, bool useReportedStation, bool useReportedDialogue) : IScreenCaptureService, IKeyboardInputService, IMouseInputService
    {
        public string Scene = "start";
        public int FlowerClicks { get; private set; }
        public int SelectedFrames { get; private set; }
        public int SelectedFramesAtLastFlowerClick { get; private set; }
        public List<long> FlowerClickIntervals { get; } = [];
        private readonly Stopwatch _sinceLastInput = new();
        private CapturedFrame? _arrivalFrame;
        private int _staleWalkFrames;
        private bool _walkingKeyDown;
        private bool _walkReleasedOnStale;

        // 输入之间至少隔着“等画面更新 + 反应时间”，不再要求固定的 1 秒。
        private void CheckInputInterval(int minimumMs = 400)
        {
            if (_sinceLastInput.IsRunning)
                Assert.IsTrue(_sinceLastInput.ElapsedMilliseconds >= minimumMs, $"{Scene} 操作间隔只有 {_sinceLastInput.ElapsedMilliseconds} ms");
            _sinceLastInput.Restart();
        }

        public CapturedFrame Capture(CaptureTargetWindow window, CaptureMethod method)
        {
            if (Scene == "arrival")
            {
                _arrivalFrame ??= Load("arrival-other-prompt", width);
                return _arrivalFrame.AddReference();
            }
            if (Scene == "walking" && _staleWalkFrames++ < 9)
                return _arrivalFrame!.AddReference();
            _arrivalFrame?.Dispose();
            _arrivalFrame = null;
            if (useReportedDialogue && Scene == "dialogue")
                return FlowerSeedScreenRecognizerTests.LoadFixture(
                    Path.Combine(Folder("2026-12-31"), "sam-dialogue-stalled.jpg"), width, width * 9 / 16, 12, 30);
            if (useReportedStation && Scene is "top" or "exit")
            {
                if (Scene == "top")
                    Assert.IsGreaterThanOrEqualTo(750L, _sinceLastInput.ElapsedMilliseconds, "进站后要先留时间加载首屏花卡");
                return LoadReportedStation();
            }
            if (Scene == "selected") SelectedFrames++;
            if (Scene == "middle")
            {
                var delay = _sinceLastInput.ElapsedMilliseconds;
                Console.WriteLine($"滚动后 {delay} ms 开始检查列表");
                Assert.IsLessThan(1000L, delay, "找花滚动不应等待界面切换的 1 秒间隔");
            }
            return Load(Scene switch
            {
                "start" or "walking" or "done" => "arrival-other-prompt",
                "map" or "marker" => "map-sam",
                "interact" => "sam-prompt",
                "dialogue" => "sam-dialogue",
                "selected" => useReportedStation ? "sunflower-income-9000" : "flowers-bottom-selected",
                "exit" or "top" => "flowers-top",
                "middle" => "flowers-middle",
                "confirm" => "confirm-multiple",
                _ => Scene
            }, width);
        }

        public async Task SendSequenceAsync(nint hwnd, string key, KeyboardInputOptions? options, CancellationToken token)
        {
            if (key == "W")
            {
                Assert.AreEqual(Timeout.Infinite, options?.HoldDurationMs);
                if (Scene == "walking")
                {
                    Assert.IsNull(_arrivalFrame, "停在旧画面时不应继续迈步");
                    Assert.IsTrue(_walkReleasedOnStale, "旧画面卡顿超过保底时长时应先自动松开 W");
                }
                _sinceLastInput.Restart();
                _walkingKeyDown = true;
                Scene = Scene switch
                {
                    "arrival" => "walking",
                    "walking" => "interact",
                    _ => throw new AssertFailedException($"{Scene} 意外按键 {key}")
                };
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                finally
                {
                    _walkingKeyDown = false;
                    if (Scene == "walking" && _arrivalFrame is not null) _walkReleasedOnStale = true;
                }
                return;
            }
            if (key == "F") Assert.IsFalse(_walkingKeyDown, "交互前必须先松开行走键 W");
            CheckInputInterval(key == "F" ? 250 : 400);
            Scene = (Scene, key) switch
            {
                ("start", "M") => "map",
                ("interact", "F") => "dialogue",
                ("dialogue", "1") => "top",
                ("reward", "Esc") => "exit",
                ("exit", "Esc") => "done",
                _ => throw new AssertFailedException($"{Scene} 意外按键 {key}")
            };
        }

        public Task ScrollAsync(nint hwnd, int x, int y, int delta, KeyboardInputMethod method, CancellationToken token)
        {
            Assert.IsFalse(useReportedStation, "向阳花已经可见，应直接点击卡片。");
            CheckInputInterval(200);
            Check(x, y, 417, 568);
            Assert.AreEqual(-6 * 120, delta);
            Assert.AreEqual("top", Scene);
            Scene = "middle";
            return Task.CompletedTask;
        }

        public Task ClickAsync(nint hwnd, int x, int y, KeyboardInputMethod method, CancellationToken token)
        {
            var (next, px, py) = Scene switch
            {
                "map" => ("marker", 237, 914),
                "marker" => ("teleport-sam", 1075, 406),
                "teleport-sam" => ("arrival", 1634, 1085),
                "top" when useReportedStation => ("selected", 211, 202),
                "middle" => ("selected", 631, 752),
                "selected" when useReportedStation && y * 2048d / width < 1000 => ("selected", 211, 200),
                "selected" when y * 2048d / width < 1000 => ("selected", 631, 322),
                "selected" => ("confirm", 238, 1080),
                "confirm" => ("reward", 1186, 948),
                _ => throw new AssertFailedException($"{Scene} 意外点击")
            };
            Check(x, y, px, py);
            var repeat = Scene == "selected" && next == "selected";
            if (repeat) FlowerClickIntervals.Add(_sinceLastInput.ElapsedMilliseconds);
            CheckInputInterval(repeat ? 145 : Scene is "top" or "middle" ? 195 : 400);
            if (next == "selected")
            {
                FlowerClicks++;
                SelectedFramesAtLastFlowerClick = SelectedFrames;
            }
            Scene = next;
            // 与实际鼠标输入一样，定位等待和按压各占 50 ms。
            return next == "selected" ? Task.Delay(100, token) : Task.CompletedTask;
        }

        private void Check(int x, int y, int px, int py)
        {
            Assert.AreEqual(px, x * 2048d / width, 15, Scene);
            Assert.AreEqual(py, y * 2048d / width, 15, Scene);
        }

        public bool IsWindowAvailable(nint hwnd) => true;
        public bool IsWindowForeground(nint hwnd) => true;
        public bool RequiresForeground(KeyboardInputMethod method) => true;
        public void EnsureReady(KeyboardInputMethod method) { }
        public void Release(CaptureTargetWindow window, CaptureMethod method) { }
        public bool TryParseSequence(string sequence, out IReadOnlyList<KeyStroke> keys, out string error) => throw new NotSupportedException();
        public Task SendSequenceAsync(nint hwnd, IReadOnlyList<KeyStroke> keys, KeyboardInputOptions? options, CancellationToken token) => throw new NotSupportedException();
        public Task PressAtCurrentPositionAsync(nint hwnd, int holdMs, KeyboardInputMethod method, CancellationToken token, int lookDownDistance = 0) => throw new NotSupportedException();
        public Task MoveVerticallyAsync(nint hwnd, int distance, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task DragAsync(nint hwnd, int x, int y, int endX, int endY, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task ScrollAtCurrentPositionAsync(nint hwnd, int delta, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
    }
}
