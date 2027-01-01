using System.Diagnostics;
using System.Globalization;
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

namespace RocoPilot.Services.IndependentTasks;

public sealed class CropSaleRunner(IScreenCaptureService capture, IImageMatchingService images,
    IKeyboardInputService keyboard, IMouseInputService mouse, ITextRecognitionService ocr,
    ILogger<CropSaleRunner>? logger = null)
{
    private const int ApproachWalkFrameDeadlineMs = 450;
    private const int ApproachWalkPollMs = 60;
    private const int StationEntrySettleMs = 800;
    private const int FlowerClickIntervalMs = 150;
    private const int FlowerScrollDelta = -6 * 120;
    private enum Step { Map, Garden, Marker, Teleport, Approach, Dialogue, FindFlower, Quantity, Confirm, Reward, Exit }

    private static string StageLabel(Step step) => step switch
    {
        Step.Map or Step.Garden or Step.Marker or Step.Teleport or Step.Approach => "前往出售站",
        Step.Dialogue => "与老山姆对话",
        Step.FindFlower or Step.Quantity => "选择作物",
        Step.Confirm or Step.Reward => "出售作物",
        _ => "离开出售站"
    };

    public async Task<string> RunAsync(RuntimeTaskState state, string flower, int quantity,
        Action<IndependentTaskProgress> progress, CancellationToken token)
    {
        var window = state.TargetWindow;
        var method = state.Options.AutoBattleSettings.KeyboardInputMethod;
        keyboard.EnsureReady(method);
        await using var walk = new ForwardWalk(keyboard, window.Hwnd, method, token, ApproachWalkFrameDeadlineMs);
        var loop = new TaskLoop<Step>("自动出售", state, capture, keyboard, mouse, progress,
            StageLabel, _ => "打开家园地图", Step.Map, token, logger)
        {
            Timeout = _ => TimeSpan.FromSeconds(45),
            Poll = step => step == Step.Approach && walk.Active ? ApproachWalkPollMs : TaskPacing.PollMs,
            DistinctFrames = step => step == Step.Approach && walk.Active,
            Paused = walk.StopAsync
        };
        var lastWalkFrameAt = DateTimeOffset.MinValue;
        var sinceFlowerClick = new Stopwatch();
        var remaining = quantity;
        var outcome = string.Empty;

        while (true)
        {
            using var frame = await loop.NextFrameAsync();
            if (frame is null) continue;
            var screen = new DailyTaskScreen(frame, window, images);
            Task<ImageMatchResult?> Find(string name, int x, int y, int right, int bottom, double score = .94,
                RecognitionAnchor anchor = RecognitionAnchor.Auto) =>
                screen.Find($"crop-sale/{name}", x, y, right, bottom, token, score, anchor: anchor);
            // 原生 1600×900 的标题得分低于默认门槛；找花时还会校验空选提示和目标卡片。
            Task<ImageMatchResult?> Station() => Find("station", 75, 0, 408, 106, .90);
            Task<ImageMatchResult?> Dialogue() => FindDialogueAsync(screen, token);
            Task<ImageMatchResult?> Empty() => Find("empty", 1400, 625, 1920, 785);
            async Task<bool> Add(double x, double y)
            {
                // 从上一次点击开始计时，鼠标定位和按压都计入间隔。
                var waitMs = FlowerClickIntervalMs - sinceFlowerClick.ElapsedMilliseconds;
                if (sinceFlowerClick.IsRunning && waitMs > 0) await Task.Delay((int)waitMs, token);
                token.ThrowIfCancellationRequested();
                sinceFlowerClick.Restart();
                if (!await loop.ClickAsync(screen.ClientX(x), screen.ClientY(y), react: false)) return false;
                remaining--;
                loop.KeepAlive();
                return true;
            }

            var result = await loop.RunStepAsync(async () =>
            {
                switch (loop.Step)
                {
                    case Step.Map:
                        if (await screen.Map(token) != null) loop.Advance(Step.Garden, "选择家园种植园");
                        else if (await screen.World(token) != null && await loop.KeyAsync("M"))
                            loop.Advance(Step.Garden, "选择家园种植园");
                        break;
                    case Step.Garden:
                        var (selected, target) = await screen.SelectGarden(token);
                        if (selected)
                        {
                            if (target == null || await loop.ClickAsync(screen, target)) loop.Advance(Step.Marker, "定位老山姆");
                        }
                        // 展开地图列表的三角是开关，等列表展开后再判断，不连点。
                        else if (target != null && loop.InputIdleFor(TaskPacing.RepeatKeyMs))
                            await loop.ClickAsync(screen, target);
                        break;
                    case Step.Marker:
                        if (await screen.Garden(token) != null && await Find("marker", 350, 130, 1620, 1030, .94) is { } marker &&
                            await loop.ClickAsync(screen, marker))
                            loop.Advance(Step.Teleport, "传送到老山姆");
                        break;
                    case Step.Teleport:
                        if (await Find("detail", 1290, 0, 1710, 120) != null && await screen.Teleport(token) is { } teleport &&
                            await loop.ClickAsync(screen, teleport))
                            loop.Advance(Step.Approach, "向前走到老山姆");
                        break;
                    case Step.Approach:
                        // 连续行走期间优先快速检查大世界与老山姆交互提示，出现提示或掉出大世界立刻停步；
                        // 卡顿返回旧帧时由 DistinctFrames + 短保底时长自动松键，不盲走爬上柜台。
                        if (walk.Active)
                        {
                            if (await screen.World(token) == null || await FindInteractAsync(screen, token) != null)
                            {
                                await walk.StopAsync();
                                loop.RequireFreshFrame();
                                break;
                            }
                            lastWalkFrameAt = frame.CapturedAt;
                            await walk.AdvanceAsync(frame.CapturedAt);
                            break;
                        }
                        // 看到对话选项才算交互成功；F 没有生效时提示仍在，按间隔再按。
                        if (await Dialogue() != null)
                        {
                            loop.Advance(Step.Dialogue, "进入农作物出售站");
                            break;
                        }
                        if (await screen.World(token) == null) break;
                        if (await FindInteractAsync(screen, token) != null)
                            await loop.RepeatKeyAsync("F");
                        else if (frame.CapturedAt > lastWalkFrameAt)
                        {
                            lastWalkFrameAt = frame.CapturedAt;
                            await walk.AdvanceAsync(frame.CapturedAt);
                        }
                        break;
                    case Step.Dialogue:
                        if (await Dialogue() != null && await loop.KeyAsync("1", settleMs: StationEntrySettleMs))
                            loop.Advance(Step.FindFlower, $"查找{flower}");
                        break;
                    case Step.FindFlower:
                        if (await Station() is not { } header || await Empty() == null) break;
                        // 从空选开始。保留顶部空间让选中后的减号完整可见。
                        var card = await FindFlowerAsync(screen, flower, token);
                        if (card != null)
                        {
                            // 这次点击计入数量，不能照原样补发；没选中时由下一步发现并回到这里。
                            if (await Add(card.X + card.Width / 2d, card.Y + card.Height / 2d))
                                loop.Advance(Step.Quantity, $"选择{flower}，目标 {quantity} 朵", retryable: false);
                            break;
                        }
                        if (loop.StepElapsed.TotalSeconds > 20)
                        {
                            outcome = $"跳过：列表中未找到{flower}";
                            if (await loop.KeyAsync("Esc")) loop.Advance(Step.Exit, "退出农作物出售站");
                            break;
                        }
                        await loop.ScrollAsync(screen.ClientX(header.X + 300 * screen.Scale),
                            screen.ClientY(header.Y + 550 * screen.Scale), FlowerScrollDelta);
                        break;
                    case Step.Quantity:
                        if (await Station() == null) break;
                        // 右侧仍是空选：选花的点击没有生效，重新选。
                        if (remaining > 0 && loop.InputIdleFor((int)TaskPacing.PointerRetryDelay.TotalMilliseconds)
                            && await Empty() != null)
                        {
                            logger?.LogWarning("自动出售：{Flower}没有选中，重新选择", flower);
                            remaining = quantity;
                            loop.Advance(Step.FindFlower, $"查找{flower}");
                            break;
                        }
                        if (await Find("sell", 90, 1020, 390, 1130, .93) is not { } sell) break;
                        if (remaining > 0)
                        {
                            // 收入栏出现后卡片可能移位；校准一次，在同一点连点，失焦后再定位。
                            if (await Find("minus", 98, 104, 740, 967, .93) is not { } minus) break;
                            var cx = minus.X + minus.Width / 2d + 82 * screen.Scale;
                            var cy = minus.Y + minus.Height / 2d + 71 * screen.Scale;
                            while (remaining > 0)
                                if (!await Add(cx, cy)) break;
                            break;
                        }
                        var income = await ReadIncomeAsync(frame, screen, ocr, token);
                        var price = income is null ? "预期收入未识别" : $"预期收入 {income} 金币";
                        outcome = $"成功：已领取{flower}的出售奖励，{price}";
                        if (await loop.ClickAsync(screen, sell)) loop.Advance(Step.Confirm, "等待出售确认");
                        break;
                    case Step.Confirm:
                        // 确认弹窗标题与底部按钮统一居中锚定，避免 4:3 下标题与按钮错位。
                        if (await Find("confirm-title", 755, 360, 1280, 508, anchor: RecognitionAnchor.Center) != null &&
                            await Find("confirm", 1030, 890, 1340, 1000, .92, anchor: RecognitionAnchor.Center) is { } confirm &&
                            await loop.ClickAsync(screen, confirm))
                            loop.Advance(Step.Reward, "等待出售奖励");
                        break;
                    case Step.Reward:
                        // 确认框消失即视为已成交：之后即使卡在奖励界面，也不能重跑再卖一次。
                        if (await Find("confirm-title", 755, 360, 1280, 508, anchor: RecognitionAnchor.Center) == null) loop.CommittedOutcome = outcome;
                        if (await Find("reward", 820, 370, 1240, 540, anchor: RecognitionAnchor.Center) != null)
                        {
                            loop.CommittedOutcome = outcome;
                            if (await loop.KeyAsync("Esc")) loop.Advance(Step.Exit, "退出农作物出售站");
                        }
                        break;
                    case Step.Exit:
                        if (await screen.World(token) != null) return outcome;
                        if (await Station() != null || await Dialogue() != null) await loop.RepeatKeyAsync("Esc");
                        else await loop.EscapeUnknownAsync();
                        break;
                }

                return null;
            });
            if (result is not null) return result;
        }
    }

    internal static Task<ImageMatchResult?> FindInteractAsync(DailyTaskScreen screen, CancellationToken token) =>
        screen.Find("crop-sale/interact", 1205, 510, 1520, 710, token, .953);

    // 选项文字在游戏更新后略放大；以新界面紧裁模板配合 0.86 阈值兼容轻微字号波动，同时远高于其他选项（全分辨率实测 ≤ 0.70）。
    internal static Task<ImageMatchResult?> FindDialogueAsync(DailyTaskScreen screen, CancellationToken token) =>
        screen.Find("crop-sale/dialogue", 1440, 710, 1950, 925, token, .86);

    internal static async Task<ImageMatchResult?> FindFlowerAsync(DailyTaskScreen screen, string flower, CancellationToken token)
    {
        ImageMatchResult? best = null;
        foreach (var card in await FindFlowerCardsAsync(screen, token))
        {
            var match = await MatchFlowerCardAsync(screen, card, flower, token);
            if (match != null && (best == null || match.Score > best.Score)) best = match;
        }
        return best;
    }

    internal static async Task<IReadOnlyList<RecognitionRegion>> FindFlowerCardsAsync(DailyTaskScreen screen, CancellationToken token)
    {
        var list = screen.Region(95, 96, 588, 1020);
        var corners = await screen.FindAll("crop-sale/flower-card-corner", list, 18, token, .96);
        int Scale(double pixels) => (int)Math.Round(pixels * screen.Scale);
        var cards = new List<RecognitionRegion>(corners.Count);
        foreach (var corner in corners)
        {
            // 以卡片左上角为基准，给主体留少量平移和缩放空间。
            var top = corner.Y + Scale(3);
            var height = Math.Min(Scale(168), list.Y + list.Height - top);
            if (height < Scale(139)) continue;
            cards.Add(new RecognitionRegion { X = corner.X + Scale(6), Y = top, Width = Scale(176), Height = height });
        }
        return cards;
    }

    internal static Task<ImageMatchResult?> MatchFlowerCardAsync(DailyTaskScreen screen, RecognitionRegion card,
        string flower, CancellationToken token) => screen.Find($"crop-sale/flowers/{flower}", card, token, .94);

    internal static async Task<long?> ReadIncomeAsync(CapturedFrame frame, DailyTaskScreen screen,
        ITextRecognitionService ocr, CancellationToken token)
    {
        // 金额右对齐，金币图标随位数左移。只把图标右侧的数字交给单行 OCR。
        var coin = await screen.Find("crop-sale/income-coin", 300, 976, 690, 1028, token);
        if (coin == null) return null;
        var digits = screen.Region(300, 986, 710, 1018);
        var left = coin.X + coin.Width + (int)Math.Round(2 * screen.Scale);
        digits.Width -= left - digits.X;
        digits.X = left;
        if (digits.Width <= 0) return null;
        try
        {
            var result = await ocr.RecognizeAsync(frame, digits, TextRecognitionMethod.OnnxOcr, token);
            return long.TryParse(result.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
                ? amount : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 金额只用于成交后的日志及每日汇总。
            return null;
        }
    }
}
