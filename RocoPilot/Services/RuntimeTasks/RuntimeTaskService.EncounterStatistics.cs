using Microsoft.Extensions.Logging;
using RocoPilot.Configuration;
using RocoPilot.Helpers;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Encounters;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Overlay;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.RuntimeTasks;
using RocoPilot.Services.Encounters;
using RocoPilot.Services.Logging;
using static RocoPilot.Services.RuntimeTasks.RuntimeFrameRecognizer;

namespace RocoPilot.Services;

public sealed partial class RuntimeTaskService
{
    private static readonly TimeSpan EncounterDuplicateSuppressWindow = TimeSpan.FromSeconds(6);

    private const string CaptureButtonEnabledTemplateName = "battle-button-capture.png";
    private const string CaptureButtonDisabledTemplateName = "battle-button-capture-disabled.png";
    private const string CaptureButtonDisabledMarkerTemplateName = "battle-button-capture-disabled-marker.png";
    internal const string ShinyBannerIconTemplateName = "battle-shiny-banner-icon.png";
    internal const double ShinyBannerIconMatchThreshold = 0.78;
    private const string ShinyTipText = "发现异色精灵";
    private const double ShinyTipMatchThreshold = 0.78;
    private const int ShinyTipMinimumTextLength = 4;

    private static readonly string[] BattleTipRegionIds =
    [
        RecognitionRegionIds.BattleMessageTip,
        "battle-tip"
    ];
    private static readonly string[] BattleShinyTipRegionIds =
    [
        RecognitionRegionIds.BattleShinyTip
    ];
    private static readonly string[] BattleShinyBannerRegionIds =
    [
        RecognitionRegionIds.BattleShinyBanner
    ];
    private static readonly string[] BattleEnemyNameRegionIds =
    [
        RecognitionRegionIds.BattleEnemyName
    ];
    private static readonly string[] BattleCaptureButtonRegionIds =
    [
        RecognitionRegionIds.BattleCaptureButton
    ];
    internal static readonly ImageMatchOptions ShinyBannerIconMatchOptions = new()
    {
        Algorithm = ImageMatchAlgorithm.OpenCvCCoeffNormalized,
        MinimumScore = ShinyBannerIconMatchThreshold,
        ScaleTolerance = 0.02,
        AlphaThreshold = 16,
        SearchStep = 1
    };
    private static readonly ImageMatchOptions CaptureButtonEnabledMatchOptions = new()
    {
        MinimumScore = EncounterCaptureButtonRecognition.ButtonPresentScore,
        AlphaThreshold = 16,
        SearchStep = 1
    };
    private static readonly ImageMatchOptions CaptureButtonDisabledMatchOptions = new()
    {
        MinimumScore = EncounterCaptureButtonRecognition.ButtonPresentScore,
        AlphaThreshold = 16,
        SearchStep = 1
    };
    private static readonly ImageMatchOptions CaptureButtonDisabledMarkerMatchOptions = new()
    {
        MinimumScore = EncounterCaptureButtonRecognition.DisabledMarkerPresentScore,
        AlphaThreshold = 16,
        SearchStep = 1
    };

    private readonly object _encounterRecordLock = new();
    private readonly object _pendingShinyRecordLock = new();
    private readonly EncounterCaptureButtonStateTracker _encounterCaptureButtonStateTracker = new();
    private volatile bool _encounterStatisticsEnabled = true;
    private bool _hasActiveEncounterRecord;
    private string? _encounterRecordId;
    private PendingEncounterOverlay? _pendingEncounterOverlay;
    private string? _lastRecordedEncounterSeasonId;
    private DateTimeOffset _lastRecordedEncounterAt;
    private RuntimePendingShinyCapture? _pendingShinyCapture;
    private TemporaryEncounterRead? _temporaryEncounterRead;
    private long _s6CloudMemoryResolvedBattleId = -1;
    private sealed record TemporaryEncounterRead(long BattleId, string AccountUid, string EventId,
        string BucketId, DateTimeOffset DetectedAt);
    private sealed record PendingEncounterOverlay(string AccountUid, string Name,
        IReadOnlyList<InfoOverlayCounter> PreviousCounters, bool Saved = false);

    public bool EncounterStatisticsEnabled => _encounterStatisticsEnabled;

