using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Configuration;
using RocoPilot.Services.Recognition;

namespace RocoPilot.Tests;

[TestClass]
public sealed class RecognitionRegionConfigServiceTests
{
    [TestMethod]
    [DataRow(1920, 1440)]
    [DataRow(2048, 1152)]
    public void BundledRegionsLoadCoreBattleRegionsWithoutRetiredSeasonRegions(int width, int height)
    {
        var config = CreateService().LoadForResolution(width, height);
        Assert.IsTrue(config.LoadedFromFile);
        Assert.IsTrue(config.Regions.Any(region => region.Id == RecognitionRegionIds.BattleCaptureButton && region.Enabled));
        Assert.IsTrue(config.Regions.Any(region => region.Id == RecognitionRegionIds.BattleEnemyName && region.Enabled));
        Assert.IsTrue(config.Regions.Any(region => region.Id == RecognitionRegionIds.BattleShinyTip && region.Enabled));
        Assert.IsTrue(config.Regions.Any(region => region.Id == RecognitionRegionIds.BattleShinyBanner && region.Enabled));
        Assert.IsFalse(config.Regions.Any(region => region.Id == "s5-opening-ten-percent"));
        Assert.IsFalse(config.Regions.Any(region => region.Id == "battle-tip-bloodline"));
        Assert.IsFalse(config.Regions.Any(region => region.Id == "battle-tip-encounter-s3"));
    }

    private static RecognitionRegionConfigService CreateService() => new(NullLogger<RecognitionRegionConfigService>.Instance);
}
