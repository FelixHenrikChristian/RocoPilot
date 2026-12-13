namespace RocoPilot.Models.Overlay;

/// <summary>
/// 一维阻尼谐振子弹簧参数（与 nuxt-vue-liquid-glass 的 stepSpring 保持一致）。
/// </summary>
public readonly record struct OverlaySpringConfig(double Omega, double Zeta)
{
    public static OverlaySpringConfig FromResponse(double responseSeconds, double zeta)
    {
        var safeResponse = Math.Max(0.05, responseSeconds);
        return new OverlaySpringConfig(2.0 * Math.PI / safeResponse, Math.Max(0.05, zeta));
    }
}

/// <summary>
/// 一维物理弹簧运行态（位置 + 速度），支持中途变更目标时保留惯性速度无缝衔接。
/// </summary>
public struct OverlaySpringState
{
    public double Value;
    public double Velocity;

    public OverlaySpringState(double value, double velocity = 0)
    {
        Value = value;
        Velocity = velocity;
    }

    public void Snap(double target)
    {
        Value = target;
        Velocity = 0;
    }

    /// <summary>
    /// 解析法精确积分步进阻尼弹簧；仍在运动返回 <c>true</c>，已收敛静止返回 <c>false</c>。
    /// </summary>
    public bool Step(double target, OverlaySpringConfig config, double dtSeconds)
    {
        var dt = Math.Clamp(dtSeconds, 0, 0.05);
        if (dt <= 0)
        {
            return Math.Abs(Value - target) > 1e-4 || Math.Abs(Velocity) > 1e-3;
        }

        var d = Value - target;
        var omega = config.Omega;
        var zeta = config.Zeta;

        if (zeta > 0.9995)
        {
            var b = Velocity + omega * d;
            var e = Math.Exp(-omega * dt);
            Value = target + (d + b * dt) * e;
            Velocity = (Velocity - omega * b * dt) * e;
        }
        else
        {
            var wd = omega * Math.Sqrt(1.0 - zeta * zeta);
            var b = (Velocity + zeta * omega * d) / wd;
            var e = Math.Exp(-zeta * omega * dt);
            var cos = Math.Cos(wd * dt);
            var sin = Math.Sin(wd * dt);
            var offset = (d * cos + b * sin) * e;
            Value = target + offset;
            Velocity = e * wd * (b * cos - d * sin) - zeta * omega * offset;
        }

        var scale = Math.Max(1.0, Math.Abs(target));
        var settled = Math.Abs(Value - target) < 5e-4 * scale && Math.Abs(Velocity) < 0.005 * scale;
        if (settled)
        {
            Value = target;
            Velocity = 0;
        }

        return !settled;
    }
}

/// <summary>
/// 灵动岛单帧物理形变与详情内容过渡快照。
/// </summary>
public readonly record struct IslandMotionFrame(
    double Width,
    double Height,
    double InnerCornerRadius,
    double DetailOpacity,
    double DetailScale,
    double DetailTranslateY,
    bool ShowDetails);

/// <summary>
/// 灵动岛双轴物理弹簧状态机：参考 nuxt-vue-liquid-glass 的 <c>glass-dynamic-island-motion</c>，
/// 宽、高、圆角与内容展开各自独立物理积分，支持状态反转保留惯性速度与收起束腰回弹。
/// </summary>
public sealed class InfoOverlayIslandMotionController
{
    private const double CollapseWaistDurationSeconds = 0.145;
    private const double CollapseWaistPinchDip = 14.0;
    private const double MinimumWidthDuringWaist = InfoOverlayAppearance.CollapsedIslandWidth - CollapseWaistPinchDip;

    // 参考 glass-dynamic-island-motion.ts 的官方阻尼弹簧参数
    private static readonly OverlaySpringConfig OpenXSpring = OverlaySpringConfig.FromResponse(0.517, 0.824);
    private static readonly OverlaySpringConfig OpenYSpring = OverlaySpringConfig.FromResponse(0.497, 0.825);
    private static readonly OverlaySpringConfig ShrinkSpring = OverlaySpringConfig.FromResponse(0.479, 0.894);
    private static readonly OverlaySpringConfig CloseYSpring = OverlaySpringConfig.FromResponse(0.453, 0.928);
    private static readonly OverlaySpringConfig ReboundSpring = OverlaySpringConfig.FromResponse(0.460, 0.555);
    private static readonly OverlaySpringConfig ArriveSpring = OverlaySpringConfig.FromResponse(0.483, 0.620);
    private static readonly OverlaySpringConfig DismissSpring = OverlaySpringConfig.FromResponse(0.442, 0.970);
    private static readonly OverlaySpringConfig ContentSwapSpring = OverlaySpringConfig.FromResponse(0.320, 0.880);

    private OverlaySpringState _width = new(InfoOverlayAppearance.CollapsedIslandWidth);
    private OverlaySpringState _height = new(InfoOverlayAppearance.CollapsedIslandHeight);
    private OverlaySpringState _cornerRadius = new(InfoOverlayAppearance.CollapsedCornerRadius);
    private OverlaySpringState _reveal = new(0);
    private OverlaySpringState _contentSwap = new(1);

    private OverlaySpringConfig _xSpring = DismissSpring;
    private OverlaySpringConfig _ySpring = CloseYSpring;

    private double _targetWidth = InfoOverlayAppearance.CollapsedIslandWidth;
    private double _targetHeight = InfoOverlayAppearance.CollapsedIslandHeight;
    private double _targetCornerRadius = InfoOverlayAppearance.CollapsedCornerRadius;
    private double _waistTargetWidth = InfoOverlayAppearance.CollapsedIslandWidth;
    private double _elapsedSinceTransition;
    private double _waistDuration;
    private bool _isExpanded;

