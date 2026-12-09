namespace RocoPilot.Models.Encounters;

public sealed class EncounterSeasonConfig
{
    public string CurrentSeasonId { get; set; } = "S1";

    public double SpiritNameMatchThreshold { get; set; } = 0.55;

    public List<string> PermanentLegendaryTargets { get; set; } = [];

    public List<EncounterSeasonDefinition> Seasons { get; set; } = [];
}

public sealed class EncounterSeasonDefinition
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string DateRange { get; set; } = string.Empty;

    public string EncounterTypeName { get; set; } = string.Empty;

    public LimitedLegendaryDefinition? LimitedLegendary { get; set; }
}

/// <summary>赛季限时传说精灵：默认于开始日 04:00 生效，至赛季结束日次日 04:00 下线。</summary>
public sealed class LimitedLegendaryDefinition
{
    public string Name { get; set; } = string.Empty;

    public string? StartDate { get; set; }

    public string? EndDate { get; set; }
}
