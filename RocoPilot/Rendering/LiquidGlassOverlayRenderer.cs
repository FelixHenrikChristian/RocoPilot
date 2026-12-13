using System.Numerics;

using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;

using Windows.Foundation;
using Windows.UI;

namespace RocoPilot.Rendering;

/// <summary>
/// 封装液态玻璃的 Win2D GPU 效果管线（局部裁剪 → 边缘延展防黑边 → 有限图块裁剪 → 坐标对齐 → 轻微柔焦 → HLSL SDF 透镜折射与色散），
/// 复用底层 D2D Effect 节点避免每帧重复分配。
/// </summary>
internal sealed class LiquidGlassOverlayRenderer : IDisposable
{
    private const float RefractionPaddingPx = 28f;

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
        BlurAmount = 1.6f,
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

    public bool Draw(
        CanvasDrawingSession drawingSession,
        CanvasRenderTarget backdropTexture,
        int sourceOriginX,
        int sourceOriginY,
        float targetWidthPx,
        float targetHeightPx,
        float cornerRadiusPx,
        float rasterizationScale,
        int opacityPercent,
        Color accentColor,
        bool isIsland)
    {
        if (_disposed || _shaderInitFailed || targetWidthPx < 2f || targetHeightPx < 2f)
        {
            return false;
        }

        var textureWidth = (int)backdropTexture.SizeInPixels.Width;
        var textureHeight = (int)backdropTexture.SizeInPixels.Height;
        if (textureWidth <= 0 || textureHeight <= 0)
        {
            return false;
        }

        var glassEffect = EnsureGlassEffect();
        if (glassEffect is null)
        {
            return false;
        }

        var scale = MathF.Max(0.5f, rasterizationScale);
        var pad = MathF.Ceiling(RefractionPaddingPx * scale);

        // 先将采样区域安全裁剪在游戏帧纹理内，再经 BorderEffect(Clamp) 向外延展边缘像素防止靠近窗口边时出现黑边，
        // 最后由 _boundedCropEffect 限制回有限图块，避免无限边界导致 Direct2D 0x88990027 平铺渲染失败。
        var cropLeft = Math.Clamp(sourceOriginX - pad, 0f, Math.Max(0f, textureWidth - 1f));
        var cropTop = Math.Clamp(sourceOriginY - pad, 0f, Math.Max(0f, textureHeight - 1f));
        var cropRight = Math.Clamp(sourceOriginX + targetWidthPx + pad, cropLeft + 1f, textureWidth);
        var cropBottom = Math.Clamp(sourceOriginY + targetHeightPx + pad, cropTop + 1f, textureHeight);

        _sourceCropEffect.Source = backdropTexture;
        _sourceCropEffect.SourceRectangle = new Rect(
            cropLeft,
            cropTop,
            Math.Max(1f, cropRight - cropLeft),
            Math.Max(1f, cropBottom - cropTop));

        _boundedCropEffect.SourceRectangle = new Rect(
            sourceOriginX - pad,
            sourceOriginY - pad,
            targetWidthPx + pad * 2f,
            targetHeightPx + pad * 2f);

        // 把目标遮罩窗口对应的游戏画面左上角精确平移到 (0, 0)
        _alignEffect.TransformMatrix = Matrix3x2.CreateTranslation(-sourceOriginX, -sourceOriginY);

        // 极轻柔焦：保留背后的色彩与轮廓，凸显液态玻璃的清澈弯曲而非浑浊毛玻璃
        var normalizedOpacity = Math.Clamp((opacityPercent - 20f) / 78f, 0f, 1f);
        _blurEffect.BlurAmount = (1.15f + normalizedOpacity * 1.45f) * scale;

        var bevelWidth = MathF.Min(
            (isIsland ? 15f : 18f) * scale,
            MathF.Min(targetWidthPx, targetHeightPx) * 0.44f);
        var refractStrength = (isIsland ? 13.0f : 16.0f) * scale;
        var tintOpacity = 0.08f + MathF.Pow(normalizedOpacity, 1.45f) * (isIsland ? 0.44f : 0.40f);

        glassEffect.MaxSamplerOffset = (int)MathF.Ceiling(pad);
        var props = glassEffect.Properties;
        props["widthPx"] = targetWidthPx;
        props["heightPx"] = targetHeightPx;
        props["cornerRadiusPx"] = cornerRadiusPx;
        props["bevelWidthPx"] = bevelWidth;
        props["refractStrengthPx"] = refractStrength;
        props["dispersion"] = 0.26f;
        props["zoom"] = 1.035f;
        props["tintOpacity"] = tintOpacity;
        props["bezelShine"] = 0.36f;
        props["causticStrength"] = 0.10f;
        props["tintRgb"] = new Vector3(0.06f, 0.08f, 0.12f);
        props["accentRgb"] = new Vector3(accentColor.R / 255f, accentColor.G / 255f, accentColor.B / 255f);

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
                MaxSamplerOffset = (int)RefractionPaddingPx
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
