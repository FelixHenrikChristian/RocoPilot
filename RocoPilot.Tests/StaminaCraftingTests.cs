using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Core.Input;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Input;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.IndependentTasks;
using RocoPilot.Services.TextRecognition;
using RocoPilot.Services.TextRecognition.Backends;

namespace RocoPilot.Tests;

[TestClass]
public sealed class DailyTaskScreenPointTests
{
    [TestMethod]
    [DataRow(1080, 608)]
    [DataRow(1920, 1080)]
    public void ReferencePointsMapIntoClientArea(int width, int height)
    {
        using var frame = new CapturedFrame(width, height, new byte[width * height * 4]);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = height };
        var screen = new DailyTaskScreen(frame, window, new ImageMatchingService());
        var scale = Math.Min(width / 2048d, height / 1152d);

        var tab = screen.ReferenceToClient(173, 516);
        Assert.AreEqual(173 * scale, (double)tab.X, 1d, "tab");
        Assert.AreEqual(516 * scale + (height - 1152 * scale) * .5, (double)tab.Y, 1d, "tab");

        var close = screen.ReferenceToClient(1900, 61);
        Assert.AreEqual(1900 * scale + (width - 2048 * scale), (double)close.X, 1d, "close");
        Assert.AreEqual(61 * scale, (double)close.Y, 1d, "close");

        Assert.AreEqual(1555 * scale + (width - 2048 * scale),
            (double)screen.ReferenceToClient(1555, 0).X, 1d, "slider");
    }

    [TestMethod]
    public void ConcretePointsStayInsideSmallClientArea()
    {
        using var frame = new CapturedFrame(1080, 608, new byte[1080 * 608 * 4]);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = 1080, ClientHeight = 608 };
        var screen = new DailyTaskScreen(frame, window, new ImageMatchingService());

        Assert.AreEqual((91, 272), screen.ReferenceToClient(173, 516));
        Assert.AreEqual((1002, 32), screen.ReferenceToClient(1900, 61));
        Assert.AreEqual(820, screen.ReferenceToClient(1555, 0).X);
    }
}

[TestClass]
[TestCategory("LocalScreenshots")]
public class StaminaCraftingTests
{
    [TestMethod]
    [DataRow("map-continent", 2048, false, false)]
    [DataRow("map-academy", 1280, false, false)]
    [DataRow("map-garden", 960, false, false)]
    [DataRow("map-garden", 960, true, false)]
    [DataRow("map-academy", 1280, true, false)]
    [DataRow("map-continent", 1600, false, true)]
    public async Task DailyCraftsOnlyAfterSelectingSeasonAndMaximum(string initialMap, int width, bool insufficient, bool useReportedRecipe)
    {
        var replay = new Replay(initialMap, width, insufficient, useReportedRecipe);
        var runner = new StaminaCraftingRunner(replay, new ImageMatchingService(), replay, replay);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        var result = await runner.RunAsync(new(window, new(), new(), DateTimeOffset.Now),
            IndependentTaskSettings.CreateDefault(), _ => { }, CancellationToken.None);
        Assert.AreEqual("done", replay.Stage);
        Assert.AreEqual(insufficient ? "注意：普通体力不足，未制造赛季球" : "成功：已制造赛季球", result);
    }

