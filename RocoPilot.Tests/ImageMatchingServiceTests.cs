using Microsoft.VisualStudio.TestTools.UnitTesting;

using OpenCvSharp;

using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Recognition;
using RocoPilot.Services.ImageMatching;

namespace RocoPilot.Tests;

[TestClass]
public sealed class ImageMatchingServiceTests
{
    [TestMethod]
    public async Task ScaleSearchFindsBothTitlesWithoutCountingDifferentScalesTwice()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "flower-seed-manual-1080p.png");
        if (!File.Exists(path)) Assert.Inconclusive("缺少本地截图素材，请按 SCREENSHOT_TESTING.md 放置素材后重新构建。");
        using var screenshot = Cv2.ImRead(path);
        using var title = new Mat(screenshot, new Rect(180, 10, 135, 45));
        using var canvas = new Mat(65, 340, MatType.CV_8UC3, Scalar.All(240));
        foreach (var x in new[] { 10, 180 })
        {
            using var target = new Mat(canvas, new Rect(x, 10, title.Width, title.Height));
            title.CopyTo(target);
        }
        using var bgra = new Mat();
        Cv2.CvtColor(canvas, bgra, ColorConversionCodes.BGR2BGRA);
        var pixels = new byte[bgra.Width * bgra.Height * 4];
        System.Runtime.InteropServices.Marshal.Copy(bgra.Data, pixels, 0, pixels.Length);
        using var frame = new CapturedFrame(bgra.Width, bgra.Height, pixels);
        var service = new ImageMatchingService();
        var area = new RecognitionRegion { Width = frame.Width, Height = frame.Height };
        var options = new ImageMatchOptions { TemplateScaleX = .9375, TemplateScaleY = .9375, MinimumScore = .90 };

        var result = await service.FindMatchesAsync(frame, area, "2048x1152/flower-seed/manual-header.png", 8, options);

        Assert.HasCount(2, result.Matches);
        CollectionAssert.AreEquivalent(new[] { 17, 187 }, result.Matches.Select(match => match.X).ToArray());
        Assert.IsTrue(result.Matches.All(match => match.Width == 119 && match.Height == 26));
        Array.Clear(pixels);
        Assert.IsFalse((await service.MatchAsync(frame, area, "2048x1152/flower-seed/manual-header.png", options)).IsMatch);
    }

    [TestMethod]
    public async Task OpenCvMatchingLocatesTemplateAndRespectsAlphaMask()
    {
        var fixture = CreateFixture([(3, 2)]);
        try
        {
            var service = new ImageMatchingService();

            var result = await service.MatchAsync(
                fixture.Frame,
                fixture.Region,
                fixture.TemplatePath,
                new ImageMatchOptions
                {
                    MinimumScore = 0.99
                });

            Assert.IsTrue(result.IsMatch);
            Assert.AreEqual(3, result.X);
            Assert.AreEqual(2, result.Y);
            Assert.IsGreaterThanOrEqualTo(0.999, result.Score);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [TestMethod]
    public async Task OpenCvMatchingFindsMultipleNonOverlappingMatches()
    {
        var fixture = CreateFixture([(2, 3), (9, 3)]);
        try
        {
            var service = new ImageMatchingService();
            var result = await service.FindMatchesAsync(
                fixture.Frame,
                fixture.Region,
                fixture.TemplatePath,
                maximumMatches: 2,
                new ImageMatchOptions
                {
                    MinimumScore = 0.99
                });

            Assert.HasCount(2, result.Matches);
            CollectionAssert.AreEquivalent(
                new[] { (2, 3), (9, 3) },
                result.Matches.Select(match => (match.X, match.Y)).ToArray());
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [TestMethod]
    public async Task OpenCvMatchingIgnoresPureBlackRegionsInsideSearchArea()
    {
        var fixture = CreateFixture([(2, 1)]);
        try
        {
            // 在搜索区域下半部分填充大于模板尺寸的纯黑 (0,0,0) 区域，验证不会因零分母 NaN/Inf 导致整图 0 分。
            for (var y = 5; y < fixture.Frame.Height; y++)
            {
                for (var x = 0; x < fixture.Frame.Width; x++)
                {
                    var offset = ((y * fixture.Frame.Width) + x) * 4;
                    fixture.Frame.Pixels[offset] = 0;
                    fixture.Frame.Pixels[offset + 1] = 0;
                    fixture.Frame.Pixels[offset + 2] = 0;
                    fixture.Frame.Pixels[offset + 3] = 255;
                }
            }

            var service = new ImageMatchingService();
            var result = await service.MatchAsync(
                fixture.Frame,
                fixture.Region,
                fixture.TemplatePath,
                new ImageMatchOptions { MinimumScore = 0.99 });

            Assert.IsTrue(result.IsMatch);
            Assert.AreEqual(2, result.X);
            Assert.AreEqual(1, result.Y);
            Assert.IsGreaterThanOrEqualTo(0.999, result.Score);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [TestMethod]
    public async Task OpaqueTemplateMatchesAccuratelyAndIgnoresPureBlackRegions()
    {
        var fixture = CreateFixture([(4, 2)]);
        try
        {
            // 用全不透明模板覆写模板文件，并把模板像素写入帧中 (4, 2)，验证无掩膜快速路径结果一致且免疫纯黑区域。
            using (var opaque = new Mat(3, 4, MatType.CV_8UC3))
            {
                for (var y = 0; y < 3; y++)
                {
                    for (var x = 0; x < 4; x++)
                    {
                        var color = new Vec3b((byte)(30 + x * 45), (byte)(50 + y * 65), (byte)(220 - x * 35));
                        opaque.Set(y, x, color);
                        var frameOffset = (((2 + y) * fixture.Frame.Width) + 4 + x) * 4;
                        fixture.Frame.Pixels[frameOffset] = color.Item0;
                        fixture.Frame.Pixels[frameOffset + 1] = color.Item1;
                        fixture.Frame.Pixels[frameOffset + 2] = color.Item2;
                        fixture.Frame.Pixels[frameOffset + 3] = 255;
                    }
                }

                Cv2.ImWrite(fixture.TemplatePath, opaque);
            }

            for (var y = 6; y < fixture.Frame.Height; y++)
            {
                for (var x = 0; x < fixture.Frame.Width; x++)
                {
                    var offset = ((y * fixture.Frame.Width) + x) * 4;
                    fixture.Frame.Pixels[offset] = 0;
                    fixture.Frame.Pixels[offset + 1] = 0;
                    fixture.Frame.Pixels[offset + 2] = 0;
                    fixture.Frame.Pixels[offset + 3] = 255;
                }
            }

            var service = new ImageMatchingService();
            var result = await service.MatchAsync(
                fixture.Frame,
                fixture.Region,
                fixture.TemplatePath,
                new ImageMatchOptions { MinimumScore = 0.99 });

            Assert.IsTrue(result.IsMatch);
            Assert.AreEqual(4, result.X);
            Assert.AreEqual(2, result.Y);
            Assert.IsGreaterThanOrEqualTo(0.999, result.Score);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [TestMethod]
    public async Task GradientOrientationSignedDistinguishesPolarityAndResistsContrastShift()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RocoPilot.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // 构造 32x32 带透明圆遮罩的暗底亮星（十字）模板，类似半透明暗色按钮。
            var templatePath = Path.Combine(directory, "icon.png");
            using (var tmpl = CreateCrossIcon(32, background: 60, foreground: 230, circularAlpha: true))
            {
                Cv2.ImWrite(templatePath, tmpl);
            }

            var service = new ImageMatchingService();
            var region = new RecognitionRegion { Id = "test", X = 0, Y = 0, Width = 96, Height = 96, Enabled = true };
            var options = new ImageMatchOptions
            {
                Algorithm = ImageMatchAlgorithm.GradientOrientationSigned,
                MinimumScore = 0.80,
                ScaleTolerance = 0
            };

            // 1. 同极性但整体变暗且背景变色（模拟极暗场景下的半透明按钮）→ 应高分命中。
            using (var darkFrame = CreateIconFrame(96, 96, 28, 24, 32, canvasBgr: new Scalar(25, 18, 45),
                       iconBg: 35, iconFg: 175))
            {
                var result = await service.MatchAsync(darkFrame, region, templatePath, options);
                Assert.IsTrue(result.IsMatch, $"同极性低对比度应命中，实际得分 {result.Score:F4}");
                Assert.IsLessThanOrEqualTo(1, Math.Abs(result.X - 28));
                Assert.IsLessThanOrEqualTo(1, Math.Abs(result.Y - 24));
            }

            // 2. 反相极性（亮底暗星，类似亮色激活按钮）→ 有符号梯度在中心为负，错位最多仅贴合部分平行边，远低于阈值。
            using (var invertedFrame = CreateIconFrame(96, 96, 28, 24, 32, canvasBgr: new Scalar(220, 220, 220),
                       iconBg: 235, iconFg: 55))
            {
                var result = await service.MatchAsync(invertedFrame, region, templatePath, options);
                Assert.IsFalse(result.IsMatch, $"反相极性不应命中，实际得分 {result.Score:F4}");
                Assert.IsLessThan(0.45, result.Score);
            }

            // 3. 纯色块背景 → 应接近 0 分。
            using (var solidFrame = CreateSolidFrame(96, 96, new Scalar(40, 210, 250)))
            {
                var result = await service.MatchAsync(solidFrame, region, templatePath, options);
                Assert.IsFalse(result.IsMatch);
                Assert.IsLessThan(0.05, result.Score);
            }
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task GradientOrientationUnsignedMatchesAcrossOppositeBackgroundsAndRejectsSolidPatches()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RocoPilot.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // 构造 30x28 无遮罩、蓝天底上的黄色实心三角模板（还原 battle-skill-turn-arrow.png 形态）。
            var templatePath = Path.Combine(directory, "arrow.png");
            var yellow = new Scalar(40, 215, 250);
            using (var tmpl = CreateTriangleMat(30, 28, new Scalar(235, 175, 95), yellow))
            {
                Cv2.ImWrite(templatePath, tmpl);
            }

            var service = new ImageMatchingService();
            var region = new RecognitionRegion { Id = "test", X = 0, Y = 0, Width = 90, Height = 64, Enabled = true };
            var options = new ImageMatchOptions
            {
                Algorithm = ImageMatchAlgorithm.GradientOrientationUnsigned,
                MinimumScore = 0.70,
                ScaleTolerance = 0
            };

            // 分别放在暗红马戏团底、亮白雪地底、深灰石地底上，均应稳定命中并精确定位。
            foreach (var bg in new[] { new Scalar(42, 24, 58), new Scalar(245, 248, 250), new Scalar(115, 118, 120) })
            {
                using var frame = CreateTriangleFrame(90, 64, 30, 18, 30, 28, bg, yellow);
                var result = await service.MatchAsync(frame, region, templatePath, options);
                Assert.IsTrue(result.IsMatch, $"背景 {bg} 应命中，实际得分 {result.Score:F4}");
                Assert.IsLessThanOrEqualTo(1, Math.Abs(result.X - 30));
                Assert.IsLessThanOrEqualTo(1, Math.Abs(result.Y - 18));
            }

            // 纯黄色块不能产生误命中。
            using (var solidYellow = CreateSolidFrame(90, 64, yellow))
            {
                var result = await service.MatchAsync(solidYellow, region, templatePath, options);
                Assert.IsFalse(result.IsMatch);
                Assert.IsLessThan(0.05, result.Score);
            }
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task OpenCvCCoeffNormalizedResistsBrightnessOffset()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RocoPilot.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var templatePath = Path.Combine(directory, "ccoeff.png");
            using (var tmpl = CreateCrossIcon(28, background: 80, foreground: 200, circularAlpha: true))
            {
                Cv2.ImWrite(templatePath, tmpl);
            }

            using var frame = CreateIconFrame(80, 80, 24, 20, 28, canvasBgr: new Scalar(30, 30, 30),
                iconBg: 120, iconFg: 240);
            var service = new ImageMatchingService();
            var region = new RecognitionRegion { Id = "test", X = 0, Y = 0, Width = 80, Height = 80, Enabled = true };
            var result = await service.MatchAsync(frame, region, templatePath, new ImageMatchOptions
            {
                Algorithm = ImageMatchAlgorithm.OpenCvCCoeffNormalized,
                MinimumScore = 0.95,
                ScaleTolerance = 0
            });

            Assert.IsTrue(result.IsMatch, $"CCoeffNormed 得分 {result.Score:F4}");
            Assert.AreEqual((24, 20), (result.X, result.Y));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void RuntimeScaledMatchOptionsPreserveAlgorithm()
    {
        var original = new ImageMatchOptions
        {
            Algorithm = ImageMatchAlgorithm.GradientOrientationUnsigned,
            MinimumScore = 0.65,
            ScaleTolerance = 0.04
        };
        using var frame = new CapturedFrame(1280, 720, new byte[1280 * 720 * 4]);
        var targetWindow = new CaptureTargetWindow { ClientWidth = 1280, ClientHeight = 720 };
        var config = new RecognitionRegionConfig { ResolutionWidth = 2048, ResolutionHeight = 1152 };

        var scaled = RocoPilot.Services.RuntimeTasks.RuntimeFrameRecognizer.CreateScaledImageMatchOptions(
            original, frame, targetWindow, config);

        Assert.AreEqual(ImageMatchAlgorithm.GradientOrientationUnsigned, scaled.Algorithm);
        Assert.AreEqual(0.65, scaled.MinimumScore);
        Assert.AreEqual(1280d / 2048d, scaled.TemplateScaleX, 1e-6);
        Assert.AreEqual(720d / 1152d, scaled.TemplateScaleY, 1e-6);
    }

    private static Mat CreateCrossIcon(int size, byte background, byte foreground, bool circularAlpha)
    {
        var mat = new Mat(size, size, MatType.CV_8UC4, Scalar.All(0));
        var center = new Point(size / 2, size / 2);
        var radius = (size / 2) - 2;
        if (circularAlpha)
        {
            Cv2.Circle(mat, center, radius, new Scalar(background, background, background, 255), -1);
        }
        else
        {
            mat.SetTo(new Scalar(background, background, background, 255));
        }

        var arm = size / 4;
        var thick = Math.Max(3, size / 8);
        Cv2.Rectangle(mat, new Rect(center.X - arm, center.Y - thick / 2, arm * 2, thick),
            new Scalar(foreground, foreground, foreground, 255), -1);
        Cv2.Rectangle(mat, new Rect(center.X - thick / 2, center.Y - arm, thick, arm * 2),
            new Scalar(foreground, foreground, foreground, 255), -1);
        return mat;
    }

    private static CapturedFrame CreateIconFrame(
        int frameWidth, int frameHeight, int originX, int originY, int iconSize,
        Scalar canvasBgr, byte iconBg, byte iconFg)
    {
        using var canvas = new Mat(frameHeight, frameWidth, MatType.CV_8UC4,
            new Scalar(canvasBgr.Val0, canvasBgr.Val1, canvasBgr.Val2, 255));
        using var icon = CreateCrossIcon(iconSize, iconBg, iconFg, circularAlpha: true);
        for (var y = 0; y < iconSize; y++)
        {
            for (var x = 0; x < iconSize; x++)
            {
                var px = icon.At<Vec4b>(y, x);
                if (px.Item3 > 0)
                {
                    canvas.Set(originY + y, originX + x, px);
                }
            }
        }

        return MatToCapturedFrame(canvas);
    }

    private static Mat CreateTriangleMat(int width, int height, Scalar background, Scalar triangleColor)
    {
        var mat = new Mat(height, width, MatType.CV_8UC3, background);
        var pts = new[]
        {
            new Point(width / 2, 5),
            new Point(5, height - 6),
            new Point(width - 6, height - 6)
        };
        Cv2.FillConvexPoly(mat, pts, triangleColor, LineTypes.AntiAlias);
        return mat;
    }

    private static CapturedFrame CreateTriangleFrame(
        int frameWidth, int frameHeight, int originX, int originY, int width, int height,
        Scalar background, Scalar triangleColor)
    {
        using var canvas = new Mat(frameHeight, frameWidth, MatType.CV_8UC3, background);
        var pts = new[]
        {
            new Point(originX + width / 2, originY + 5),
            new Point(originX + 5, originY + height - 6),
            new Point(originX + width - 6, originY + height - 6)
        };
        Cv2.FillConvexPoly(canvas, pts, triangleColor, LineTypes.AntiAlias);
        using var bgra = new Mat();
        Cv2.CvtColor(canvas, bgra, ColorConversionCodes.BGR2BGRA);
        return MatToCapturedFrame(bgra);
    }

    private static CapturedFrame CreateSolidFrame(int width, int height, Scalar bgr)
    {
        using var bgra = new Mat(height, width, MatType.CV_8UC4, new Scalar(bgr.Val0, bgr.Val1, bgr.Val2, 255));
        return MatToCapturedFrame(bgra);
    }

    private static CapturedFrame MatToCapturedFrame(Mat bgra)
    {
        var pixels = new byte[bgra.Width * bgra.Height * 4];
        System.Runtime.InteropServices.Marshal.Copy(bgra.Data, pixels, 0, pixels.Length);
        return new CapturedFrame(bgra.Width, bgra.Height, pixels);
    }

    private static ImageMatchingFixture CreateFixture(IReadOnlyList<(int X, int Y)> origins)
    {
        const int templateWidth = 4;
        const int templateHeight = 3;
        const int frameWidth = 16;
        const int frameHeight = 9;
        var templatePixels = new byte[]
        {
            0, 0, 0, 0,       30, 80, 220, 255,  180, 20, 40, 255,   0, 0, 0, 0,
            90, 210, 40, 255,  10, 120, 250, 255, 60, 40, 190, 255,   210, 150, 20, 255,
            0, 0, 0, 0,       240, 60, 100, 255, 20, 230, 130, 255,  0, 0, 0, 0
        };
        var framePixels = new byte[frameWidth * frameHeight * 4];
        for (var offset = 0; offset < framePixels.Length; offset += 4)
        {
            framePixels[offset] = 12;
            framePixels[offset + 1] = 18;
            framePixels[offset + 2] = 24;
            framePixels[offset + 3] = 255;
        }

        foreach (var (originX, originY) in origins)
        {
            for (var y = 0; y < templateHeight; y++)
            {
                for (var x = 0; x < templateWidth; x++)
                {
                    var templateOffset = ((y * templateWidth) + x) * 4;
                    if (templatePixels[templateOffset + 3] == 0)
                    {
                        continue;
                    }

                    var frameOffset = (((originY + y) * frameWidth) + originX + x) * 4;
                    Array.Copy(templatePixels, templateOffset, framePixels, frameOffset, 4);
                }
            }
        }

        var directory = Path.Combine(Path.GetTempPath(), "RocoPilot.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var templatePath = Path.Combine(directory, "template.png");
        using (var image = new Mat(templateHeight, templateWidth, MatType.CV_8UC4))
        {
            for (var y = 0; y < templateHeight; y++)
            {
                for (var x = 0; x < templateWidth; x++)
                {
                    var offset = ((y * templateWidth) + x) * 4;
                    image.Set(y, x, new Vec4b(
                        templatePixels[offset],
                        templatePixels[offset + 1],
                        templatePixels[offset + 2],
                        templatePixels[offset + 3]));
                }
            }

            Cv2.ImWrite(templatePath, image);
        }

        return new ImageMatchingFixture(
            directory,
            templatePath,
            new CapturedFrame(frameWidth, frameHeight, framePixels),
            new RecognitionRegion
            {
                Id = "test",
                X = 0,
                Y = 0,
                Width = frameWidth,
                Height = frameHeight,
                Enabled = true
            });
    }

    private sealed record ImageMatchingFixture(
        string DirectoryPath,
        string TemplatePath,
        CapturedFrame Frame,
        RecognitionRegion Region) : IDisposable
    {
        public void Dispose()
        {
            Frame.Dispose();
            if (Directory.Exists(DirectoryPath))
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        }
    }
}
