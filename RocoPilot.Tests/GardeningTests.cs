using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;
using RocoPilot.Models.Capture;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.IndependentTasks;

namespace RocoPilot.Tests;

[TestClass]
[TestCategory("LocalScreenshots")]
public sealed class GardeningTests
{
    private static readonly int[] MapWidths = [2560, 2048, 1920, 1600, 1366, 1280, 1024, 960, 854];

    private static string Folder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    [TestMethod]
    public void NorthwardMovementReducesRowFromTheEntrance()
    {
        Assert.AreEqual("W", new GardenPosition(2.5, 4.3).DirectionTo(2.5, 2.5));
        Assert.IsNull(new GardenPosition(2.5, 2.7).DirectionTo(2.5, 2.5));
        Assert.AreEqual("S", new GardenPosition(2.5, 2.5).DirectionTo(2.5, 4.3));
    }

    [TestMethod]
    public void EntryWalkBudgetStartsAfterLoadingAndCannotBeRenewed()
    {
        var tracker = new GardeningRunner.FieldTracker();
        var start = TimeSpan.FromSeconds(9);
        Assert.AreEqual(5000, tracker.RemainingEntryWalkMs(start));
        Assert.AreEqual(100, tracker.RemainingEntryWalkMs(start + TimeSpan.FromMilliseconds(4900)));
        Assert.AreEqual(0, tracker.RemainingEntryWalkMs(start + TimeSpan.FromSeconds(5)));
        Assert.AreEqual(0, tracker.RemainingEntryWalkMs(start + TimeSpan.FromSeconds(6)));
    }

    [TestMethod]
    public void LosingTheFieldDoesNotResumeTheEntryWalk()
    {
        var tracker = new GardeningRunner.FieldTracker();
        var at = DateTimeOffset.UtcNow;
        var seen = new GardenPosition(2.5, 3.7);
        Assert.AreEqual(seen, tracker.Update(seen, at));
        Assert.IsNull(tracker.Update(null, at.AddMilliseconds(100)));
        Assert.AreEqual(0, tracker.RemainingEntryWalkMs(TimeSpan.FromMilliseconds(100)));
        var closer = new GardenPosition(2.5, 3.3);
        Assert.AreEqual(closer, tracker.Update(closer, at.AddMilliseconds(300)));
    }

    [TestMethod]
    public void SuddenJumpStopsMovementUntilPositionIsRechecked()
    {
        var tracker = new GardeningRunner.FieldTracker();
        var at = DateTimeOffset.UtcNow;
        var start = new GardenPosition(.5, 2.5);
        tracker.Update(start, at);
        Assert.IsNull(tracker.Update(new(1.5, 2.5), at.AddMilliseconds(100)));
        Assert.AreEqual(0, tracker.RemainingEntryWalkMs(TimeSpan.FromMilliseconds(100)));
        Assert.AreEqual(start, tracker.Update(start, at.AddMilliseconds(200)));
        var nextRow = new GardenPosition(.5, 1.5);
        Assert.IsNull(tracker.Update(nextRow, at.AddMilliseconds(300)));
        Assert.AreEqual(nextRow, tracker.Update(nextRow, at.AddSeconds(1)));
    }

    [TestMethod]
    public void SowContinuousWalkStopsNearTargetCenterForMicroStepSettle()
    {
        // 横向跨格（A/D）：从第 1 块地中心 (0.5, 2.5) 走向第 2 块地中心 (1.5, 2.5)，距 0.68 格内松键转短步。
        var start = new GardenPosition(0.5, 2.5);
        Assert.AreEqual("D", start.DirectionTo(1.5, 2.5));
        Assert.IsTrue(GardeningRunner.ShouldContinuousWalk(start, 1.5, 2.5, "D", GardeningRunner.SowContinuousWalkThresholdFor("D")));

        var nearEdge = new GardenPosition(0.85, 2.5);
        Assert.AreEqual("D", nearEdge.DirectionTo(1.5, 2.5));
        Assert.IsFalse(GardeningRunner.ShouldContinuousWalk(nearEdge, 1.5, 2.5, "D", GardeningRunner.SowContinuousWalkThresholdFor("D")));

        // 前后换行（W/S）：留更大提前量（0.78 格）松键转短步微调，避免卡顿或惯性偏前越格。
        Assert.IsTrue(GardeningRunner.ShouldContinuousWalk(new GardenPosition(4.5, 2.5), 4.5, 1.5, "W", GardeningRunner.SowContinuousWalkThresholdFor("W")));
        Assert.IsFalse(GardeningRunner.ShouldContinuousWalk(new GardenPosition(4.5, 2.25), 4.5, 1.5, "W", GardeningRunner.SowContinuousWalkThresholdFor("W")));
    }

