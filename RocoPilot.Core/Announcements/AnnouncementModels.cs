#nullable enable

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RocoPilot.Core.Announcements;

[JsonConverter(typeof(AnnouncementLevelJsonConverter))]
public enum AnnouncementLevel
{
    Normal = 0,
    Important = 1,
    Urgent = 2
}

public sealed class AnnouncementLevelJsonConverter : JsonConverter<AnnouncementLevel>
{
    public override AnnouncementLevel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => ParseLevel(reader.GetString()),
            JsonTokenType.Number when reader.TryGetInt32(out var number) => number switch
            {
                >= 2 => AnnouncementLevel.Urgent,
                1 => AnnouncementLevel.Important,
                _ => AnnouncementLevel.Normal
            },
            _ => AnnouncementLevel.Normal
        };
    }

    public override void Write(Utf8JsonWriter writer, AnnouncementLevel value, JsonSerializerOptions options)
    {
        var text = value switch
        {
            AnnouncementLevel.Urgent => "urgent",
            AnnouncementLevel.Important => "important",
            _ => "normal"
        };
        writer.WriteStringValue(text);
    }

    public static AnnouncementLevel ParseLevel(string? raw)
    {
        return raw?.Trim().ToLowerInvariant() switch
        {
            "urgent" or "critical" or "emergency" => AnnouncementLevel.Urgent,
            "important" or "warning" or "caution" or "high" => AnnouncementLevel.Important,
            _ => AnnouncementLevel.Normal
        };
    }
}

public sealed class AnnouncementFeed
{
    public int SchemaVersion { get; set; } = 1;

    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public List<AnnouncementEntry> Announcements { get; set; } = [];
}

public sealed class AnnouncementEntry
{
    private static readonly Regex MarkdownLinkRegex = new(@"\[([^\]]+)\]\([^)]+\)", RegexOptions.Compiled);
    private static readonly Regex MarkdownSyntaxRegex = new(@"[#>*_`~]+", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    public AnnouncementLevel Level { get; set; } = AnnouncementLevel.Normal;

    public bool IsPinned { get; set; }

    public bool IsArchived { get; set; }

    public DateTimeOffset? PublishedAtUtc { get; set; }

    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public DateTimeOffset? StartsAtUtc { get; set; }

    public DateTimeOffset? ExpiresAtUtc { get; set; }

    public string? MinVersion { get; set; }

    public string? MaxVersion { get; set; }

    public string LinkText { get; set; } = string.Empty;

    public string LinkUrl { get; set; } = string.Empty;

    [JsonIgnore]
    public bool RequiresAutoPopup => Level is AnnouncementLevel.Important or AnnouncementLevel.Urgent;

    public bool IsStartedAt(DateTimeOffset nowUtc)
        => StartsAtUtc is null || StartsAtUtc <= nowUtc;

    public bool IsExpiredAt(DateTimeOffset nowUtc)
        => ExpiresAtUtc is not null && ExpiresAtUtc <= nowUtc;

    public bool IsActiveAt(DateTimeOffset nowUtc, Version? appVersion = null)
        => !IsArchived
            && IsStartedAt(nowUtc)
            && !IsExpiredAt(nowUtc)
            && MatchesAppVersion(appVersion);

    public bool IsArchivedAt(DateTimeOffset nowUtc, Version? appVersion = null)
        => IsStartedAt(nowUtc)
            && (IsArchived || IsExpiredAt(nowUtc))
            && MatchesAppVersion(appVersion);

    public bool MatchesAppVersion(Version? appVersion)
    {
        if (appVersion is null)
        {
            return true;
        }

        var normalizedApp = AnnouncementFeedParser.NormalizeVersion(appVersion);
        if (!string.IsNullOrWhiteSpace(MinVersion)
            && AnnouncementFeedParser.TryParseNormalizedVersion(MinVersion, out var minVer)
            && normalizedApp < minVer)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(MaxVersion)
            && AnnouncementFeedParser.TryParseNormalizedVersion(MaxVersion, out var maxVer)
            && normalizedApp > maxVer)
        {
            return false;
        }

        return true;
    }

    public string GetPreviewText(int maxLength = 80)
    {
        var source = !string.IsNullOrWhiteSpace(Summary) ? Summary : Content;
        if (string.IsNullOrWhiteSpace(source))
        {
            return Title;
        }

        var plain = MarkdownLinkRegex.Replace(source, "$1");
        plain = MarkdownSyntaxRegex.Replace(plain, " ");
        plain = WhitespaceRegex.Replace(plain, " ").Trim();
        if (string.IsNullOrEmpty(plain))
        {
            return Title;
        }

        if (maxLength > 1 && plain.Length > maxLength)
        {
            return string.Concat(plain.AsSpan(0, maxLength - 1).TrimEnd(), "…");
        }

        return plain;
    }
}

