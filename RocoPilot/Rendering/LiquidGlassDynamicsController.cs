using System.Numerics;

using RocoPilot.Models.Overlay;

using Windows.UI;

namespace RocoPilot.Rendering;

/// <summary>
/// 液态玻璃事件内透光脉冲强度档位。
/// </summary>
internal enum LiquidGlassPulseKind
{
    Subtle,
    Standard,
    Alert
}

/// <summary>
/// 传递至液态玻璃着色器的单帧动态光影快照。
/// </summary>
internal readonly record struct LiquidGlassDynamicFrame(
    Vector2 LightAxis,
    float GlowAmount,
    float GlowRadiusPx,
    Vector3 GlowTintRgb)
{
    public static readonly LiquidGlassDynamicFrame Resting = new(
        LiquidGlassDynamicsController.RestLightAxis,
        GlowAmount: 0f,
        GlowRadiusPx: 1f,
        GlowTintRgb: Vector3.One);
}

/// <summary>
/// 管理单个液态玻璃窗口的两类实时光影动效（参考 nuxt-vue-liquid-glass 的 GLOW 与 cursorLight）：
/// 1. 事件触发的内透微光脉冲（展开、状态切换、异色保护、奇遇计数 +1）；
/// 2. 边缘 1.22px 受光高光随光标方位轻柔偏转并在静止后自动收敛休眠。
/// </summary>
internal sealed class LiquidGlassDynamicsController
{
    public static readonly Vector2 RestLightAxis = Vector2.Normalize(new Vector2(1f, 1f));

    private const float CursorInfluenceDistancePx = 560f;
    private const float MaxCursorLean = 0.42f;
    private const float AxisSmoothingRate = 9.0f;

    private static readonly OverlaySpringConfig GlowRiseSpring = new(42.0, 1.0);
    private static readonly OverlaySpringConfig GlowSpreadSpring = new(6.5, 1.0);

    private Vector2 _lightAxis = RestLightAxis;
    private Vector2 _targetLightAxis = RestLightAxis;

    private OverlaySpringState _glowIntensity;
    private OverlaySpringState _glowSpread;
    private OverlaySpringConfig _glowFadeSpring = new(6.2, 1.0);
    private double _glowTargetPeak;
    private double _glowHoldRemaining;
    private Vector3 _glowTintRgb = Vector3.One;

    public bool IsAnimating { get; private set; }

    public Vector2 CurrentLightAxis => _lightAxis;

    public void TriggerPulse(LiquidGlassPulseKind kind, Color? tintColor, bool motionEnabled)
    {
        if (!motionEnabled)
        {
            ResetGlow();
            return;
        }

        var (peak, holdSeconds, fadeOmega) = kind switch
        {
            LiquidGlassPulseKind.Alert => (1.15, 0.12, 5.2),
            LiquidGlassPulseKind.Standard => (0.55, 0.05, 6.8),
            _ => (0.28, 0.03, 8.2)
        };

        if (_glowIntensity.Value < 0.08)
        {
            _glowSpread = new OverlaySpringState(0, 0);
        }

        // 不做叠加累积，避免连续状态更新把内透亮度推高成整块泛白。
        _glowTargetPeak = Math.Max(_glowIntensity.Value, peak);
        _glowHoldRemaining = Math.Max(_glowHoldRemaining, holdSeconds);
        _glowFadeSpring = new OverlaySpringConfig(fadeOmega, 1.0);
        _glowTintRgb = tintColor is { } c
            ? new Vector3(c.R / 255f, c.G / 255f, c.B / 255f)
            : Vector3.One;
        IsAnimating = true;
    }

