using System.Numerics;

using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;

using RocoPilot.Models.Overlay;
using RocoPilot.Services.Overlay;

using Windows.Foundation;

namespace RocoPilot.Rendering;

/// <summary>
/// 封装液态玻璃的 Win2D GPU 效果管线（局部 ROI 裁剪 → 边缘延展防黑边 → 有限图块裁剪 → 坐标对齐 → 柔焦 → HLSL SDF 透镜折射与色散），
/// 复用底层 D2D Effect 节点避免每帧重复分配。光学参数遵循官网 nuxt-vue-liquid-glass / Glisse 默认模型。
/// </summary>
internal sealed class LiquidGlassOverlayRenderer : IDisposable
{
    private const float RefractionPaddingDip = 48f;
    private static readonly Vector3 DefaultTintRgb = new(0.004f, 0.004f, 0.012f);

    private readonly CropEffect _sourceCropEffect = new();
    private readonly BorderEffect _borderEffect = new()
    {
        ExtendX = CanvasEdgeBehavior.Clamp,
        ExtendY = CanvasEdgeBehavior.Clamp
    };
    private readonly CropEffect _boundedCropEffect = new();
    private readonly Transform2DEffect _alignEffect = new()
    {
        InterpolationMode = CanvasImageInterpolation.Linear
    };
    private readonly GaussianBlurEffect _blurEffect = new()
    {
        BlurAmount = 2.0f,
        BorderMode = EffectBorderMode.Hard,
        Optimization = EffectOptimization.Speed
    };

    private PixelShaderEffect? _glassEffect;
    private bool _shaderInitFailed;
    private bool _disposed;

    public LiquidGlassOverlayRenderer()
    {
        _borderEffect.Source = _sourceCropEffect;
        _boundedCropEffect.Source = _borderEffect;
        _alignEffect.Source = _boundedCropEffect;
        _blurEffect.Source = _alignEffect;
    }

    public static int GetRequiredPaddingPx(float rasterizationScale)
    {
        var scale = MathF.Max(0.5f, rasterizationScale);
        return (int)MathF.Ceiling(RefractionPaddingDip * scale);
    }

