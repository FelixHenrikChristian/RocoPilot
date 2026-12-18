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