public sealed class AnnouncementLocalState
{
    public HashSet<string> ReadAnnouncementIds { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> AutoShownAnnouncementIds { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> NotifiedAnnouncementIds { get; set; } = new(StringComparer.Ordinal);

    public DateTimeOffset? LastSyncedAtUtc { get; set; }

    public AnnouncementFeed? CachedFeed { get; set; }

    public void Normalize()
    {
        ReadAnnouncementIds = NormalizeSet(ReadAnnouncementIds);
        AutoShownAnnouncementIds = NormalizeSet(AutoShownAnnouncementIds);
        NotifiedAnnouncementIds = NormalizeSet(NotifiedAnnouncementIds);
    }

    private static HashSet<string> NormalizeSet(IEnumerable<string>? source)
        => new(
            (source ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.Ordinal);
}

public static class AnnouncementFeedParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public static AnnouncementFeed Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("公告数据为空。");
        }

        var raw = JsonSerializer.Deserialize<AnnouncementFeed>(json, JsonOptions)
            ?? throw new FormatException("无法解析公告 JSON 数据。");

        var normalized = new AnnouncementFeed
        {
            SchemaVersion = raw.SchemaVersion <= 0 ? 1 : raw.SchemaVersion,
            UpdatedAtUtc = raw.UpdatedAtUtc,
            Announcements = []
        };

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in raw.Announcements ?? [])
        {
            if (entry is null)
            {
                continue;
            }

            var id = entry.Id?.Trim() ?? string.Empty;
            var title = entry.Title?.Trim() ?? string.Empty;
            var content = NormalizeLineEndings(entry.Content);
            var summary = entry.Summary?.Trim() ?? string.Empty;

            if (string.IsNullOrEmpty(id)
                || string.IsNullOrEmpty(title)
                || (string.IsNullOrEmpty(content) && string.IsNullOrEmpty(summary))
                || !seenIds.Add(id))
            {
                continue;
            }

            var linkUrl = NormalizeSafeHttpsUrl(entry.LinkUrl);
            var linkText = string.IsNullOrEmpty(linkUrl)
                ? string.Empty
                : (string.IsNullOrWhiteSpace(entry.LinkText) ? "查看详情" : entry.LinkText.Trim());

            normalized.Announcements.Add(new AnnouncementEntry
            {
                Id = id,
                Title = title,
                Summary = summary,
                Content = string.IsNullOrEmpty(content) ? summary : content,
                Level = entry.Level,
                IsPinned = entry.IsPinned,
                IsArchived = entry.IsArchived,
                PublishedAtUtc = entry.PublishedAtUtc,
                UpdatedAtUtc = entry.UpdatedAtUtc,
                StartsAtUtc = entry.StartsAtUtc,
                ExpiresAtUtc = entry.ExpiresAtUtc,
                MinVersion = NormalizeOptionalText(entry.MinVersion),
                MaxVersion = NormalizeOptionalText(entry.MaxVersion),
                LinkText = linkText,
                LinkUrl = linkUrl
            });
        }

        return normalized;
    }

    public static IReadOnlyList<AnnouncementEntry> GetActiveAnnouncements(
        AnnouncementFeed? feed,
        DateTimeOffset nowUtc,
        Version? appVersion = null)
    {
        if (feed?.Announcements is not { Count: > 0 } items)
        {
            return [];
        }

        return items
            .Select((item, index) => (item, index))
            .Where(pair => pair.item.IsActiveAt(nowUtc, appVersion))
            .OrderByDescending(pair => pair.item.IsPinned)
            .ThenByDescending(pair => pair.item.PublishedAtUtc ?? DateTimeOffset.MinValue)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.item)
            .ToList();
    }

    public static IReadOnlyList<AnnouncementEntry> GetArchivedAnnouncements(
        AnnouncementFeed? feed,
        DateTimeOffset nowUtc,
        Version? appVersion = null)
    {
        if (feed?.Announcements is not { Count: > 0 } items)
        {
            return [];
        }

        return items
            .Select((item, index) => (item, index))
            .Where(pair => pair.item.IsArchivedAt(nowUtc, appVersion))
            .OrderByDescending(pair => pair.item.PublishedAtUtc ?? DateTimeOffset.MinValue)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.item)
            .ToList();
    }

    public static IReadOnlyList<AnnouncementEntry> GetUnreadActiveAnnouncements(
        AnnouncementFeed? feed,
        AnnouncementLocalState state,
        DateTimeOffset nowUtc,
        Version? appVersion = null)
        => GetActiveAnnouncements(feed, nowUtc, appVersion)
            .Where(item => !state.ReadAnnouncementIds.Contains(item.Id))
            .ToList();

    public static IReadOnlyList<AnnouncementEntry> GetPendingAutoPopupAnnouncements(
        AnnouncementFeed? feed,
        AnnouncementLocalState state,
        DateTimeOffset nowUtc,
        Version? appVersion = null)
        => GetActiveAnnouncements(feed, nowUtc, appVersion)
            .Where(item => item.RequiresAutoPopup
                && !state.ReadAnnouncementIds.Contains(item.Id)
                && !state.AutoShownAnnouncementIds.Contains(item.Id))
            .OrderByDescending(item => item.Level)
            .ThenByDescending(item => item.IsPinned)
            .ThenByDescending(item => item.PublishedAtUtc ?? DateTimeOffset.MinValue)
            .ToList();

    public static IReadOnlyList<AnnouncementEntry> GetUnnotifiedActiveAnnouncements(
        AnnouncementFeed? feed,
        AnnouncementLocalState state,
        DateTimeOffset nowUtc,
        Version? appVersion = null)
        => GetActiveAnnouncements(feed, nowUtc, appVersion)
            .Where(item => !state.ReadAnnouncementIds.Contains(item.Id)
                && !state.NotifiedAnnouncementIds.Contains(item.Id))
            .ToList();

    public static bool TryParseNormalizedVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = raw.Trim().TrimStart('v', 'V');
        var metadataIndex = text.IndexOfAny(['-', '+']);
        if (metadataIndex >= 0)
        {
            text = text[..metadataIndex];
        }

        if (!Version.TryParse(text, out var parsed) || parsed is null)
        {
            return false;
        }

        version = NormalizeVersion(parsed);
        return true;
    }

    public static Version NormalizeVersion(Version version)
        => new(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));

    private static string NormalizeLineEndings(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return raw
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
    }

    private static string? NormalizeOptionalText(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

    private static string NormalizeSafeHttpsUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var candidate = raw.Trim();
        return Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? uri.AbsoluteUri
            : string.Empty;
    }
}