    public void SetEncounterStatisticsEnabled(bool isEnabled)
    {
        if (_encounterStatisticsEnabled == isEnabled) return;
        if (isEnabled && CurrentState is { } state)
            _ = _statisticsUidCoordinator.PrepareEnabledStatisticsAsync(state.Options);
        else if (!isEnabled)
            _statisticsUidCoordinator.Clear();

        _encounterStatisticsEnabled = isEnabled;
        _logger.LogInformation("奇遇统计{State}", isEnabled ? "已开启" : "已关闭");
        UpdateInfoOverlayTaskIndicators();
        NotifySettingsChanged();
        _ = SaveEncounterStatisticsEnabledAsync(isEnabled);
    }

    private async Task SaveEncounterStatisticsEnabledAsync(bool isEnabled)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(SettingsKeys.EncounterStatisticsEnabled, isEnabled);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存奇遇统计开关失败，下次启动会恢复为之前的状态");
        }
    }

    private IReadOnlyList<InfoOverlayCounter> UpdateEncounterOverlay(DateTimeOffset now, bool worldFrame)
    {
        lock (_encounterRecordLock)
        {
            var pending = _pendingEncounterOverlay;
            if (pending is null || pending.AccountUid != GetEncounterAccountUid())
            {
                _pendingEncounterOverlay = null;
                return GetCurrentSeasonEncounterCounters();
            }

            // 保存和退战谁先完成都可以。等两者都完成，再用同一份计数刷新两处。
            if (!worldFrame || !pending.Saved) return pending.PreviousCounters;

            var counters = GetCurrentSeasonEncounterCounters();
            var counter = counters.FirstOrDefault(item => TextMatchingHelper.AreSameSpiritName(item.CreatureName, pending.Name));
            if (counter is not null) _overlayActivities.Record(counter.CreatureName, counter.PollutionCount, now);
            _pendingEncounterOverlay = null;
            return counters;
        }
    }

    private IReadOnlyList<InfoOverlayCounter> GetCurrentSeasonEncounterCounters()
    {
        var season = _encounterSeasonConfigService.GetCurrentSeason();
        if (season is null)
        {
            return [];
        }

        season = EncounterSeasonTimeline.ResolveForRecording(_encounterSeasonConfigService.Load(), DateTimeOffset.Now, season);
        if (season.Id == EncounterSeasonTimeline.PendingSeasonId) return [];

        return _statisticsService.GetActiveAccountSeasonEncounters(season.Id)
            .Select(record => new InfoOverlayCounter(
                record.Name,
                record.Count,
                0,
                record.LastCapturedAt))
            .ToList();
    }

    private InfoOverlayPendingShinyCapture? GetCurrentPendingShinyCapture()
    {
        var pendingCaptures = _statisticsService.GetSelectedAccountPendingShinyCaptures();
        var pendingCapture = pendingCaptures.FirstOrDefault();
        return pendingCapture is null
            ? null
            : new InfoOverlayPendingShinyCapture(
                string.IsNullOrWhiteSpace(pendingCapture.Name) ? "未识别精灵" : pendingCapture.Name,
                pendingCapture.Season == EncounterSeasonTimeline.PendingSeasonId
                    ? EncounterSeasonTimeline.PendingSeasonName : pendingCapture.Season,
                pendingCapture.DetectedAt,
                pendingCaptures.Count);
    }

    private async Task UpdateRuntimeEncounterOcrSignalsAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        long battleId,
        CancellationToken cancellationToken)
    {
        var season = _encounterSeasonConfigService.GetCurrentSeason();
        if (season is null)
        {
            return;
        }

        if (state.Options.RecognitionOverlayEnabled)
        {
            await _frameRecognizer.RecognizeRegionTextAsync(state, frame, BattleTipRegionIds, cancellationToken);
        }

        if (battleId != _battle.BattleId) return;
        await TryRecordEncounterAfterRelievedAsync(
            state,
            frame,
            season,
            battleId,
            cancellationToken);
        await TryCompletePendingShinyNameAsync(state, frame, battleId, cancellationToken);
        await UpdateRuntimeSpiritNameAsync(state, frame, battleId, cancellationToken);
    }

    private async Task UpdateEncounterCaptureButtonStateAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        CancellationToken cancellationToken)
    {
        var season = _encounterSeasonConfigService.GetCurrentSeason();
        if (season is null)
        {
            return;
        }

        var observation = await RecognizeEncounterCaptureButtonStateAsync(
            state,
            frame,
            cancellationToken);
        ApplyEncounterCaptureButtonState(season, observation);
    }

    private async Task<EncounterCaptureButtonObservation> RecognizeEncounterCaptureButtonStateAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        CancellationToken cancellationToken)
    {
        var matchAlgorithm = _imageMatchingService.DefaultAlgorithm;
        var disabledMarkerTemplatePath = GetResolutionTemplatePath(
            state.RecognitionRegionConfig,
            CaptureButtonDisabledMarkerTemplateName);
        if (!_frameRecognizer.TemplateExists(disabledMarkerTemplatePath))
        {
            return new EncounterCaptureButtonObservation(
                EncounterCaptureButtonState.Unknown,
                0,
                0,
                0,
                matchAlgorithm);
        }

        var enabledMatchTask = _frameRecognizer.MatchRuntimeTemplateResultAsync(
            state,
            frame,
            BattleCaptureButtonRegionIds,
            CaptureButtonEnabledTemplateName,
            CaptureButtonEnabledMatchOptions,
            cancellationToken);
        var disabledMatchTask = _frameRecognizer.MatchRuntimeTemplateResultAsync(
            state,
            frame,
            BattleCaptureButtonRegionIds,
            CaptureButtonDisabledTemplateName,
            CaptureButtonDisabledMatchOptions,
            cancellationToken);
        await Task.WhenAll(
            enabledMatchTask,
            disabledMatchTask);
        var enabledMatch = await enabledMatchTask;
        var disabledMatch = await disabledMatchTask;
        var anchorMatch = enabledMatch.Score >= disabledMatch.Score
            ? enabledMatch
            : disabledMatch;
        RecognitionRegion alignedMarkerRegion;
        if (anchorMatch.Width > 0 && anchorMatch.Height > 0)
        {
            // 四周留少量对齐与缩放余量，避免按钮在小尺度命中时导致禁止标记的基准尺度被搜索区裁掉。
            var pad = Math.Max(2, (int)Math.Round(anchorMatch.Width * 0.05));
            var alignedLeft = Math.Max(0, anchorMatch.X - pad);
            var alignedTop = Math.Max(0, anchorMatch.Y - pad);
            var alignedRight = Math.Min(frame.Width, anchorMatch.X + anchorMatch.Width + pad);
            var alignedBottom = Math.Min(frame.Height, anchorMatch.Y + anchorMatch.Height + pad);
            alignedMarkerRegion = new RecognitionRegion
            {
                Id = RecognitionRegionIds.BattleCaptureButton,
                X = alignedLeft,
                Y = alignedTop,
                Width = Math.Max(0, alignedRight - alignedLeft),
                Height = Math.Max(0, alignedBottom - alignedTop),
                Enabled = true
            };
        }
        else
        {
            alignedMarkerRegion = new RecognitionRegion
            {
                Id = RecognitionRegionIds.BattleCaptureButton,
                Enabled = true
            };
        }
        var disabledMarkerMatchOptions = CreateScaledImageMatchOptions(
            CaptureButtonDisabledMarkerMatchOptions,
            frame,
            state.TargetWindow,
            state.RecognitionRegionConfig);
        var disabledMarkerMatch = await _imageMatchingService.MatchAsync(
            frame,
            alignedMarkerRegion,
            disabledMarkerTemplatePath,
            disabledMarkerMatchOptions,
            cancellationToken);
        var captureButtonRegion = FindRegion(
            state.RecognitionRegionConfig,
            BattleCaptureButtonRegionIds);
        _recognitionOverlayService.ShowImageMatchResult(
            captureButtonRegion.Id,
            disabledMarkerMatch.Score);
        var buttonState = EncounterCaptureButtonRecognition.Classify(
            enabledMatch.Score,
            disabledMatch.Score,
            disabledMarkerMatch.Score);
        return new EncounterCaptureButtonObservation(
            buttonState,
            enabledMatch.Score,
            disabledMatch.Score,
            disabledMarkerMatch.Score,
            matchAlgorithm);
    }

    private void ApplyEncounterCaptureButtonState(
        EncounterSeasonDefinition season,
        EncounterCaptureButtonObservation observation)
    {
        if (_encounterCaptureButtonStateTracker.Observe(observation.State))
        {
            const string source = "捕捉按钮状态";
            _logger.LogInformation("奇遇效果已解除（{Source}）", source);
            _logger.LogDebug(
                "奇遇解除判定：Season={SeasonId}, Algorithm={Algorithm}, EnabledScore={EnabledScore:F3}, DisabledScore={DisabledScore:F3}, DisabledMarkerScore={DisabledMarkerScore:F3}, EnabledConfirmations={EnabledConfirmationCount}/{RequiredEnabledConfirmationCount}",
                season.Id,
                observation.Algorithm,
                observation.EnabledScore,
                observation.DisabledScore,
                observation.DisabledMarkerScore,
                _encounterCaptureButtonStateTracker.EnabledConfirmationCount,
                EncounterCaptureButtonStateTracker.RequiredEnabledConfirmationCount);
            ApplyAutoBattleEncounterRelievedDetection(source);
        }
    }

    private async Task TryRecordEncounterAfterRelievedAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        EncounterSeasonDefinition season,
        long battleId,
        CancellationToken cancellationToken)
    {
        var pendingRead = _temporaryEncounterRead;
        if (!EncounterStatisticsEnabled
            || !_encounterCaptureButtonStateTracker.IsRelieved
            || (HasActiveEncounterRecord() && pendingRead?.BattleId != battleId)
            || _statisticsService.IsActiveAccountSelectionRequired)
        {
            return;
        }

        // 在异步 OCR 前固定这次奇遇的账号和时间，避免切换账号后记到其他账号。
        var accountUid = pendingRead?.BattleId == battleId ? pendingRead.AccountUid : GetEncounterAccountUid();
        if (accountUid is null) return;
        var detectedAt = pendingRead?.BattleId == battleId ? pendingRead.DetectedAt : DateTimeOffset.Now;
        season = EncounterSeasonTimeline.ResolveForRecording(_encounterSeasonConfigService.Load(), detectedAt, season);
        var enemyNameText = await _frameRecognizer.RecognizeRegionTextAsync(
            state,
            frame,
            BattleEnemyNameRegionIds,
            cancellationToken);
        if (S6CloudMemoryRecognition.IsPlaceholderName(enemyNameText))
        {
            return;
        }
        var enemyName = await MatchRecognizedSpiritNameAsync(enemyNameText, cancellationToken,
            season.Id == EncounterSeasonTimeline.PendingSeasonId || pendingRead?.BattleId == battleId);
        if (battleId != _battle.BattleId)
        {
            return;
        }

        NoteBattleSpirit(battleId, enemyName);
        _battle.ObserveEnemyName(battleId, enemyName);

        if (pendingRead is { } pending && pending.BattleId == battleId)
        {
            if (string.IsNullOrWhiteSpace(enemyNameText)) return;
            if (enemyName.Length > 0) enemyName = await ResolveEncounterStatisticsRecordNameAsync(enemyName, cancellationToken);
            if (battleId != _battle.BattleId) return;
            await _statisticsService.RecordTemporaryEncounterAsync(pending.AccountUid, pending.EventId,
                enemyNameText, enemyName, pending.DetectedAt, pending.BucketId);
            _temporaryEncounterRead = null;
            return;
        }
        // 正常赛季不创建新的暂存；识别失败时后续帧继续尝试，战斗操作不等待名称。
        if (season.Id != EncounterSeasonTimeline.PendingSeasonId && string.IsNullOrWhiteSpace(enemyName)) return;

        RefreshOverlayActivity(state, _overlayActivities.RecognizeSpirit(battleId, null, enemyName, DateTimeOffset.Now));
        await RecordEncounterAsync(
            season,
            enemyName,
            enemyNameText,
            detectedAt,
            accountUid,
            battleId,
            cancellationToken);
    }

    private async Task TryRecognizeS6CloudMemoryAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        long battleId,
        CancellationToken cancellationToken)
    {
        if (!_encounterCaptureButtonStateTracker.HasSeenDisabled
            || _encounterCaptureButtonStateTracker.IsRelieved
            || _battle.Bloodline != EncounterBloodlineKind.Unrecognized
            || _s6CloudMemoryResolvedBattleId == battleId)
        {
            return;
        }

        var enemyNameText = await _frameRecognizer.RecognizeRegionTextAsync(
            state,
            frame,
            BattleEnemyNameRegionIds,
            cancellationToken);
        if (battleId != _battle.BattleId)
        {
            return;
        }

        if (S6CloudMemoryRecognition.TryParse(enemyNameText, out var cloudMatch))
        {
            ApplyS6CloudMemoryMatch(battleId, cloudMatch);
        }
    }

    private void ApplyS6CloudMemoryMatch(long battleId, S6CloudMemoryMatch cloudMatch)
    {
        if (battleId != _battle.BattleId)
        {
            return;
        }

        _s6CloudMemoryResolvedBattleId = battleId;
        if (cloudMatch.Bloodline != EncounterBloodlineKind.Unrecognized)
        {
            if (_battle.ObserveBloodline(battleId, cloudMatch.Bloodline))
            {
                _logger.LogInformation(
                    "自动战斗：识别到云朵血脉 {Bloodline}（{CloudName}）",
                    AutoBattleSettingsRules.GetBloodlineDisplay(cloudMatch.Bloodline),
                    cloudMatch.CanonicalName);
            }
        }
        else if (cloudMatch.Kind == S6CloudMemoryKind.NanYiWangQue)
        {
            _logger.LogInformation("自动战斗：识别到拾忆之境云朵（{CloudName}）", cloudMatch.CanonicalName);
        }
    }

    private async Task<bool> TryUpdateRuntimeShinyBannerSignalAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        EncounterSeasonDefinition? season,
        long battleId,
        CancellationToken cancellationToken)
    {
        if (_battle.IsSuspendedForShiny || battleId != _battle.BattleId)
        {
            return false;
        }

        var region = state.RecognitionRegionConfig.Regions.FirstOrDefault(
            item => IsRegionMatch(item, BattleShinyBannerRegionIds));
        if (region is null)
        {
            return false;
        }

        var frameRegion = Services.Recognition.RecognitionRegionImageHelper.ToFrameRegion(
            region,
            frame,
            state.TargetWindow,
            state.RecognitionRegionConfig);
        if (frameRegion.Width <= 0 || frameRegion.Height <= 0)
        {
            return false;
        }

        // 先做 <0.1ms 级蓝星+金环像素存在性预筛并收窄水平搜索窗，绝大多数非异色帧直接跳过带掩膜的模板匹配。
        if (!TryGetShinyBannerCandidateRegion(frame, frameRegion, out var candidateRegion))
        {
            if (state.Options.RecognitionOverlayEnabled)
            {
                _recognitionOverlayService.ShowImageMatchResult(region.Id, 0);
            }

            return false;
        }

        var templatePath = GetResolutionTemplatePath(state.RecognitionRegionConfig, ShinyBannerIconTemplateName);
        if (!_frameRecognizer.TemplateExists(templatePath))
        {
            return false;
        }

        var matchOptions = CreateScaledImageMatchOptions(
            ShinyBannerIconMatchOptions,
            frame,
            state.TargetWindow,
            state.RecognitionRegionConfig);
        var match = await _imageMatchingService.MatchAsync(
            frame,
            candidateRegion,
            templatePath,
            matchOptions,
            cancellationToken);
        _recognitionOverlayService.ShowImageMatchResult(region.Id, match.Score);
        if (!match.IsMatch)
        {
            return false;
        }

        return await ApplyShinyDetectionAsync(
            $"横幅异色星标(score={match.Score:F3}, x={match.X}, y={match.Y})",
            "横幅异色识别",
            frame,
            season,
            battleId,
            DateTimeOffset.Now,
            GetEncounterAccountUid());
    }

    /// <summary>
    /// 快速预筛横幅条带内是否同时存在异色星标的亮蓝核心与暖金星环像素（步长 2 采样），
    /// 并将水平搜索区间收窄到亮蓝像素包围盒外扩一个图标宽度，避免对无关区域运行带掩膜的模板匹配。
    /// 即使在 854×480 下星标仍有约 20 个亮蓝采样点与 20 个暖金采样点，阈值为 6，留足安全余量。
    /// </summary>
    internal static bool TryGetShinyBannerCandidateRegion(
        CapturedFrame frame,
        RecognitionRegion region,
        out RecognitionRegion candidateRegion)
    {
        const int MinimumSamplesPerColor = 6;
        candidateRegion = new RecognitionRegion();
        if (region.Width <= 0 || region.Height <= 0 || frame.Width <= 0 || frame.Height <= 0)
        {
            return false;
        }

        var pixels = frame.Pixels;
        var stride = frame.Width * 4;
        var xStart = Math.Max(0, region.X);
        var yStart = Math.Max(0, region.Y);
        var xEnd = Math.Min(frame.Width, region.X + region.Width);
        var yEnd = Math.Min(frame.Height, region.Y + region.Height);
        if (xEnd <= xStart || yEnd <= yStart || frame.PixelByteLength < yEnd * stride)
        {
            return false;
        }

        var blueCount = 0;
        var goldCount = 0;
        var minBlueX = int.MaxValue;
        var maxBlueX = int.MinValue;
        for (var y = yStart; y < yEnd; y += 2)
        {
            var rowOffset = y * stride;
            for (var x = xStart; x < xEnd; x += 2)
            {
                var offset = rowOffset + x * 4;
                var b = pixels[offset];
                var g = pixels[offset + 1];
                var r = pixels[offset + 2];

                if (b >= 145 && b - r >= 75)
                {
                    blueCount++;
                    if (x < minBlueX) minBlueX = x;
                    if (x > maxBlueX) maxBlueX = x;
                }
                else if (r >= 195 && g >= 140 && r - b >= 75)
                {
                    goldCount++;
                }
            }
        }

        if (blueCount < MinimumSamplesPerColor || goldCount < MinimumSamplesPerColor)
        {
            return false;
        }

        var pad = Math.Max(24, region.Height);
        var left = Math.Max(xStart, minBlueX - pad);
        var right = Math.Min(xEnd, maxBlueX + pad);
        candidateRegion = new RecognitionRegion
        {
            Id = region.Id,
            X = left,
            Y = yStart,
            Width = Math.Max(0, right - left),
            Height = yEnd - yStart,
            Anchor = region.Anchor,
            Enabled = true
        };
        return candidateRegion.Width > 0 && candidateRegion.Height > 0;
    }

    private async Task<bool> TryUpdateRuntimeShinyTipSignalAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        EncounterSeasonDefinition? season,
        long battleId,
        CancellationToken cancellationToken)
    {
        var accountUid = GetEncounterAccountUid();
        var detectedAt = DateTimeOffset.Now;
        var tipText = await _frameRecognizer.RecognizeRegionTextAsync(
            state,
            frame,
            BattleShinyTipRegionIds,
            cancellationToken);

        return await ApplyShinyTipAsync(tipText, frame, season, battleId, detectedAt, accountUid);
    }

    private string? GetEncounterAccountUid() => _statisticsService.IsActiveAccountSelectionRequired ? null
            : _statisticsService.ActiveAccountUid ?? _statisticsService.SelectedAccountUid
                ?? _statisticsService.CurrentDocument.Accounts.FirstOrDefault()?.Uid;

    private async Task<bool> ApplyShinyTipAsync(string tipText, CapturedFrame frame, EncounterSeasonDefinition? season,
        long battleId, DateTimeOffset detectedAt, string? accountUid)
    {
        if (!IsShinyTip(tipText))
        {
            return false;
        }

        return await ApplyShinyDetectionAsync(tipText, "异色识别", frame, season, battleId, detectedAt, accountUid);
    }

    private async Task<bool> ApplyShinyDetectionAsync(string detailText, string source, CapturedFrame frame,
        EncounterSeasonDefinition? season, long battleId, DateTimeOffset detectedAt, string? accountUid)
    {
        if (battleId != _battle.BattleId) return false;
        if (ApplyAutoBattleShinySuspension(detailText, source, battleId))
            await _shinyNotification.NotifyAsync(frame);
        if (season is not null && EncounterStatisticsEnabled && !_statisticsService.IsActiveAccountSelectionRequired && accountUid is not null)
        {
            season = EncounterSeasonTimeline.ResolveForRecording(_encounterSeasonConfigService.Load(), detectedAt, season);
            RuntimePendingShinyCapture capture;
            lock (_pendingShinyRecordLock)
            {
                if (_pendingShinyCapture?.BattleId != battleId)
                    _pendingShinyCapture = new RuntimePendingShinyCapture(battleId, accountUid, season, detectedAt);
                capture = _pendingShinyCapture!;
            }
            // 名称 OCR 或图鉴匹配失败也不能丢掉已确认的异色提示。
            await capture.SaveAsync(_statisticsService);
        }
        return true;
    }

    private async Task RecordEncounterAsync(
        EncounterSeasonDefinition season,
        string enemyName,
        string rawText,
        DateTimeOffset now,
        string accountUid,
        long battleId,
        CancellationToken cancellationToken)
    {
        if (!EncounterStatisticsEnabled)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(enemyName))
            enemyName = await ResolveEncounterStatisticsRecordNameAsync(enemyName, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (battleId != _battle.BattleId || !EncounterStatisticsEnabled) return;

        // 统计照常入账，右侧面板在战斗和过场期间保留原次数。
        var pending = season.Id == EncounterSeasonTimeline.PendingSeasonId ? null
            : new PendingEncounterOverlay(accountUid, enemyName, GetCurrentSeasonEncounterCounters());
        if (!TryReserveEncounterRecord(battleId, season.Id, now, pending, out var recordId))
        {
            return;
        }

        try
        {
            if (season.Id == EncounterSeasonTimeline.PendingSeasonId)
            {
                var bucketId = await _statisticsService.RecordTemporaryEncounterAsync(accountUid, recordId, rawText, enemyName, now);
                if (bucketId is null) return;
                if (string.IsNullOrWhiteSpace(rawText))
                    _temporaryEncounterRead = new(battleId, accountUid, recordId, bucketId, now);
                _logger.LogInformation("奇遇统计：新赛季奇遇已暂存，精灵 {Spirit}，账号 {Uid}",
                    string.IsNullOrWhiteSpace(enemyName) ? "待识别" : enemyName, accountUid);
                return;
            }

            var document = await _statisticsService.RecordEncounterAsync(season, enemyName, now, accountUid);
            var currentCount = document.Accounts.FirstOrDefault(account => account.Uid == accountUid)?.Seasons
                .FirstOrDefault(item => item.Id == season.Id)?.Encounters
                .FirstOrDefault(item => TextMatchingHelper.AreSameSpiritName(item.Name, enemyName))?.Count ?? 0;
            lock (_encounterRecordLock)
            {
                if (pending is not null && ReferenceEquals(_pendingEncounterOverlay, pending))
                    _pendingEncounterOverlay = currentCount > 0 ? pending with { Saved = true } : null;
            }
            if (currentCount == 0) return;
            _logger.LogInformation(
                "奇遇统计：{SpiritName} 奇遇 +1（当前 {Count}）",
                enemyName,
                currentCount);
        }
        catch
        {
            // 保存失败时允许后续帧重试；不能把尚未落盘的事件当成已经记录。
            lock (_encounterRecordLock)
            {
                if (ReferenceEquals(_pendingEncounterOverlay, pending)) _pendingEncounterOverlay = null;
                if (_lastRecordedEncounterAt == now && _encounterRecordId == recordId)
                {
                    _hasActiveEncounterRecord = false;
                    _lastRecordedEncounterAt = default;
                }
            }
            throw;
        }
    }

    private async Task TryCompletePendingShinyNameAsync(
        RuntimeTaskState state,
        CapturedFrame frame,
        long battleId,
        CancellationToken cancellationToken)
    {
        RuntimePendingShinyCapture? capture;
        lock (_pendingShinyRecordLock) capture = _pendingShinyCapture;
        if (!EncounterStatisticsEnabled || capture is null || capture.BattleId != battleId
            || battleId != _battle.BattleId || capture.HasName) return;

        // 即使异色提示已消失，首次保存失败仍可重试；与自动战斗的名称判定解耦。
        await capture.SaveAsync(_statisticsService);
        var rawText = await _frameRecognizer.RecognizeRegionTextAsync(
            state, frame, BattleEnemyNameRegionIds, cancellationToken);
        if (battleId != _battle.BattleId || S6CloudMemoryRecognition.IsPlaceholderName(rawText)) return;
        await capture.SaveAsync(_statisticsService, rawText);
        var name = await MatchRecognizedSpiritNameAsync(rawText, cancellationToken, capture.IsTemporary);
        if (string.IsNullOrWhiteSpace(name)) return;
        name = await ResolveEncounterStatisticsRecordNameAsync(name, cancellationToken);
        if (battleId != _battle.BattleId) return;
        await capture.SaveAsync(_statisticsService, rawText, name);
        NoteBattleSpirit(battleId, name);
        _logger.LogInformation("异色识别：{SpiritName} 已暂存，等待在统计页面确认", name);
    }

    private bool TryReserveEncounterRecord(long battleId, string seasonId, DateTimeOffset now,
        PendingEncounterOverlay? pending, out string recordId)
    {
        lock (_encounterRecordLock)
        {
            recordId = string.Empty;
            if (battleId != _battle.BattleId) return false;
            if (string.Equals(_lastRecordedEncounterSeasonId, seasonId, StringComparison.OrdinalIgnoreCase)
                && (_hasActiveEncounterRecord || now - _lastRecordedEncounterAt < EncounterDuplicateSuppressWindow))
            {
                return false;
            }

            _lastRecordedEncounterSeasonId = seasonId;
            _encounterRecordId ??= Guid.NewGuid().ToString("N");
            recordId = _encounterRecordId;
            _lastRecordedEncounterAt = now;
            _hasActiveEncounterRecord = true;
            _pendingEncounterOverlay = pending;
            return true;
        }
    }

    private bool HasActiveEncounterRecord()
    {
        lock (_encounterRecordLock)
        {
            return _hasActiveEncounterRecord;
        }
    }

    private void ResetEncounterRecordSuppression()
    {
        _temporaryEncounterRead = null;
        _s6CloudMemoryResolvedBattleId = -1;
        lock (_encounterRecordLock)
        {
            _hasActiveEncounterRecord = false;
            _encounterRecordId = null;
            if (_scene != GameScene.World) _pendingEncounterOverlay = null;
        }

        lock (_pendingShinyRecordLock)
        {
            _pendingShinyCapture = null;
        }

        _encounterCaptureButtonStateTracker.Reset();
    }

    private async Task<string> MatchRecognizedSpiritNameAsync(
        string recognizedText,
        CancellationToken cancellationToken, bool exactOnly = false)
    {
        if (S6CloudMemoryRecognition.IsPlaceholderName(recognizedText))
        {
            return string.Empty;
        }

        try
        {
            var name = await _spiritCatalogService.MatchSpiritNameAsync(
                recognizedText,
                exactOnly ? 1 : GetSpiritNameMatchThreshold(),
                cancellationToken);
            _spiritNameFailures.Reset();
            return name;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 后台 OCR 每秒都会走到这里，同一种故障不逐次记录。
            if (_spiritNameFailures.TryEnter(out var skipped))
            {
                _logger.LogWarning(ex, "精灵名与图鉴匹配时出错，本次识别到的名字已跳过{Repeat}",
                    RepeatedFailureGate.Describe(skipped));
            }

            return string.Empty;
        }
    }

    private double GetSpiritNameMatchThreshold()
    {
        return _encounterSeasonConfigService.Load().SpiritNameMatchThreshold;
    }

    private async Task<string> ResolveEncounterStatisticsRecordNameAsync(
        string spiritName,
        CancellationToken cancellationToken)
    {
        var normalizedName = TextMatchingHelper.NormalizeSpiritNameForDisplay(spiritName);
        if (normalizedName.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            var resolvedName = await _spiritCatalogService.ResolveEvolutionRecordNameAsync(
                normalizedName,
                cancellationToken);
            return string.IsNullOrWhiteSpace(resolvedName)
                ? normalizedName
                : resolvedName;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(
                ex,
                "查找 {SpiritName} 的进化链最低阶名称时出错，统计按识别到的名字记录",
                normalizedName);
            return normalizedName;
        }
    }

    private static bool IsShinyTip(string tipText)
    {
        var normalized = TextMatchingHelper.CleanRecognizedText(tipText);
        if (normalized.Length < ShinyTipMinimumTextLength)
        {
            return false;
        }

        if (normalized.Contains("异色", StringComparison.OrdinalIgnoreCase)
            && normalized.Contains("精灵", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var similarity = Math.Max(
            TextMatchingHelper.CalculateSimilarity(normalized, ShinyTipText),
            TextMatchingHelper.CalculateSimilarity(normalized, "异色精灵"));
        return similarity >= ShinyTipMatchThreshold;
    }

    private sealed record EncounterCaptureButtonObservation(
        EncounterCaptureButtonState State,
        double EnabledScore,
        double DisabledScore,
        double DisabledMarkerScore,
        ImageMatchAlgorithm Algorithm);
}
