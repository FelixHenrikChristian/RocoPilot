using System.Numerics;

using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

using RocoPilot.Helpers;

using Windows.Foundation;
using Windows.UI;

namespace RocoPilot.Seasonal;

public enum SnowfallDensity
{
    /// <summary>
    /// 主内容区背景轻柔飘雪：稀疏、克制、不遮挡文字与卡片。
    /// </summary>
    Subtle = 0,

    /// <summary>
    /// 启动页封面图内飘雪：略密且保持雪白通透质感。
    /// </summary>
    Cover = 1,
}

/// <summary>
/// 单个雪花粒子的纯几何与动效描述（纯值对象，便于单元测试且不依赖 UI 线程）。
/// </summary>
public readonly record struct SnowflakeSpec(
    double NormalizedX,
    float InitialPhase,
    double Size,
    bool IsCrystal,
    bool UseAccentColor,
    float PeakOpacity,
    double FallDurationSeconds,
    double SwayDurationSeconds,
    float SwayAmplitude,
    double SpinDurationSeconds,
    float InitialRotationDegrees,
    bool SpinClockwise);

/// <summary>
/// 确定性纯净飘雪布局与透明度包络算法（纯逻辑，零 UI 依赖）。
/// </summary>
public static class SnowfallLayoutEngine
{
    public static IReadOnlyList<SnowflakeSpec> GenerateFlakes(SnowfallDensity density)
    {
        var count = density == SnowfallDensity.Cover ? 26 : 28;
        var seed = density == SnowfallDensity.Cover ? 20261224 : 20261225;
        var rng = new Random(seed);
        var flakes = new List<SnowflakeSpec>(count);

        for (var i = 0; i < count; i++)
        {
            var laneCenter = (i + 0.5) / count;
            var jitter = (rng.NextDouble() - 0.5) * (0.72 / count);
            var normalizedX = Math.Clamp(laneCenter + jitter, 0.03, 0.97);

            var initialPhase = (float)(0.07 + rng.NextDouble() * 0.86);
            var isCrystal = i % 3 == 0;
            var useAccentColor = i % 4 == 1;

            double size;
            float peakOpacity;
            double fallSeconds;
            float swayAmp;

            if (density == SnowfallDensity.Cover)
            {
                size = isCrystal
                    ? 8.5 + rng.NextDouble() * 4.5
                    : 2.2 + rng.NextDouble() * 3.0;
                peakOpacity = isCrystal
                    ? (float)(0.36 + rng.NextDouble() * 0.24)
                    : (float)(0.32 + rng.NextDouble() * 0.34);
                fallSeconds = isCrystal
                    ? 8.5 + rng.NextDouble() * 5.5
                    : 7.0 + rng.NextDouble() * 6.0;
                swayAmp = (float)(6.0 + rng.NextDouble() * 12.0);
            }
            else
            {
                size = isCrystal
                    ? 9.5 + rng.NextDouble() * 5.0
                    : 2.4 + rng.NextDouble() * 3.2;
                peakOpacity = isCrystal
                    ? (float)(0.24 + rng.NextDouble() * 0.16)
                    : (float)(0.20 + rng.NextDouble() * 0.22);
                fallSeconds = isCrystal
                    ? 14.0 + rng.NextDouble() * 9.0
                    : 12.0 + rng.NextDouble() * 10.0;
                swayAmp = (float)(10.0 + rng.NextDouble() * 18.0);
            }

            flakes.Add(new SnowflakeSpec(
                NormalizedX: normalizedX,
                InitialPhase: initialPhase,
                Size: size,
                IsCrystal: isCrystal,
                UseAccentColor: useAccentColor,
                PeakOpacity: peakOpacity,
                FallDurationSeconds: fallSeconds,
                SwayDurationSeconds: 4.2 + rng.NextDouble() * 4.4,
                SwayAmplitude: swayAmp,
                SpinDurationSeconds: 15.0 + rng.NextDouble() * 14.0,
                InitialRotationDegrees: (float)(rng.NextDouble() * 360.0),
                SpinClockwise: rng.Next(2) == 0));
        }

        return flakes;
    }

