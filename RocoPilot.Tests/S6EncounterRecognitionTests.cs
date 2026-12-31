using System.Diagnostics;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;
using RocoPilot.Configuration;
using RocoPilot.Contracts.Services;
using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Services;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.RuntimeTasks;
using RocoPilot.Services.TextRecognition;
using RocoPilot.Services.TextRecognition.Backends;

namespace RocoPilot.Tests;

[TestClass]
public sealed class S6EncounterRecognitionTests
{
    public TestContext TestContext { get; set; } = null!;

    private static readonly (int Width, int Height)[] SixteenByNineResolutions =
    [
        (854, 480),
        (960, 540),
        (1024, 576),
        (1280, 720),
        (1600, 900),
        (1920, 1080),
        (2048, 1152),
        (2560, 1440)
    ];

    [TestMethod]
    [DataRow("酸涩的记忆", "酸涩的记忆", EncounterBloodlineKind.WuRan)]
    [DataRow("酸涩的记忆 43级", "酸涩的记忆", EncounterBloodlineKind.WuRan)]
    [DataRow("奇妙的记忆", "奇妙的记忆", EncounterBloodlineKind.QiYi)]
    [DataRow("美好的记忆", "美好的记忆", EncounterBloodlineKind.NormalOrHunXue)]
    [DataRow("美好 的记忆", "美好的记忆", EncounterBloodlineKind.NormalOrHunXue)]
    [DataRow("难以忘却的记忆", "难以忘却的记忆", EncounterBloodlineKind.Unrecognized)]
    [DataRow("忘却的记忆", "难以忘却的记忆", EncounterBloodlineKind.Unrecognized)]
    public void CloudMemoryParserMapsKnownCloudsToExpectedBloodlines(
        string text,
        string expectedCanonicalName,
        EncounterBloodlineKind expectedBloodline)
    {
        Assert.IsTrue(S6CloudMemoryRecognition.TryParse(text, out var match), $"未能解析：{text}");
        Assert.AreEqual(expectedCanonicalName, match.CanonicalName);
        Assert.AreEqual(expectedBloodline, match.Bloodline);
        Assert.IsTrue(S6CloudMemoryRecognition.IsPlaceholderName(text));
    }

    [TestMethod]
    [DataRow("记忆石")]
    [DataRow("果冻")]
    [DataRow("月牙雪熊")]
    [DataRow("咔咔羽毛")]
    [DataRow("雪灵兽")]
    [DataRow("烈钻鸟")]
    [DataRow("")]
    [DataRow("   ")]
    public void CloudMemoryParserDoesNotMisclassifyRealSpiritsIncludingJiYiShi(string text)
    {
        Assert.IsFalse(S6CloudMemoryRecognition.TryParse(text, out _), $"误识别真实精灵：{text}");
        Assert.IsFalse(S6CloudMemoryRecognition.IsPlaceholderName(text), $"误过滤真实精灵：{text}");
    }