    /// <summary>
    /// 根据系统光标与遮罩窗口中心的相对位置更新目标受光轴；若与当前轴有差异则返回 <c>true</c>。
    /// </summary>
    public bool UpdateCursorTarget(
        float overlayCenterX,
        float overlayCenterY,
        float cursorX,
        float cursorY,
        bool motionEnabled)
    {
        Vector2 nextTarget;
        if (!motionEnabled)
        {
            nextTarget = RestLightAxis;
            _lightAxis = RestLightAxis;
            _targetLightAxis = RestLightAxis;
            return false;
        }

        var dx = cursorX - overlayCenterX;
        var dy = cursorY - overlayCenterY;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist <= 4f || dist >= CursorInfluenceDistancePx)
        {
            nextTarget = RestLightAxis;
        }
        else
        {
            var t = 1f - dist / CursorInfluenceDistancePx;
            var smoothWeight = t * t * (3f - 2f * t) * MaxCursorLean;
            var cursorDir = new Vector2(dx / dist, dy / dist);
            // 边缘高光按 abs(dot(dir, axis)) 对称受光：始终投影到与默认轴同一半球，确保最短弧平滑旋转无跳变。
            if (Vector2.Dot(cursorDir, RestLightAxis) < 0f)
            {
                cursorDir = -cursorDir;
            }

            var blended = Vector2.Lerp(RestLightAxis, cursorDir, smoothWeight);
            nextTarget = blended.LengthSquared() > 1e-6f ? Vector2.Normalize(blended) : RestLightAxis;
        }

        _targetLightAxis = nextTarget;
        var needsMove = Vector2.DistanceSquared(_lightAxis, _targetLightAxis) > 2e-5f;
        if (needsMove)
        {
            IsAnimating = true;
        }

        return needsMove;
    }

    public bool Step(double dtSeconds)
    {
        var dt = Math.Clamp(dtSeconds, 0.001, 0.05);

        // 1. 步进内透微光脉冲
        var holding = _glowHoldRemaining > 0;
        if (holding)
        {
            _glowHoldRemaining = Math.Max(0, _glowHoldRemaining - dt);
        }

        var glowTarget = holding ? _glowTargetPeak : 0.0;
        var glowSpring = holding ? GlowRiseSpring : _glowFadeSpring;
        var glowMoving = _glowIntensity.Step(glowTarget, glowSpring, dt);
        var spreadTarget = holding || _glowIntensity.Value > 0.004 ? 1.0 : 0.0;
        var spreadMoving = _glowSpread.Step(spreadTarget, GlowSpreadSpring, dt);
        if (!holding && _glowIntensity.Value < 0.004)
        {
            _glowIntensity.Snap(0);
            glowMoving = false;
            spreadMoving = false;
        }

        var isGlowing = holding || glowMoving || (spreadMoving && _glowIntensity.Value > 0.004);

        // 2. 步进边缘高光随光标流转
        var isLightMoving = false;
        if (Vector2.DistanceSquared(_lightAxis, _targetLightAxis) > 1e-5f)
        {
            var alpha = 1f - MathF.Exp((float)(-dt * AxisSmoothingRate));
            var next = Vector2.Lerp(_lightAxis, _targetLightAxis, alpha);
            _lightAxis = next.LengthSquared() > 1e-6f ? Vector2.Normalize(next) : RestLightAxis;
            if (Vector2.DistanceSquared(_lightAxis, _targetLightAxis) <= 1e-5f)
            {
                _lightAxis = _targetLightAxis;
            }
            else
            {
                isLightMoving = true;
            }
        }
        else
        {
            _lightAxis = _targetLightAxis;
        }

        IsAnimating = isGlowing || isLightMoving;
        return IsAnimating;
    }

    public LiquidGlassDynamicFrame GetFrameState(float targetWidthPx, float targetHeightPx)
    {
        var glowAmount = (float)Math.Max(0.0, _glowIntensity.Value);
        var maxDim = MathF.Max(MathF.Max(targetWidthPx, targetHeightPx), 16f);
        var spread = (float)Math.Clamp(_glowSpread.Value, 0.0, 1.0);
        var radiusPx = maxDim * (0.48f + 0.85f * spread);
        return new LiquidGlassDynamicFrame(_lightAxis, glowAmount, radiusPx, _glowTintRgb);
    }

    public void Reset()
    {
        ResetGlow();
        _lightAxis = RestLightAxis;
        _targetLightAxis = RestLightAxis;
        IsAnimating = false;
    }

    private void ResetGlow()
    {
        _glowIntensity.Snap(0);
        _glowSpread.Snap(0);
        _glowTargetPeak = 0;
        _glowHoldRemaining = 0;
        _glowTintRgb = Vector3.One;
    }
}
