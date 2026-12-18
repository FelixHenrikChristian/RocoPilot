using System.Diagnostics;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Helpers;
using RocoPilot.Models.Overlay;
using RocoPilot.Rendering;

using Windows.UI;

namespace RocoPilot.Views.Windows;

public sealed partial class InfoOverlayWindow
{
    private readonly InfoOverlayIslandMotionController _islandMotion = new();

    private DispatcherQueueTimer? _islandAnimationTimer;
    private InfoOverlaySnapshot _islandSnapshot = InfoOverlaySnapshot.CreateInitial(DateTimeOffset.Now);
    private InfoOverlayNotice? _uidNotice;
    private InfoOverlayIslandPresentation? _islandPresentation;
    private double _islandWidth = InfoOverlayAppearance.CollapsedIslandWidth;
    private double _islandHeight = InfoOverlayAppearance.CollapsedIslandHeight;
    private double _islandCornerRadius = InfoOverlayAppearance.CollapsedCornerRadius;
    private long _lastIslandAnimationTimestamp;
    private bool _hasPendingShinyBadge;
    private bool _islandStatusBreathing = true;
    private InfoOverlayPendingShinyCapture? _pendingShinyReminder;

    private void InitializeIsland()
    {
        UpdateIslandStatusDot(IslandStatusForeground, isBreathing: true);
        _islandAnimationTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _islandAnimationTimer.Interval = TimeSpan.FromMilliseconds(16);
        _islandAnimationTimer.Tick += (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            var dt = _lastIslandAnimationTimestamp == 0
                ? 1.0 / 60.0
                : Stopwatch.GetElapsedTime(_lastIslandAnimationTimestamp, now).TotalSeconds;
            _lastIslandAnimationTimestamp = now;

            var frame = _islandMotion.Step(dt);
            ApplyIslandMotionFrame(frame);
            if (!_islandMotion.IsAnimating)
            {
                _islandAnimationTimer.Stop();
            }

            if (!_isDragging) UpdateOverlayState(forceMove: true);
        };
    }

    private void ApplyIslandCornerRadius(double innerRadius)
    {
        _islandCornerRadius = innerRadius;
        IslandPanel.CornerRadius = new CornerRadius(innerRadius);
        IslandOuterRim.CornerRadius = new CornerRadius(innerRadius + InfoOverlayAppearance.OuterRimThickness);
        InvalidateLiquidGlassCanvas();
    }

    private void ApplyIslandMotionFrame(IslandMotionFrame frame)
    {
        _islandWidth = frame.Width;
        _islandHeight = frame.Height;
        ApplyIslandCornerRadius(frame.InnerCornerRadius);

        IslandDetails.Visibility = frame.ShowDetails ? Visibility.Visible : Visibility.Collapsed;
        IslandDetails.Opacity = frame.DetailOpacity;
        IslandDetailsScale.ScaleX = frame.DetailScale;
        IslandDetailsScale.ScaleY = frame.DetailScale;
        IslandDetailsTranslate.Y = frame.DetailTranslateY;
    }

    private void UpdateIslandSnapshot(InfoOverlaySnapshot snapshot)
    {
        _islandSnapshot = snapshot;
        IslandStatusText.Text = snapshot.MainStatusText;
        ToolTipService.SetToolTip(IslandStatusText, snapshot.MainStatusText);
        if (snapshot.MagicPointCount.HasValue)
        {
            _lastMagicPointMaximum = Math.Max(1, snapshot.MagicPointMaximum);
            _lastMagicPointCount = Math.Clamp(snapshot.MagicPointCount.Value, 0, _lastMagicPointMaximum);
            IslandMagicText.Text = $"{_lastMagicPointCount} / {_lastMagicPointMaximum}";
        }
        RefreshIslandPresentation();
    }

    public void UpdateUidNotice(InfoOverlayNotice? notice)
    {
        _uidNotice = notice;
        if (_isIsland && !_isClosed) RefreshIslandPresentation();
    }

