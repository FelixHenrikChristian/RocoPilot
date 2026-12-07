using Microsoft.VisualStudio.TestTools.UnitTesting;

using RocoPilot.Models.Spirits;
using RocoPilot.Views.Windows;

namespace RocoPilot.Tests;

[TestClass]
public sealed class SpiritCatalogShinyDisplayTests
{
    [TestMethod]
    public void FiltersShinyVariantsByIdAndExactStage()
    {
        var target = CreateItem("031", "三阶", "原始形态");
        var sameStage = CreateItem("031", "三阶", "原始形态");
        var sameStageVariant = CreateItem("031", "三阶", "变种形态");
        var lowerStage = CreateItem("031", "二阶", "原始形态");
        var differentSpirit = CreateItem("032", "三阶", "原始形态");
        var missingAvatar = CreateItem("031", "三阶", "原始形态");
        missingAvatar.ShinyAvatarPath = string.Empty;

        var result = SpiritCatalogWindow.FilterShinyVariants(
            target,
            [sameStage, sameStageVariant, lowerStage, differentSpirit, missingAvatar]);

        CollectionAssert.AreEqual(
            new[] { sameStage, sameStageVariant },
            result.ToArray());
    }

    [TestMethod]
    public void ExcludesLeaderFormsFromShinyDisplay()
    {
        var leaderStage = CreateItem("031", "首领形态", "原始形态");
        var leaderForm = CreateItem("031", "三阶", "首领形态");

        Assert.IsFalse(SpiritCatalogWindow.CanShowShiny(leaderStage));
        Assert.IsFalse(SpiritCatalogWindow.CanShowShiny(leaderForm));
    }

    [TestMethod]
    public void FormatsVariantShortLabelsConcisely()
    {
        var regional = new SpiritCatalogItem
        {
            Id = "040",
            Name = "晶石蜗（星彩榴石的样子）",
            Form = "地区形态",
            RegionalForm = "星彩榴石的样子"
        };
        var bossNamed = new SpiritCatalogItem
        {
            Id = "001",
            Name = "圣光迪莫",
            Form = "首领形态",
            Stage = "首领形态"
        };
        var original = new SpiritCatalogItem
        {
            Id = "001",
            Name = "迪莫",
            Form = "原始形态",
            RegionalForm = "本来的样子"
        };

        Assert.AreEqual("星彩榴石", SpiritCatalogHelpers.FormatVariantShortLabel(regional, "晶石蜗"));
        Assert.AreEqual("圣光迪莫", SpiritCatalogHelpers.FormatVariantShortLabel(bossNamed, "迪莫"));
        Assert.AreEqual("原始形态", SpiritCatalogHelpers.FormatVariantShortLabel(original, "迪莫"));
    }

    [TestMethod]
    public void MatchesFilterAcrossIdVariantAliasAttributeAndFlags()
    {
        var baseSpirit = new SpiritCatalogItem
        {
            Id = "001",
            Name = "迪莫",
            BaseName = "迪莫",
            Form = "原始形态",
            PrimaryAttribute = "光",
            HasShiny = true,
            ShinyAvatarPath = "Avatars/001_shiny.png"
        };
        var bossVariant = new SpiritCatalogItem
        {
            Id = "001",
            Name = "圣火迪莫",
            BaseName = "迪莫",
            Form = "首领形态",
            Stage = "首领形态",
            PrimaryAttribute = "火",
            Aliases = ["火迪莫"]
        };
        var variants = new[] { baseSpirit, bossVariant };

        Assert.IsTrue(SpiritCatalogHelpers.MatchesFilter(baseSpirit, variants, true, "NO.001", false));
        Assert.IsTrue(SpiritCatalogHelpers.MatchesFilter(baseSpirit, variants, true, "圣火迪莫", false));
        Assert.IsTrue(SpiritCatalogHelpers.MatchesFilter(baseSpirit, variants, true, "火迪莫", false));
        Assert.IsTrue(SpiritCatalogHelpers.MatchesFilter(baseSpirit, variants, true, string.Empty, true));
        Assert.IsFalse(SpiritCatalogHelpers.MatchesFilter(baseSpirit, [baseSpirit], false, string.Empty, true));
        Assert.IsFalse(SpiritCatalogHelpers.MatchesFilter(baseSpirit, variants, true, "喵喵", false));

        var best = SpiritCatalogHelpers.FindBestMatchingVariant(baseSpirit, variants, "圣火迪莫");
        Assert.AreSame(bossVariant, best);
    }

    private static SpiritCatalogItem CreateItem(string id, string stage, string form)
    {
        return new SpiritCatalogItem
        {
            Id = id,
            Stage = stage,
            Form = form,
            HasShiny = true,
            ShinyAvatarPath = $"Avatars/{id}_shiny.png"
        };
    }
}
