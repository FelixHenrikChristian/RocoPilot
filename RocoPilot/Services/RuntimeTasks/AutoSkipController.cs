using Microsoft.Extensions.Logging;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Recognition;
using RocoPilot.Services.Recognition;

namespace RocoPilot.Services.RuntimeTasks;

/// <summary>仅由实时截图循环处理剧情帧。每次输入后等待新画面，避免在旧帧上连续操作。</summary>
internal sealed class AutoSkipController(
    IImageMatchingService images,
    IKeyboardInputService keyboard,
    IMouseInputService mouse,
    ILogger logger,
    Func<bool>? isInputBlocked = null)
{
    private static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BlackNarrationRetryDelay = TimeSpan.FromSeconds(1.5);
    // 缩放时透明背景和按钮边缘会混色。只比较仍接近完全不透明的像素。
    internal const byte TemplateAlphaThreshold = 224;
    private enum SkipPhase { Ready, Waiting, Retrying, Confirmed, DialogueFallback }
    private SkipPhase _skipPhase;
    private DateTimeOffset _lastFrameAt;
    private DateTimeOffset _escapeAt;
    private bool _choiceSelected;
    private bool _rewardDismissed;
    private int[]? _previousNarration;
    private int[]? _clickedNarration;
    private DateTimeOffset _narrationClickedAt;

    public volatile bool Enabled;

    public void Reset()
    {
        _skipPhase = SkipPhase.Ready;
        _choiceSelected = false;
        _rewardDismissed = false;
        _previousNarration = null;
        _clickedNarration = null;
    }

    public async Task ProcessAsync(CaptureTargetWindow window, CapturedFrame frame, AutoBattleSettings settings,
        CancellationToken token)
    {
        var hwnd = window.Hwnd;
        bool CanAct() => Enabled && isInputBlocked?.Invoke() != true && keyboard.IsWindowForeground(hwnd);
        if (!CanAct())
        {
            Reset();
            return;
        }

        // WGC 暂无新画面时会返回同一帧的另一个引用。不能据此重试点击或判定字幕已稳定。
        if (frame.CapturedAt <= _lastFrameAt) return;
        _lastFrameAt = frame.CapturedAt;

        RecognitionRegionImageHelper.TryGetClientAreaInCapturedFrame(frame, window,
            out var left, out var top, out var width, out var height);
        if (width <= 0 || height <= 0 || left + width > frame.Width || top + height > frame.Height) return;
        var scale = Math.Min(width / 2048d, height / 1152d);
        var method = settings.KeyboardInputMethod;

        // 只有本次 Esc 之后出现的跳过剧情弹窗才允许确认。
        if (_skipPhase is SkipPhase.Waiting or SkipPhase.Retrying or SkipPhase.Confirmed)
        {
            var title = await Match("title", 870, 365, 308, 118, RecognitionAnchor.Center, .90);
            if (title.IsMatch)
            {
                if (_skipPhase == SkipPhase.Confirmed || frame.CapturedAt - _escapeAt >= ConfirmationTimeout) return;
                var button = await Match("confirm", 1040, 855, 300, 185, RecognitionAnchor.Center, .93);
                if (!button.IsMatch || !CanAct()) return;
                var x = button.X + button.Width / 2 - left;
                var y = button.Y + button.Height / 2 - top;
                await mouse.ClickAsync(hwnd, x, y, method, token);
                _skipPhase = SkipPhase.Confirmed;
                logger.LogInformation("自动跳过：已确认跳过剧情");
                return;
            }
            if (_skipPhase == SkipPhase.Confirmed) _skipPhase = SkipPhase.Ready;
        }

        var narration = ReadBlackNarration(frame, left, top, width, height);
        if (narration is not null)
        {
            _skipPhase = SkipPhase.Ready;
            _choiceSelected = false;
            _rewardDismissed = false;
            // 连续两帧文字稳定才点击。相邻旁白可以直接换字，中间没有亮屏帧。
            var stable = SameText(_previousNarration, narration);
            _previousNarration = narration;
            var repeated = SameText(_clickedNarration, narration);
            if (stable && (!repeated || frame.CapturedAt - _narrationClickedAt >= BlackNarrationRetryDelay) && CanAct()
                && await mouse.TryClickAtCurrentPositionAsync(hwnd, method, token))
            {
                _clickedNarration = narration;
                _narrationClickedAt = frame.CapturedAt;
                logger.LogInformation("自动跳过：{Action}黑屏过场", repeated ? "已重试单击" : "已单击");
            }
            return;
        }
        _previousNarration = null;
        _clickedNarration = null;

        var reward = await Match("reward", 830, 370, 388, 165, RecognitionAnchor.Center, .90,
            ImageMatchAlgorithm.OpenCvCCoeffNormalized);
        if (reward.IsMatch)
        {
            _skipPhase = SkipPhase.Ready;
            _choiceSelected = false;
            if (_rewardDismissed || !CanAct()) return;
            // 奖励框居中，横幅最左侧约在参考坐标 460。点左侧空白处，避开下方对话。
            var outside = Area(260, 576, 1, 1, RecognitionAnchor.Center);
            await mouse.ClickAsync(hwnd, outside.X - left, outside.Y - top, method, token);
            _rewardDismissed = true;
            logger.LogInformation("自动跳过：已单击奖励框外侧");
            return;
        }
        _rewardDismissed = false;

        // 炼金和魔力之源是交互菜单，即使同时出现跳过、Tab 或数字键也交给玩家选择。
        var alchemy = await images.MatchAsync(frame, Area(1420, 600, 490, 155, RecognitionAnchor.BottomRight),
            "2048x1152/stamina-crafting/choices.png", MatchOptions(.82, ImageMatchAlgorithm.OpenCvCCoeffNormalized), token);
        if (alchemy.IsMatch || (await Match("magic-source", 460, 830, 370, 130, RecognitionAnchor.BottomCenter,
            .85, ImageMatchAlgorithm.OpenCvCCoeffNormalized)).IsMatch)
        {
            Reset();
            return;
        }

        if ((_skipPhase is SkipPhase.Waiting or SkipPhase.Retrying) && frame.CapturedAt - _escapeAt < ConfirmationTimeout)
            return;

        if (await HasSkipButton(RecognitionAnchor.TopLeft) || await HasSkipButton(RecognitionAnchor.TopRight))
        {
            // 只在原按钮仍可见、确认弹窗未出现时重试。第二次超时后继续处理对话和选项。
            if (_skipPhase is SkipPhase.Ready or SkipPhase.Waiting)
            {
                if (!CanAct()) return;
                await keyboard.SendSequenceAsync(hwnd, "Esc", AutoBattleInputExecutor.CreateOptions(settings), token);
                _escapeAt = frame.CapturedAt;
                _skipPhase = _skipPhase == SkipPhase.Ready ? SkipPhase.Waiting : SkipPhase.Retrying;
                _choiceSelected = false;
                logger.LogInformation("自动跳过：{Action} Esc，等待跳过剧情弹窗",
                    _skipPhase == SkipPhase.Retrying ? "已重按" : "已按");
                return;
            }
            if (_skipPhase == SkipPhase.Retrying)
            {
                _skipPhase = SkipPhase.DialogueFallback;
                logger.LogInformation("自动跳过：两次 Esc 均未出现确认弹窗，继续推进对话");
            }
        }
        else _skipPhase = SkipPhase.Ready;

        // 选项的图标随剧情变化。先识别数字键和选项条，再判断普通对话的 Tab 提示。
        // 选项自下向上排列，数量增加时第一项会上移。逐个验证数字候选，避免背景中的高分误匹配盖过真正的选项。
        var firstRows = await images.FindMatchesAsync(frame,
            Area(1360, 360, 190, 645, RecognitionAnchor.BottomRight), "2048x1152/auto-skip/choice-number-1.png",
            5, MatchOptions(.84, ImageMatchAlgorithm.OpenCvCCoeffNormalized), cancellationToken: token);
        foreach (var first in firstRows.Matches)
        {
            if (!IsActiveOption(first)) continue;
            if (_choiceSelected) return;
            var secondArea = new RecognitionRegion
            {
                X = first.X - (int)Math.Round(12 * scale),
                Y = first.Y + (int)Math.Round(55 * scale),
                Width = first.Width + (int)Math.Round(24 * scale),
                Height = (int)Math.Round(65 * scale)
            };
            var second = await MatchArea("choice-number-2", secondArea, .84, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (second.IsMatch && IsActiveOption(second))
            {
                await SelectFirstOptionAsync();
                return;
            }
        }

        var hasTab = await HasTabButton(RecognitionAnchor.TopRight) || await HasTabButton(RecognitionAnchor.TopLeft);
        var hasNarration = !hasTab && await HasNarration();
        if (!hasTab && !hasNarration)
        {
            _choiceSelected = false;
            return;
        }

        // 去掉场景背景后浅色键帽占比很高。用相关性识别气泡内的点和数字，排除浅色地面。
        var bubble = await Match("choice-bubble", 1380, 710, 260, 295, RecognitionAnchor.BottomRight,
            .86, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
        if (bubble.IsMatch)
        {
            if (_choiceSelected) return;
            var single = await Match("choice-1", 1360, 710, 190, 295, RecognitionAnchor.BottomRight,
                .90, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (single.IsMatch) await SelectFirstOptionAsync();
            return;
        }

        _choiceSelected = false;
        // 对话提示仍在时，每轮识别都推进一次，允许游戏忽略首次点击后继续推进。
        if (CanAct() && await mouse.TryClickAtCurrentPositionAsync(hwnd, method, token))
        {
            logger.LogDebug("自动跳过：已单击{Type}", hasNarration ? "旁白" : "对话");
        }

        async Task SelectFirstOptionAsync()
        {
            if (!CanAct()) return;
            await keyboard.SendSequenceAsync(hwnd, "1", AutoBattleInputExecutor.CreateOptions(settings), token);
            _choiceSelected = true;
            logger.LogInformation("自动跳过：已选择第一个对话选项");
        }

        bool IsActiveOption(ImageMatchResult number)
        {
            // 白色数字键帽在弹窗遮挡后会变暗。选项条右端是与图标、文字无关的深色背景。
            var x = number.X + number.Width / 2;
            var y = number.Y + number.Height / 2;
            var end = x + (int)Math.Round(460 * scale);
            if (end >= left + width) return false;
            var pixels = frame.Pixels;
            var badge = (y * frame.Width + x - number.Width / 2) * 4;
            if (pixels[badge] < 170 || pixels[badge + 1] < 170 || pixels[badge + 2] < 170) return false;
            var start = x + (int)Math.Round(300 * scale);
            for (var column = start; column <= end; column += 4)
            {
                var i = (y * frame.Width + column) * 4;
                if (pixels[i] > 75 || pixels[i + 1] > 75 || pixels[i + 2] > 75) return false;
            }
            return true;
        }

        async Task<bool> HasSkipButton(RecognitionAnchor anchor)
        {
            // 只取图标内部和 Esc 字样，避开随剧情变化的背景。保留整块按钮匹配作为补充。
            var x = anchor == RecognitionAnchor.TopLeft ? 40 : 1718;
            var area = Area(x, 10, 290, 130, anchor);
            var skip = await MatchArea("skip-icon", area, .82, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (!skip.IsMatch)
                skip = await MatchArea("skip", area, .82, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (!skip.IsMatch) return false;

            // 弹窗下方仍能看见跳过图标，但已变暗。
            var edge = (skip.Y + skip.Height / 2) * frame.Width + skip.X + (int)Math.Round(5 * scale);
            if (frame.Pixels[edge * 4 + 1] < 170) return false;

            var keyArea = new RecognitionRegion
            {
                X = skip.X - (int)Math.Round(14 * scale),
                Y = skip.Y + skip.Height,
                Width = (int)Math.Round(80 * scale),
                Height = (int)Math.Round(60 * scale)
            };
            var text = await MatchArea("esc-text", keyArea, .80, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (text.IsMatch) return true;
            return (await MatchArea("esc", keyArea, .90, ImageMatchAlgorithm.OpenCvSqDiffNormalized)).IsMatch;
        }

        async Task<bool> HasTabButton(RecognitionAnchor anchor)
        {
            var x = anchor == RecognitionAnchor.TopLeft ? 40 : 1718;
            var area = Area(x, 64, 290, 78, anchor);
            // 浅色菜单与键帽底色相近，使用相关性匹配检查 Tab 字形及边缘。
            var tab = await MatchArea("tab", area, .82, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (tab.IsMatch && IsBrightTab(tab)) return true;
            var lightTab = await MatchArea("tab-light", area, .82, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (lightTab.IsMatch && IsBrightTab(lightTab)) return true;

            // 「自动」和「播放中」分别显示播放和暂停图标，连同下方的 Tab 一起匹配。
            var controls = Area(x, 8, 290, 140, anchor);
            foreach (var state in new[] { "play", "pause" })
            {
                var control = await MatchArea(state, controls, .82, ImageMatchAlgorithm.OpenCvCCoeffNormalized);
                if (!control.IsMatch) continue;
                // 背景对话在弹窗下会整体变暗，不能继续点击。
                var center = (control.Y + control.Height / 3) * frame.Width + control.X + control.Width / 4;
                if (frame.Pixels[center * 4 + 1] >= 170) return true;
            }
            return false;
        }

        bool IsBrightTab(ImageMatchResult tab)
        {
            var edge = (tab.Y + tab.Height / 2) * frame.Width + tab.X + tab.Width / 8;
            return frame.Pixels[edge * 4 + 1] >= 170;
        }

        async Task<bool> HasNarration()
        {
            var dots = await Match("narration", 1480, 1000, 165, 105, RecognitionAnchor.BottomCenter, .82,
                ImageMatchAlgorithm.OpenCvCCoeffNormalized);
            if (!dots.IsMatch) return false;
            // 旁白框内有白字和暗色底板，排除场景中的亮点或其他菜单的省略号。
            var text = Area(460, 965, 620, 65, RecognitionAnchor.BottomCenter);
            return HasWhiteTextOnDarkBackground(frame, text);
        }

        RecognitionRegion Area(int x, int y, int w, int h, RecognitionAnchor anchor)
            => RecognitionRegionImageHelper.MapReferenceArea(left, top, width, height, 2048, 1152, x, y, w, h, anchor);

        Task<ImageMatchResult> Match(string name, int x, int y, int w, int h, RecognitionAnchor anchor,
            double threshold, ImageMatchAlgorithm algorithm = ImageMatchAlgorithm.OpenCvSqDiffNormalized)
            => MatchArea(name, Area(x, y, w, h, anchor), threshold, algorithm);

        Task<ImageMatchResult> MatchArea(string name, RecognitionRegion region, double threshold, ImageMatchAlgorithm algorithm)
        {
            var options = MatchOptions(threshold, algorithm);
            options.AlphaThreshold = TemplateAlphaThreshold;
            return images.MatchAsync(frame, region, $"2048x1152/auto-skip/{name}.png", options, token);
        }

        ImageMatchOptions MatchOptions(double threshold, ImageMatchAlgorithm algorithm) => new()
        {
            MinimumScore = threshold,
            Algorithm = algorithm,
            TemplateScaleX = scale,
            TemplateScaleY = scale
        };
    }

    private static int[]? ReadBlackNarration(CapturedFrame frame, int left, int top, int width, int height)
    {
        // 先稀疏采样，快速排除普通场景。纯黑抓帧没有中央白字，不能触发点击。
        const int columns = 96;
        const int rows = 36;
        int[]? distribution = null;
        var pixels = frame.Pixels;
        var samples = ((width + 3) / 4) * ((height + 3) / 4);
        var nonDark = 0;
        var white = 0;
        for (var y = 0; y < height; y += 4)
        {
            for (var x = 0; x < width; x += 4)
            {
                var i = ((top + y) * frame.Width + left + x) * 4;
                if (pixels[i] < 25 && pixels[i + 1] < 25 && pixels[i + 2] < 25) continue;
                if (++nonDark > samples * .04) return null;
                if (x > width / 6 && x < width * 5 / 6 && y > height / 3 && y < height * 2 / 3
                    && pixels[i] > 180 && pixels[i + 1] > 180 && pixels[i + 2] > 180)
                {
                    // 只记录中央白字的空间分布，忽略右下角账号标识和少量像素变化。
                    distribution ??= new int[columns * rows];
                    distribution[y * rows / height * columns + x * columns / width]++;
                    white++;
                }
            }
        }
        return white >= samples * .001 ? distribution : null;
    }

    private static bool SameText(int[]? previous, int[] current)
    {
        if (previous is null) return false;
        var overlap = 0;
        var total = 0;
        for (var i = 0; i < current.Length; i++)
        {
            overlap += Math.Min(previous[i], current[i]);
            total += Math.Max(previous[i], current[i]);
        }
        return overlap >= total * .70;
    }

    private static bool HasWhiteTextOnDarkBackground(CapturedFrame frame, RecognitionRegion region)
    {
        var pixels = frame.Pixels;
        var dark = 0;
        var white = 0;
        for (var y = region.Y; y < region.Y + region.Height; y++)
        {
            for (var x = region.X; x < region.X + region.Width; x++)
            {
                var i = (y * frame.Width + x) * 4;
                if (pixels[i] < 80 && pixels[i + 1] < 80 && pixels[i + 2] < 80) dark++;
                if (pixels[i] > 180 && pixels[i + 1] > 180 && pixels[i + 2] > 180) white++;
            }
        }
        var area = region.Width * region.Height;
        return area > 0 && dark > area * .65 && white > area * .005;
    }
}
