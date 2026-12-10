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

namespace RocoPilot.Services.IndependentTasks;

public sealed class RedeemCodeRunner(
    IScreenCaptureService capture,
    IImageMatchingService images,
    IKeyboardInputService keyboard,
    IMouseInputService mouse,
    ITextRecognitionService ocr,
    IClipboardTextService clipboard,
    IRedeemWindowFinder windowFinder,
    IGameWindowService? gameWindowService = null,
    ILogger<RedeemCodeRunner>? logger = null)
{
    private enum Step { World, Menu, Settings, UserTab, RedeemPage, Exit }

    private const double TemplateThreshold = 0.88;
    private const double CdKeyTemplateThreshold = 0.86;
    private const double CdKeyTitleReferenceWidth = 308d;
    private static readonly TimeSpan ToastWaitTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ToastClearTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RedeemPageLoadTimeout = TimeSpan.FromSeconds(25);

    /// <summary>供单元测试调整节奏，避免回放白等真实动画。</summary>
    internal int InputActionDelayMs { get; init; } = 120;
    internal int ToastPollDelayMs { get; init; } = 320;
    internal int BetweenCodesDelayMs { get; init; } = 500;
    internal int RateLimitRetryDelayMs { get; init; } = 2200;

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
                Describe,
                Step.World,
                token,
                logger);

            var succeededCount = 0;
            var alreadyRedeemedCount = 0;
            var failedCount = 0;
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
                    processedAllCodes = true;
                    loop.CommittedOutcome = FormatOutcome(succeededCount, alreadyRedeemedCount, failedCount);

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
                                return FormatOutcome(succeededCount, alreadyRedeemedCount, failedCount);
                            }

                            if (windowFinder.FindRedeemWindow() is { } strayWindow)
                            {
                                await TryCloseRedeemPageAsync(state, strayWindow, token);
                                loop.RequireFreshFrame();
                                break;
                            }

                            if (await SettingsHeader() is not null || await MenuSettings() is not null)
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

    private async Task<(int Succeeded, int AlreadyRedeemed, int Failed)> ProcessRedeemPageAsync(
        RuntimeTaskState state,
        IReadOnlyList<RedeemCodeEntry> codes,
        Action<IndependentTaskProgress> progress,
        Func<RedeemCodeEntry, RedeemCodeToastOutcome, string?, Task>? onCodeProcessed,
        Action<CaptureTargetWindow?> trackWindow,
        CancellationToken token)
    {
        progress(new("兑换码领取", "等待 CDKey 兑换页加载"));

        var (activeWindow, titleMatch, claimMatch, backMatch) = await WaitForRedeemPageLayoutAsync(
            state,
            trackWindow,
            progress,
            token);

        var succeeded = 0;
        var alreadyRedeemed = 0;
        var failed = 0;
        var method = state.Options.AutoBattleSettings.KeyboardInputMethod;
        var keyOptions = new KeyboardInputOptions
        {
            Method = method,
            HoldDurationMs = state.Options.AutoBattleSettings.KeyboardHoldDurationMs
        };

        for (var i = 0; i < codes.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = codes[i];
            progress(new("兑换码领取", $"正在兑换 ({i + 1}/{codes.Count})：{entry.Code}"));

            if (i > 0)
            {
                await WaitForToastClearAsync(state, activeWindow, titleMatch, token);
                if (BetweenCodesDelayMs > 0)
                {
                    await Task.Delay(BetweenCodesDelayMs, token);
                }
            }

            var (outcome, toastText) = await RedeemSingleCodeAsync(
                state,
                activeWindow,
                titleMatch,
                claimMatch,
                entry,
                method,
                keyOptions,
                token);

            if (outcome == RedeemCodeToastOutcome.RateLimited)
            {
                logger?.LogWarning("兑换码 {Code} 触发频率限制（{Text}），稍后重试一次", entry.Code, toastText);
                await Task.Delay(RateLimitRetryDelayMs, token);
                await WaitForToastClearAsync(state, activeWindow, titleMatch, token);
                (outcome, toastText) = await RedeemSingleCodeAsync(
                    state,
                    activeWindow,
                    titleMatch,
                    claimMatch,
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

        progress(new("兑换码领取", "关闭 CDKey 兑换页返回游戏"));
        await CloseRedeemPageViaBackArrowAsync(state, activeWindow, backMatch, token);
        return (succeeded, alreadyRedeemed, failed);
    }

    private async Task<(CaptureTargetWindow Window, ImageMatchResult Title, ImageMatchResult Claim, ImageMatchResult? Back)> WaitForRedeemPageLayoutAsync(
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
                    progress(new("兑换码领取", "已暂停，等待切回兑换页"));
                    await Task.Delay(300, token);
                    continue;
                }
            }

            using var frame = await Task.Run(() => capture.Capture(candidateWindow, state.Options.CaptureMethod), token);
            if (frame is not null)
            {
                var (title, claim, back) = await DetectCdKeyLayoutAsync(frame, candidateWindow, token);
                if (title is not null && claim is not null)
                {
                    return (candidateWindow, title, claim, back);
                }
            }

            await Task.Delay(Math.Max(150, ToastPollDelayMs), token);
        }

        throw new TaskStalledException("兑换码领取等待超时：未检测到 CDKey 兑换页。");
    }

    private async Task<(ImageMatchResult? Title, ImageMatchResult? Claim, ImageMatchResult? Back)> DetectCdKeyLayoutAsync(
        CapturedFrame frame,
        CaptureTargetWindow window,
        CancellationToken token)
    {
        RecognitionRegionImageHelper.TryGetClientAreaInCapturedFrame(frame, window, out var cx, out var cy, out var cw, out var ch);
        if (cw <= 0 || ch <= 0)
        {
            return (null, null, null);
        }

        // CDKey 兑换页窗口可能包含浏览器导航栏，按客户区宽度推算缩放更稳定，并用容差覆盖纵横比差异。
        var scale = Math.Min(cw / 2048d, ch / 1152d);
        var options = new ImageMatchOptions
        {
            MinimumScore = CdKeyTemplateThreshold,
            TemplateScaleX = scale,
            TemplateScaleY = scale,
            ScaleTolerance = 0.08
        };

        var titleRegion = new RecognitionRegion
        {
            X = cx + (int)Math.Round(cw * 0.25),
            Y = cy + (int)Math.Round(ch * 0.18),
            Width = (int)Math.Round(cw * 0.50),
            Height = (int)Math.Round(ch * 0.42),
            Enabled = true
        };
        var titleResult = await images.MatchAsync(frame, titleRegion, "2048x1152/redeem-code/cdkey-title.png", options, token);
        if (!titleResult.IsMatch)
        {
            return (null, null, null);
        }

        var claimRegion = new RecognitionRegion
        {
            X = cx + (int)Math.Round(cw * 0.30),
            Y = cy + (int)Math.Round(ch * 0.72),
            Width = (int)Math.Round(cw * 0.40),
            Height = (int)Math.Round(ch * 0.28),
            Enabled = true
        };
        var claimResult = await images.MatchAsync(frame, claimRegion, "2048x1152/redeem-code/cdkey-claim.png", options, token);
        if (!claimResult.IsMatch)
        {
            return (titleResult, null, null);
        }

        var backRegion = new RecognitionRegion
        {
            X = cx + (int)Math.Round(cw * 0.80),
            Y = cy,
            Width = (int)Math.Round(cw * 0.20),
            Height = (int)Math.Round(ch * 0.28),
            Enabled = true
        };
        var backResult = await images.MatchAsync(frame, backRegion, "2048x1152/redeem-code/cdkey-back.png", options, token);

        return (titleResult, claimResult, backResult.IsMatch ? backResult : null);
    }

    private async Task<(RedeemCodeToastOutcome Outcome, string? RawText)> RedeemSingleCodeAsync(
        RuntimeTaskState state,
        CaptureTargetWindow activeWindow,
        ImageMatchResult titleMatch,
        ImageMatchResult claimMatch,
        RedeemCodeEntry entry,
        KeyboardInputMethod method,
        KeyboardInputOptions keyOptions,
        CancellationToken token)
    {
        using (var layoutFrame = await Task.Run(() => capture.Capture(activeWindow, state.Options.CaptureMethod), token))
        {
            var screen = layoutFrame is not null
                ? new DailyTaskScreen(layoutFrame, activeWindow, images)
                : null;

            var titleCenterX = titleMatch.X + titleMatch.Width / 2d;
            var titleBottom = titleMatch.Y + titleMatch.Height;
            var inputFrameY = titleBottom + (claimMatch.Y - titleBottom) * 0.26;
            var claimFrameX = claimMatch.X + claimMatch.Width / 2d;
            var claimFrameY = claimMatch.Y + claimMatch.Height / 2d;

            var inputClientX = screen?.ClientX(titleCenterX) ?? (int)Math.Round(titleCenterX);
            var inputClientY = screen?.ClientY(inputFrameY) ?? (int)Math.Round(inputFrameY);
            var claimClientX = screen?.ClientX(claimFrameX) ?? (int)Math.Round(claimFrameX);
            var claimClientY = screen?.ClientY(claimFrameY) ?? (int)Math.Round(claimFrameY);

            await EnsureWindowForegroundAsync(activeWindow, token);
            await mouse.ClickAsync(activeWindow.Hwnd, inputClientX, inputClientY, method, token);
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

            await mouse.ClickAsync(activeWindow.Hwnd, claimClientX, claimClientY, method, token);
        }

        return await WaitForToastResultAsync(state, activeWindow, titleMatch, token);
    }

    private async Task<(RedeemCodeToastOutcome Outcome, string? RawText)> WaitForToastResultAsync(
        RuntimeTaskState state,
        CaptureTargetWindow activeWindow,
        ImageMatchResult titleMatch,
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

            var toastRegion = BuildToastRegion(frame, titleMatch);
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
        ImageMatchResult titleMatch,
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

            var toastRegion = BuildToastRegion(frame, titleMatch);
            var recognition = await ocr.RecognizeAsync(frame, toastRegion, TextRecognitionMethod.OnnxOcr, token);
            if (RedeemCodeToastClassifier.Classify(recognition.Text) == RedeemCodeToastOutcome.None)
            {
                return;
            }

            await DelayAsync(ToastPollDelayMs, token);
        }
    }

    private async Task CloseRedeemPageViaBackArrowAsync(
        RuntimeTaskState state,
        CaptureTargetWindow activeWindow,
        ImageMatchResult? backMatch,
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

            using var frame = await Task.Run(() => capture.Capture(activeWindow, state.Options.CaptureMethod), token);
            if (frame is null)
            {
                if (isSeparateWindow && windowFinder.FindRedeemWindow() is null)
                {
                    return;
                }

                await DelayAsync(ToastPollDelayMs, token);
                continue;
            }

            var (title, _, freshBack) = await DetectCdKeyLayoutAsync(frame, activeWindow, token);
            if (!isSeparateWindow && title is null)
            {
                return;
            }

            var arrow = freshBack ?? backMatch;
            if (arrow is not null)
            {
                var screen = new DailyTaskScreen(frame, activeWindow, images);
                var clickX = screen.ClientX(arrow.X + arrow.Width / 2d);
                var clickY = screen.ClientY(arrow.Y + arrow.Height / 2d);
                await EnsureWindowForegroundAsync(activeWindow, token);
                await mouse.ClickAsync(activeWindow.Hwnd, clickX, clickY, method, token);
            }
            else
            {
                await keyboard.SendSequenceAsync(activeWindow.Hwnd, "Esc", new()
                {
                    Method = method,
                    HoldDurationMs = state.Options.AutoBattleSettings.KeyboardHoldDurationMs
                }, token);
            }

            await DelayAsync(Math.Max(300, ToastPollDelayMs * 2), token);
        }
    }

    private async Task TryCloseRedeemPageAsync(
        RuntimeTaskState state,
        CaptureTargetWindow cdKeyWindow,
        CancellationToken token)
    {
        try
        {
            using var frame = await Task.Run(() => capture.Capture(cdKeyWindow, state.Options.CaptureMethod), token);
            if (frame is not null)
            {
                var (_, _, back) = await DetectCdKeyLayoutAsync(frame, cdKeyWindow, token);
                await CloseRedeemPageViaBackArrowAsync(state, cdKeyWindow, back, token);
            }
        }
        finally
        {
            capture.Release(cdKeyWindow, state.Options.CaptureMethod);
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

    internal static RecognitionRegion BuildToastRegion(CapturedFrame frame, ImageMatchResult titleMatch)
    {
        var scale = titleMatch.Width / CdKeyTitleReferenceWidth;
        var centerX = titleMatch.X + titleMatch.Width / 2d;
        var left = Math.Clamp((int)Math.Round(centerX - 340 * scale), 0, Math.Max(0, frame.Width - 1));
        var right = Math.Clamp((int)Math.Round(centerX + 340 * scale), left + 1, frame.Width);
        var top = Math.Clamp((int)Math.Round(titleMatch.Y - 215 * scale), 0, Math.Max(0, frame.Height - 1));
        var bottom = Math.Clamp((int)Math.Round(titleMatch.Y - 125 * scale), top + 1, frame.Height);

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

    internal static string FormatOutcome(int succeeded, int alreadyRedeemed, int failed)
    {
        var parts = new List<string>();
        if (succeeded > 0) parts.Add($"成功 {succeeded} 个");
        if (alreadyRedeemed > 0) parts.Add($"已领取/限量 {alreadyRedeemed} 个");
        if (failed > 0) parts.Add($"未生效 {failed} 个");

        if (parts.Count == 0)
        {
            return "成功：未执行兑换";
        }

        var prefix = succeeded > 0 || failed == 0 ? "成功" : "完成";
        return $"{prefix}：{string.Join("，", parts)}";
    }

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
