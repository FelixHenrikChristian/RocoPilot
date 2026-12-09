using System.Globalization;
using RocoPilot.Models.Encounters;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Services.Encounters;

internal static class EncounterSeasonTimeline
{
    public const string PendingSeasonId = "__pending_season__";
    public const string PendingSeasonName = "新赛季";
    private static readonly TimeSpan GameTimeZoneOffset = TimeSpan.FromHours(8);
    private const int GameDayResetHour = 4;

    public static bool TryGetDates(string? dateRange, out DateOnly start, out DateOnly end)
    {
        start = end = default;
        var dates = dateRange?.Split('-', StringSplitOptions.TrimEntries);
        return dates is { Length: 2 }
            && TryParseDate(dates[0], out start)
            && TryParseDate(dates[1], out end)
            && start <= end;
    }

    public static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy/M/d", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static EncounterSeasonDefinition? FindSeason(EncounterSeasonConfig config, DateOnly date)
    {
        var matches = config.Seasons.Where(season => !string.IsNullOrWhiteSpace(season.Id)
            && TryGetDates(season.DateRange, out var start, out var end) && start <= date && date <= end).Take(2).ToList();
        // 有重叠的错误配置也不能把记录随意分给其中一个赛季。
        return matches.Count == 1 ? matches[0] : null;
    }

    public static bool IsExpired(EncounterSeasonConfig config, DateOnly date)
    {
        var latestEnd = config.Seasons
            .Where(season => !string.IsNullOrWhiteSpace(season.Id))
            .Select(season => TryGetDates(season.DateRange, out _, out var end) ? (DateOnly?)end : null)
            .Max();
        return latestEnd is { } endDate && date > endDate;
    }

    public static EncounterSeasonDefinition ResolveForRecording(
        EncounterSeasonConfig config, DateTimeOffset occurredAt, EncounterSeasonDefinition fallback)
    {
        var date = DateOnly.FromDateTime(occurredAt.DateTime);
        return FindSeason(config, date) ?? (IsExpired(config, date)
            ? new EncounterSeasonDefinition { Id = PendingSeasonId, Name = PendingSeasonName }
            : fallback);
    }

    /// <summary>
    /// 按当前时间解析内置传说精灵候选名单：有效限时目标排在前面，随后接常驻名单。
    /// 游戏按 UTC+8 凌晨 04:00 切日：开始日 04:00 生效，结束日次日 04:00 过期。
    /// </summary>
    public static IReadOnlyList<string> ResolveLegendaryTargets(EncounterSeasonConfig? config, DateTimeOffset now)
    {
        List<string> result = [];
        if (config?.Seasons is { Count: > 0 })
        {
            foreach (var season in config.Seasons)
            {
                if (season.LimitedLegendary is not { } limited || string.IsNullOrWhiteSpace(limited.Name)) continue;
                if (!TryGetLimitedLegendaryWindow(season, limited, out var startsAt, out var endsAt)) continue;
                if (now >= startsAt && now < endsAt)
                {
                    var name = limited.Name.Trim();
                    if (!result.Contains(name, StringComparer.Ordinal)) result.Add(name);
                }
            }
        }

        var permanent = config?.PermanentLegendaryTargets is { Count: > 0 } configured
            ? configured
            : IndependentTaskSettings.LegendaryTargets;
        foreach (var name in permanent)
        {
            var trimmed = name?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && !result.Contains(trimmed, StringComparer.Ordinal))
                result.Add(trimmed);
        }

        return Array.AsReadOnly(result.ToArray());
    }

    public static bool TryGetLimitedLegendaryWindow(
        EncounterSeasonDefinition season, LimitedLegendaryDefinition limited,
        out DateTimeOffset startsAt, out DateTimeOffset endsAt)
    {
        startsAt = endsAt = default;
        var hasSeasonDates = TryGetDates(season.DateRange, out var seasonStart, out var seasonEnd);

        DateOnly endDay;
        if (!string.IsNullOrWhiteSpace(limited.EndDate))
        {
            if (!TryParseDate(limited.EndDate, out endDay)) return false;
        }
        else if (hasSeasonDates)
        {
            endDay = seasonEnd;
        }
        else
        {
            return false;
        }

        DateOnly startDay;
        if (!string.IsNullOrWhiteSpace(limited.StartDate))
        {
            if (!TryParseDate(limited.StartDate, out startDay)) return false;
        }
        else if (hasSeasonDates)
        {
            startDay = seasonStart;
        }
        else
        {
            return false;
        }

        if (startDay > endDay) return false;
        startsAt = ToGameResetTime(startDay);
        endsAt = ToGameResetTime(endDay.AddDays(1));
        return true;
    }

    private static DateTimeOffset ToGameResetTime(DateOnly date) =>
        new(date.Year, date.Month, date.Day, GameDayResetHour, 0, 0, GameTimeZoneOffset);
}