    [TestMethod]
    [DataRow("2026-11-09", "selected-corner", 0, 2, true)]
    [DataRow("2026-11-09", "empty-field", 2, 2, true)]
    [DataRow("2026-11-14", "planted", 4, 0, false)]
    public async Task LocatesPlotAndRecognizesPlantAction(string date, string name, int column, int row, bool empty)
    {
        var images = new ImageMatchingService();
        using var garden = new GardenMap(images.TemplateDirectory);
        foreach (var width in new[] { 2048, 1600, 1366, 1280, 960 })
        {
            var (frame, window) = Load(date, name, width);
            using (frame)
            {
                var pos = new GardenVision(frame, window).Locate(garden);
                Assert.IsNotNull(pos);
                Assert.AreEqual(column, (int)pos.Value.Column);
                Assert.AreEqual(row, (int)pos.Value.Row);
                var screen = new DailyTaskScreen(frame, window, images);
                Assert.AreEqual(empty, await screen.CanPlant(default));
                Assert.IsNotNull(await screen.World(default));
                if (!empty)
                    Assert.IsTrue(await screen.Find("gardening/shovel", 1610, 950, 1850, 1130, default, .90) != null ||
                        await screen.Find("gardening/growth", 775, 160, 1240, 555, default) != null);
            }
        }
    }

    [TestMethod]
    [DataRow("2026-11-14", "care-pending", false, true)]
    [DataRow("2026-11-14", "care-finished", false, false)]
    [DataRow("2026-11-15", "care-already-finished", false, false)]
    [DataRow("2026-11-09", "empty-field", true, false)]
    [DataRow("2026-11-09", "ripe-field", true, true)]
    public async Task ChecksFieldBubbles(string date, string name, bool harvest, bool expected)
    {
        foreach (var width in new[] { 2048, 1600, 1280, 960 })
        {
            var (frame, window) = Load(date, name, width);
            using (frame)
            {
                var found = harvest
                    ? await new DailyTaskScreen(frame, window, new ImageMatchingService()).HasHarvestPrompt(default)
                    : new GardenVision(frame, window).HasCareBubble();
                Assert.AreEqual(expected, found, $"{width}");
            }
        }
    }

