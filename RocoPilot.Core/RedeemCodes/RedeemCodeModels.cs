#nullable enable

using System.Text.Json;
using System.Text.Json.Serialization;

namespace RocoPilot.Core.RedeemCodes;

public sealed class RedeemCodeFeed
{
    public int SchemaVersion { get; set; } = 1;

    public string Source { get; set; } = string.Empty;

    public DateTimeOffset? SourceUpdatedAtUtc { get; set; }

    public DateTimeOffset? SyncedAtUtc { get; set; }

    public List<RedeemCodeEntry> Codes { get; set; } = [];
}

public sealed class RedeemCodeEntry
{
    public string Id { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;

    public string Reward { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public bool IsExpired { get; set; }

    public string CreatedDate { get; set; } = string.Empty;

    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public DateTimeOffset? ExpiresAtUtc { get; set; }

    public bool IsActiveAt(DateTimeOffset nowUtc)
        => !IsExpired && (ExpiresAtUtc is null || ExpiresAtUtc > nowUtc);
}

public sealed class RedeemCodeLocalState
{
    public HashSet<string> ReadCodeIds { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> NotifiedCodeIds { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> RedeemedCodeIds { get; set; } = new(StringComparer.Ordinal);

    public RedeemCodeFeed? CachedFeed { get; set; }

    public void Normalize()
    {
        ReadCodeIds = new HashSet<string>(
            (ReadCodeIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.Ordinal);
        NotifiedCodeIds = new HashSet<string>(
            (NotifiedCodeIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.Ordinal);
        RedeemedCodeIds = new HashSet<string>(
            (RedeemedCodeIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.Ordinal);
    }
}

public enum RedeemCodeToastOutcome
{
    None,
    Succeeded,
    AlreadyRedeemed,
    InvalidOrExpired,
    RateLimited,
    UnknownFailure
}

public static class RedeemCodeToastClassifier
{
    private static readonly string[] SuccessKeywords =
    [
        "成功"
    ];

    private static readonly string[] AlreadyRedeemedKeywords =
    [
        "限量",
        "上限",
        "已领",
        "已兑",
        "重复",
        "使用过",
        "已使用",
        "已激活"
    ];

    private static readonly string[] InvalidOrExpiredKeywords =
    [
        "过期",
        "失效",
        "不存在",
        "无效",
        "错误",
        "不正确",
        "未开始",
        "已结束",
        "无法使用",
        "不在"
    ];

    private static readonly string[] RateLimitedKeywords =
    [
        "频繁",
        "过快",
        "稍后",
        "繁忙"
    ];

    public static RedeemCodeToastOutcome Classify(string? rawText)
    {
        var normalized = Normalize(rawText);
        if (string.IsNullOrEmpty(normalized))
        {
            return RedeemCodeToastOutcome.None;
        }

        if (ContainsAny(normalized, SuccessKeywords))
        {
            return RedeemCodeToastOutcome.Succeeded;
        }

        if (ContainsAny(normalized, AlreadyRedeemedKeywords))
        {
            return RedeemCodeToastOutcome.AlreadyRedeemed;
        }

        if (ContainsAny(normalized, RateLimitedKeywords))
        {
            return RedeemCodeToastOutcome.RateLimited;
        }

        if (ContainsAny(normalized, InvalidOrExpiredKeywords))
        {
            return RedeemCodeToastOutcome.InvalidOrExpired;
        }

        return RedeemCodeToastOutcome.UnknownFailure;
    }

    public static string Normalize(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        return string.Concat(rawText.Where(ch => !char.IsWhiteSpace(ch)));
    }

    private static bool ContainsAny(string text, IReadOnlyList<string> keywords)
    {
        foreach (var keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

public static class RedeemCodeFeedParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public static RedeemCodeFeed Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("兑换码数据为空。");
        }

        var raw = JsonSerializer.Deserialize<RedeemCodeFeed>(json, JsonOptions)
            ?? throw new FormatException("无法解析兑换码 JSON 数据。");

        var normalized = new RedeemCodeFeed
        {
            SchemaVersion = raw.SchemaVersion <= 0 ? 1 : raw.SchemaVersion,
            Source = raw.Source?.Trim() ?? string.Empty,
            SourceUpdatedAtUtc = raw.SourceUpdatedAtUtc,
            SyncedAtUtc = raw.SyncedAtUtc,
            Codes = []
        };

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in raw.Codes ?? [])
        {
            if (entry is null)
            {
                continue;
            }

            var id = entry.Id?.Trim() ?? string.Empty;
            var code = entry.Code?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(code) || !seenIds.Add(id))
            {
                continue;
            }

            normalized.Codes.Add(new RedeemCodeEntry
            {
                Id = id,
                Code = code,
                Reward = entry.Reward?.Trim() ?? string.Empty,
                Note = entry.Note?.Trim() ?? string.Empty,
                IsExpired = entry.IsExpired,
                CreatedDate = entry.CreatedDate?.Trim() ?? string.Empty,
                UpdatedAtUtc = entry.UpdatedAtUtc,
                ExpiresAtUtc = entry.ExpiresAtUtc
            });
        }

        return normalized;
    }

    public static IReadOnlyList<RedeemCodeEntry> GetActiveCodes(RedeemCodeFeed? feed, DateTimeOffset nowUtc)
        => feed?.Codes.Where(item => item.IsActiveAt(nowUtc)).ToList() ?? [];

    public static IReadOnlyList<RedeemCodeEntry> GetExpiredCodes(RedeemCodeFeed? feed, DateTimeOffset nowUtc)
        => feed?.Codes.Where(item => !item.IsActiveAt(nowUtc)).ToList() ?? [];

    public static IReadOnlyList<RedeemCodeEntry> GetUnreadActiveCodes(
        RedeemCodeFeed? feed,
        RedeemCodeLocalState state,
        DateTimeOffset nowUtc)
        => GetActiveCodes(feed, nowUtc)
            .Where(item => !state.ReadCodeIds.Contains(item.Id))
            .ToList();

    public static IReadOnlyList<RedeemCodeEntry> GetUnnotifiedActiveCodes(
        RedeemCodeFeed? feed,
        RedeemCodeLocalState state,
        DateTimeOffset nowUtc)
        => GetActiveCodes(feed, nowUtc)
            .Where(item => !state.ReadCodeIds.Contains(item.Id) && !state.NotifiedCodeIds.Contains(item.Id))
            .ToList();

    public static IReadOnlyList<RedeemCodeEntry> GetPendingRedeemCodes(
        RedeemCodeFeed? feed,
        RedeemCodeLocalState state,
        DateTimeOffset nowUtc)
        => GetActiveCodes(feed, nowUtc)
            .Where(item => !state.RedeemedCodeIds.Contains(item.Id))
            .ToList();
}
