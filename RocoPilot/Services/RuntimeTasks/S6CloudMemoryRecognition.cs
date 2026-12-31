using RocoPilot.Helpers;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Services.RuntimeTasks;

internal enum S6CloudMemoryKind
{
    None = 0,
    MeiHao = 1,
    SuanSe = 2,
    QiMiao = 3,
    NanYiWangQue = 4
}

internal readonly record struct S6CloudMemoryMatch(
    S6CloudMemoryKind Kind,
    EncounterBloodlineKind Bloodline,
    string CanonicalName);

/// <summary>
/// S6「追忆云彩」破盾前云朵名称识别与占位名过滤。
/// 酸涩的记忆 → 污染；奇妙的记忆 → 奇异；美好的记忆 → 普通/混血；难以忘却的记忆 → 拾忆之境（必异色，由横幅异色通道接管）。
/// </summary>
internal static class S6CloudMemoryRecognition
{
    private const double SimilarityThreshold = 0.72;
    private const double LongCloudSimilarityThreshold = 0.70;

    private static readonly S6CloudMemoryMatch[] KnownClouds =
    [
        new(S6CloudMemoryKind.SuanSe, EncounterBloodlineKind.WuRan, "酸涩的记忆"),
        new(S6CloudMemoryKind.QiMiao, EncounterBloodlineKind.QiYi, "奇妙的记忆"),
        new(S6CloudMemoryKind.MeiHao, EncounterBloodlineKind.NormalOrHunXue, "美好的记忆"),
        new(S6CloudMemoryKind.NanYiWangQue, EncounterBloodlineKind.Unrecognized, "难以忘却的记忆")
    ];

    public static bool TryParse(string? recognizedText, out S6CloudMemoryMatch match)
    {
        match = default;
        var cleaned = TextMatchingHelper.CleanRecognizedText(recognizedText);
        if (cleaned.Length < 3 || string.Equals(cleaned, "记忆石", StringComparison.Ordinal))
        {
            return false;
        }

        // 先匹配完整标准名或明确前缀 + 记忆，避免与真实精灵名（如「记忆石」）冲突。
        if (cleaned.Contains("难以忘却的记忆", StringComparison.Ordinal)
            || cleaned.Contains("忘却的记忆", StringComparison.Ordinal)
            || (cleaned.Contains("难以", StringComparison.Ordinal) && cleaned.Contains("记忆", StringComparison.Ordinal))
            || (cleaned.Contains("忘却", StringComparison.Ordinal) && cleaned.Contains("记忆", StringComparison.Ordinal)))
        {
            match = KnownClouds[3];
            return true;
        }

        if (cleaned.Contains("酸涩的记忆", StringComparison.Ordinal)
            || (cleaned.Contains("酸涩", StringComparison.Ordinal) && cleaned.Contains("记忆", StringComparison.Ordinal)))
        {
            match = KnownClouds[0];
            return true;
        }

        if (cleaned.Contains("奇妙的记忆", StringComparison.Ordinal)
            || (cleaned.Contains("奇妙", StringComparison.Ordinal) && cleaned.Contains("记忆", StringComparison.Ordinal)))
        {
            match = KnownClouds[1];
            return true;
        }

        if (cleaned.Contains("美好的记忆", StringComparison.Ordinal)
            || (cleaned.Contains("美好", StringComparison.Ordinal) && cleaned.Contains("记忆", StringComparison.Ordinal)))
        {
            match = KnownClouds[2];
            return true;
        }

        // 兜底：单字 OCR 误识（例如“酸”识错成相近字），仅在长度 >= 4 且含“的”或“记忆”时按相似度选唯一最高项。
        if (cleaned.Length < 4 || (!cleaned.Contains('的') && !cleaned.Contains("记忆", StringComparison.Ordinal)))
        {
            return false;
        }

        S6CloudMemoryMatch best = default;
        var bestScore = 0d;
        var secondBestScore = 0d;
        foreach (var candidate in KnownClouds)
        {
            var score = TextMatchingHelper.CalculateSimilarity(cleaned, candidate.CanonicalName);
            if (score > bestScore)
            {
                secondBestScore = bestScore;
                bestScore = score;
                best = candidate;
            }
            else if (score > secondBestScore)
            {
                secondBestScore = score;
            }
        }

        var threshold = best.Kind == S6CloudMemoryKind.NanYiWangQue
            ? LongCloudSimilarityThreshold
            : SimilarityThreshold;
        if (bestScore >= threshold && bestScore - secondBestScore >= 0.08)
        {
            match = best;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 判断是否为云朵占位名，防止在破盾过渡帧被误记录为奇遇统计精灵名或待确认异色精灵名。
    /// </summary>
    public static bool IsPlaceholderName(string? recognizedText)
    {
        if (TryParse(recognizedText, out _))
        {
            return true;
        }

        var cleaned = TextMatchingHelper.CleanRecognizedText(recognizedText);
        return cleaned.Length >= 4
            && cleaned.EndsWith("的记忆", StringComparison.Ordinal);
    }
}