    [TestMethod]
    public async Task PetPanelDoesNotOfferPlanting()
    {
        var (frame, window) = Load("2026-11-14", "pet-panel", 1280);
        using (frame)
        {
            var screen = new DailyTaskScreen(frame, window, new ImageMatchingService());
            Assert.IsNotNull(await screen.Find("gardening/pet-panel", 1650, 0, 1980, 145, default, .89));
            Assert.IsFalse(await screen.CanPlant(default));
        }
    }

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1280)]
    [DataRow(960)]
    [DataRow(854)]
    public async Task PocketIdentifiesVisibleSeedsQuantityAndEquippedState(int width)
    {
        var images = new ImageMatchingService();
        foreach (var (file, top, quantity, equipped) in new[]
        {
            ("top-twenty", true, 3, false), ("bottom-four", false, 3, false),
            ("equipped-three", false, 3, true), ("unequipped-one", false, 1, false),
            ("unequipped-two", false, 2, false), ("unequipped-three", false, 3, false)
        })
        {
            var window = new CaptureTargetWindow { ClientWidth = width, ClientHeight = width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
            using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(
                Path.Combine(Folder(), "LocalScreenshots", "2026-11-16", "seed-pocket", file + ".png"), width, window.ClientHeight, 12, 30);
            var screen = new DailyTaskScreen(frame, window, images);
            var pocket = new GardenSeedPocket(frame, screen);
            Assert.IsNotNull(await pocket.Title(default));
            Assert.AreEqual(equipped, await pocket.Remove(default) != null);
            Assert.AreEqual(!equipped, await pocket.Equip(default) != null);
            for (var n = 1; n <= 3; n++) Assert.AreEqual(n == quantity, pocket.QuantitySelected(n));
            if (file is not ("top-twenty" or "bottom-four")) continue;
            for (var index = 0; index < 24; index++)
            {
                Assert.AreEqual(index == 22, await pocket.Detail(index, default) != null, $"详情 {file} {width} {index}");
                var match = await pocket.Seed(index, default);
                var visible = top ? index < 20 : index >= 5;
                Assert.AreEqual(visible, match != null, $"列表 {file} {width} {index}");
                if (match == null) continue;
                var y = top ? 399 + index / 5 * 138 : 430 + (index / 5 - 1) * 138;
                Assert.AreEqual(y, screen.ClientY(match.Y + match.Height / 2d) / screen.Scale, 9, $"位置 {index}");
            }
        }
    }

    [TestMethod]
    public async Task WorldAfterEquipIsRecognizedWithPocketClosed()
    {
        var window = new CaptureTargetWindow { ClientWidth = 2048, ClientHeight = 1152 };
        using var frame = FlowerSeedScreenRecognizerTests.LoadFixture(
            Path.Combine(Folder(), "LocalScreenshots", "2026-11-16", "seed-pocket", "world-after-equip.png"), 2048, 1152, 0, 0);
        var screen = new DailyTaskScreen(frame, window, new ImageMatchingService());
        Assert.IsNull(await new GardenSeedPocket(frame, screen).Title(default));
        Assert.IsNotNull(await screen.World(default));
    }

    [TestMethod]
    [DataRow(2048)]
    [DataRow(1600)]
    [DataRow(1366)]
    [DataRow(1280)]
    [DataRow(960)]
    public async Task RestoredTenthPlotCanNavigateToEleventh(int width)
    {
        var (frame, window) = Load("2026-11-17", "plot-ten-manually-restored", width);
        using (frame)
        {
            var images = new ImageMatchingService();
            using var garden = new GardenMap(images.TemplateDirectory);
            var screen = new DailyTaskScreen(frame, window, images);
            Assert.IsNotNull(await screen.World(default));
            Assert.IsNull(await screen.Find("gardening/pet-panel", 1650, 0, 1980, 145, default, .89));
            var position = new GardenVision(frame, window).Locate(garden);
            Assert.IsNotNull(position);
            Assert.AreEqual(0, (int)position.Value.Column);
            Assert.AreEqual(1, (int)position.Value.Row);
            Assert.AreEqual("W", position.Value.DirectionTo(.5, .5));
            Assert.IsFalse(await screen.CanPlant(default));
        }
    }

    [TestMethod]
    [DataRow("failure-stalled-client", .74, 1.57)]
    [DataRow("failure-before-turn-client", .95, 1.70)]
    [DataRow("success-turn-client", .68, .61)]
    public void VideoTurnPositionsRemainVisibleUnderPlayerMarker(string name, double column, double row)
    {
        using var garden = new GardenMap(new ImageMatchingService().TemplateDirectory);
        foreach (var width in MapWidths)
        {
            var (frame, window) = Load("2026-11-17", name, width);
            using (frame)
            {
                var position = new GardenVision(frame, window).Locate(garden);
                Assert.IsNotNull(position, $"{name} {width}");
                // 视频压缩及缩放会使边缘偏移少量像素，按田格单位比较位置。
                Assert.AreEqual(column, position.Value.Column, .15, $"{name} {width}");
                Assert.AreEqual(row, position.Value.Row, .15, $"{name} {width}");
                if (name == "failure-stalled-client") Assert.AreEqual("W", position.Value.DirectionTo(.5, .5));
            }
        }
    }

    [TestMethod]
    [DataRow("2026-11-09", "garden-arrival", 2.28, 13.42, 2.5, "W")]
    [DataRow("2026-11-14", "sowing", 2.45, 2.45, 2.5, null)]
    [DataRow("2026-11-15", "care-already-finished", 2.41, 4.10, 4.3, null)]
    public void LocatesEntranceFieldAndCarePosition(string date, string name, double column, double row,
        double targetRow, string? direction)
    {
        using var garden = new GardenMap(new ImageMatchingService().TemplateDirectory);
        foreach (var width in MapWidths)
        {
            var (frame, window) = Load(date, name, width);
            using (frame)
            {
                var position = new GardenVision(frame, window).Locate(garden);
                Assert.IsNotNull(position, $"{name} {width}");
                Assert.AreEqual(column, position.Value.Column, .15, $"{name} {width}");
                Assert.AreEqual(row, position.Value.Row, .15, $"{name} {width}");
                Assert.AreEqual(direction, position.Value.DirectionTo(2.5, targetRow), $"{name} {width}");
            }
        }
    }

    [TestMethod]
    public void MissingMinimapDoesNotReuseTheLastPosition()
    {
        using var garden = new GardenMap(new ImageMatchingService().TemplateDirectory);
        var (frame, window) = Load("2026-11-09", "garden-arrival", 1366);
        using (frame)
        {
            Assert.IsNotNull(new GardenVision(frame, window).Locate(garden));
            Array.Clear(frame.Pixels);
            Assert.IsNull(new GardenVision(frame, window).Locate(garden));
        }
    }

    [TestMethod]
    [DataRow(1680, 1050)]
    [DataRow(1280, 800)]
    [DataRow(2560, 1440)]
    [DataRow(2048, 1152)]
    [DataRow(1920, 1080)]
    [DataRow(1600, 900)]
    [DataRow(1366, 768)]
    [DataRow(1280, 720)]
    [DataRow(1024, 576)]
    [DataRow(960, 540)]
    [DataRow(854, 480)]
    public async Task OverlappingQuestLeadsToGardenOptionThenTeleport(int width, int height)
    {
        var images = new ImageMatchingService();
        using var garden = new GardenMap(images.TemplateDirectory);
        var wide = width * 10 != height * 16;
        var scale = width / 1680d;
        foreach (var (name, x, y, teleport) in new[]
        {
            ("entrance-quest-overlap", 832, 782, false),
            ("entrance-quest-options", 1331, 487, false),
            ("entrance-quest-garden-detail", 1341, 994, true)
        })
        {
            var (frame, window) = Load("2027-01-01", name, width, height, wide ? CropToWide : null);
            using (frame)
            {
                var screen = new DailyTaskScreen(frame, window, images);
                if (name == "entrance-quest-overlap")
                {
                    var (selected, target) = await screen.SelectGarden(default);
                    Assert.IsTrue(selected);
                    Assert.IsNull(target);
                }
                var click = await new GardenVision(frame, window).EntranceClick(screen, garden, default);
                Assert.IsNotNull(click, name);
                Assert.AreEqual(teleport, click.Value.IsTeleport, name);
                Assert.AreEqual(x * scale, click.Value.X, 4, name);
                var offsetY = wide ? (teleport ? 105 : 52) : 0;
                Assert.AreEqual((y - offsetY) * scale, click.Value.Y, 4, name);
            }
        }

        // 原图是 1680×1050。模拟 16:9 时保留顶栏和底部按钮，居中裁地图，避免拉伸地形。
        static void CropToWide(Mat source)
        {
            using var header = source.RowRange(0, 90);
            using var map = source.RowRange(142, 907);
            using var footer = source.RowRange(960, 1050);
            Cv2.VConcat([header, map, footer], source);
        }
    }

    [TestMethod]
    [DataRow("garden-map", 1006, 689, false)]
    [DataRow("garden-teleport", 1634, 1085, true)]
    public async Task MapScreensCannotEnterFieldNavigation(string name, int x, int y, bool teleport)
    {
        var images = new ImageMatchingService();
        using var garden = new GardenMap(images.TemplateDirectory);
        foreach (var width in MapWidths)
        {
            var (frame, window) = Load("2026-11-09", name, width);
            using (frame)
            {
                var screen = new DailyTaskScreen(frame, window, images);
                Assert.IsNull(await screen.World(default), $"{name} {width}");
                var click = await new GardenVision(frame, window).EntranceClick(screen, garden, default);
                Assert.IsNotNull(click, $"{name} {width}");
                Assert.AreEqual(teleport, click.Value.IsTeleport);
                Assert.AreEqual(x * screen.Scale, click.Value.X, 4);
                Assert.AreEqual(y * screen.Scale, click.Value.Y, 4);
            }
        }
    }

    private static (CapturedFrame, CaptureTargetWindow) Load(string date, string name, int width,
        int? height = null, Action<Mat>? transform = null)
    {
        var window = new CaptureTargetWindow { ClientWidth = width, ClientHeight = height ?? width * 9 / 16, ClientOffsetX = 12, ClientOffsetY = 30 };
        var path = Path.Combine(Folder(), "LocalScreenshots", date, "gardening", name + ".png");
        return (FlowerSeedScreenRecognizerTests.LoadFixture(path, width, window.ClientHeight, 12, 30, transform), window);
    }
}