    [TestMethod]
    [DataRow(2560)]
    [DataRow(2048)]
    [DataRow(1920)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    [DataRow(854)]
    public async Task DialogueAdvanceControlMatchesPlayingAndManualAutoAcrossResolutions(int width)
    {
        var images = new ImageMatchingService();
        var height = width * 9 / 16;
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = height, ClientOffsetX = 12, ClientOffsetY = 30 };

        string RequireScreenshot(params string[] parts)
        {
            var path = Path.Combine([SourceDirectory(), "LocalScreenshots", .. parts]);
            if (!File.Exists(path)) Assert.Inconclusive($"缺少本地回放图：{path}");
            return path;
        }

        // 正样本：炼金釜「|| 播放中 Tab」与关闭自动播放后的「▶ 自动 Tab」。
        foreach (var (label, path) in new[]
        {
            ("playing", RequireScreenshot("2026-11-18", "stamina-crafting", "dialogue-before-choices.png")),
            ("manual-auto", RequireScreenshot("2027-01-02", "auto-skip", "choices-manual.png"))
        })
        {
            using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(path, width, height, 12, 30);
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsTrue(await StaminaCraftingRunner.HasDialogueAdvanceControlAsync(screen, CancellationToken.None),
                $"{label} 应在 {width}×{height} 识别为可推进对话");
        }

        // 反例：大世界、过场动画、大地图、传送详情与炼金配方页不得误命中。
        foreach (var (label, path) in new[]
        {
            ("world-arrival", RequireScreenshot("2026-11-07", "stamina-crafting", "world-arrival.png")),
            ("world-interaction", RequireScreenshot("2026-11-18", "stamina-crafting", "world-interaction.png")),
            ("intro-animation", RequireScreenshot("2026-11-18", "stamina-crafting", "intro-animation.png")),
            ("map-garden", RequireScreenshot("2026-11-07", "stamina-crafting", "map-garden.png")),
            ("teleport", RequireScreenshot("2026-11-07", "stamina-crafting", "teleport.png")),
            ("basic-alchemy", RequireScreenshot("2026-11-25", "stamina-crafting", "basic-alchemy.png"))
        })
        {
            using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(path, width, height, 12, 30);
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsFalse(await StaminaCraftingRunner.HasDialogueAdvanceControlAsync(screen, CancellationToken.None),
                $"{label} 不应在 {width}×{height} 误判为对话控制");
        }
    }

    [TestMethod]
    [DataRow(1920)]
    [DataRow(1280)]
    public async Task DailyCraftsWhenDialogueAutoPlayIsOff(int width)
    {
        var replay = new Replay("map-garden", width, insufficient: false, useReportedRecipe: false, manualDialogue: true);
        var runner = new StaminaCraftingRunner(replay, new ImageMatchingService(), replay, replay);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        var result = await runner.RunAsync(new(window, new(), new(), DateTimeOffset.Now),
            IndependentTaskSettings.CreateDefault(), _ => { }, CancellationToken.None);
        Assert.AreEqual("done", replay.Stage);
        Assert.AreEqual("成功：已制造赛季球", result);
    }

    [TestMethod]
    [DataRow(2000)]
    [DataRow(1280)]
    [DataRow(960)]
    public async Task DailyCraftsFromRedSeasonBadgeAcrossResolutions(int width)
    {
        var replay = new Replay("map-garden", width, insufficient: false, useReportedRecipe: false, useRedBadgeRecipe: true);
        var runner = new StaminaCraftingRunner(replay, new ImageMatchingService(), replay, replay);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        var result = await runner.RunAsync(new(window, new(), new(), DateTimeOffset.Now),
            IndependentTaskSettings.CreateDefault(), _ => { }, CancellationToken.None);
        Assert.AreEqual("done", replay.Stage);
        Assert.AreEqual("成功：已制造赛季球", result);
    }

    [TestMethod]
    [DataRow(2560)]
    [DataRow(2048)]
    [DataRow(2000)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(1080)]
    [DataRow(960)]
    [DataRow(854)]
    public async Task MatchesDarkAndRedSeasonBadgeAndTimerAcrossResolutions(int width)
    {
        var images = new ImageMatchingService();
        var height = width * 9 / 16;
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = height, ClientOffsetX = 12, ClientOffsetY = 30 };
        var scale = Math.Min(width / 2048d, height / 1152d);

        string RequireScreenshot(params string[] parts)
        {
            var path = Path.Combine([SourceDirectory(), "LocalScreenshots", .. parts]);
            if (!File.Exists(path)) Assert.Inconclusive($"缺少本地回放图：{path}");
            return path;
        }