    /// <summary>
    /// 计算纵向归一化进度 u ∈ [0, 1] 对应的淡入淡出包络（顶端淡入、底端淡出、折返点归零）。
    /// </summary>
    public static float EvaluateOpacityEnvelope(float normalizedProgress)
    {
        if (normalizedProgress <= 0f || normalizedProgress >= 1f)
        {
            return 0f;
        }

        const float fadeInEnd = 0.12f;
        const float fadeOutStart = 0.84f;

        if (normalizedProgress < fadeInEnd)
        {
            return normalizedProgress / fadeInEnd;
        }

        if (normalizedProgress > fadeOutStart)
        {
            return (1f - normalizedProgress) / (1f - fadeOutStart);
        }

        return 1f;
    }
}

/// <summary>
/// 圣诞限定 GPU 合成轻柔飘雪层：
/// 非节日期间保持折叠空壳（不创建子画布、不监听尺寸与主题事件，零布局/渲染开销）；
/// 节日期间全程在合成器线程运行关键帧动画，零 UI 定时器开销、不拦截点击、遵循系统无障碍设置。
/// </summary>
public sealed class SnowfallOverlay : Grid
{
    private const double SizeRebuildThreshold = 12.0;

    private static readonly Color DarkSnowPrimary = Color.FromArgb(0xFF, 0xFF, 0xFA, 0xF3);
    private static readonly Color DarkSnowAccent = Color.FromArgb(0xFF, 0xFF, 0xE6, 0xBD);
    private static readonly Color LightSnowPrimary = Color.FromArgb(0xFF, 0x6E, 0x91, 0xAD);
    private static readonly Color LightSnowAccent = Color.FromArgb(0xFF, 0x8F, 0xA8, 0xBD);

    private readonly List<UIElement> _activeFlakes = [];
    private Canvas? _canvas;
    private SeasonalThemeState _seasonalState = SeasonalThemeManager.CurrentState;
    private double _lastBuiltWidth;
    private double _lastBuiltHeight;
    private bool _isLoaded;
    private bool _isSubscribedSeasonal;
    private bool _isSubscribedActiveEvents;

    public SnowfallDensity Density { get; set; } = SnowfallDensity.Subtle;

    /// <summary>
    /// 是否强制使用亮雪配色（例如叠在启动页暗幕封面图上，深浅模式均保持洁白雪花）。
    /// </summary>
    public bool ForceBrightSnow { get; set; }

    public SnowfallOverlay()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private bool IsChristmasActive => _seasonalState.ActiveEvent == SeasonalEvent.Christmas;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        _seasonalState = SeasonalThemeManager.CurrentState;
        if (!_isSubscribedSeasonal)
        {
            SeasonalThemeManager.StateChanged += OnSeasonalStateChanged;
            _isSubscribedSeasonal = true;
        }

        ApplyActiveState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        if (_isSubscribedSeasonal)
        {
            SeasonalThemeManager.StateChanged -= OnSeasonalStateChanged;
            _isSubscribedSeasonal = false;
        }