    public bool IsAnimating { get; private set; }

    public IslandMotionFrame CurrentFrame => BuildFrame();

    public IslandMotionFrame SetTarget(
        bool isExpanded,
        bool hasPendingShinyBadge,
        bool contentChangedWhileExpanded,
        bool motionEnabled)
    {
        var nextWidth = isExpanded
            ? InfoOverlayAppearance.ExpandedIslandWidth
            : InfoOverlayAppearance.CollapsedIslandWidth
                + (hasPendingShinyBadge ? InfoOverlayAppearance.PendingShinyBadgeWidthDelta : 0);
        var nextHeight = isExpanded
            ? InfoOverlayAppearance.ExpandedIslandHeight
            : InfoOverlayAppearance.CollapsedIslandHeight;
        var nextCornerRadius = isExpanded
            ? InfoOverlayAppearance.ExpandedCornerRadius
            : InfoOverlayAppearance.CollapsedCornerRadius;

        var wasExpanded = _isExpanded;
        var previousTargetWidth = _targetWidth;
        _isExpanded = isExpanded;
        _targetWidth = nextWidth;
        _targetHeight = nextHeight;
        _targetCornerRadius = nextCornerRadius;

        if (!motionEnabled)
        {
            _width.Snap(nextWidth);
            _height.Snap(nextHeight);
            _cornerRadius.Snap(nextCornerRadius);
            _reveal.Snap(isExpanded ? 1.0 : 0.0);
            _contentSwap.Snap(1.0);
            _waistDuration = 0;
            _elapsedSinceTransition = 0;
            IsAnimating = false;
            return BuildFrame();
        }

        _elapsedSinceTransition = 0;

        if (isExpanded && !wasExpanded)
        {
            _xSpring = OpenXSpring;
            _ySpring = OpenYSpring;
            _waistDuration = 0;
            _contentSwap.Snap(1.0);
        }
        else if (!isExpanded && wasExpanded)
        {
            // 收起时先向略窄于目标的“束腰”收缩一小段，再以较低阻尼回弹停稳，还原灵动岛经典手感。
            _xSpring = ReboundSpring;
            _ySpring = CloseYSpring;
            _waistTargetWidth = Math.Max(MinimumWidthDuringWaist, nextWidth - CollapseWaistPinchDip);
            _waistDuration = CollapseWaistDurationSeconds;
            _contentSwap.Snap(1.0);
        }
        else if (isExpanded && contentChangedWhileExpanded)
        {
            // 展开态内切换事件内容时，触发一次轻微的弹性涌现与微幅形变呼应。
            _xSpring = OpenXSpring;
            _ySpring = OpenYSpring;
            _waistDuration = 0;
            _contentSwap = new OverlaySpringState(0.0, 0.0);
            _width.Velocity += 28.0;
        }
        else
        {
            _xSpring = nextWidth > previousTargetWidth ? ArriveSpring : DismissSpring;
            _ySpring = CloseYSpring;
            _waistDuration = 0;
        }

        IsAnimating = true;
        return BuildFrame();
    }

    public IslandMotionFrame Step(double dtSeconds)
    {
        var dt = Math.Clamp(dtSeconds, 0.001, 0.05);
        _elapsedSinceTransition += dt;
        var inWaistLeg = _elapsedSinceTransition < _waistDuration;

        var widthTarget = inWaistLeg ? _waistTargetWidth : _targetWidth;
        var widthSpring = inWaistLeg ? ShrinkSpring : _xSpring;

        var widthMoving = _width.Step(widthTarget, widthSpring, dt);
        var heightMoving = _height.Step(_targetHeight, _ySpring, dt);
        var radiusMoving = _cornerRadius.Step(_targetCornerRadius, _ySpring, dt);
        var revealMoving = _reveal.Step(_isExpanded ? 1.0 : 0.0, _ySpring, dt);
        var swapMoving = _contentSwap.Step(1.0, ContentSwapSpring, dt);

        IsAnimating = inWaistLeg || widthMoving || heightMoving || radiusMoving || revealMoving || swapMoving;
        return BuildFrame();
    }

    private IslandMotionFrame BuildFrame()
    {
        var reveal = Math.Clamp(_reveal.Value, 0.0, 1.0);
        var swap = Math.Clamp(_contentSwap.Value, 0.0, 1.0);
        // 遵循 glass-dynamic-island-motion.ts：展开详情在进度过 16% 后快速浮现，收起时提前淡出避免裁切文字。
        var revealOpacity = Math.Clamp((reveal - 0.16) / 0.78, 0.0, 1.0);
        var swapOpacity = Math.Clamp(0.25 + 0.75 * swap, 0.0, 1.0);
        var detailOpacity = revealOpacity * swapOpacity;
        var detailScale = (0.88 + 0.12 * reveal) * (0.95 + 0.05 * swap);
        var detailTranslateY = 6.0 * (1.0 - reveal) + 4.0 * (1.0 - swap);

        var clampedWidth = Math.Max(MinimumWidthDuringWaist, _width.Value);
        var clampedHeight = Math.Max(InfoOverlayAppearance.CollapsedIslandHeight, _height.Value);
        var clampedRadius = Math.Clamp(
            _cornerRadius.Value,
            InfoOverlayAppearance.CollapsedCornerRadius,
            InfoOverlayAppearance.ExpandedCornerRadius);
        var showDetails = _isExpanded || detailOpacity > 0.01;

        return new IslandMotionFrame(
            Width: clampedWidth,
            Height: clampedHeight,
            InnerCornerRadius: clampedRadius,
            DetailOpacity: detailOpacity,
            DetailScale: detailScale,
            DetailTranslateY: detailTranslateY,
            ShowDetails: showDetails);
    }
}
