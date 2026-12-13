using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Helpers;
using RocoPilot.Models.Overlay;

using Windows.UI;

namespace RocoPilot.Views.Windows;

public sealed partial class InfoOverlayWindow
{
    private DispatcherQueueTimer? _islandAnimationTimer;
    private InfoOverlaySnapshot _islandSnapshot = InfoOverlaySnapshot.CreateInitial(DateTimeOffset.Now);
    private InfoOverlayNotice? _uidNotice;
    private InfoOverlayIslandPresentation? _islandPresentation;
    private const double IslandExpandAnimationMs = 420;
    private const double IslandCollapseAnimationMs = 300;
    private double _islandWidth = InfoOverlayAppearance.CollapsedIslandWidth;
    private double _islandHeight = InfoOverlayAppearance.CollapsedIslandHeight;
    private double _islandCornerRadius = InfoOverlayAppearance.CollapsedCornerRadius;
    private double _animationFromWidth, _animationFromHeight, _animationFromCornerRadius = InfoOverlayAppearance.CollapsedCornerRadius;
    private double _animationToWidth = InfoOverlayAppearance.CollapsedIslandWidth, _animationToHeight = InfoOverlayAppearance.CollapsedIslandHeight, _animationToCornerRadius = InfoOverlayAppearance.CollapsedCornerRadius;
    private DateTimeOffset _islandAnimationStartedAt;
    private bool _islandExpanding;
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
            var duration = _islandExpanding ? IslandExpandAnimationMs : IslandCollapseAnimationMs;
            var t = Math.Clamp((DateTimeOffset.UtcNow - _islandAnimationStartedAt).TotalMilliseconds / duration, 0, 1);
            ApplyIslandAnimationFrame(t);
            if (t >= 1)
            {
                _islandAnimationTimer.Stop();
                if (!_islandExpanding) IslandDetails.Visibility = Visibility.Collapsed;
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

    private void ApplyIslandAnimationFrame(double normalizedTime)
    {
        var (width, height, radius) = InfoOverlayAppearance.EvaluateIslandFrame(
            _animationFromWidth, _animationToWidth,
            _animationFromHeight, _animationToHeight,
            _animationFromCornerRadius, _animationToCornerRadius,
            normalizedTime, _islandExpanding);
        _islandWidth = width;
        _islandHeight = height;
        ApplyIslandCornerRadius(radius);

        if (_islandExpanding)
        {
            var detailT = Math.Clamp((normalizedTime - 0.20) / 0.55, 0, 1);
            var detailEase = 1 - Math.Pow(1 - detailT, 3);
            IslandDetails.Opacity = detailEase;
            var scale = 0.96 + 0.04 * detailEase;
            IslandDetailsScale.ScaleX = scale;
            IslandDetailsScale.ScaleY = scale;
            IslandDetailsTranslate.Y = 6 * (1 - detailEase);
        }
        else
        {
            var collapseT = Math.Clamp(normalizedTime / 0.42, 0, 1);
            IslandDetails.Opacity = 1 - collapseT;
            var scale = 1 - 0.04 * collapseT;
            IslandDetailsScale.ScaleX = scale;
            IslandDetailsScale.ScaleY = scale;
            IslandDetailsTranslate.Y = -3 * collapseT;
        }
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
        if (presentation == _islandPresentation && !badgeChanged) return;
        var wasExpanded = _islandPresentation is not null;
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
            IslandDetails.Visibility = Visibility.Visible;
        }
        else ToolTipService.SetToolTip(IslandDetails, null);
        // 待确认标记只增加收起时的宽度，不撑高窗口或挤占操作详情。
        if (wasExpanded == (presentation is not null) && (wasExpanded || !badgeChanged)) return;
        _islandExpanding = presentation is not null;
        _animationFromWidth = _islandWidth;
        _animationFromHeight = _islandHeight;
        _animationFromCornerRadius = _islandCornerRadius;
        _animationToWidth = _islandExpanding
            ? InfoOverlayAppearance.ExpandedIslandWidth
            : InfoOverlayAppearance.CollapsedIslandWidth + (hasPendingBadge ? InfoOverlayAppearance.PendingShinyBadgeWidthDelta : 0);
        _animationToHeight = _islandExpanding
            ? InfoOverlayAppearance.ExpandedIslandHeight
            : InfoOverlayAppearance.CollapsedIslandHeight;
        _animationToCornerRadius = _islandExpanding
            ? InfoOverlayAppearance.ExpandedCornerRadius
            : InfoOverlayAppearance.CollapsedCornerRadius;

        if (!UiMotionHelper.IsMotionEnabled())
        {
            _islandAnimationTimer?.Stop();
            ApplyIslandAnimationFrame(1);
            if (!_islandExpanding) IslandDetails.Visibility = Visibility.Collapsed;
            if (!_isDragging) UpdateOverlayState(forceMove: true);
            return;
        }

        _islandAnimationStartedAt = DateTimeOffset.UtcNow;
        _islandAnimationTimer?.Start();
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