    [TestMethod]
    public void CloudMemoryPlaceholderFilterCatchesPartialSuffixesWithoutBlockingRealSpirits()
    {
        Assert.IsTrue(S6CloudMemoryRecognition.IsPlaceholderName("未知的记忆"));
        Assert.IsFalse(S6CloudMemoryRecognition.IsPlaceholderName("记忆石"));
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    public async Task ShinyBannerIconMatchesAcrossResolutionsOffsetsAndPositionsWhileRejectingNonShinyFrames()
    {
        var screenshotDir = Path.Combine(Root(), "RocoPilot.Tests", "LocalScreenshots", "2026-12-31", "s6-encounter");
        var positivePath = Path.Combine(screenshotDir, "s6-meihao-shiny-relieved-banner-and-skill.png");
        if (!File.Exists(positivePath))
        {
            Assert.Inconclusive($"缺少本地 S6 截图素材：{positivePath}");
        }

        var negativeNames = new[]
        {
            "s6-suanse-shield-battle.png",
            "s6-suanse-relieved-guodong.png",
            "s6-qimiao-shield-battle.png",
            "s6-qimiao-relieved-snowbear.png",
            "s6-meihao-relieved-normal-kaka.png",
            "s6-meihao-relieved-normal-blood-kaka.png",
            "s6-meihao-relieved-ice-hybrid-kaka-capture.png",
            "s6-meihao-shiny-shield-battle.png",
            "s6-meihao-shiny-overhead-badge-only.png",
            "s6-box-ice-hybrid-kaka-detail.png"
        };

        var config = LoadRegionConfig("2048x1152.json");
        var matcher = new ImageMatchingService();
        var recognizer = new RuntimeFrameRecognizer(matcher, new TextRecognitionService([]), new NoopOverlay());

        using var positiveNative = FlowerSeedScreenRecognizerTests.LoadFixture(positivePath);
        // 构造 6V（极靠左 X=505）与 0V（极靠右 X=910）的横幅图标位移样本，验证不同词条长度下全条带搜索鲁棒性。
        using var shiftedLeft6V = CreateShiftedShinyBannerFrame(positiveNative, targetX: 505);
        using var shiftedRight0V = CreateShiftedShinyBannerFrame(positiveNative, targetX: 910);

        var negatives = negativeNames
            .Select(name => Path.Combine(screenshotDir, name))
            .Where(File.Exists)
            .Select(path => (Name: Path.GetFileName(path), Frame: FlowerSeedScreenRecognizerTests.LoadFixture(path)))
            .ToList();

        try
        {
            var probeOptions = new ImageMatchOptions
            {
                Algorithm = RuntimeTaskService.ShinyBannerIconMatchOptions.Algorithm,
                MinimumScore = 1.0,
                ScaleTolerance = RuntimeTaskService.ShinyBannerIconMatchOptions.ScaleTolerance,
                AlphaThreshold = RuntimeTaskService.ShinyBannerIconMatchOptions.AlphaThreshold,
                SearchStep = 1
            };

            var minPositiveScore = 1.0;
            var maxNegativeScore = 0.0;
            var worstNegative = string.Empty;
            var bannerRegion = config.Regions.Single(r => r.Id == RecognitionRegionIds.BattleShinyBanner);

            foreach (var (width, height) in SixteenByNineResolutions)
            {
                foreach (var (offsetX, offsetY) in new[] { (0, 0), (12, 30) })
                {
                    var window = new CaptureTargetWindow
                    {
                        ClientWidth = width,
                        ClientHeight = height,
                        ClientOffsetX = offsetX,
                        ClientOffsetY = offsetY
                    };
                    var state = new RuntimeTaskState(window, config, new RuntimeTaskStartOptions(), DateTimeOffset.Now);

                    foreach (var (label, source) in new[]
                    {
                        ("real-3v", positiveNative),
                        ("shifted-6v-left", shiftedLeft6V),
                        ("shifted-0v-right", shiftedRight0V)
                    })
                    {
                        using var resized = ResizeAndPad(source, width, height, offsetX, offsetY);
                        var frameRegion = RocoPilot.Services.Recognition.RecognitionRegionImageHelper.ToFrameRegion(
                            bannerRegion, resized, window, config);
                        Assert.IsTrue(
                            RuntimeTaskService.TryGetShinyBannerCandidateRegion(resized, frameRegion, out var candidateRegion),
                            $"颜色预筛误拒正样本：{label} @ {width}x{height} offset=({offsetX},{offsetY})");

                        var templatePath = RuntimeFrameRecognizer.GetResolutionTemplatePath(
                            config, RuntimeTaskService.ShinyBannerIconTemplateName);
                        var scaledOptions = RuntimeFrameRecognizer.CreateScaledImageMatchOptions(
                            RuntimeTaskService.ShinyBannerIconMatchOptions, resized, window, config);
                        var prodResult = await matcher.MatchAsync(
                            resized,
                            candidateRegion,
                            templatePath,
                            scaledOptions,
                            CancellationToken.None);
                        minPositiveScore = Math.Min(minPositiveScore, prodResult.Score);
                        Assert.IsTrue(
                            prodResult.IsMatch,
                            $"正样本未命中：{label} @ {width}x{height} offset=({offsetX},{offsetY}) score={prodResult.Score:F4}");
                    }

                    // 负样本在原生与代表性分辨率下全量校验，同时在所有分辨率下校验最关键的 3 个非异色横幅。
                    foreach (var (negName, negFrame) in negatives)
                    {
                        if (offsetX != 0 && negName is not ("s6-suanse-relieved-guodong.png" or "s6-meihao-relieved-normal-kaka.png" or "s6-meihao-shiny-overhead-badge-only.png"))
                        {
                            continue;
                        }

                        using var resizedNeg = ResizeAndPad(negFrame, width, height, offsetX, offsetY);
                        var negResult = await recognizer.MatchRuntimeTemplateResultAsync(
                            state,
                            resizedNeg,
                            [RecognitionRegionIds.BattleShinyBanner],
                            RuntimeTaskService.ShinyBannerIconTemplateName,
                            probeOptions,
                            CancellationToken.None);
                        if (negResult.Score > maxNegativeScore)
                        {
                            maxNegativeScore = negResult.Score;
                            worstNegative = $"{negName} @ {width}x{height} ({offsetX},{offsetY})";
                        }

                        Assert.IsLessThan(
                            RuntimeTaskService.ShinyBannerIconMatchThreshold,
                            negResult.Score,
                            $"负样本误命中：{negName} @ {width}x{height} offset=({offsetX},{offsetY}) score={negResult.Score:F4}");
                    }
                }
            }

            // 性能基准：预热模板缓存后，实测完整生产路径（预筛收窄 + OpenCV）的正/负帧耗时，以及绕过预筛的最坏 3 档 OpenCV 耗时。
            foreach (var (width, height) in new[] { (2048, 1152), (1280, 720) })
            {
                var window = new CaptureTargetWindow { ClientWidth = width, ClientHeight = height };
                var state = new RuntimeTaskState(window, config, new RuntimeTaskStartOptions(), DateTimeOffset.Now);
                using var posFrame = ResizeAndPad(positiveNative, width, height, 0, 0);
                using var negFrame = ResizeAndPad(negatives.First(x => x.Name == "s6-suanse-relieved-guodong.png").Frame, width, height, 0, 0);
                var posFrameRegion = RocoPilot.Services.Recognition.RecognitionRegionImageHelper.ToFrameRegion(
                    bannerRegion, posFrame, window, config);
                var negFrameRegion = RocoPilot.Services.Recognition.RecognitionRegionImageHelper.ToFrameRegion(
                    bannerRegion, negFrame, window, config);
                var templatePath = RuntimeFrameRecognizer.GetResolutionTemplatePath(
                    config, RuntimeTaskService.ShinyBannerIconTemplateName);
                var scaledOptions = RuntimeFrameRecognizer.CreateScaledImageMatchOptions(
                    RuntimeTaskService.ShinyBannerIconMatchOptions, posFrame, window, config);

                // 预热
                Assert.IsTrue(RuntimeTaskService.TryGetShinyBannerCandidateRegion(posFrame, posFrameRegion, out var warmCandidate));
                await matcher.MatchAsync(posFrame, warmCandidate, templatePath, scaledOptions, CancellationToken.None);
                await recognizer.MatchRuntimeTemplateResultAsync(state, negFrame, [RecognitionRegionIds.BattleShinyBanner],
                    RuntimeTaskService.ShinyBannerIconTemplateName, RuntimeTaskService.ShinyBannerIconMatchOptions, CancellationToken.None);

                var posTimes = new List<double>();
                var negFastTimes = new List<double>();
                var negWorstTimes = new List<double>();
                for (var i = 0; i < 30; i++)
                {
                    var t0 = Stopwatch.GetTimestamp();
                    if (RuntimeTaskService.TryGetShinyBannerCandidateRegion(posFrame, posFrameRegion, out var posCand))
                    {
                        await matcher.MatchAsync(posFrame, posCand, templatePath, scaledOptions, CancellationToken.None);
                    }
                    posTimes.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);

                    var tFast = Stopwatch.GetTimestamp();
                    if (RuntimeTaskService.TryGetShinyBannerCandidateRegion(negFrame, negFrameRegion, out var negCand))
                    {
                        await matcher.MatchAsync(negFrame, negCand, templatePath, scaledOptions, CancellationToken.None);
                    }
                    negFastTimes.Add(Stopwatch.GetElapsedTime(tFast).TotalMilliseconds);

                    var t1 = Stopwatch.GetTimestamp();
                    await recognizer.MatchRuntimeTemplateResultAsync(state, negFrame, [RecognitionRegionIds.BattleShinyBanner],
                        RuntimeTaskService.ShinyBannerIconTemplateName, RuntimeTaskService.ShinyBannerIconMatchOptions, CancellationToken.None);
                    negWorstTimes.Add(Stopwatch.GetElapsedTime(t1).TotalMilliseconds);
                }

                posTimes.Sort();
                negFastTimes.Sort();
                negWorstTimes.Sort();
                TestContext.WriteLine(
                    $"Latency {width}x{height}: pos(prod) median={posTimes[15]:F2}ms p95={posTimes[28]:F2}ms | neg(prod) median={negFastTimes[15]:F2}ms p95={negFastTimes[28]:F2}ms | neg(worst full-strip) median={negWorstTimes[15]:F2}ms p95={negWorstTimes[28]:F2}ms");
            }

            TestContext.WriteLine(
                $"Score separation: minPositive={minPositiveScore:F4}, maxNegative={maxNegativeScore:F4} ({worstNegative}), threshold={RuntimeTaskService.ShinyBannerIconMatchThreshold:F2}, margin={minPositiveScore - maxNegativeScore:F4}");
            Assert.IsGreaterThan(0.10, minPositiveScore - maxNegativeScore, "正负样本得分间距过小");
        }
        finally
        {
            foreach (var (_, frame) in negatives)
            {
                frame.Dispose();
            }
        }
    }