    private void RefreshIslandPresentation()
    {
        var pending = _islandSnapshot.PendingShinyCapture;
        var hasPendingBadge = pending is not null && !_islandSnapshot.IsShinyProtectionActive;
        var badgeChanged = hasPendingBadge != _hasPendingShinyBadge;
        var pendingCountIncreased = pending is not null
            && (_pendingShinyReminder is null || pending.TotalCount > _pendingShinyReminder.TotalCount);
        _hasPendingShinyBadge = hasPendingBadge;
        if (badgeChanged) IslandPendingShinyBadge.Visibility = hasPendingBadge ? Visibility.Visible : Visibility.Collapsed;
        if (pending != _pendingShinyReminder)
        {
            _pendingShinyReminder = pending;
            IslandPendingShinyText.Text = pending is null ? string.Empty : $"异色 {Math.Max(1, pending.TotalCount)}";
            ToolTipService.SetToolTip(IslandPendingShinyBadge, pending is null ? null
                : $"异色待确认：{Math.Max(1, pending.TotalCount)} 条\n最新发现：{pending.CreatureName}\n请前往统计页面确认，可继续其他战斗");
        }

        var presentation = InfoOverlayIslandPresentation.Resolve(_islandSnapshot, _uidNotice, DateTimeOffset.Now);
        var presentationChanged = presentation != _islandPresentation;
        if (!presentationChanged && !badgeChanged)
        {
            if (pendingCountIncreased)
            {
                TriggerGlassPulse(LiquidGlassPulseKind.Alert, Color.FromArgb(255, 251, 191, 36));
            }

            return;
        }

        var previousPresentation = _islandPresentation;
        var isExpanded = presentation is not null;
        _islandPresentation = presentation;
        var warning = presentation?.IsWarning == true;
        var error = presentation?.IsError == true;
        // 呼吸灯严格遵循语义色：绿 = 正常运行，琥珀黄 = 提醒/警告，珊瑚红 = 异常。
        var tint = warning ? Color.FromArgb(255, 251, 191, 36)
            : error ? Color.FromArgb(255, 255, 145, 160) : IslandStatusForeground;
        UpdateIslandStatusDot(tint, isBreathing: !error);
        if (presentation is not null)
        {
            IslandCategoryText.Text = presentation.Category;
            IslandCategoryText.Foreground = new SolidColorBrush(warning || error ? tint : CounterSecondaryForeground);
            IslandTitleText.Text = presentation.Title;
            IslandTitleText.Visibility = string.IsNullOrWhiteSpace(presentation.Title) ? Visibility.Collapsed : Visibility.Visible;
            IslandDescriptionText.Text = presentation.Description;
            IslandDescriptionText.Visibility = string.IsNullOrWhiteSpace(presentation.Description) ? Visibility.Collapsed : Visibility.Visible;
            ToolTipService.SetToolTip(IslandDetails, string.Join("\n", new[] { presentation.Category, presentation.Title, presentation.Description }
                .Where(text => !string.IsNullOrWhiteSpace(text))));
            RefreshIslandAvatar();
        }
        else ToolTipService.SetToolTip(IslandDetails, null);

        var feedback = ResolveIslandTransitionFeedback(previousPresentation, presentation, badgeChanged, pendingCountIncreased);
        if (feedback.PulseKind is { } pulseKind)
        {
            var pulseTint = feedback.UsePendingShinyTint
                ? Color.FromArgb(255, 251, 191, 36)
                : feedback.UseSemanticTint ? tint : _accentPrimaryColor;
            TriggerGlassPulse(pulseKind, pulseTint);
        }

        if (!feedback.ShouldAnimateShape) return;

        var frame = _islandMotion.SetTarget(
            isExpanded,
            hasPendingBadge,
            feedback.AnimateContentSwap,
            UiMotionHelper.IsMotionEnabled());
        ApplyIslandMotionFrame(frame);

        if (_islandMotion.IsAnimating)
        {
            _lastIslandAnimationTimestamp = Stopwatch.GetTimestamp();
            _islandAnimationTimer?.Start();
        }
        else
        {
            _islandAnimationTimer?.Stop();
            if (!_isDragging) UpdateOverlayState(forceMove: true);
        }
    }

    internal readonly record struct IslandTransitionFeedback(
        LiquidGlassPulseKind? PulseKind,
        bool UseSemanticTint,
        bool UsePendingShinyTint,
        bool ShouldAnimateShape,
        bool AnimateContentSwap);

    /// <summary>
    /// 区分重要状态跃迁（首次展开、升级为告警/异常、新增待确认异色）与展开态内的常规步骤文字更新：
    /// 常规进度更新原地刷新文案，不触发内透发光或形变动画，避免液态玻璃反复闪白。
    /// </summary>
    internal static IslandTransitionFeedback ResolveIslandTransitionFeedback(
        InfoOverlayIslandPresentation? previous,
        InfoOverlayIslandPresentation? current,
        bool badgeChanged,
        bool pendingCountIncreased)
    {
        var wasExpanded = previous is not null;
        var isExpanded = current is not null;
        var isAlert = current is { IsWarning: true } or { IsError: true };
        var escalatedToAlert = isExpanded
            && ((current!.IsWarning && previous?.IsWarning != true)
                || (current.IsError && previous?.IsError != true));

        LiquidGlassPulseKind? pulseKind = null;
        var useSemanticTint = false;
        var usePendingShinyTint = false;
        if (isExpanded && (!wasExpanded || escalatedToAlert))
        {
            pulseKind = isAlert ? LiquidGlassPulseKind.Alert : LiquidGlassPulseKind.Subtle;
            useSemanticTint = isAlert;
        }
        else if (pendingCountIncreased)
        {
            pulseKind = LiquidGlassPulseKind.Alert;
            usePendingShinyTint = true;
        }

        var shouldAnimateShape = wasExpanded != isExpanded || (!isExpanded && badgeChanged) || escalatedToAlert;
        return new IslandTransitionFeedback(
            pulseKind,
            useSemanticTint,
            usePendingShinyTint,
            shouldAnimateShape,
            AnimateContentSwap: escalatedToAlert);
    }

    private void UpdateIslandStatusDot(Color tint, bool isBreathing)
    {
        _islandStatusBreathing = isBreathing;
        IslandStatusDot.Fill = new SolidColorBrush(tint);
        IslandStatusDotHalo.Fill = new SolidColorBrush(Color.FromArgb(0x59, tint.R, tint.G, tint.B));
        UiMotionHelper.SetBreathing(IslandStatusDotHalo, isActive: isBreathing && _isOverlayVisible);
    }

    private void RefreshIslandAvatar()
    {
        if (_islandPresentation is not { } presentation) return;
        IslandAvatar.Child = string.IsNullOrWhiteSpace(presentation.CreatureName)
            ? new FontIcon { FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 23,
                Glyph = presentation.IsWarning || presentation.IsError ? "\uE7BA" : "\uF272",
                Foreground = new SolidColorBrush(_accentPrimaryColor) }
            : CreateCounterAvatar(presentation.CreatureName, 42, cornerRadius: 12);
    }
}