    public bool Draw(
        CanvasDrawingSession drawingSession,
        OverlayBackdropSnapshot backdropSnapshot,
        int sourceOriginX,
        int sourceOriginY,
        float targetWidthPx,
        float targetHeightPx,
        float cornerRadiusPx,
        float rasterizationScale,
        int tintPercent,
        double blurPx,
        LiquidGlassDynamicFrame? dynamicFrame = null)
    {
        if (_disposed || _shaderInitFailed || targetWidthPx < 2f || targetHeightPx < 2f)
        {
            return false;
        }

        if (backdropSnapshot.CopiedWidth <= 0 || backdropSnapshot.CopiedHeight <= 0)
        {
            return false;
        }

        var glassEffect = EnsureGlassEffect();
        if (glassEffect is null)
        {
            return false;
        }

        var scale = MathF.Max(0.5f, rasterizationScale);
        var pad = (float)GetRequiredPaddingPx(scale);
        var minSidePx = MathF.Min(targetWidthPx, targetHeightPx);
        var bevelWidth = MathF.Min(0.30f * minSidePx, 36f * scale);
        var clampedTint = InfoOverlayAppearance.ClampLiquidGlassTintPercent(tintPercent) / 100f;
        var clampedBlurDip = (float)InfoOverlayAppearance.ClampLiquidGlassBlurPx(blurPx);
        var blurAmount = clampedBlurDip * scale;
        var dynamics = dynamicFrame ?? LiquidGlassDynamicFrame.Resting;

        // 在小尺寸 ROI 纹理的局部坐标系中对齐：
        // 1. _sourceCropEffect 精确取 ROI 有效像素区域 [0, 0, CopiedWidth, CopiedHeight]；
        // 2. _borderEffect(Clamp) 向外延展边缘像素防止窗口靠近游戏边缘或拖拽瞬间出现黑边；
        // 3. _boundedCropEffect 限制回有限图块，避免 Direct2D 0x88990027 平铺渲染失败；
        // 4. _alignEffect 将遮罩窗口左上角精确平移至 (0, 0)。
        var localOriginX = sourceOriginX - backdropSnapshot.CopiedOriginX;
        var localOriginY = sourceOriginY - backdropSnapshot.CopiedOriginY;

        _sourceCropEffect.Source = backdropSnapshot.Texture;
        _sourceCropEffect.SourceRectangle = new Rect(
            0,
            0,
            backdropSnapshot.CopiedWidth,
            backdropSnapshot.CopiedHeight);

        _boundedCropEffect.SourceRectangle = new Rect(
            localOriginX - pad,
            localOriginY - pad,
            targetWidthPx + pad * 2f,
            targetHeightPx + pad * 2f);

        _alignEffect.TransformMatrix = Matrix3x2.CreateTranslation(-localOriginX, -localOriginY);

        // 0 px 时直接绕过 GaussianBlurEffect，保留官方无模糊清澈光学折射并省去一次模糊 pass。
        if (blurAmount > 0.01f)
        {
            _blurEffect.BlurAmount = blurAmount;
            if (!ReferenceEquals(glassEffect.Source1, _blurEffect))
            {
                glassEffect.Source1 = _blurEffect;
            }
        }
        else if (!ReferenceEquals(glassEffect.Source1, _alignEffect))
        {
            glassEffect.Source1 = _alignEffect;
        }

        glassEffect.MaxSamplerOffset = (int)MathF.Ceiling(pad);
        var props = glassEffect.Properties;
        props["widthPx"] = targetWidthPx;
        props["heightPx"] = targetHeightPx;
        props["cornerRadiusPx"] = cornerRadiusPx;
        props["bevelWidthPx"] = bevelWidth;
        props["refractStrengthPx"] = bevelWidth;
        props["dispersion"] = 0.12f;
        props["tintOpacity"] = clampedTint;
        props["bezelShine"] = 0.18f;
        props["rimWidthPx"] = 1.22f * scale;
        props["causticStrength"] = 0.08f;
        props["glowAmount"] = dynamics.GlowAmount;
        props["glowRadiusPx"] = MathF.Max(1f, dynamics.GlowRadiusPx);
        props["lightAxis"] = dynamics.LightAxis;
        props["tintRgb"] = DefaultTintRgb;
        props["glowTintRgb"] = dynamics.GlowTintRgb;

        var previousUnits = drawingSession.Units;
        drawingSession.Units = CanvasUnits.Pixels;
        try
        {
            var bounds = new Rect(0, 0, targetWidthPx, targetHeightPx);
            drawingSession.DrawImage(glassEffect, bounds, bounds);
            return true;
        }
        finally
        {
            drawingSession.Units = previousUnits;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _glassEffect?.Dispose();
        _glassEffect = null;
        _blurEffect.Dispose();
        _alignEffect.Dispose();
        _boundedCropEffect.Dispose();
        _borderEffect.Dispose();
        _sourceCropEffect.Dispose();
    }

    private PixelShaderEffect? EnsureGlassEffect()
    {
        if (_glassEffect is not null)
        {
            return _glassEffect;
        }

        try
        {
            var effect = new PixelShaderEffect(LiquidGlassShaderBytecode.GetBytecode())
            {
                Source1 = _blurEffect,
                Source1Interpolation = CanvasImageInterpolation.Linear,
                Source1BorderMode = EffectBorderMode.Hard,
                Source1Mapping = SamplerCoordinateMapping.Offset,
                MaxSamplerOffset = (int)RefractionPaddingDip
            };
            _glassEffect = effect;
            return effect;
        }
        catch
        {
            _shaderInitFailed = true;
            return null;
        }
    }
}