    [TestMethod]
    [TestCategory("LocalScreenshots")]
    public async Task CloudNameOcrRecognizesS6CloudsAndDistinguishesRelievedSpirits()
    {
        var screenshotDir = Path.Combine(Root(), "RocoPilot.Tests", "LocalScreenshots", "2026-12-31", "s6-encounter");
        var suansePath = Path.Combine(screenshotDir, "s6-suanse-shield-hud.png");
        var qimiaoPath = Path.Combine(screenshotDir, "s6-qimiao-shield-hud.png");
        var meihaoPath = Path.Combine(screenshotDir, "s6-meihao-shiny-shield-battle.png");
        var relievedGuodongPath = Path.Combine(screenshotDir, "s6-suanse-relieved-guodong.png");
        var relievedShinyPath = Path.Combine(screenshotDir, "s6-meihao-shiny-relieved-banner-and-skill.png");
        if (!File.Exists(suansePath) || !File.Exists(qimiaoPath) || !File.Exists(meihaoPath))
        {
            Assert.Inconclusive($"缺少本地 S6 截图素材：{screenshotDir}");
        }

        var config = LoadRegionConfig("2048x1152.json");
        var window = new CaptureTargetWindow { ClientWidth = 2048, ClientHeight = 1152 };
        var state = new RuntimeTaskState(window, config, new RuntimeTaskStartOptions(), DateTimeOffset.Now);
        using var backend = new OnnxOcrSingleLineTextRecognitionBackend();
        await backend.PrewarmAsync();
        var recognizer = new RuntimeFrameRecognizer(
            new ImageMatchingService(),
            new TextRecognitionService([new OnnxOcrTextRecognitionBackend(backend)]),
            new NoopOverlay());

        using var suanseFrame = FlowerSeedScreenRecognizerTests.LoadFixture(suansePath);
        var suanseText = await recognizer.RecognizeRegionTextAsync(state, suanseFrame, [RecognitionRegionIds.BattleEnemyName], CancellationToken.None);
        TestContext.WriteLine($"s6-suanse-shield-hud OCR: {suanseText}");
        Assert.IsTrue(S6CloudMemoryRecognition.TryParse(suanseText, out var suanseMatch), $"未识别酸涩的记忆：{suanseText}");
        Assert.AreEqual(EncounterBloodlineKind.WuRan, suanseMatch.Bloodline);

        using var qimiaoFrame = FlowerSeedScreenRecognizerTests.LoadFixture(qimiaoPath);
        var qimiaoText = await recognizer.RecognizeRegionTextAsync(state, qimiaoFrame, [RecognitionRegionIds.BattleEnemyName], CancellationToken.None);
        TestContext.WriteLine($"s6-qimiao-shield-hud OCR: {qimiaoText}");
        Assert.IsTrue(S6CloudMemoryRecognition.TryParse(qimiaoText, out var qimiaoMatch), $"未识别奇妙的记忆：{qimiaoText}");
        Assert.AreEqual(EncounterBloodlineKind.QiYi, qimiaoMatch.Bloodline);

        using var meihaoFrame = FlowerSeedScreenRecognizerTests.LoadFixture(meihaoPath);
        var meihaoText = await recognizer.RecognizeRegionTextAsync(state, meihaoFrame, [RecognitionRegionIds.BattleEnemyName], CancellationToken.None);
        TestContext.WriteLine($"s6-meihao-shiny-shield-battle OCR: {meihaoText}");
        Assert.IsTrue(S6CloudMemoryRecognition.TryParse(meihaoText, out var meihaoMatch), $"未识别美好的记忆：{meihaoText}");
        Assert.AreEqual(EncounterBloodlineKind.NormalOrHunXue, meihaoMatch.Bloodline);

        if (File.Exists(relievedGuodongPath))
        {
            using var guodongFrame = FlowerSeedScreenRecognizerTests.LoadFixture(relievedGuodongPath);
            var guodongText = await recognizer.RecognizeRegionTextAsync(state, guodongFrame, [RecognitionRegionIds.BattleEnemyName], CancellationToken.None);
            TestContext.WriteLine($"s6-suanse-relieved-guodong OCR: {guodongText}");
            Assert.IsFalse(S6CloudMemoryRecognition.IsPlaceholderName(guodongText));
        }

        if (File.Exists(relievedShinyPath))
        {
            using var shinyFrame = FlowerSeedScreenRecognizerTests.LoadFixture(relievedShinyPath);
            var shinyText = await recognizer.RecognizeRegionTextAsync(state, shinyFrame, [RecognitionRegionIds.BattleEnemyName], CancellationToken.None);
            TestContext.WriteLine($"s6-meihao-shiny-relieved-banner-and-skill OCR: {shinyText}");
            Assert.IsFalse(S6CloudMemoryRecognition.IsPlaceholderName(shinyText));
        }
    }

