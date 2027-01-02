using System.Globalization;
using Microsoft.Extensions.Logging;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Models.Runtime;
using RocoPilot.Services.IndependentTasks.Engine;
using RocoPilot.Services.TextRecognition.Backends;

namespace RocoPilot.Services.IndependentTasks;

public sealed class GiftBallRunner(IScreenCaptureService capture, IImageMatchingService images,
    IKeyboardInputService keyboard, IMouseInputService mouse, OnnxOcrSingleLineTextRecognitionBackend ocr,
    ILogger<GiftBallRunner> logger)
{
    private const int QuantityClicksPerBatch = 10;
    private enum Step { FindEntry, WaitForAction, WaitForBag, SelectBall, SetQuantity, Confirm, WaitForActive, WaitForFinish }

    public async Task<string> RunAsync(RuntimeTaskState state, IndependentTaskSettings settings,
        Action<IndependentTaskProgress> progress, CancellationToken token)
    {
        if (!ocr.IsAvailable) throw new InvalidOperationException("自动送球所需的文字识别不可用。");

        var rounds = 0L;
        var switchedFromFavorites = false;
        string? chosenBall = null;
        int? quantityBeforeAdjustment = null;
        string? previousObservation = null;
        var stableFrames = 0;
        var loop = new TaskLoop<Step>("自动送球", state, capture, keyboard, mouse, progress,
            _ => "自动送球", Describe, Step.FindEntry, token, logger)
        {
            DistinctFrames = _ => true,
            Timeout = step => step == Step.WaitForFinish ? TimeSpan.MaxValue : TimeSpan.FromSeconds(18),
            Paused = () =>
            {
                Observe(null);
                return Task.CompletedTask;
            }
        };

        while (true)
        {
            using var frame = await loop.NextFrameAsync();
            if (frame is null) continue;
            var screen = new GiftBallScreen(frame, state.TargetWindow, images, ocr);
            var result = await loop.RunStepAsync(() => ProcessAsync(screen));
            if (result is not null) return result;
        }

        async Task<string?> ProcessAsync(GiftBallScreen screen)
        {
            switch (loop.Step)
            {
                case Step.FindEntry:
                case Step.WaitForAction:
                    await OpenBagAsync(screen);
                    break;
                case Step.WaitForBag:
                    if (Observe(await screen.OfferAsync(token) is null ? null : "bag")) Advance(Step.SelectBall);
                    break;
                case Step.SelectBall:
                    await SelectBallAsync(screen);
                    break;
                case Step.SetQuantity:
                    await SetQuantityAsync(screen);
                    break;
                case Step.Confirm:
                    await ConfirmAsync(screen);
                    break;
                case Step.WaitForActive:
                    if (Observe(await screen.MenuAsync(token) is not null && await screen.ActionAsync(true, token) is not null
                        ? "active" : null)) Advance(Step.WaitForFinish);
                    break;
                case Step.WaitForFinish:
                    var menu = await screen.MenuAsync(token);
                    var finished = menu is not null
                        ? await screen.ActionAsync(false, token) is not null ? "ready" : null
                        : await screen.IsWorldAsync(token) ? "world" : null;
                    if (!Observe(finished)) break;

                    rounds++;
                    if (settings.GiftBallRounds > 0 && rounds >= settings.GiftBallRounds)
                        return $"成功：已赠送 {rounds} 轮，每轮 {settings.GiftBallQuantity} 个{chosenBall}";
                    switchedFromFavorites = false;
                    Advance(Step.FindEntry);
                    break;
            }
            return null;
        }

        async Task OpenBagAsync(GiftBallScreen screen)
        {
            if (await screen.IsConfirmationAsync(token))
            {
                if (Observe("existing-confirm")) throw new InvalidOperationException("请先处理已打开的赠送确认弹窗。");
                return;
            }

            if (await screen.OfferAsync(token) is not null)
            {
                if (Observe("bag")) Advance(Step.SelectBall);
                return;
            }

            if (await screen.MenuAsync(token) is not null)
            {
                var action = await screen.ActionAsync(false, token);
                if (action is not null)
                {
                    var shortcut = await screen.ShortcutAsync(action, token);
                    if (Observe(shortcut) && await loop.KeyAsync(shortcut!)) Advance(Step.WaitForBag);
                }
                else if (!switchedFromFavorites && await screen.IsFavoritesAsync(token)
                    && await screen.ActionAsync(true, token) is null)
                {
                    if (Observe("favorites") && await loop.KeyAsync("Tab"))
                    {
                        switchedFromFavorites = true;
                        Advance(Step.WaitForAction);
                    }
                }
                else Observe(null);
                return;
            }

            if (loop.Step == Step.FindEntry && await screen.IsWorldAsync(token))
            {
                if (Observe("world") && await loop.KeyAsync("Tab")) Advance(Step.WaitForAction);
            }
            else Observe(null);
        }

        async Task SelectBallAsync(GiftBallScreen screen)
        {
            if (await screen.OfferAsync(token) is null)
            {
                Observe(null);
                return;
            }

            var slot = screen.Slot(settings.GiftBallSlot);
            if (!Observe(slot.Selected ? "selected" : slot.Exists ? "slot" : "empty")) return;
            if (!slot.Exists) throw new InvalidOperationException($"赠送背包第 {settings.GiftBallSlot} 格没有球。");
            if (!slot.Selected && !await loop.ClickAsync(slot.X, slot.Y)) return;
            quantityBeforeAdjustment = null;
            Advance(Step.SetQuantity);
        }

        async Task SetQuantityAsync(GiftBallScreen screen)
        {
            var offer = await screen.OfferAsync(token);
            if (offer is null || !screen.Slot(settings.GiftBallSlot).Selected)
            {
                Observe(null);
                return;
            }

            var name = await screen.BallNameAsync(token);
            var quantity = await screen.QuantityAsync(false, token);
            if (!Observe(name is not null && quantity.HasValue ? $"{name}:{quantity}" : null) || quantity is null) return;
            if (chosenBall is not null && chosenBall != name)
                throw new InvalidOperationException($"第 {settings.GiftBallSlot} 格已从{chosenBall}变为{name}，请重新选球。");
            chosenBall = name;

            if (quantityBeforeAdjustment == quantity) return;
            quantityBeforeAdjustment = null;
            var target = settings.GiftBallQuantity;
            if (quantity == target)
            {
                if (await loop.ClickAsync(screen.Screen, offer)) Advance(Step.Confirm);
                return;
            }

            var adjust = await screen.AdjustQuantityAsync(quantity.Value, target, token);
            if (adjust is null) return;
            var clicks = target == IndependentTaskSettings.MaximumGiftBallQuantity ? 1
                : Math.Min(QuantityClicksPerBatch, Math.Abs(target - quantity.Value));
            for (var click = 0; click < clicks; click++)
            {
                if (!await loop.ClickAsync(screen.Screen, adjust, react: false)) break;
                // 下一批根据新画面的数量决定，可以补上游戏来不及处理的加减操作。
                quantityBeforeAdjustment = quantity;
                loop.KeepAlive();
                Observe(null);
            }
        }

        async Task ConfirmAsync(GiftBallScreen screen)
        {
            if (!await screen.IsConfirmationAsync(token))
            {
                Observe(null);
                return;
            }

            var button = await screen.ConfirmButtonAsync(token);
            var quantity = await screen.QuantityAsync(true, token);
            if (!Observe(button is not null && quantity.HasValue ? $"confirm:{quantity}" : null)) return;
            if (quantity != settings.GiftBallQuantity)
                throw new InvalidOperationException($"确认弹窗显示 {quantity} 个，设置为 {settings.GiftBallQuantity} 个。");
            if (!loop.IsForeground || button is null) return;

            // 确认可能已经生效。输入发生异常、画面没跟上或窗口失焦时都不重按。
            token.ThrowIfCancellationRequested();
            await mouse.ClickAsync(loop.Hwnd, screen.Screen.ClientX(button.X + button.Width / 2d),
                screen.Screen.ClientY(button.Y + button.Height / 2d), loop.Method, token);
            loop.NoteInput();
            Advance(Step.WaitForActive);
        }

        bool Observe(string? observation)
        {
            stableFrames = observation is null ? 0 : previousObservation == observation ? stableFrames + 1 : 1;
            previousObservation = observation;
            return stableFrames >= 3;
        }

        void Advance(Step step)
        {
            Observe(null);
            loop.Advance(step, retryable: false);
        }

        string Describe(Step step)
        {
            var action = step switch
            {
                Step.FindEntry => "寻找赠送入口",
                Step.WaitForAction => "等待动作菜单中的赠送条件球和快捷键",
                Step.WaitForBag => "等待赠送背包",
                Step.SelectBall => $"选择第 {settings.GiftBallSlot} 格",
                Step.SetQuantity => $"设置赠送数量为 {settings.GiftBallQuantity}",
                Step.Confirm => "核对赠送确认弹窗",
                Step.WaitForActive => "等待橙色赠送图标",
                Step.WaitForFinish => "等待赠送完成",
                _ => string.Empty
            };
            var total = settings.GiftBallRounds == 0 ? "不限" : settings.GiftBallRounds.ToString(CultureInfo.InvariantCulture);
            return $"已完成 {rounds}/{total} 轮，{action}";
        }
    }
}
