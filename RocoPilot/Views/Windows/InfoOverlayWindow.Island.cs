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

        var wasExpanded = _islandPresentation is not null;
        var isExpanded = presentation is not null;
        var contentChangedWhileExpanded = wasExpanded && isExpanded && presentationChanged;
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

        // 触发事件内透微光：展开、内容切换、异色保护或新增待确认异色时，玻璃内部柔和亮起后散开。
        if (isExpanded && (!wasExpanded || contentChangedWhileExpanded))
        {
            var pulseKind = (warning || error)
                ? LiquidGlassPulseKind.Alert
                : (wasExpanded ? LiquidGlassPulseKind.Subtle : LiquidGlassPulseKind.Standard);
            Color? pulseTint = (warning || error) ? tint : null;
            TriggerGlassPulse(pulseKind, pulseTint);
        }
        else if (pendingCountIncreased)
        {
            TriggerGlassPulse(LiquidGlassPulseKind.Alert, Color.FromArgb(255, 251, 191, 36));
        }

        // 物理双轴弹簧更新目标：展开/收起、待确认徽章进出，或展开态内容切换时均保留当前速度平滑衔接。
        var shouldAnimateShape = wasExpanded != isExpanded || (!isExpanded && badgeChanged) || contentChangedWhileExpanded;
        if (!shouldAnimateShape) return;

        var frame = _islandMotion.SetTarget(
            isExpanded,
            hasPendingBadge,
            contentChangedWhileExpanded,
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