    private static CapturedFrame CreateShiftedShinyBannerFrame(CapturedFrame source, int targetX)
    {
        var pixels = (byte[])source.Pixels.Clone();
        const int srcX = 648;
        const int srcY = 160;
        const int copyW = 64;
        const int copyH = 55;
        var stride = source.Width * 4;
        for (var row = 0; row < copyH; row++)
        {
            var y = srcY + row;
            // 用右侧纯白横幅背景覆盖原位置，避免同时存在两个图标
            Buffer.BlockCopy(source.Pixels, y * stride + 585 * 4, pixels, y * stride + srcX * 4, copyW * 4);
            // 将异色图标整体平移到目标 X（模拟 6V 极靠左或 0V 极靠右）
            Buffer.BlockCopy(source.Pixels, y * stride + srcX * 4, pixels, y * stride + targetX * 4, copyW * 4);
        }

        return new CapturedFrame(source.Width, source.Height, pixels);
    }

    private static CapturedFrame ResizeAndPad(CapturedFrame source, int width, int height, int offsetX, int offsetY)
    {
        using var srcMat = Mat.FromPixelData(source.Height, source.Width, MatType.CV_8UC4, source.Pixels);
        using var resized = new Mat();
        Cv2.Resize(srcMat, resized, new Size(width, height), 0, 0,
            width < source.Width ? InterpolationFlags.Area : InterpolationFlags.Cubic);

        var outWidth = width + offsetX * 2;
        var outHeight = height + offsetY + offsetX;
        using var canvas = new Mat(outHeight, outWidth, MatType.CV_8UC4, new Scalar(24, 24, 24, 255));
        using var roi = new Mat(canvas, new Rect(offsetX, offsetY, width, height));
        resized.CopyTo(roi);

        var bytes = new byte[outWidth * outHeight * 4];
        System.Runtime.InteropServices.Marshal.Copy(canvas.Data, bytes, 0, bytes.Length);
        return new CapturedFrame(outWidth, outHeight, bytes);
    }

    private static RecognitionRegionConfig LoadRegionConfig(string fileName) =>
        JsonSerializer.Deserialize<RecognitionRegionConfig>(
            File.ReadAllText(Path.Combine(Root(), "RocoPilot", "Configuration", "RecognitionRegions", fileName)),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string path = "") =>
        Path.GetDirectoryName(Path.GetDirectoryName(path))!;

    private sealed class NoopOverlay : IRecognitionOverlayService
    {
        public void Show(RuntimeTaskState state, RecognitionRegionConfig? config = null) { }
        public void ShowOcrResult(string id, string text) { }
        public void ShowImageMatchResult(string id, double score) { }
        public void Hide() { }
    }
}
