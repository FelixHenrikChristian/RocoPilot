using System.Diagnostics;

using Microsoft.Extensions.Logging;

using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Contracts.Services.TextRecognition;
using RocoPilot.Core.RedeemCodes;
using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Input;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Models.TextRecognition;
using RocoPilot.Services.IndependentTasks.Engine;
using RocoPilot.Services.Recognition;
using RocoPilot.Services.RedeemCodes;
using RocoPilot.Services.TextRecognition;

namespace RocoPilot.Services.IndependentTasks;

public sealed class RedeemCodeRunner(
    IScreenCaptureService capture,
    IImageMatchingService images,
    IKeyboardInputService keyboard,
    IMouseInputService mouse,
    ITextRecognitionService ocr,
    OnnxTextLocator textLocator,
    IClipboardTextService clipboard,
    IRedeemWindowFinder windowFinder,
    IGameWindowService? gameWindowService = null,
    ILogger<RedeemCodeRunner>? logger = null)
{
    private enum Step { World, Menu, Settings, UserTab, RedeemPage, Exit }

    private const double TemplateThreshold = 0.88;
    private static readonly TimeSpan ToastWaitTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ToastClearTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RedeemPageLoadTimeout = TimeSpan.FromSeconds(25);

    /// <summary>供单元测试调整节奏，避免回放白等真实动画。</summary>
    internal int InputActionDelayMs { get; init; } = 120;
    internal int ToastPollDelayMs { get; init; } = 320;
    internal int BetweenCodesDelayMs { get; init; } = 500;
    internal int RateLimitRetryDelayMs { get; init; } = 2200;

    internal sealed record CdKeyPageLayout(
        RecognitionRegion TitleBounds,
        RecognitionRegion ClaimBounds,
        RecognitionRegion? InputBounds,
        RecognitionRegion ClientBounds,
        int InputClientX,
        int InputClientY,
        int ClaimClientX,
        int ClaimClientY,
        double EstimatedScale);

    public async Task<string> RunAsync(
        RuntimeTaskState state,
        IReadOnlyList<RedeemCodeEntry> codes,
        Action<IndependentTaskProgress> progress,
        Func<RedeemCodeEntry, RedeemCodeToastOutcome, string?, Task>? onCodeProcessed,
        CancellationToken token)
    {
        if (codes.Count == 0)
        {
            return "成功：没有待兑换的兑换码";
        }

        var hadPreviousClipboard = clipboard.TryGetText(out var previousClipboardText);
        CaptureTargetWindow? trackedCdKeyWindow = null;

        try
        {
            var gameWindow = state.TargetWindow;
            var loop = new TaskLoop<Step>(
                "兑换码领取",
                state,
                capture,
                keyboard,
                mouse,
                progress,
                StageLabel,
                Describe,
                Step.World,
                token,
                logger);

            var succeededCount = 0;
            var alreadyRedeemedCount = 0;
            var failedCount = 0;
            var unrecognizedCount = 0;
            var processedAllCodes = false;

            while (true)
            {
                token.ThrowIfCancellationRequested();

                if (loop.Step == Step.RedeemPage && !processedAllCodes)
                {
                    var pageResult = await ProcessRedeemPageAsync(
                        state,
                        codes,
                        progress,
                        onCodeProcessed,
                        w => trackedCdKeyWindow = w,
                        token);

                    succeededCount = pageResult.Succeeded;
                    alreadyRedeemedCount = pageResult.AlreadyRedeemed;
                    failedCount = pageResult.Failed;
                    unrecognizedCount = pageResult.Unrecognized;
                    processedAllCodes = true;
                    loop.CommittedOutcome = FormatOutcome(succeededCount, alreadyRedeemedCount, failedCount, unrecognizedCount);

                    if (trackedCdKeyWindow is not null)
                    {
                        capture.Release(trackedCdKeyWindow, state.Options.CaptureMethod);
                        trackedCdKeyWindow = null;
                    }

                    gameWindowService?.TryBringGameWindowToForeground(gameWindow);
                    loop.RequireFreshFrame();
                    loop.Advance(Step.Exit, "返回大世界", retryable: false);
                    continue;
                }

                using var frame = await loop.NextFrameAsync();
                if (frame is null)
                {
                    continue;
                }

                var screen = new DailyTaskScreen(frame, gameWindow, images);
                Task<ImageMatchResult?> MenuSettings() => screen.Find("redeem-code/menu-settings", 420, 1020, 540, 1140, token, TemplateThreshold);
                Task<ImageMatchResult?> SettingsHeader() => screen.Find("redeem-code/settings-header", 80, 0, 300, 110, token, TemplateThreshold);
                Task<ImageMatchResult?> SettingsUserTab() => screen.Find("redeem-code/settings-user-tab", 100, 440, 240, 600, token, TemplateThreshold);
                Task<ImageMatchResult?> RedeemLabel() => screen.Find("redeem-code/redeem-label", 290, 320, 520, 760, token, TemplateThreshold);

                var result = await loop.RunStepAsync(async () =>
                {
                    switch (loop.Step)
                    {
                        case Step.World:
                            if (windowFinder.FindRedeemWindow() is not null)
                            {
                                loop.Advance(Step.RedeemPage, retryable: false);
                            }
                            else if (await RedeemLabel() is not null)
                            {
                                loop.Advance(Step.UserTab, retryable: false);
                            }
                            else if (await SettingsHeader() is not null)
                            {
                                loop.Advance(Step.Settings, retryable: false);
                            }
                            else if (await MenuSettings() is not null)
                            {
                                loop.Advance(Step.Menu, retryable: false);
                            }
                            else if (await screen.World(token) is not null && await loop.KeyAsync("Esc"))
                            {
                                loop.Advance(Step.Menu);
                            }

                            break;

                        case Step.Menu:
                            if (await SettingsHeader() is not null)
                            {
                                loop.Advance(Step.Settings, retryable: false);
                            }
                            else if (await MenuSettings() is { } gear && await loop.ClickAsync(screen, gear))
                            {
                                loop.Advance(Step.Settings);
                            }

                            break;

                        case Step.Settings:
                            if (await RedeemLabel() is not null)
                            {
                                loop.Advance(Step.UserTab, retryable: false);
                            }
                            else if (await SettingsHeader() is not null
                                && await SettingsUserTab() is { } userTab
                                && await loop.ClickAsync(screen, userTab))
                            {
                                loop.Advance(Step.UserTab);
                            }

                            break;

                        case Step.UserTab:
                            if (windowFinder.FindRedeemWindow() is not null)
                            {
                                loop.Advance(Step.RedeemPage, retryable: false);
                                break;
                            }

                            if (await FindRedeemGoButtonAsync(screen, await RedeemLabel(), token) is { } goButton
                                && await loop.ClickAsync(screen, goButton))
                            {
                                loop.Advance(Step.RedeemPage);
                            }

                            break;

                        case Step.Exit:
                            if (await screen.World(token) is not null)
                            {
                                return FormatOutcome(succeededCount, alreadyRedeemedCount, failedCount, unrecognizedCount);
                            }

                            if (windowFinder.FindRedeemWindow() is { } strayWindow)
                            {
                                await CloseRedeemPageAsync(state, strayWindow, token);
                                loop.RequireFreshFrame();
                                break;
                            }

                            if (await RedeemLabel() is not null || await SettingsHeader() is not null || await MenuSettings() is not null)
                            {
                                await loop.RepeatKeyAsync("Esc");
                            }
                            else
                            {
                                await loop.EscapeUnknownAsync();
                            }

                            break;
                    }

                    return null;
                });

                if (result is not null)
                {
                    return result;
                }
            }
        }
        finally
        {
            if (trackedCdKeyWindow is not null)
            {
                try
                {
                    capture.Release(trackedCdKeyWindow, state.Options.CaptureMethod);
                }
                catch (Exception ex)
                {
                    logger?.LogDebug(ex, "释放 CDKey 兑换页捕获会话失败");
                }
            }

            if (hadPreviousClipboard && previousClipboardText is not null)
            {
                _ = clipboard.TrySetText(previousClipboardText);
            }
        }
    }

    private async Task<ImageMatchResult?> FindRedeemGoButtonAsync(
        DailyTaskScreen screen,
        ImageMatchResult? labelMatch,
        CancellationToken token)
    {
        if (labelMatch is null)
        {
            return null;
        }

        var rightColumn = screen.Region(1620, 0, 1940, 1152);
        var marginY = (int)Math.Round(34 * screen.Scale);
        var rowTop = Math.Max(0, labelMatch.Y - marginY);
        var rowHeight = labelMatch.Height + marginY * 2;
        var rowRegion = new RecognitionRegion
        {
            X = rightColumn.X,
            Y = rowTop,
            Width = rightColumn.Width,
            Height = rowHeight,
            Enabled = true
        };

        return await screen.Find("redeem-code/go-button", rowRegion, token, TemplateThreshold);
    }

    private async Task<(int Succeeded, int AlreadyRedeemed, int Failed, int Unrecognized)> ProcessRedeemPageAsync(
        RuntimeTaskState state,
        IReadOnlyList<RedeemCodeEntry> codes,
        Action<IndependentTaskProgress> progress,
        Func<RedeemCodeEntry, RedeemCodeToastOutcome, string?, Task>? onCodeProcessed,
        Action<CaptureTargetWindow?> trackWindow,
        CancellationToken token)
    {
        progress(new("打开兑换页", "等待 CDKey 兑换页加载"));

        var (activeWindow, layout) = await WaitForRedeemPageLayoutAsync(
            state,
            trackWindow,
            progress,
            token);

        var succeeded = 0;
        var alreadyRedeemed = 0;
        var failed = 0;
        var unrecognized = 0;

        // 独立 CDKey 兑换页是浏览器弹窗，PostMessage 无法把 Ctrl+V 送进内嵌 WebView 输入框，自动切为 SendInput。
        var configuredMethod = state.Options.AutoBattleSettings.KeyboardInputMethod;
        var method = activeWindow.Hwnd != state.TargetWindow.Hwnd && configuredMethod == KeyboardInputMethod.PostMessage
            ? KeyboardInputMethod.SendInput
            : configuredMethod;
        var keyOptions = new KeyboardInputOptions
        {
            Method = method,
            HoldDurationMs = state.Options.AutoBattleSettings.KeyboardHoldDurationMs
        };

        for (var i = 0; i < codes.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = codes[i];
            progress(new("兑换中", $"正在兑换 {i + 1}/{codes.Count}", entry.Code));

            if (i > 0)
            {
                await WaitForToastClearAsync(state, activeWindow, layout, token);
                if (BetweenCodesDelayMs > 0)
                {
                    await Task.Delay(BetweenCodesDelayMs, token);
                }
            }

            var (outcome, toastText) = await RedeemSingleCodeAsync(
                state,
                activeWindow,
                layout,
                entry,
                method,
                keyOptions,
                token);

            if (outcome == RedeemCodeToastOutcome.RateLimited)
            {
                logger?.LogWarning("兑换码 {Code} 触发频率限制（{Text}），稍后重试一次", entry.Code, toastText);
                await Task.Delay(RateLimitRetryDelayMs, token);
                await WaitForToastClearAsync(state, activeWindow, layout, token);
                (outcome, toastText) = await RedeemSingleCodeAsync(
                    state,
                    activeWindow,
                    layout,
                    entry,
                    method,
                    keyOptions,
                    token);
            }

            switch (outcome)
            {
                case RedeemCodeToastOutcome.Succeeded:
                    succeeded++;
                    logger?.LogInformation("兑换码 {Code} 兑换成功（{Text}）", entry.Code, toastText);
                    break;

                case RedeemCodeToastOutcome.AlreadyRedeemed:
                    alreadyRedeemed++;
                    logger?.LogInformation("兑换码 {Code} 已领取或达到限量（{Text}）", entry.Code, toastText);
                    break;

                case RedeemCodeToastOutcome.None:
                    unrecognized++;
                    logger?.LogWarning("兑换码 {Code} 已提交，但未识别到结果提示", entry.Code);
                    break;

                default:
                    failed++;
                    logger?.LogWarning("兑换码 {Code} 未能领取（状态 {Outcome}，提示：{Text}）",
                        entry.Code, outcome, string.IsNullOrWhiteSpace(toastText) ? "未识别到提示" : toastText);
                    break;
            }

            if (onCodeProcessed is not null)
            {
                await onCodeProcessed(entry, outcome, toastText);
            }
        }

        progress(new("结束兑换", "关闭 CDKey 兑换页返回游戏"));
        await CloseRedeemPageAsync(state, activeWindow, token);
        return (succeeded, alreadyRedeemed, failed, unrecognized);
    }

    private async Task<(CaptureTargetWindow Window, CdKeyPageLayout Layout)> WaitForRedeemPageLayoutAsync(
        RuntimeTaskState state,
        Action<CaptureTargetWindow?> trackWindow,
        Action<IndependentTaskProgress> progress,
        CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        var triedBringToFront = false;

        while (timer.Elapsed < RedeemPageLoadTimeout)
        {
            token.ThrowIfCancellationRequested();
            if (!keyboard.IsWindowAvailable(state.TargetWindow.Hwnd))
            {
                throw new InvalidOperationException("游戏窗口已关闭。");
            }

            var cdKeyWindow = windowFinder.FindRedeemWindow();
            var candidateWindow = cdKeyWindow ?? state.TargetWindow;
            trackWindow(cdKeyWindow);

            if (cdKeyWindow is not null && !keyboard.IsWindowForeground(cdKeyWindow.Hwnd))
            {
                if (!triedBringToFront)
                {
                    triedBringToFront = true;
                    gameWindowService?.TryBringGameWindowToForeground(cdKeyWindow);
                }
                else if (!keyboard.IsWindowForeground(state.TargetWindow.Hwnd))
                {
                    progress(new("打开兑换页", "已暂停，等待切回兑换页"));
                    await Task.Delay(300, token);
                    continue;
                }
            }

            using var frame = await Task.Run(() => capture.Capture(candidateWindow, state.Options.CaptureMethod), token);
            if (frame is not null)
            {
                var layout = await DetectCdKeyLayoutAsync(textLocator, images, frame, candidateWindow, token);
                if (layout is not null)
                {
                    logger?.LogDebug(
                        "已定位 CDKey 兑换页（窗口 {Title} {ClientW}x{ClientH}，帧 {FrameW}x{FrameH}）：输入框 ({InputX},{InputY})，领取 ({ClaimX},{ClaimY})，缩放 {Scale:F2}",
                        candidateWindow.Title,
                        candidateWindow.ClientWidth,
                        candidateWindow.ClientHeight,
                        frame.Width,
                        frame.Height,
                        layout.InputClientX,
                        layout.InputClientY,
                        layout.ClaimClientX,
                        layout.ClaimClientY,
                        layout.EstimatedScale);
                    return (candidateWindow, layout);
                }
            }

            await Task.Delay(Math.Max(150, ToastPollDelayMs), token);
        }

        throw new TaskStalledException("兑换码领取等待超时：未检测到 CDKey 兑换页。");
    }

    /// <summary>
    /// 统一使用 ONNX 文字检测定位 CDKey 兑换页中的「兑换码」「请输入兑换码」「领取」三处文本，
    /// 天然适应任意分辨率、屏幕比例、黑边、Windows DPI 与网页缩放，不依赖模板尺度。
    /// </summary>
    internal static async Task<CdKeyPageLayout?> DetectCdKeyLayoutAsync(
        OnnxTextLocator textLocator,
        IImageMatchingService images,
        CapturedFrame frame,
        CaptureTargetWindow window,
        CancellationToken token)
    {
        RecognitionRegionImageHelper.TryGetClientAreaInCapturedFrame(frame, window, out var cx, out var cy, out var cw, out var ch);
        if (cw <= 0 || ch <= 0)
        {
            return null;
        }

        var boxes = await textLocator.DetectTextBoxesAsync(frame, window, token);
        if (boxes.Count == 0)
        {
            return null;
        }

        var claimCandidates = boxes
            .Where(item => item.Text == "领取" || (item.Text.Contains("领取", StringComparison.Ordinal) && item.Text.Length <= 4))
            .OrderByDescending(item => item.Region.Y)
            .ToList();

        var titleCandidates = boxes
            .Where(item => item.Text.Contains("兑换码", StringComparison.Ordinal)
                && !item.Text.Contains("请输入", StringComparison.Ordinal)
                && !item.Text.Contains("CDKey", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (claimCandidates.Count == 0 || titleCandidates.Count == 0)
        {
            return null;
        }

        // 配对上下对齐的「兑换码」标题与「领取」按钮，杜绝页面其他文字误配。
        RecognitionRegion? matchedTitle = null;
        RecognitionRegion? matchedClaim = null;
        var bestHorizontalOffset = double.MaxValue;

        foreach (var claim in claimCandidates)
        {
            var claimCenterX = claim.Region.X + claim.Region.Width / 2d;
            var claimCenterY = claim.Region.Y + claim.Region.Height / 2d;

            foreach (var title in titleCandidates)
            {
                var titleCenterX = title.Region.X + title.Region.Width / 2d;
                var titleCenterY = title.Region.Y + title.Region.Height / 2d;
                var verticalSpan = claimCenterY - titleCenterY;
                if (verticalSpan < 60)
                {
                    continue;
                }

                var horizontalOffset = Math.Abs(claimCenterX - titleCenterX);
                if (horizontalOffset > Math.Max(120, verticalSpan * 0.45))
                {
                    continue;
                }

                if (horizontalOffset < bestHorizontalOffset)
                {
                    bestHorizontalOffset = horizontalOffset;
                    matchedTitle = title.Region;
                    matchedClaim = claim.Region;
                }
            }
        }

        if (matchedTitle is null || matchedClaim is null)
        {
            return null;
        }

        var titleYCenter = matchedTitle.Y + matchedTitle.Height / 2d;
        var claimYCenter = matchedClaim.Y + matchedClaim.Height / 2d;
        var span = claimYCenter - titleYCenter;
        var estimatedScale = span / 600d;

        var inputBox = boxes
            .Where(item => item.Text.Contains("请输入", StringComparison.Ordinal)
                && item.Region.Y > matchedTitle.Y
                && item.Region.Y < matchedClaim.Y)
            .OrderBy(item => Math.Abs((item.Region.Y + item.Region.Height / 2d) - (titleYCenter + span * 0.36)))
            .Select(item => item.Region)
            .FirstOrDefault();

        var centerX = ((matchedTitle.X + matchedTitle.Width / 2d) + (matchedClaim.X + matchedClaim.Width / 2d)) / 2d;
        var inputFrameX = inputBox is not null
            ? inputBox.X + inputBox.Width / 2d
            : centerX;
        var inputFrameY = inputBox is not null
            ? inputBox.Y + inputBox.Height / 2d
            : titleYCenter + span * 0.36;
        var claimFrameX = matchedClaim.X + matchedClaim.Width / 2d;
        var claimFrameY = claimYCenter;

        // 用同一帧直接换算客户区坐标，保证检测帧与点击坐标完全一致。
        var screen = new DailyTaskScreen(frame, window, images);
        var clientBounds = new RecognitionRegion { X = cx, Y = cy, Width = cw, Height = ch, Enabled = true };

        return new CdKeyPageLayout(
            matchedTitle,
            matchedClaim,
            inputBox,
            clientBounds,
            screen.ClientX(inputFrameX),
            screen.ClientY(inputFrameY),
            screen.ClientX(claimFrameX),
            screen.ClientY(claimFrameY),
            estimatedScale);
    }

    private async Task<(RedeemCodeToastOutcome Outcome, string? RawText)> RedeemSingleCodeAsync(
        RuntimeTaskState state,
        CaptureTargetWindow activeWindow,
        CdKeyPageLayout layout,
        RedeemCodeEntry entry,
        KeyboardInputMethod method,
        KeyboardInputOptions keyOptions,
        CancellationToken token)
    {
        await EnsureWindowForegroundAsync(activeWindow, token);
        await mouse.ClickAsync(activeWindow.Hwnd, layout.InputClientX, layout.InputClientY, method, token);
        await DelayAsync(InputActionDelayMs, token);

        await keyboard.SendSequenceAsync(activeWindow.Hwnd, "Ctrl+A", keyOptions, token);
        await DelayAsync(Math.Max(40, InputActionDelayMs / 2), token);
        await keyboard.SendSequenceAsync(activeWindow.Hwnd, "Backspace", keyOptions, token);
        await DelayAsync(Math.Max(40, InputActionDelayMs / 2), token);

        if (!clipboard.TrySetText(entry.Code))
        {
            throw new InvalidOperationException("写入剪贴板失败，无法粘贴兑换码。");
        }

        await keyboard.SendSequenceAsync(activeWindow.Hwnd, "Ctrl+V", keyOptions, token);
        await DelayAsync(InputActionDelayMs, token);

        await mouse.ClickAsync(activeWindow.Hwnd, layout.ClaimClientX, layout.ClaimClientY, method, token);

        return await WaitForToastResultAsync(state, activeWindow, layout, token);
    }

    private async Task<(RedeemCodeToastOutcome Outcome, string? RawText)> WaitForToastResultAsync(
        RuntimeTaskState state,
        CaptureTargetWindow activeWindow,
        CdKeyPageLayout layout,
        CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < ToastWaitTimeout)
        {
            await DelayAsync(ToastPollDelayMs, token);
            using var frame = await Task.Run(() => capture.Capture(activeWindow, state.Options.CaptureMethod), token);
            if (frame is null)
            {
                continue;
            }

            var toastRegion = BuildToastRegion(frame, layout);
            var recognition = await ocr.RecognizeAsync(frame, toastRegion, TextRecognitionMethod.OnnxOcr, token);
            var outcome = RedeemCodeToastClassifier.Classify(recognition.Text);
            if (outcome != RedeemCodeToastOutcome.None)
            {
                return (outcome, recognition.Text?.Trim());
            }
        }

        return (RedeemCodeToastOutcome.None, null);
    }

    private async Task WaitForToastClearAsync(
        RuntimeTaskState state,
        CaptureTargetWindow activeWindow,
        CdKeyPageLayout layout,
        CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < ToastClearTimeout)
        {
            using var frame = await Task.Run(() => capture.Capture(activeWindow, state.Options.CaptureMethod), token);
            if (frame is null)
            {
                return;
            }

            var toastRegion = BuildToastRegion(frame, layout);
            var recognition = await ocr.RecognizeAsync(frame, toastRegion, TextRecognitionMethod.OnnxOcr, token);
            if (RedeemCodeToastClassifier.Classify(recognition.Text) == RedeemCodeToastOutcome.None)
            {
                return;
            }

            await DelayAsync(ToastPollDelayMs, token);
        }
    }

    private async Task CloseRedeemPageAsync(
        RuntimeTaskState state,
        CaptureTargetWindow activeWindow,
        CancellationToken token)
    {
        var method = state.Options.AutoBattleSettings.KeyboardInputMethod;
        var isSeparateWindow = activeWindow.Hwnd != state.TargetWindow.Hwnd;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (isSeparateWindow && windowFinder.FindRedeemWindow() is null)
            {
                return;
            }

            if (isSeparateWindow)
            {
                await EnsureWindowForegroundAsync(activeWindow, token);
                await mouse.ClickWindowCloseButtonAsync(activeWindow.Hwnd, method, token);
            }
            else
            {
                await keyboard.SendSequenceAsync(activeWindow.Hwnd, "Esc", new()
                {
                    Method = method,
                    HoldDurationMs = state.Options.AutoBattleSettings.KeyboardHoldDurationMs
                }, token);
            }

            await DelayAsync(Math.Max(250, ToastPollDelayMs * 2), token);
        }
    }

    private async Task EnsureWindowForegroundAsync(CaptureTargetWindow window, CancellationToken token)
    {
        var waited = Stopwatch.StartNew();
        while (!keyboard.IsWindowForeground(window.Hwnd))
        {
            token.ThrowIfCancellationRequested();
            if (!keyboard.IsWindowAvailable(window.Hwnd))
            {
                throw new InvalidOperationException("兑换页窗口已关闭。");
            }

            if (waited.ElapsedMilliseconds < 500)
            {
                gameWindowService?.TryBringGameWindowToForeground(window);
            }

            await Task.Delay(150, token);
        }
    }

    internal static RecognitionRegion BuildToastRegion(CapturedFrame frame, CdKeyPageLayout layout)
    {
        var titleCenterY = layout.TitleBounds.Y + layout.TitleBounds.Height / 2d;
        var claimCenterY = layout.ClaimBounds.Y + layout.ClaimBounds.Height / 2d;
        var span = Math.Max(60d, claimCenterY - titleCenterY);
        var centerX = ((layout.TitleBounds.X + layout.TitleBounds.Width / 2d)
            + (layout.ClaimBounds.X + layout.ClaimBounds.Width / 2d)) / 2d;
        var toastCenterY = titleCenterY - span * 0.362;
        var halfWidth = span * 0.56;
        var halfHeight = span * 0.068;

        var minTop = Math.Clamp(layout.ClientBounds.Y, 0, Math.Max(0, frame.Height - 1));
        var left = Math.Clamp((int)Math.Round(centerX - halfWidth), 0, Math.Max(0, frame.Width - 1));
        var right = Math.Clamp((int)Math.Round(centerX + halfWidth), left + 1, frame.Width);
        var top = Math.Clamp((int)Math.Round(toastCenterY - halfHeight), minTop, Math.Max(minTop, frame.Height - 1));
        var bottom = Math.Clamp((int)Math.Round(toastCenterY + halfHeight), top + 1, frame.Height);

        return new RecognitionRegion
        {
            Id = "redeem-code-toast",
            X = left,
            Y = top,
            Width = right - left,
            Height = bottom - top,
            Enabled = true
        };
    }

    private static Task DelayAsync(int ms, CancellationToken token)
        => ms > 0 ? Task.Delay(ms, token) : Task.CompletedTask;

    internal static string FormatOutcome(int succeeded, int alreadyRedeemed, int failed, int unrecognized = 0)
    {
        var parts = new List<string>();
        if (succeeded > 0) parts.Add($"成功 {succeeded} 个");
        if (alreadyRedeemed > 0) parts.Add($"已领取/限量 {alreadyRedeemed} 个");
        if (failed > 0) parts.Add($"未生效 {failed} 个");
        if (unrecognized > 0) parts.Add($"结果未识别 {unrecognized} 个");

        if (parts.Count == 0)
        {
            return "成功：未执行兑换";
        }

        var prefix = succeeded > 0 || (failed == 0 && unrecognized == 0) ? "成功" : "完成";
        return $"{prefix}：{string.Join("，", parts)}";
    }

    private static string StageLabel(Step step) => step switch
    {
        Step.World or Step.Menu or Step.Settings => "准备兑换",
        Step.UserTab or Step.RedeemPage => "打开兑换页",
        _ => "结束兑换"
    };

    private static string Describe(Step step) => step switch
    {
        Step.World => "等待大世界",
        Step.Menu => "打开设置",
        Step.Settings => "切换至用户设置",
        Step.UserTab => "前往兑换码页面",
        Step.RedeemPage => "正在兑换",
        _ => "返回大世界"
    };
}
