using System.Text.Json;

using Microsoft.Extensions.Logging;

using RocoPilot.Contracts.Services.Encounters;
using RocoPilot.Models.Encounters;

namespace RocoPilot.Services.Encounters;

public sealed class EncounterSeasonConfigService : IEncounterSeasonConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly ILogger<EncounterSeasonConfigService> _logger;
    private EncounterSeasonConfig? _config;

    public EncounterSeasonConfigService(ILogger<EncounterSeasonConfigService> logger)
    {
        _logger = logger;
    }

    public EncounterSeasonConfig Load()
    {
        if (_config is not null)
        {
            return _config;
        }

        var configPath = Path.Combine(
            AppContext.BaseDirectory,
            "Configuration",
            "EncounterSeasons",
            "seasons.json");

        try
        {
            if (File.Exists(configPath))
            {
                var json = File.ReadAllText(configPath);
                var config = JsonSerializer.Deserialize<EncounterSeasonConfig>(json, JsonOptions);
                if (config?.Seasons is { Count: > 0 })
                {
                    _config = Normalize(config);
                    return _config;
                }
            }
            _logger.LogWarning("没有找到有效的赛季奇遇配置，奇遇统计按没有赛季处理：{ConfigPath}", configPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取赛季奇遇配置失败，奇遇统计按没有赛季处理：{ConfigPath}", configPath);
        }

        _config = new EncounterSeasonConfig();
        return _config;
    }

    public EncounterSeasonDefinition? GetCurrentSeason()
    {
        var config = Load();
        return config.Seasons.FirstOrDefault(season =>
                string.Equals(season.Id, config.CurrentSeasonId, StringComparison.OrdinalIgnoreCase))
            ?? config.Seasons.FirstOrDefault();
    }

    private static EncounterSeasonConfig Normalize(EncounterSeasonConfig config)
    {
        config.PermanentLegendaryTargets = (config.PermanentLegendaryTargets ?? [])
            .Select(name => name?.Trim() ?? string.Empty)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        config.Seasons = (config.Seasons ?? [])
            .Where(season => !string.IsNullOrWhiteSpace(season.Id))
            .Select(NormalizeSeason)
            .ToList();

        config.CurrentSeasonId = string.IsNullOrWhiteSpace(config.CurrentSeasonId)
            ? config.Seasons.FirstOrDefault()?.Id ?? string.Empty
            : config.CurrentSeasonId.Trim();
        config.SpiritNameMatchThreshold = Math.Clamp(config.SpiritNameMatchThreshold, 0.1, 1);

        return config;
    }

    private static EncounterSeasonDefinition NormalizeSeason(EncounterSeasonDefinition season)
    {
        season.Id = season.Id.Trim();
        season.Name = string.IsNullOrWhiteSpace(season.Name)
            ? $"{season.Id}赛季"
            : season.Name.Trim();
        season.DateRange = season.DateRange?.Trim() ?? string.Empty;
        season.EncounterTypeName = season.EncounterTypeName?.Trim() ?? string.Empty;
        if (season.LimitedLegendary is { } limited)
        {
            var name = limited.Name?.Trim() ?? string.Empty;
            season.LimitedLegendary = string.IsNullOrWhiteSpace(name)
                ? null
                : new LimitedLegendaryDefinition
                {
                    Name = name,
                    StartDate = string.IsNullOrWhiteSpace(limited.StartDate) ? null : limited.StartDate.Trim(),
                    EndDate = string.IsNullOrWhiteSpace(limited.EndDate) ? null : limited.EndDate.Trim()
                };
        }
        return season;
    }
}
