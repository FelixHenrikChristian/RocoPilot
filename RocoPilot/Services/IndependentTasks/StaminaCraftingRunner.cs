using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Contracts.Services.TextRecognition;
using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Recognition;
using RocoPilot.Models.Runtime;
using RocoPilot.Models.TextRecognition;
using RocoPilot.Services.IndependentTasks.Engine;
using RocoPilot.Services.RuntimeTasks;

namespace RocoPilot.Services.IndependentTasks;

public sealed partial class StaminaCraftingRunner(IScreenCaptureService capture, IImageMatchingService images,
    IKeyboardInputService keyboard, IMouseInputService mouse, ITextRecognitionService? ocr = null,
    ILogger<StaminaCraftingRunner>? logger = null)
{
    private const int ApproachWalkFrameDeadlineMs = 450;
    private const int ApproachWalkPollMs = 60;
    private const int SeasonBallStaminaCost = 4;
    private const int CondensedMarkStaminaCost = 40;
    private const double MinNormalizedStaminaPixels = 450d;
    private const double MinResultBannerRatio = 0.45d;
    private const double MinResultBadgeDarkRatio = 0.35d;

    // 结算动画期间 Esc 不起作用；制造按钮消失后及每次 Esc 之后都等这么久再按。
    private static readonly TimeSpan ResultPause = TimeSpan.FromSeconds(3);

    internal enum SeasonStaminaKind
    {
        Unknown,
        Blue,
        Purple
    }

    public async Task<string> RunAsync(RuntimeTaskState state, IndependentTaskSettings settings,
        Action<IndependentTaskProgress> progress, CancellationToken token)
    {
        var window = state.TargetWindow;
        var method = state.Options.AutoBattleSettings.KeyboardInputMethod;
        keyboard.EnsureReady(method);
        await using var walk = new ForwardWalk(keyboard, window.Hwnd, method, token, ApproachWalkFrameDeadlineMs);
        var loop = new TaskLoop<Step>("体力合成", state, capture, keyboard, mouse, progress,
            StageLabel, Describe, Step.OpenMap, token, logger)
        {
            Timeout = _ => TimeSpan.FromSeconds(45),
            Poll = step => step == Step.Approach && walk.Active ? ApproachWalkPollMs : TaskPacing.PollMs,
            DistinctFrames = step => step == Step.Approach && walk.Active,
            Paused = walk.StopAsync
        };
        var mark = settings.StaminaCraftingProduct == StaminaCraftingProductKind.CondensedMark;
        var outcome = FormatCraftOutcome(mark, null, null);
        var scrolls = 0;
        var purpleStaminaFrames = 0;
        var lastWalkFrameAt = DateTimeOffset.MinValue;
        int? plannedCraftCount = null;
        int? obtainedCraftCount = null;
        var nextResultEscape = ResultPause;

        while (true)
        {
            using var frame = await loop.NextFrameAsync();
            if (frame is null) continue;
            var screen = new DailyTaskScreen(frame, window, images);
            Task<ImageMatchResult?> Find(string name, int left, int top, int right, int bottom, double threshold = .94) =>
                screen.Find($"stamina-crafting/{name}", left, top, right, bottom, token, threshold);
            Task<ImageMatchResult?> MakeButton() => Find("make", 1640, 1010, 1960, 1140);
            Task<ImageMatchResult?> BasicTitle() => Find("basic-title", 150, 0, 375, 115, .90);
            Task<ImageMatchResult?> Choices() => Find("choices", 1420, 620, 1950, 735, .90);
            Task<ImageMatchResult?> SeasonTimer() => FindSeasonTimerAsync(screen, token);
            Task<ImageMatchResult?> Maximum() => Find("max", 1460, 975, 1560, 1060);

            Task<ImageMatchResult?> ConvertTitle() => Find("convert-title", 150, 0, 375, 115);
            async Task<bool> SelectedMark() =>
                await Find("mark-name", 430, 895, 590, 965, .85) is not null &&
                await Find("starseed", 290, 895, 440, 1025, .90) is not null;
            async Task<bool> RecipePanelVisible() =>
                await BasicTitle() is not null || (mark && await ConvertTitle() is not null);

            var result = await loop.RunStepAsync(async () =>
            {
                switch (loop.Step)
                {
                    case Step.OpenMap:
                        if (await screen.Map(token) is not null) loop.Advance(Step.SelectMap);
                        else if (await screen.World(token) is not null && await loop.KeyAsync("M")) loop.Advance(Step.SelectMap);
                        break;
                    case Step.SelectMap:
                        var (selected, target) = await screen.SelectGarden(token);
                        if (selected)
                        {
                            if (target is null || await loop.ClickAsync(screen, target)) loop.Advance(Step.Cauldron);
                        }
                        // 展开地图列表的三角是开关，等列表展开后再判断，不连点。
                        else if (target is not null && loop.InputIdleFor(TaskPacing.RepeatKeyMs))
                            await loop.ClickAsync(screen, target);
                        break;
                    case Step.Cauldron:
                        if (await screen.Garden(token) is not null &&
                            await Find("cauldron", 350, 210, 1530, 960) is { } marker &&
                            await loop.ClickAsync(screen, marker))
                            loop.Advance(Step.Teleport);
                        break;
                    case Step.Teleport:
                        if (await Find("teleport-title", 1280, 0, 1790, 118) is not null &&
                            await screen.Teleport(token) is { } teleport &&
                            await loop.ClickAsync(screen, teleport))
                            loop.Advance(Step.Approach);
                        break;
                    case Step.Approach:
                        if (await Find("interact", 1100, 420, 1610, 800) is not null)
                        {
                            if (walk.Active)
                            {
                                await walk.StopAsync();
                                loop.RequireFreshFrame();
                                break;
                            }
                            if (await loop.KeyAsync("F")) loop.Advance(Step.Dialogue);
                        }
                        else if (await screen.World(token) is null)
                        {
                            await walk.StopAsync();
                        }
                        else if (walk.Active || frame.CapturedAt > lastWalkFrameAt)
                        {
                            lastWalkFrameAt = frame.CapturedAt;
                            await walk.AdvanceAsync(frame.CapturedAt);
                        }
                        break;
                    case Step.Dialogue:
                        if (await Choices() is not null)
                        {
                            if (await loop.KeyAsync("1")) loop.Advance(mark ? Step.ConvertTab : Step.SelectRecipe);
                        }
                        else if (await screen.Find("flower-seed/animation-skip", 80, 10, 240, 146, token) is not null)
                            await loop.RepeatKeyAsync("Esc");
                        else if (await HasDialogueAdvanceControlAsync(screen, token))
                            await loop.RepeatKeyAsync("Space");
                        break;
                    case Step.ConvertTab:
                        if (await ConvertTitle() is not null)
                        {
                            loop.Advance(Step.SelectMark);
                        }
                        else if (await BasicTitle() is not null)
                        {
                            var tab = screen.ReferenceToClient(173, 516);
                            if (await loop.ClickAsync(tab.X, tab.Y)) loop.Advance(Step.SelectMark);
                        }
                        break;
                    case Step.SelectMark:
                        if (await ConvertTitle() is null) break;
                        if (await SelectedMark())
                        {
                            loop.Advance(Step.SetAmount);
                            break;
                        }
                        if (await Find("mark-card", 250, 140, 1050, 870, .93) is { } card)
                        {
                            if (await loop.ClickAsync(screen, card)) loop.Advance(Step.SetAmount);
                            break;
                        }
                        if (await Find("mark-card-disabled", 250, 140, 1050, 870, .93) is not null)
                        {
                            outcome = "注意：蜂蜜或体力不足，未制造凝练印记";
                            loop.Advance(Step.CloseRecipe);
                        }
                        else if (loop.InputIdleFor(TaskPacing.RepeatKeyMs))
                        {
                            if (scrolls >= 10)
                            {
                                outcome = "注意：未找到凝练印记";
                                loop.Advance(Step.CloseRecipe);
                                break;
                            }
                            var list = screen.ReferenceToClient(650, 500);
                            if (await loop.ScrollAsync(list.X, list.Y, -480)) scrolls++;
                        }
                        break;
                    case Step.SelectRecipe:
                        // 1600×900 的标题匹配分数略低，点击仍须同时命中赛季球角标。
                        if (await Find("recipe", 40, 0, 370, 115, .90) is not null &&
                            await FindSeasonBadgeAsync(screen, token) is { } badge &&
                            await loop.ClickAsync(screen, badge, -45, 45))
                            loop.Advance(Step.SetAmount);
                        break;
                    case Step.SetAmount:
                    case Step.Make:
                        if (mark ? !await SelectedMark() : await SeasonTimer() is null)
                        {
                            purpleStaminaFrames = 0;
                            break;
                        }
                        if (await Find("make-disabled", 1640, 1010, 1960, 1140) is not null)
                        {
                            outcome = mark ? "注意：凝练印记不可制造" : "注意：普通体力不足，未制造赛季球";
                            loop.Advance(Step.CloseRecipe);
                            break;
                        }
                        if (!mark)
                        {
                            // 普通蓝星体力不足 1 颗赛季球但持有紫星体力时，游戏会自动切到紫星配方且保持制造按钮亮起。
                            var staminaKind = DetectSeasonStaminaKind(frame, screen);
                            if (staminaKind == SeasonStaminaKind.Purple)
                            {
                                if (++purpleStaminaFrames >= 2)
                                {
                                    outcome = "注意：普通体力不足，未制造赛季球";
                                    loop.Advance(Step.CloseRecipe);
                                }
                                break;
                            }

                            purpleStaminaFrames = 0;
                            if (staminaKind != SeasonStaminaKind.Blue) break;
                        }
                        if (await Maximum() is not null)
                        {
                            if (await MakeButton() is { } make)
                            {
                                plannedCraftCount = await ReadCraftCountAsync(ocr, frame, screen, mark, token);
                                outcome = FormatCraftOutcome(mark, plannedCraftCount, null);
                                if (await loop.ClickAsync(screen, make))
                                    loop.Advance(Step.ConfirmMake);
                            }
                            break;
                        }
                        if (loop.Step == Step.SetAmount && await Find("handle", 1180, 970, 1305, 1070) is { } handle)
                        {
                            var px = handle.X + handle.Width / 2d;
                            var py = screen.ClientY(handle.Y + handle.Height / 2d);
                            // 略过滑轨右端再松手，避免数量差一档。
                            if (await loop.DragAsync(screen.ClientX(px), py, screen.ClientX(px + 340 * screen.Scale), py))
                                loop.Advance(Step.Make);
                        }
                        break;
                    case Step.ConfirmMake:
                        // 制造会消耗体力。按钮还在说明点击没生效，循环会回到上一步重新点击；消失后才开始等结算。
                        if (await MakeButton() is not null) break;
                        loop.CommittedOutcome = outcome;
                        nextResultEscape = ResultPause;
                        loop.Advance(Step.ExitRecipe);
                        break;
                    case Step.ExitRecipe:
                        if (obtainedCraftCount is null && ocr is not null &&
                            await ReadObtainedCountAsync(ocr, frame, screen, plannedCraftCount, token) is { } obtained)
                        {
                            obtainedCraftCount = obtained;
                            outcome = FormatCraftOutcome(mark, plannedCraftCount, obtainedCraftCount);
                            loop.CommittedOutcome = outcome;
                        }
                        if (loop.StepElapsed < nextResultEscape) break;
                        if (await RecipePanelVisible()) loop.Advance(Step.CloseRecipe);
                        else if (await loop.KeyAsync("Esc", react: false)) nextResultEscape = loop.StepElapsed + ResultPause;
                        break;
                    case Step.CloseRecipe:
                        if (await RecipePanelVisible() && await Find("basic-close", 1830, 12, 1960, 108) is { } close &&
                            await loop.ClickAsync(screen, close))
                            loop.Advance(Step.ExitDialogue);
                        break;
                    case Step.ExitDialogue:
                        if (await Choices() is not null)
                        {
                            if (await loop.RepeatKeyAsync("Esc")) loop.Advance(Step.ReturnWorld);
                        }
                        else if (await screen.World(token) is not null) return outcome;
                        else if (!await RecipePanelVisible()) await loop.EscapeUnknownAsync();
                        break;
                    case Step.ReturnWorld:
                        if (await screen.World(token) is not null) return outcome;
                        if (await Choices() is not null) await loop.RepeatKeyAsync("Esc");
                        else await loop.EscapeUnknownAsync();
                        break;
                }

                return null;
            });
            if (result is not null) return result;
        }
    }

    // 同时兼容对话自动播放开启（|| 播放中）与关闭（▶ 自动），复用 auto-skip 透明模板避免受白天/夜晚背景影响。
    internal static async Task<bool> HasDialogueAdvanceControlAsync(DailyTaskScreen screen, CancellationToken token)
    {
        foreach (var template in new[] { "auto-skip/pause", "auto-skip/play" })
        {
            if (await screen.Find(template, 1718, 8, 2008, 148, token, .82,
                anchor: RecognitionAnchor.TopRight,
                algorithm: ImageMatchAlgorithm.OpenCvCCoeffNormalized,
                alphaThreshold: AutoSkipController.TemplateAlphaThreshold) is not null)
                return true;
        }

        foreach (var template in new[] { "auto-skip/tab", "auto-skip/tab-light" })
        {
            if (await screen.Find(template, 1718, 64, 2008, 142, token, .82,
                anchor: RecognitionAnchor.TopRight,
                algorithm: ImageMatchAlgorithm.OpenCvCCoeffNormalized,
                alphaThreshold: AutoSkipController.TemplateAlphaThreshold) is not null)
                return true;
        }

        return false;
    }

    // 赛季临近结束时角标与详情倒计时图标会变红，改用 OpenCvCCoeffNormalized 兼容深灰/黄/红等不同配色。
    // 跨 854×480~2560×1440 实测：badge 正样本（深灰与红角标）≥ 0.6819、负样本 ≤ 0.3972；
    // timer 正样本（实拍黄 ≥ 0.7780、实拍红 ≥ 0.6760）、负样本 ≤ 0.4895。
    internal static Task<ImageMatchResult?> FindSeasonBadgeAsync(DailyTaskScreen screen, CancellationToken token) =>
        screen.Find("stamina-crafting/badge", 250, 110, 1100, 906, token, .60,
            algorithm: ImageMatchAlgorithm.OpenCvCCoeffNormalized);

    internal static Task<ImageMatchResult?> FindSeasonTimerAsync(DailyTaskScreen screen, CancellationToken token) =>
        screen.Find("stamina-crafting/timer", 550, 870, 1020, 971, token, .62,
            algorithm: ImageMatchAlgorithm.OpenCvCCoeffNormalized);

    internal static SeasonStaminaKind DetectSeasonStaminaKind(CapturedFrame frame, DailyTaskScreen screen)
    {
        if (screen.Scale <= 0)
        {
            return SeasonStaminaKind.Unknown;
        }

        // 炼金釜上方消耗体力气泡带上下漂浮与半透明效果，在覆盖整个漂浮范围的区域内按面积归一化统计蓝/紫像素。
        var region = screen.Region(1385, 435, 1535, 590);
        if (!TryClampRegion(frame, region, out var left, out var top, out var right, out var bottom))
        {
            return SeasonStaminaKind.Unknown;
        }

        var blue = 0;
        var purple = 0;
        var pixels = frame.Pixels;
        var stride = frame.Width * 4;
        for (var y = top; y < bottom; y++)
        {
            var rowOffset = y * stride + left * 4;
            for (var x = left; x < right; x++, rowOffset += 4)
            {
                var b = pixels[rowOffset];
                var g = pixels[rowOffset + 1];
                var r = pixels[rowOffset + 2];

                if (b > 175 && b - r > 65 && g - r > 20)
                {
                    blue++;
                }
                else if (b > 180 && r > 150 && r - g > 35 && b - g > 55)
                {
                    purple++;
                }
            }
        }

        var scaleArea = screen.Scale * screen.Scale;
        var normalizedBlue = blue / scaleArea;
        var normalizedPurple = purple / scaleArea;

        if (normalizedBlue >= MinNormalizedStaminaPixels && normalizedBlue >= normalizedPurple * 2d)
        {
            return SeasonStaminaKind.Blue;
        }

        if (normalizedPurple >= MinNormalizedStaminaPixels && normalizedPurple >= normalizedBlue * 2d)
        {
            return SeasonStaminaKind.Purple;
        }

        return SeasonStaminaKind.Unknown;
    }

    internal static bool HasCraftResultBanner(CapturedFrame frame, DailyTaskScreen screen)
    {
        var region = screen.Region(860, 765, 1160, 825, RecognitionAnchor.Center);
        if (!TryClampRegion(frame, region, out var left, out var top, out var right, out var bottom))
        {
            return false;
        }

        var orange = 0;
        var total = (right - left) * (bottom - top);
        var pixels = frame.Pixels;
        var stride = frame.Width * 4;
        for (var y = top; y < bottom; y++)
        {
            var rowOffset = y * stride + left * 4;
            for (var x = left; x < right; x++, rowOffset += 4)
            {
                var b = pixels[rowOffset];
                var g = pixels[rowOffset + 1];
                var r = pixels[rowOffset + 2];
                if (r > 200 && g is > 100 and < 175 && b < 60)
                {
                    orange++;
                }
            }
        }

        return total > 0 && (double)orange / total >= MinResultBannerRatio;
    }

    internal static async Task<int?> ReadCraftCountAsync(
        ITextRecognitionService? ocr,
        CapturedFrame frame,
        DailyTaskScreen screen,
        bool isCondensedMark,
        CancellationToken token)
    {
        if (ocr is null)
        {
            return null;
        }

        var region = isCondensedMark
            ? screen.Region(1220, 954, 1410, 994, RecognitionAnchor.BottomRight)
            : screen.Region(1285, 954, 1515, 994, RecognitionAnchor.BottomRight);
        if (!TryClampRegion(frame, region, out var left, out var top, out var right, out var bottom))
        {
            return null;
        }

        var clamped = new RecognitionRegion
        {
            Id = "stamina-crafting-count",
            X = left,
            Y = top,
            Width = right - left,
            Height = bottom - top,
            Enabled = true
        };

        try
        {
            var result = await ocr.RecognizeAsync(frame, clamped, TextRecognitionMethod.OnnxOcr, token);
            return TryParseCraftCount(result.Text);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    internal static async Task<int?> ReadObtainedCountAsync(
        ITextRecognitionService? ocr,
        CapturedFrame frame,
        DailyTaskScreen screen,
        int? minimumExpected,
        CancellationToken token)
    {
        if (ocr is null || !HasCraftResultBanner(frame, screen))
        {
            return null;
        }

        var region = screen.Region(1102, 732, 1204, 763, RecognitionAnchor.Center);
        if (!TryClampRegion(frame, region, out var left, out var top, out var right, out var bottom))
        {
            return null;
        }

        var dark = 0;
        var total = (right - left) * (bottom - top);
        var pixels = frame.Pixels;
        var stride = frame.Width * 4;
        for (var y = top; y < bottom; y++)
        {
            var rowOffset = y * stride + left * 4;
            for (var x = left; x < right; x++, rowOffset += 4)
            {
                if (pixels[rowOffset] < 90 && pixels[rowOffset + 1] < 90 && pixels[rowOffset + 2] < 90)
                {
                    dark++;
                }
            }
        }

        if (total <= 0 || (double)dark / total < MinResultBadgeDarkRatio)
        {
            return null;
        }

        var clamped = new RecognitionRegion
        {
            Id = "stamina-crafting-obtained",
            X = left,
            Y = top,
            Width = right - left,
            Height = bottom - top,
            Enabled = true
        };

        try
        {
            var result = await ocr.RecognizeAsync(frame, clamped, TextRecognitionMethod.OnnxOcr, token);
            var obtained = TryParseObtainedCount(result.Text);
            if (obtained is { } count && (minimumExpected is null || count >= minimumExpected.Value))
            {
                return count;
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    internal static int? TryParseCraftCount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var labeled = CraftCountLabeledRegex().Match(text);
        if (labeled.Success && int.TryParse(labeled.Groups[1].Value, out var count) && count is >= 1 and <= 999)
        {
            return count;
        }

        var afterColon = CraftCountColonRegex().Match(text);
        if (afterColon.Success && int.TryParse(afterColon.Groups[1].Value, out count) && count is >= 1 and <= 999)
        {
            return count;
        }

        if (!text.Contains('/'))
        {
            var matches = StandaloneNumberRegex().Matches(text);
            if (matches.Count > 0 && int.TryParse(matches[^1].Groups[1].Value, out count) && count is >= 1 and <= 999)
            {
                return count;
            }
        }

        return null;
    }

    internal static int? TryParseObtainedCount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var prefixed = ObtainedCountPrefixedRegex().Match(text);
        if (prefixed.Success && int.TryParse(prefixed.Groups[1].Value, out var count) && count is >= 1 and <= 9999)
        {
            return count;
        }

        var trimmed = text.Trim();
        if (ObtainedCountDigitsOnlyRegex().IsMatch(trimmed) && int.TryParse(trimmed, out count) && count is >= 1 and <= 9999)
        {
            return count;
        }

        return null;
    }

    internal static string FormatCraftOutcome(bool isCondensedMark, int? craftCount, int? obtainedCount)
    {
        var itemName = isCondensedMark ? "凝练印记" : "赛季球";
        var unitCost = isCondensedMark ? CondensedMarkStaminaCost : SeasonBallStaminaCost;

        if (craftCount is { } count and > 0)
        {
            var stamina = count * unitCost;
            if (obtainedCount is { } obtained && obtained > count)
            {
                return $"成功：消耗 {stamina} 体力，合成 {obtained} 个{itemName}（制造 {count} 次）";
            }

            if (obtainedCount is { } obtainedSame && obtainedSame == count)
            {
                return $"成功：消耗 {stamina} 体力，合成 {obtainedSame} 个{itemName}";
            }

            return $"成功：消耗 {stamina} 体力，制造 {count} 次{itemName}";
        }

        if (obtainedCount is { } onlyObtained and > 0)
        {
            return $"成功：合成 {onlyObtained} 个{itemName}";
        }

        return $"成功：已制造{itemName}";
    }

    private static bool TryClampRegion(CapturedFrame frame, RecognitionRegion region, out int left, out int top, out int right, out int bottom)
    {
        left = Math.Clamp(region.X, 0, frame.Width);
        top = Math.Clamp(region.Y, 0, frame.Height);
        right = Math.Clamp(region.X + region.Width, left, frame.Width);
        bottom = Math.Clamp(region.Y + region.Height, top, frame.Height);
        return right > left && bottom > top;
    }

    [GeneratedRegex(@"(?:制造)?次数\s*[:：]?\s*(\d{1,3})")]
    private static partial Regex CraftCountLabeledRegex();

    [GeneratedRegex(@"[:：]\s*(\d{1,3})")]
    private static partial Regex CraftCountColonRegex();

    [GeneratedRegex(@"(\d{1,3})")]
    private static partial Regex StandaloneNumberRegex();

    [GeneratedRegex(@"[xX×\*]\s*(\d{1,4})")]
    private static partial Regex ObtainedCountPrefixedRegex();

    [GeneratedRegex(@"^\d{1,4}$")]
    private static partial Regex ObtainedCountDigitsOnlyRegex();

    private enum Step { OpenMap, SelectMap, Cauldron, Teleport, Approach, Dialogue, ConvertTab, SelectMark, SelectRecipe,
        SetAmount, Make, ConfirmMake, ExitRecipe, CloseRecipe, ExitDialogue, ReturnWorld }

    private static string StageLabel(Step step) => step switch
    {
        Step.OpenMap or Step.SelectMap or Step.Cauldron or Step.Teleport or Step.Approach => "前往炼金釜",
        Step.Dialogue => "打开炼金界面",
        Step.ConvertTab or Step.SelectMark or Step.SelectRecipe => "选择配方",
        Step.SetAmount or Step.Make => "设置制造数量",
        Step.ConfirmMake or Step.ExitRecipe => "确认制造结果",
        _ => "结束炼金"
    };

    private static string Describe(Step step) => step switch
    {
        Step.OpenMap or Step.SelectMap => "选择家园种植园地图",
        Step.Cauldron or Step.Teleport => "传送到炼金釜",
        Step.Approach => "接近炼金釜",
        Step.Dialogue => "等待炼金造物选项",
        Step.ConvertTab => "切换到转化炼金",
        Step.SelectMark => "查找凝练印记",
        Step.SelectRecipe => "定位赛季球角标",
        Step.SetAmount => "确认配方并拖动制造次数",
        Step.Make => "确认最大次数和制造按钮",
        Step.ConfirmMake => "确认制造按钮消失",
        Step.ExitRecipe => "等待结算并返回炼金界面",
        _ => "退出炼金并返回大世界"
    };
}