        // 1. 赛季临近结束时的红色角标原图（当前选中普通国王球，无赛季倒计时）。
        var redBadgePath = RequireScreenshot("2026-12-30", "stamina-crafting", "season-red-badge-stalled.jpg");
        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(redBadgePath, width, height, 12, 30))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            var badge = await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None);
            Assert.IsNotNull(badge, $"红角标应在 {width}×{height} 命中");
            Assert.AreEqual(693d, (badge.X - 12) / scale, 15d, $"红角标 X 偏移 @ {width}");
            Assert.AreEqual(469d, (badge.Y - 30) / scale, 15d, $"红角标 Y 偏移 @ {width}");
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None), $"未选中赛季球时不应命中倒计时 @ {width}");
        }

        // 遮去红色角标后，同页其余 12 颗咕噜球均不得误命中。
        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(redBadgePath, width, height, 12, 30, transform: mat =>
        {
            var sx = mat.Width / 2048d;
            var sy = mat.Height / 1152d;
            OpenCvSharp.Cv2.Rectangle(mat,
                new OpenCvSharp.Rect((int)Math.Round(678 * sx), (int)Math.Round(458 * sy), (int)Math.Round(55 * sx), (int)Math.Round(55 * sy)),
                new OpenCvSharp.Scalar(235, 240, 245), -1);
        }))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None), $"遮去红角标后不应误命中 @ {width}");
        }

        // 2. 常规深灰角标原图（覆盖不同列位与未选中/已选中状态）。
        var darkStalledPath = RequireScreenshot("2026-11-28", "stamina-crafting", "crafting-season-badge-stalled.png");
        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(darkStalledPath, width, height, 12, 30, transform: mat =>
        {
            using var client = new OpenCvSharp.Mat(mat, new OpenCvSharp.Rect(1, 31, 1600, 900));
            using var copy = client.Clone();
            copy.CopyTo(mat);
        }))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            var badge = await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None);
            Assert.IsNotNull(badge, $"深灰角标（1600×900 实拍）应在 {width}×{height} 命中");
            Assert.AreEqual(536d, (badge.X - 12) / scale, 15d, $"深灰角标 X 偏移 @ {width}");
            Assert.AreEqual(468d, (badge.Y - 30) / scale, 15d, $"深灰角标 Y 偏移 @ {width}");
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None));
        }

        var basicPath = RequireScreenshot("2026-11-25", "stamina-crafting", "basic-alchemy.png");
        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(basicPath, width, height, 12, 30))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNotNull(await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None), $"basic-alchemy 深灰角标 @ {width}");
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None), $"basic-alchemy 无倒计时 @ {width}");
        }

        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(basicPath, width, height, 12, 30, transform: mat =>
        {
            OpenCvSharp.Cv2.Rectangle(mat, new OpenCvSharp.Rect(678, 458, 55, 55), new OpenCvSharp.Scalar(235, 240, 245), -1);
        }))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None), $"遮去深灰角标后不应误命中 @ {width}");
        }

        // 3. 详情栏倒计时图标：常规黄色实拍 + 临期红色实拍 + 仅保留倒计时文字的反例。
        var selectedPath = RequireScreenshot("2026-11-07", "stamina-crafting", "season-selected.png");
        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(selectedPath, width, height, 12, 30))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNotNull(await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None), $"season-selected 角标 @ {width}");
            Assert.IsNotNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None), $"season-selected 黄色倒计时 @ {width}");
        }

        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(selectedPath, width, height, 12, 30, transform: mat =>
        {
            OpenCvSharp.Cv2.Rectangle(mat, new OpenCvSharp.Rect(835, 905, 36, 36), new OpenCvSharp.Scalar(48, 48, 45), -1);
        }))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None), $"遮去黄色倒计时图标后不应误命中文字 @ {width}");
        }

        var redSelectedPath = RequireScreenshot("2026-12-30", "stamina-crafting", "season-red-timer-selected.jpg");
        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(redSelectedPath, width, height, 12, 30))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNotNull(await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None), $"选中态红角标 @ {width}");
            var redTimer = await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None);
            Assert.IsNotNull(redTimer, $"临期红色倒计时实拍应在 {width}×{height} 命中");
            Assert.AreEqual(821d, (redTimer.X - 12) / scale, 15d, $"红色倒计时 X 偏移 @ {width}");
            Assert.AreEqual(914d, (redTimer.Y - 30) / scale, 15d, $"红色倒计时 Y 偏移 @ {width}");
            Assert.AreEqual(StaminaCraftingRunner.SeasonStaminaKind.Blue, StaminaCraftingRunner.DetectSeasonStaminaKind(frame, screen), $"临期红倒计时选中态蓝星体力 @ {width}");
        }

        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(redSelectedPath, width, height, 12, 30, transform: mat =>
        {
            var sx = mat.Width / 2048d;
            var sy = mat.Height / 1152d;
            OpenCvSharp.Cv2.Rectangle(mat,
                new OpenCvSharp.Rect((int)Math.Round(812 * sx), (int)Math.Round(905 * sy), (int)Math.Round(38 * sx), (int)Math.Round(38 * sy)),
                new OpenCvSharp.Scalar(43, 44, 42), -1);
        }))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None), $"遮去红色倒计时图标后不应误命中文字 @ {width}");
        }

        var blueStaminaPath = RequireScreenshot("2026-12-19", "stamina-crafting", "season-blue-stamina.jpg");
        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(blueStaminaPath, width, height, 12, 30))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNotNull(await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None), $"season-blue-stamina 角标 @ {width}");
            Assert.IsNotNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None), $"season-blue-stamina 倒计时 @ {width}");
        }

        // 4. 其他炼金页签（含家园烹饪的沙漏图标）不得误命中角标或赛季倒计时。
        foreach (var file in new[] { "convert-mark-selected-max-one.png", "pet-supplies.png", "cooking-pudding.png" })
        {
            var path = RequireScreenshot("2026-11-29", "stamina-crafting", file);
            using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(path, width, height, 12, 30);
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonBadgeAsync(screen, CancellationToken.None), $"{file} 不应误命中角标 @ {width}");
            Assert.IsNull(await StaminaCraftingRunner.FindSeasonTimerAsync(screen, CancellationToken.None), $"{file} 不应误命中倒计时 @ {width}");
        }
    }

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    public async Task SeasonPurpleStaminaFallbackSkipsCraftingWithAttention(int width)
    {
        var replay = new Replay("map-garden", width, insufficient: false, useReportedRecipe: false, purpleFallback: true);
        var runner = new StaminaCraftingRunner(replay, new ImageMatchingService(), replay, replay);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        var result = await runner.RunAsync(new(window, new(), new(), DateTimeOffset.Now),
            IndependentTaskSettings.CreateDefault(), _ => { }, CancellationToken.None);
        Assert.AreEqual("done", replay.Stage);
        Assert.AreEqual("注意：普通体力不足，未制造赛季球", result);
        Assert.AreEqual(DailyTaskOutcomeKind.Attention, DailyTaskOutcome.Classify(result));
    }

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    public void DetectsBlueAndPurpleSeasonStaminaAcrossResolutions(int width)
    {
        var images = new ImageMatchingService();
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        (string RelativePath, StaminaCraftingRunner.SeasonStaminaKind Expected)[] cases =
        [
            (Path.Combine("2026-12-19", "stamina-crafting", "season-blue-stamina.jpg"), StaminaCraftingRunner.SeasonStaminaKind.Blue),
            (Path.Combine("2026-12-19", "stamina-crafting", "season-purple-stamina-fallback.jpg"), StaminaCraftingRunner.SeasonStaminaKind.Purple),
            (Path.Combine("2026-12-19", "stamina-crafting", "season-recipe-switch-dialog.jpg"), StaminaCraftingRunner.SeasonStaminaKind.Unknown),
            (Path.Combine("2026-11-07", "stamina-crafting", "season-selected.png"), StaminaCraftingRunner.SeasonStaminaKind.Blue),
            (Path.Combine("2026-11-07", "stamina-crafting", "slider-maximum.png"), StaminaCraftingRunner.SeasonStaminaKind.Blue),
            (Path.Combine("2026-11-08", "stamina-crafting", "season-insufficient-stamina.png"), StaminaCraftingRunner.SeasonStaminaKind.Blue),
            (Path.Combine("2026-11-25", "stamina-crafting", "basic-alchemy.png"), StaminaCraftingRunner.SeasonStaminaKind.Purple),
            (Path.Combine("2026-11-29", "stamina-crafting", "convert-mark-selected-max-one.png"), StaminaCraftingRunner.SeasonStaminaKind.Blue)
        ];

        foreach (var (relativePath, expected) in cases)
        {
            var path = Path.Combine(SourceDirectory(), "LocalScreenshots", relativePath);
            if (!File.Exists(path)) Assert.Inconclusive($"缺少本地回放图：{path}");
            using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(path, width, width * 9 / 16, 12, 30);
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.AreEqual(expected, StaminaCraftingRunner.DetectSeasonStaminaKind(frame, screen), $"{relativePath} @ {width}");
        }
    }

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    public async Task ReadsCraftAndObtainedCountsWithOnnxOcrAcrossResolutions(int width)
    {
        var images = new ImageMatchingService();
        using var singleLine = new OnnxOcrSingleLineTextRecognitionBackend();
        var ocr = new TextRecognitionService([new OnnxOcrTextRecognitionBackend(singleLine)]);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };

        async Task AssertCraftCountAsync(string relativePath, bool isCondensedMark, int expected)
        {
            var path = Path.Combine(SourceDirectory(), "LocalScreenshots", relativePath);
            if (!File.Exists(path)) Assert.Inconclusive($"缺少本地回放图：{path}");
            using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(path, width, width * 9 / 16, 12, 30);
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsFalse(StaminaCraftingRunner.HasCraftResultBanner(frame, screen), $"{relativePath} 不应误判为结算界面");
            Assert.AreEqual(expected, await StaminaCraftingRunner.ReadCraftCountAsync(ocr, frame, screen, isCondensedMark, CancellationToken.None), $"{relativePath} @ {width}");
        }

        await AssertCraftCountAsync(Path.Combine("2026-11-07", "stamina-crafting", "slider-maximum.png"), isCondensedMark: false, 30);
        await AssertCraftCountAsync(Path.Combine("2026-12-19", "stamina-crafting", "season-blue-stamina.jpg"), isCondensedMark: false, 1);
        await AssertCraftCountAsync(Path.Combine("2026-11-29", "stamina-crafting", "convert-mark-selected-max-one.png"), isCondensedMark: true, 1);

        var resultOnePath = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-07", "stamina-crafting", "craft-result.png");
        var resultBonusPath = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-08", "stamina-crafting", "craft-result-bonus-61.png");
        if (!File.Exists(resultOnePath) || !File.Exists(resultBonusPath)) Assert.Inconclusive("缺少结算结果本地回放图。");

        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(resultOnePath, width, width * 9 / 16, 12, 30))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsTrue(StaminaCraftingRunner.HasCraftResultBanner(frame, screen), $"craft-result @ {width}");
            Assert.AreEqual(1, await StaminaCraftingRunner.ReadObtainedCountAsync(ocr, frame, screen, 1, CancellationToken.None), $"craft-result @ {width}");
            Assert.IsNull(await StaminaCraftingRunner.ReadObtainedCountAsync(ocr, frame, screen, 30, CancellationToken.None), "低于制造次数的结算读数应忽略");
        }

        using (var frame = FlowerSeedScreenRecognizerTests.LoadFixture(resultBonusPath, width, width * 9 / 16, 12, 30))
        {
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsTrue(StaminaCraftingRunner.HasCraftResultBanner(frame, screen), $"craft-result-bonus-61 @ {width}");
            Assert.AreEqual(61, await StaminaCraftingRunner.ReadObtainedCountAsync(ocr, frame, screen, 30, CancellationToken.None), $"craft-result-bonus-61 @ {width}");
        }
    }

    [TestMethod]
    [DataRow("map-academy", 1280, null, "成功：消耗 120 体力，合成 61 个赛季球（制造 30 次）")]
    [DataRow("map-continent", 2048, null, "成功：消耗 120 体力，制造 30 次赛季球")]
    [DataRow("map-continent", 1600, "convert-mark-selected-max-one", "成功：消耗 40 体力，合成 1 个凝练印记")]
    public async Task DailyCraftsReportsStaminaAndCountWithRealOcr(string initialMap, int width, string? firstMarkRecipe, string expected)
    {
        var replay = new Replay(initialMap, width, insufficient: false, useReportedRecipe: false, firstMarkRecipe: firstMarkRecipe);
        using var singleLine = new OnnxOcrSingleLineTextRecognitionBackend();
        var ocr = new TextRecognitionService([new OnnxOcrTextRecognitionBackend(singleLine)]);
        var runner = new StaminaCraftingRunner(replay, new ImageMatchingService(), replay, replay, ocr);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        var settings = firstMarkRecipe is null
            ? IndependentTaskSettings.CreateDefault()
            : new IndependentTaskSettings { StaminaCraftingProduct = StaminaCraftingProductKind.CondensedMark };
        var result = await runner.RunAsync(new(window, new(), new(), DateTimeOffset.Now), settings, _ => { }, CancellationToken.None);
        Assert.AreEqual("done", replay.Stage);
        Assert.AreEqual(expected, result);
    }

    [TestMethod]
    [DataRow("convert-purifying-potion", 1600, "注意：蜂蜜或体力不足，未制造凝练印记")]
    [DataRow("convert-mark-selected-max-one", 2048, "成功：已制造凝练印记")]
    [DataRow("convert-bright-mark-dust-selected", 1080, "成功：已制造凝练印记")]
    public async Task ConvertsOnlySelectedAvailableMark(string firstRecipe, int width, string expected)
    {
        var replay = new Replay("map-garden", width, false, false, firstRecipe);
        var runner = new StaminaCraftingRunner(replay, new ImageMatchingService(), replay, replay);
        var window = new CaptureTargetWindow { Hwnd = 1, ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        var settings = new IndependentTaskSettings { StaminaCraftingProduct = StaminaCraftingProductKind.CondensedMark };
        var result = await runner.RunAsync(new(window, new(), new(), DateTimeOffset.Now), settings, _ => { }, CancellationToken.None);
        Assert.AreEqual(expected, result);
        Assert.AreEqual("done", replay.Stage);
    }

    private static string SourceDirectory([System.Runtime.CompilerServices.CallerFilePath] string path = "")
        => Path.GetDirectoryName(path)!;

    private sealed class Replay(string initialMap, int width, bool insufficient, bool useReportedRecipe, string? firstMarkRecipe = null, bool purpleFallback = false, bool useRedBadgeRecipe = false, bool manualDialogue = false) : IScreenCaptureService, IMouseInputService, IKeyboardInputService
    {
        public string Stage = "start";
        private int _frames;
        private bool _resultCloseSent;
        private CapturedFrame? _staticResult;
        private bool _walkingKeyDown;
        private readonly Stopwatch _resultWait = new();

        public CapturedFrame Capture(CaptureTargetWindow window, CaptureMethod method)
        {
            // 识别间隔约 0.12 秒：普通界面 5 秒、等结算的界面 20 秒内没有推进视为停滞。
            Assert.IsTrue(++_frames < (Stage is "skip-craft" or "craft-result" or "exit-recipe" ? 160 : 40), $"流程停在 {Stage}");
            if (Stage == "craft-result" && _staticResult is not null) return _staticResult.AddReference();
            var name = Stage switch
            {
                "start" or "done" => "world-arrival",
                "open" => initialMap,
                "options" => "map-options",
                "garden" => "garden-cauldron-marked",
                // F 交互后先保留一帧没有跳过或播放中提示的画面，期间应等待。
                "intro-animation" when _frames == 1 => "world-interaction",
                "season-selected" when _frames == 1 => "recipe-list-marked",
                "slider-maximum" when _frames == 1 => "season-selected",
                "skip-craft" when _frames <= 2 => "slider-maximum",
                "skip-craft" => "legendary-skip",
                "exit-recipe" when firstMarkRecipe != null => "convert-purifying-potion",
                "exit-recipe" => "basic-alchemy",
                "exit-dialogue" => "choices",
                _ => Stage
            };
            if (Stage == "skip-craft" && _frames == 3) _resultWait.Restart();
            var path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-07", "stamina-crafting", name + ".png");
            if (name.StartsWith("convert-", StringComparison.Ordinal) || name == "basic-ball")
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-29", "stamina-crafting", name + ".png");
            if (name is "world-interaction" or "intro-animation" or "dialogue-before-choices" or "choices")
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-18", "stamina-crafting", name + ".png");
            if (name == "season-selected" && insufficient)
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-08", "stamina-crafting", "season-insufficient-stamina.png");
            if (name == "season-selected" && purpleFallback)
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-12-19", "stamina-crafting", "season-purple-stamina-fallback.jpg");
            if (name == "craft-result" && initialMap != "map-continent")
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-08", "stamina-crafting", "craft-result-bonus-61.png");
            if (name == "basic-alchemy")
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-25", "stamina-crafting", name + ".png");
            var useReportedFrame = useReportedRecipe && name is "recipe-list-marked" or "basic-alchemy";
            if (useReportedFrame)
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-11-28", "stamina-crafting", "crafting-season-badge-stalled.png");
            var useRedBadgeFrame = useRedBadgeRecipe && name is "recipe-list-marked" or "basic-alchemy";
            if (useRedBadgeFrame)
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-12-30", "stamina-crafting", "season-red-badge-stalled.jpg");
            if (useRedBadgeRecipe && name == "slider-maximum")
                path = Path.Combine(SourceDirectory(), "LocalScreenshots", "2026-12-30", "stamina-crafting", "season-red-timer-selected.jpg");
            if (name == "legendary-skip") path = Path.Combine(SourceDirectory(), "Fixtures", name + ".png");
            if (!File.Exists(path)) Assert.Inconclusive($"缺少本地回放图：{path}");
            var frame = FlowerSeedScreenRecognizerTests.LoadFixture(path, width, width * 9 / 16, 12, 30, transform: mat =>
            {
                if (manualDialogue && name == "dialogue-before-choices")
                {
                    var manualPath = Path.Combine(SourceDirectory(), "LocalScreenshots", "2027-01-02", "auto-skip", "choices-manual.png");
                    if (!File.Exists(manualPath)) Assert.Inconclusive($"缺少本地回放图：{manualPath}");
                    using var manual = OpenCvSharp.Cv2.ImRead(manualPath, OpenCvSharp.ImreadModes.Color);
                    var topRight = new OpenCvSharp.Rect(1718, 0, 290, 148);
                    using var src = new OpenCvSharp.Mat(manual, topRight);
                    using var dst = new OpenCvSharp.Mat(mat, topRight);
                    src.CopyTo(dst);
                }
                if (!useRedBadgeFrame && (useReportedFrame || name == "recipe-list-marked"))
                {
                    var clientArea = useReportedFrame ? new OpenCvSharp.Rect(1, 31, 1600, 900) : new OpenCvSharp.Rect(2, 45, 2048, 1152);
                    using var client = new OpenCvSharp.Mat(mat, clientArea);
                    using var copy = client.Clone();
                    copy.CopyTo(mat);
                    if (initialMap == "map-academy")
                    {
                        // 将赛季角标所在卡片从第三行第三列换到第一行第一列。
                        using var from = new OpenCvSharp.Mat(mat, new OpenCvSharp.Rect(584, 460, 146, 146));
                        using var to = new OpenCvSharp.Mat(mat, new OpenCvSharp.Rect(271, 151, 146, 146));
                        using var original = to.Clone();
                        from.CopyTo(to);
                        original.CopyTo(from);
                    }
                }
            });
            if (initialMap == "map-garden" && Stage == "craft-result") _staticResult = frame.AddReference();
            return frame;
        }

        public async Task SendSequenceAsync(nint hwnd, string key, KeyboardInputOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (key == "W")
            {
                Assert.AreEqual("world-arrival", Stage);
                Assert.AreEqual(Timeout.Infinite, options?.HoldDurationMs);
                _walkingKeyDown = true;
                Advance("world-interaction");
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                finally
                {
                    _walkingKeyDown = false;
                }
                return;
            }
            if (key == "F") Assert.IsFalse(_walkingKeyDown, "交互前必须先松开行走键 W");
            // 首次空格只补全当前句，仍需识别播放中后再次推进。
            if (Stage == "dialogue-before-choices" && key == "Space" && _frames == 1)
                return;
            if (Stage is "skip-craft" or "craft-result" && key == "Esc")
            {
                Assert.IsTrue(_resultWait.Elapsed >= TimeSpan.FromSeconds(3), "制造按钮消失后或前次 ESC 后需等待结算。");
                _resultWait.Restart();
            }
            // 模拟结算动画尚未接受第一次关闭输入。
            if (initialMap == "map-garden" && Stage == "craft-result" && key == "Esc" && !_resultCloseSent)
            {
                _resultCloseSent = true;
                return;
            }
            if (Stage == "craft-result") _staticResult?.Dispose();
            Advance((Stage, key) switch
            {
                ("start", "M") => "open",
                ("world-interaction", "F") => "intro-animation",
                ("intro-animation", "Esc") when _frames > 1 => "dialogue-before-choices",
                ("dialogue-before-choices", "Space") => "choices",
                ("skip-craft", "Esc") => "craft-result",
                ("choices", "1") => firstMarkRecipe == null ? "recipe-list-marked" : "basic-ball",
                ("craft-result", "Esc") => "exit-recipe",
                ("exit-dialogue", "Esc") => "done",
                _ => throw new AssertFailedException($"{Stage} 意外按键 {key}")
            });
        }

        public Task ClickAsync(nint hwnd, int x, int y, KeyboardInputMethod method, CancellationToken cancellationToken)
        {
            if (Stage == "slider-maximum") Assert.IsTrue(_frames > 1);
            var (next, cx, cy) = Stage switch
            {
                "basic-ball" => (firstMarkRecipe!, 173, 516),
                "convert-bright-mark-dust-selected" => ("convert-mark-selected-max-one", 342, 210),
                "convert-mark-selected-max-one" => ("skip-craft", 1800, 1080),
                "convert-gray-mark-potion-selected" => ("exit-dialogue", 1900, 59),
                "open" when initialMap == "map-continent" => ("options", 333, 1074),
                "open" when initialMap == "map-academy" => ("options", 300, 1074),
                "options" => ("garden", 237, 914),
                "open" or "garden" => ("teleport", 813, 550),
                "teleport" => ("world-arrival", 1634, 1085),
                "recipe-list-marked" when useReportedRecipe => ("season-selected", 505, 528),
                "recipe-list-marked" when initialMap == "map-academy" => ("season-selected", 345, 219),
                "recipe-list-marked" => ("season-selected", 658, 528),
                "slider-maximum" => ("skip-craft", 1800, 1080),
                "season-selected" when insufficient || purpleFallback => ("exit-dialogue", 1900, 59),
                "exit-recipe" => ("exit-dialogue", 1900, 59),
                _ => throw new AssertFailedException($"{Stage} 意外点击")
            };
            CheckPoint(x, y, cx, cy);
            Advance(next);
            return Task.CompletedTask;
        }

        public Task PressAtCurrentPositionAsync(nint hwnd, int holdMs, KeyboardInputMethod method, CancellationToken token, int lookDownDistance = 0) => throw new NotSupportedException();
        public Task MoveVerticallyAsync(nint hwnd, int distance, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public Task DragAsync(nint hwnd, int x, int y, int endX, int endY, KeyboardInputMethod method, CancellationToken cancellationToken)
        {
            Assert.IsFalse(insufficient || purpleFallback, "普通体力不足或自动切到紫星体力时不应拖动滑块。");
            Assert.AreEqual("season-selected", Stage);
            Assert.IsTrue(_frames > 1);
            CheckPoint(x, y, 1239, 1021);
            CheckPoint(endX, endY, 1579, 1021);
            Advance("slider-maximum");
            return Task.CompletedTask;
        }

        private void CheckPoint(int x, int y, int referenceX, int referenceY)
        {
            Assert.AreEqual(referenceX, x * 2048d / width, 12, Stage);
            Assert.AreEqual(referenceY, y * 2048d / width, 12, Stage);
        }

        private void Advance(string next) { Stage = next; _frames = 0; }
        public bool IsWindowAvailable(nint hwnd) => true;
        public bool IsWindowForeground(nint hwnd) => true;
        public bool RequiresForeground(KeyboardInputMethod method) => true;
        public void EnsureReady(KeyboardInputMethod method) { }
        public void Release(CaptureTargetWindow window, CaptureMethod method) { }
        public Task ScrollAsync(nint hwnd, int x, int y, int delta, KeyboardInputMethod method, CancellationToken token)
        {
            Assert.AreEqual("convert-purifying-potion", Stage);
            Assert.IsTrue(delta < 0);
            CheckPoint(x, y, 650, 500);
            Advance("convert-gray-mark-potion-selected");
            return Task.CompletedTask;
        }
        public Task ScrollAtCurrentPositionAsync(nint hwnd, int delta, KeyboardInputMethod method, CancellationToken token) => throw new NotSupportedException();
        public bool TryParseSequence(string sequence, out IReadOnlyList<KeyStroke> keys, out string error) => throw new NotSupportedException();
        public Task SendSequenceAsync(nint hwnd, IReadOnlyList<KeyStroke> keys, KeyboardInputOptions? options, CancellationToken token) => throw new NotSupportedException();
    }
}