        Deactivate();
    }

    private void OnSeasonalStateChanged(object? sender, SeasonalThemeState state)
    {
        void Apply()
        {
            _seasonalState = state;
            ApplyActiveState();
        }

        if (DispatcherQueue.HasThreadAccess)
        {
            Apply();
        }
        else
        {
            DispatcherQueue.TryEnqueue(Apply);
        }
    }

    private void ApplyActiveState()
    {
        if (!_isLoaded || !IsChristmasActive)
        {
            Deactivate();
            return;
        }

        if (_canvas is null)
        {
            _canvas = new Canvas
            {
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            Children.Add(_canvas);
        }

        if (!_isSubscribedActiveEvents)
        {
            SizeChanged += OnSizeChanged;
            ActualThemeChanged += OnActualThemeChanged;
            _isSubscribedActiveEvents = true;
        }

        Visibility = Visibility.Visible;
        RebuildSnowfall(force: true);
    }

    private void Deactivate()
    {
        if (_isSubscribedActiveEvents)
        {
            SizeChanged -= OnSizeChanged;
            ActualThemeChanged -= OnActualThemeChanged;
            _isSubscribedActiveEvents = false;
        }

        ClearFlakes();
        if (_canvas is not null)
        {
            Children.Remove(_canvas);
            _canvas = null;
        }

        Clip = null;
        _lastBuiltWidth = 0;
        _lastBuiltHeight = 0;
        Visibility = Visibility.Collapsed;
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        if (_isLoaded && IsChristmasActive)
        {
            RebuildSnowfall(force: true);
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isLoaded || !IsChristmasActive)
        {
            return;
        }

        var width = e.NewSize.Width;
        var height = e.NewSize.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };

        if (Math.Abs(width - _lastBuiltWidth) >= SizeRebuildThreshold
            || Math.Abs(height - _lastBuiltHeight) >= SizeRebuildThreshold)
        {
            RebuildSnowfall(force: true);
        }
    }

    private void RebuildSnowfall(bool force)
    {
        if (!_isLoaded || !IsChristmasActive || _canvas is null)
        {
            return;
        }

        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 24 || height < 24)
        {
            return;
        }

        if (!force
            && _activeFlakes.Count > 0
            && Math.Abs(width - _lastBuiltWidth) < SizeRebuildThreshold
            && Math.Abs(height - _lastBuiltHeight) < SizeRebuildThreshold)
        {
            return;
        }

        ClearFlakes();
        _lastBuiltWidth = width;
        _lastBuiltHeight = height;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };

        var isLightBackground = !ForceBrightSnow && ActualTheme == ElementTheme.Light;
        var primaryBrush = new SolidColorBrush(isLightBackground ? LightSnowPrimary : DarkSnowPrimary);
        var accentBrush = new SolidColorBrush(isLightBackground ? LightSnowAccent : DarkSnowAccent);
        var isMotionEnabled = UiMotionHelper.IsMotionEnabled();
        var specs = SnowfallLayoutEngine.GenerateFlakes(Density);

        foreach (var spec in specs)
        {
            var element = CreateFlakeElement(spec, spec.UseAccentColor ? accentBrush : primaryBrush);
            Canvas.SetLeft(element, spec.NormalizedX * width - spec.Size / 2.0);
            Canvas.SetTop(element, 0);

            _canvas.Children.Add(element);
            _activeFlakes.Add(element);

            AttachCompositionMotion(element, spec, (float)height, isMotionEnabled);
        }
    }

    private static UIElement CreateFlakeElement(SnowflakeSpec spec, SolidColorBrush brush)
    {
        if (!spec.IsCrystal)
        {
            return new Ellipse
            {
                Width = spec.Size,
                Height = spec.Size,
                Fill = brush,
                IsHitTestVisible = false,
            };
        }

        return new Microsoft.UI.Xaml.Shapes.Path
        {
            Width = spec.Size,
            Height = spec.Size,
            Stretch = Stretch.None,
            Stroke = brush,
            StrokeThickness = spec.Size >= 11.5 ? 1.15 : 0.95,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Data = BuildCrystalSnowflakeGeometry(spec.Size),
            IsHitTestVisible = false,
        };
    }

    private static PathGeometry BuildCrystalSnowflakeGeometry(double size)
    {
        var center = size / 2.0;
        var armRadius = size * 0.44;
        var branchBase = size * 0.27;
        var branchTip = size * 0.39;
        const double branchAngleOffset = 28.0 * Math.PI / 180.0;

        var geometry = new PathGeometry();

        for (var i = 0; i < 6; i++)
        {
            var angle = i * Math.PI / 3.0;
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);

            AddSegment(
                geometry,
                new Point(center, center),
                new Point(center + armRadius * cos, center + armRadius * sin));

            var branchOrigin = new Point(center + branchBase * cos, center + branchBase * sin);
            var leftAngle = angle - branchAngleOffset;
            var rightAngle = angle + branchAngleOffset;

            AddSegment(
                geometry,
                branchOrigin,
                new Point(center + branchTip * Math.Cos(leftAngle), center + branchTip * Math.Sin(leftAngle)));

            AddSegment(
                geometry,
                branchOrigin,
                new Point(center + branchTip * Math.Cos(rightAngle), center + branchTip * Math.Sin(rightAngle)));
        }

        return geometry;
    }

    private static void AddSegment(PathGeometry geometry, Point start, Point end)
    {
        var figure = new PathFigure
        {
            StartPoint = start,
            IsClosed = false,
            IsFilled = false,
        };
        figure.Segments.Add(new LineSegment { Point = end });
        geometry.Figures.Add(figure);
    }

    private static void AttachCompositionMotion(
        UIElement element,
        SnowflakeSpec spec,
        float containerHeight,
        bool isMotionEnabled)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);

        var margin = (float)Math.Max(20.0, spec.Size + 8.0);
        var yStart = -margin;
        var yEnd = containerHeight + margin;
        var ySpan = yEnd - yStart;
        var y0 = yStart + spec.InitialPhase * ySpan;

        if (!isMotionEnabled)
        {
            visual.Properties.InsertVector3("Translation", new Vector3(0f, y0, 0f));
            visual.Opacity = spec.PeakOpacity * SnowfallLayoutEngine.EvaluateOpacityEnvelope(spec.InitialPhase) * 0.78f;
            if (spec.IsCrystal)
            {
                visual.CenterPoint = new Vector3((float)(spec.Size / 2.0), (float)(spec.Size / 2.0), 0f);
                visual.RotationAngleInDegrees = spec.InitialRotationDegrees;
            }

            return;
        }

        var compositor = visual.Compositor;
        var linear = compositor.CreateLinearEasingFunction();
        var step = compositor.CreateStepEasingFunction();
        var fallDuration = TimeSpan.FromSeconds(spec.FallDurationSeconds);

        var wrapKey = Math.Clamp(1f - spec.InitialPhase, 0.05f, 0.94f);
        var wrapAfterKey = Math.Min(0.995f, wrapKey + 0.002f);

        var fallAnimation = compositor.CreateScalarKeyFrameAnimation();
        fallAnimation.InsertKeyFrame(0f, y0);
        fallAnimation.InsertKeyFrame(wrapKey, yEnd, linear);
        fallAnimation.InsertKeyFrame(wrapAfterKey, yStart, step);
        fallAnimation.InsertKeyFrame(1f, y0, linear);
        fallAnimation.Duration = fallDuration;
        fallAnimation.IterationBehavior = AnimationIterationBehavior.Forever;

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        var sampleKeys = new SortedSet<float> { 0f, wrapKey, wrapAfterKey, 1f };
        for (var i = 1; i < 16; i++)
        {
            var t = i / 16f;
            if (Math.Abs(t - wrapKey) > 0.01f && Math.Abs(t - wrapAfterKey) > 0.01f)
            {
                sampleKeys.Add(t);
            }
        }

        foreach (var key in sampleKeys)
        {
            var value = Math.Abs(key - wrapKey) < 0.0005f || Math.Abs(key - wrapAfterKey) < 0.0005f
                ? 0f
                : spec.PeakOpacity * SnowfallLayoutEngine.EvaluateOpacityEnvelope((spec.InitialPhase + key) % 1f);
            opacityAnimation.InsertKeyFrame(key, value, linear);
        }

        opacityAnimation.Duration = fallDuration;
        opacityAnimation.IterationBehavior = AnimationIterationBehavior.Forever;

        var easeInOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.37f, 0f),
            new Vector2(0.63f, 1f));
        var swayAnimation = compositor.CreateScalarKeyFrameAnimation();
        swayAnimation.InsertKeyFrame(0f, 0f);
        swayAnimation.InsertKeyFrame(0.25f, spec.SwayAmplitude, easeInOut);
        swayAnimation.InsertKeyFrame(0.5f, 0f, easeInOut);
        swayAnimation.InsertKeyFrame(0.75f, -spec.SwayAmplitude, easeInOut);
        swayAnimation.InsertKeyFrame(1f, 0f, easeInOut);
        swayAnimation.Duration = TimeSpan.FromSeconds(spec.SwayDurationSeconds);
        swayAnimation.IterationBehavior = AnimationIterationBehavior.Forever;

        visual.StartAnimation("Translation.Y", fallAnimation);
        visual.StartAnimation("Translation.X", swayAnimation);
        visual.StartAnimation("Opacity", opacityAnimation);

        if (spec.IsCrystal)
        {
            visual.CenterPoint = new Vector3((float)(spec.Size / 2.0), (float)(spec.Size / 2.0), 0f);
            var spinAnimation = compositor.CreateScalarKeyFrameAnimation();
            var delta = spec.SpinClockwise ? 360f : -360f;
            spinAnimation.InsertKeyFrame(0f, spec.InitialRotationDegrees);
            spinAnimation.InsertKeyFrame(1f, spec.InitialRotationDegrees + delta, linear);
            spinAnimation.Duration = TimeSpan.FromSeconds(spec.SpinDurationSeconds);
            spinAnimation.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("RotationAngleInDegrees", spinAnimation);
        }
    }

    private void ClearFlakes()
    {
        foreach (var element in _activeFlakes)
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.StopAnimation("Translation.Y");
            visual.StopAnimation("Translation.X");
            visual.StopAnimation("Opacity");
            visual.StopAnimation("RotationAngleInDegrees");
        }

        _activeFlakes.Clear();
        _canvas?.Children.Clear();
    }
}
