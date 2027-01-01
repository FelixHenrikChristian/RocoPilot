using Microsoft.Extensions.Logging;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.IndependentTasks.Engine;

namespace RocoPilot.Services.IndependentTasks;

public sealed class GardeningRunner(IScreenCaptureService capture, IImageMatchingService images,
    IKeyboardInputService keyboard, IMouseInputService mouse, ILogger<GardeningRunner>? logger = null)
{
    private enum Step { Map, Garden, Entrance, OpenPocket, PickSeed, EquipSeed, WaitForGarden, Approach, Harvest, Recall, RestoreView, Sow, Observe, Care }

    private static string StageLabel(Step step) => step switch
    {
        Step.Map or Step.Garden or Step.Entrance => "前往种植园",
        Step.OpenPocket or Step.PickSeed or Step.EquipSeed => "准备种子",
        Step.WaitForGarden or Step.Approach => "前往田地",
        Step.Harvest or Step.Recall or Step.RestoreView => "收获作物",
        Step.Sow => "播种",
        _ => "养护作物"
    };

    // 田里的长动画操作等待时长。
    private const int FieldSettleMs = 1300;
    // 格间微调移动只需等角色停稳（实测短步约 250~300ms 停步）。
    private const int MoveSettleMs = 260;
    // 按下 F 播种后约 200ms 出现铲除图标，短等后再核对是否种上。
    private const int PlantSettleMs = 380;
    // 连续行走单帧保底时长：即使低配电脑整帧卡死，400ms 内也会自动松键（最多多走约 0.54 格）。
    private const int WalkFrameDeadlineMs = 400;
    // 距离目标地块中心超过该格数时连续行走，以内松键并由短步稳落中心；
    // 横向 0.68 / 前后 0.78 留足约 1 格缓冲（含惯性与掉帧余量），保证跨配置不越格往返。
    internal const double SowColumnContinuousWalkThreshold = 0.68;
    internal const double SowRowContinuousWalkThreshold = 0.78;
    internal const double ObserveContinuousWalkThreshold = 0.70;
    private const int WalkPollMs = 60;
    private const int FieldPollMs = 180;
    private const int CarePollMs = 1200;

    internal sealed class FieldTracker
    {
        private GardenPosition? _lastPosition;
        private DateTimeOffset _lastLocatedAt;
        private TimeSpan? _entryStarted;

        public GardenPosition? Update(GardenPosition? position, DateTimeOffset capturedAt)
        {
            if (position is not { } current) return null;

            // 正常行走 400 ms 约移动半格。突然跨过整格时先停步，不用可疑坐标更新位置。
            if (_lastPosition is { } last && (capturedAt - _lastLocatedAt).TotalMilliseconds <= WalkFrameDeadlineMs &&
                (Math.Abs(current.Column - last.Column) >= 1 || Math.Abs(current.Row - last.Row) >= 1))
                return null;

            _lastPosition = current;
            _lastLocatedAt = capturedAt;
            return current;
        }

        public int RemainingEntryWalkMs(TimeSpan stepElapsed)
        {
            // 入口尚未定位时，从首次直行开始计时，排除传送加载和切出前台的时间。
            if (_lastPosition.HasValue) return 0;
            _entryStarted ??= stepElapsed;
            return Math.Max(0, 5000 - (int)(stepElapsed - _entryStarted.Value).TotalMilliseconds);
        }
    }

    public async Task<string> RunAsync(RuntimeTaskState state, IndependentTaskSettings settings,
        Action<IndependentTaskProgress> progress, CancellationToken token, int previouslySown = 0)
    {
        var window = state.TargetWindow;
        var method = state.Options.AutoBattleSettings.KeyboardInputMethod;
        keyboard.EnsureReady(method);
        await using var walk = new ForwardWalk(keyboard, window.Hwnd, method, token, WalkFrameDeadlineMs);
        var tracker = new FieldTracker();
        using var garden = new GardenMap(images.TemplateDirectory);
        var harvestCamera = new GardenHarvestCamera(mouse, window.Hwnd, method);
        var route = Enumerable.Range(0, 15).Select(i =>
            (2 - i / 5) * 5 + (i / 5 == 1 ? 4 - i % 5 : i % 5)).ToArray();
        var plots = new Queue<int>(route);
        var revisit = new HashSet<int>();
        var pendingSows = new HashSet<int>();
        var newlySown = 0;
        var unconfirmed = 0;
        var seedIndex = IndependentTaskSettings.SaleFlowers.ToList().IndexOf(settings.GardenSeed);
        var stable = 0;
        var planted = false;
        var atPlot = false;
        var loop = new TaskLoop<Step>("自动种菜", state, capture, keyboard, mouse, progress,
            StageLabel, _ => "打开家园地图", Step.Map, token, logger)
        {
            Timeout = step => TimeSpan.FromSeconds(step == Step.Care ? 600 : 60),
            // 地图和口袋是静止界面，按引擎节奏识别；田里行走时高频定位及时停步，定点确认每帧只算一次。
            Poll = step => step == Step.Care ? CarePollMs : step < Step.Approach ? TaskPacing.PollMs : walk.Active ? WalkPollMs : FieldPollMs,
            DistinctFrames = step => step >= Step.Approach,
            Paused = async () =>
            {
                stable = 0;
                await walk.StopAsync();
            }
        };
        int TotalSown() => Math.Min(15, previouslySown + newlySown);
        // 田里的输入由这里的状态自己核对结果，不交给引擎照原样补发。
        void Advance(Step next, string message)
        {
            stable = 0;
            loop.Advance(next, message, retryable: loop.Step < Step.Approach);
        }
        void ReportPlot(int plot)
        {
            var message = $"第 {Array.IndexOf(route, plot) + 1} 块地，已种 {TotalSown()}/15";
            if (message != loop.Status) loop.Report(message);
        }
        void NextPlot(bool success)
        {
            var plot = plots.Dequeue();
            if (success)
            {
                if (pendingSows.Remove(plot))
                {
                    newlySown++;
                    ReportPlot(plot);
                }
            }
            else if (revisit.Add(plot)) plots.Enqueue(plot);
            else
            {
                pendingSows.Remove(plot);
                unconfirmed++;
            }
            planted = atPlot = false;
            if (plots.Count > 0)
            {
                loop.KeepAlive();
                stable = 0;
            }
            else Advance(Step.Observe, "退到田边观察养护");
        }
        Task<bool> Key(string key, int? duration = null, int settleMs = FieldSettleMs) =>
            loop.KeyAsync(key, duration, react: false, settleMs: settleMs);

        try
        {
            while (true)
        {
            using var frame = await loop.NextFrameAsync();
            if (frame is null) continue;
            var screen = new DailyTaskScreen(frame, window, images);
            Task<ImageMatchResult?> Find(string name, int x, int y, int right, int bottom, double score = .94) =>
                screen.Find(name, x, y, right, bottom, token, score);

            var result = await loop.RunStepAsync(async () =>
            {
                if (loop.Step <= Step.Entrance)
                {
                    switch (loop.Step)
                    {
                        case Step.Map:
                            if (await screen.Map(token) != null) Advance(Step.Garden, "选择家园种植园");
                            else if (await screen.World(token) != null && await loop.KeyAsync("M"))
                                Advance(Step.Garden, "选择家园种植园");
                            break;
                        case Step.Garden:
                            var (selected, target) = await screen.SelectGarden(token);
                            if (selected)
                            {
                                if (target == null || await loop.ClickAsync(screen, target)) Advance(Step.Entrance, "定位种植园入口");
                            }
                            // 展开地图列表的三角是开关，等列表展开后再判断，不连点。
                            else if (target != null && loop.InputIdleFor(TaskPacing.RepeatKeyMs))
                                await loop.ClickAsync(screen, target);
                            break;
                        case Step.Entrance:
                            var click = await new GardenVision(frame, window).EntranceClick(screen, garden, token);
                            if (click is not { } point) break;
                            if (!point.IsTeleport && !loop.InputIdleFor(TaskPacing.RepeatKeyMs)) break;
                            if (!await loop.ClickAsync(point.X, point.Y)) break;
                            if (!point.IsTeleport) loop.Report("传送到种植园入口");
                            else if (settings.ReuseEquippedSeed) Advance(Step.Approach, "从入口接近田地");
                            else Advance(Step.OpenPocket, "打开种子口袋");
                            break;
                    }
                    return null;
                }

                if (loop.Step is >= Step.OpenPocket and <= Step.WaitForGarden)
                {
                    var pocket = new GardenSeedPocket(frame, screen);
                    if (await pocket.Title(token) == null)
                    {
                        if (await screen.World(token) != null)
                        {
                            // E 是开关键：口袋没打开时隔足够久再按，避免刚打开又被关上。
                            if (loop.Step == Step.OpenPocket)
                                await loop.RepeatKeyAsync("E", (int)TaskPacing.KeyRetryDelay.TotalMilliseconds);
                            else if (loop.Step == Step.WaitForGarden) Advance(Step.Approach, "从入口接近田地");
                        }
                        return null;
                    }
                    switch (loop.Step)
                    {
                        case Step.OpenPocket:
                            if (await pocket.Remove(token) is { } remove)
                            {
                                if (loop.InputIdleFor(TaskPacing.RepeatKeyMs)) await loop.ClickAsync(screen, remove);
                            }
                            else if (await pocket.Equip(token) != null)
                                Advance(Step.PickSeed, $"选择{settings.GardenSeed}种子");
                            break;
                        case Step.PickSeed:
                            if (await pocket.Seed(seedIndex, token) is { } seed)
                            {
                                if (await loop.ClickAsync(screen, seed))
                                    Advance(Step.EquipSeed, $"装备{settings.GardenSeed}，每格 {settings.SeedsPerPlot} 颗");
                            }
                            else
                            {
                                var (x, y) = pocket.ClientPoint(757, 619);
                                await loop.ScrollAsync(x, y, seedIndex < 5 ? 720 : -720);
                            }
                            break;
                        case Step.EquipSeed:
                            if (await pocket.Equip(token) is not { } equip || await pocket.Detail(seedIndex, token) == null) break;
                            if (!pocket.QuantitySelected(settings.SeedsPerPlot))
                            {
                                var (x, y) = pocket.ClientPoint(1228 + (settings.SeedsPerPlot - 1) * 158, 577);
                                await loop.ClickAsync(x, y);
                                break;
                            }
                            if (await loop.ClickAsync(screen, equip)) Advance(Step.WaitForGarden, "等待返回种植园");
                            break;
                    }
                    return null;
                }

                if (loop.Step == Step.Sow && !walk.Active && await Find("gardening/pet-panel", 1650, 0, 1980, 145, .89) != null)
                {
                    if (!await Key("Esc", settleMs: 450)) return null;
                    stable = 0;
                    if (planted) pendingSows.Remove(plots.Peek());
                    planted = false;
                    return null;
                }
                if (await screen.World(token) == null)
                {
                    await walk.StopAsync();
                    stable = 0;
                    return null;
                }
                if (loop.Step == Step.RestoreView)
                {
                    try
                    {
                        await harvestCamera.RestoreAsync(token);
                    }
                    catch (InvalidOperationException) when (!loop.IsForeground)
                    {
                        return null;
                    }
                    loop.NoteInput(settleMs: 350);
                    Advance(Step.Sow, "定位当前地块");
                    return null;
                }
                var vision = new GardenVision(frame, window);
                var pos = tracker.Update(vision.Locate(garden), frame.CapturedAt);
                if (pos is null)
                {
                    stable = 0;
                    var remaining = loop.Step == Step.Approach ? tracker.RemainingEntryWalkMs(loop.StepElapsed) : 0;
                    if (remaining > 0)
                    {
                        await walk.AdvanceAsync(frame.CapturedAt, maxHoldMs: remaining);
                        return null;
                    }
                }
                // 从南侧入口直行，提前一行松键，停稳后再微调到收菜位置，避免惯性或掉帧偏前。
                if (loop.Step == Step.Approach && pos is { Row: > 3.5 })
                {
                    await walk.AdvanceAsync(frame.CapturedAt);
                    return null;
                }
                // 地块间移动：距当前轴目标中心超过阈值时连续行走，接近后松键并视停步位置短步微调。
                if (loop.Step == Step.Sow && pos is { } sowing)
                {
                    if (sowing.Column is >= 0 and < 5 && sowing.Row is >= 0 and < 3)
                        ReportPlot((int)sowing.Row * 5 + (int)sowing.Column);
                    var nextPlotId = plots.Peek();
                    var targetColumn = nextPlotId % 5 + .5;
                    var targetRow = nextPlotId / 5 + .5;
                    if (sowing.DirectionTo(targetColumn, targetRow) is { } sowDirection &&
                        ShouldContinuousWalk(sowing, targetColumn, targetRow, sowDirection, SowContinuousWalkThresholdFor(sowDirection)))
                    {
                        atPlot = false;
                        stable = 0;
                        await walk.AdvanceAsync(frame.CapturedAt, sowDirection);
                        return null;
                    }
                }
                // 退到观察点时连续走，接近当前轴目标后松键，再沿用短步定位。
                if (loop.Step == Step.Observe && pos is { } observing &&
                    observing.DirectionTo(2.5, 4.3) is { } awayDirection &&
                    ShouldContinuousWalk(observing, 2.5, 4.3, awayDirection, ObserveContinuousWalkThreshold))
                {
                    await walk.AdvanceAsync(frame.CapturedAt, awayDirection);
                    return null;
                }
                if (walk.Active)
                {
                    await walk.StopAsync();
                    loop.RequireFreshFrame();
                    return null;
                }
                if (pos is not { } location) return null;
                switch (loop.Step)
                {
                    case Step.Approach:
                        if (location.DirectionTo(2.5, 2.5) is { } approach)
                        {
                            await Key(approach, 150, MoveSettleMs);
                            break;
                        }
                        if (await screen.HasHarvestPrompt(token))
                        {
                            if (!await Key("1")) break;
                            try
                            {
                                await Task.Delay(950, token);
                                await harvestCamera.ThrowAsync(token);
                            }
                            catch (InvalidOperationException) when (!loop.IsForeground)
                            {
                                // 中途被切走：暂停后回到这一步重新判断，提示还在就再放一次精灵。
                                break;
                            }
                            loop.NoteInput(settleMs: 1800 + 350);
                            Advance(Step.Harvest, "等待精灵收菜");
                        }
                        else if (++stable >= 3) Advance(Step.Sow, "定位当前地块");
                        break;
                    case Step.Harvest:
                        if (await screen.HasHarvestPrompt(token)) stable = 0;
                        else if (++stable >= 3) Advance(Step.Recall, "收回精灵");
                        break;
                    case Step.Recall:
                        try
                        {
                            await harvestCamera.RecallAsync(token);
                        }
                        catch (InvalidOperationException) when (!loop.IsForeground)
                        {
                            break;
                        }
                        loop.NoteInput(settleMs: GardenHarvestCamera.RecallSettleMs);
                        Advance(Step.RestoreView, "抬回镜头");
                        break;
                    case Step.Sow:
                        if (location.Column is >= 0 and < 5 && location.Row is >= 0 and < 3)
                            ReportPlot((int)location.Row * 5 + (int)location.Column);
                        var id = plots.Peek();
                        if (location.DirectionTo(id % 5 + .5, id / 5 + .5) is { } direction)
                        {
                            atPlot = false;
                            stable = 0;
                            // 距目标中心半格以内短步微调，避免越格。
                            await Key(direction, 100, MoveSettleMs);
                            break;
                        }
                        if (!atPlot)
                        {
                            atPlot = true;
                            loop.KeepAlive();
                        }
                        var canPlant = await screen.CanPlant(token);
                        if (!canPlant && (await Find("gardening/shovel", 1610, 950, 1850, 1130, .90) != null ||
                            await Find("gardening/growth", 775, 160, 1240, 555, .94) != null))
                        {
                            NextPlot(true);
                            if (plots.Count > 0)
                            {
                                var nextId = plots.Peek();
                                var nextColumn = nextId % 5 + .5;
                                var nextRow = nextId / 5 + .5;
                                if (location.DirectionTo(nextColumn, nextRow) is { } nextDirection)
                                {
                                    if (ShouldContinuousWalk(location, nextColumn, nextRow, nextDirection, SowContinuousWalkThresholdFor(nextDirection)))
                                        await walk.AdvanceAsync(frame.CapturedAt, nextDirection);
                                    else
                                        await Key(nextDirection, 100, MoveSettleMs);
                                }
                            }
                            break;
                        }
                        if (canPlant && !planted)
                        {
                            if (++stable >= 2 && await Key("F", settleMs: PlantSettleMs))
                            {
                                pendingSows.Add(id);
                                planted = true;
                                loop.KeepAlive();
                                stable = 0;
                            }
                        }
                        else stable = 0;
                        // 这一格 7 秒内没种上（F 没生效或被挡住）：先去下一格，整圈走完再回来补一次。
                        if (loop.StepElapsed.TotalSeconds > 7) NextPlot(false);
                        break;
                    case Step.Observe:
                        if (location.DirectionTo(2.5, 4.3) is { } away) await Key(away, 130, MoveSettleMs);
                        else Advance(Step.Care, "等待整田浇水施肥");
                        break;
                    case Step.Care:
                        // 重跑会重新走一遍田：已种的格子直接跳过，再回到观察点确认养护。
                        if (location.DirectionTo(2.5, 4.3) != null)
                            throw new TaskStalledException("已离开田边观察位置，养护未确认。");
                        if (vision.HasCareBubble())
                            stable = 0;
                        else if (++stable >= 4)
                            return FormatOutcome(TotalSown(), unconfirmed);
                        break;
                }

                return null;
            });
            if (result is not null) return result;
        }
        }
        catch (TaskStalledException ex) when (newlySown > 0)
        {
            throw new TaskStalledException(ex.Message, ex)
            {
                CommittedOutcome = ex.CommittedOutcome,
                CompletedRuns = newlySown
            };
        }
    }

    internal static double SowContinuousWalkThresholdFor(string direction)
        => direction is "A" or "D" ? SowColumnContinuousWalkThreshold : SowRowContinuousWalkThreshold;

    internal static bool ShouldContinuousWalk(GardenPosition location, double targetColumn, double targetRow, string direction, double threshold)
    {
        var axisDistance = direction is "A" or "D"
            ? Math.Abs(location.Column - targetColumn)
            : Math.Abs(location.Row - targetRow);
        return axisDistance > threshold;
    }

    internal static string FormatOutcome(int totalSown, int unconfirmed)
    {
        var sown = Math.Clamp(totalSown, 0, 15);
        var failed = Math.Clamp(unconfirmed, 0, 15 - sown);
        if (sown == 15) return "成功：种了 15/15";
        var existing = 15 - sown - failed;
        var details = new List<string>(2);
        if (existing > 0) details.Add($"{existing} 块已有作物");
        if (failed > 0) details.Add($"{failed} 块未确认种上");
        return details.Count == 0
            ? $"注意：种了 {sown}/15"
            : $"注意：种了 {sown}/15，{string.Join("，", details)}";
    }
}
