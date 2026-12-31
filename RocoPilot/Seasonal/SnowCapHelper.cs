using System.Numerics;
using System.Runtime.CompilerServices;

using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.Graphics.DirectX;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Helpers;

using Windows.Foundation;
using Windows.UI;

namespace RocoPilot.Seasonal;

/// <summary>
/// 一维柔和粉雪高度场物理引擎（纯数学逻辑，零 UI 依赖，便于单元测试）：
/// 1) 初始从零开始，按随机洗牌区间逐次向目标高度场落下轻柔小雪团，显示高度场以指数缓动平滑追赶目标（柔和隆起不突兀）；
/// 2) 覆盖范围直抵左右圆角肩部（CornerInset = 2px），配合圆角基线曲线严丝合缝包裹两端；
/// 3) 成熟雪体高 2.9~4.2px 叠加约 1.2px 轻柔垂雪（视觉总厚约 5.4px），全宽均衡且起伏自然。
/// </summary>
public sealed class SnowHeightfieldEngine
{
    public const float BucketWidth = 4.0f;
    public const float CornerInset = 2.0f;
    public const float MaxSnowHeight = 4.2f;

    private const int ZoneCount = 12;

    private readonly float[] _heights;
    private readonly float[] _targetHeights;
    private readonly float[] _edgeWeights;
    private readonly int[] _zoneDeck;
    private readonly Random _rng;
    private int _deckCursor;

    public float Width { get; }

    public int BucketCount => _heights.Length;

    public ReadOnlySpan<float> Heights => _heights;

    public float AverageFillRatio => ComputeFillRatio(_heights);

    public float TargetFillRatio => ComputeFillRatio(_targetHeights);

    private float ComputeFillRatio(float[] values)
    {
        if (values.Length == 0)
        {
            return 0f;
        }

        var sum = 0f;
        var weightSum = 0f;
        for (var i = 0; i < values.Length; i++)
        {
            sum += values[i];
            weightSum += _edgeWeights[i] * MaxSnowHeight;
        }

        return weightSum <= 0.001f ? 0f : Math.Clamp(sum / weightSum, 0f, 1f);
    }

    public float MaxCurrentHeight
    {
        get
        {
            var max = 0f;
            for (var i = 0; i < _heights.Length; i++)
            {
                if (_heights[i] > max)
                {
                    max = _heights[i];
                }
            }

            return max;
        }
    }

    public SnowHeightfieldEngine(double width, int seed)
    {
        Width = (float)Math.Max(64.0, width);
        var usableSpan = MathF.Max(24f, Width - CornerInset * 2f);
        var count = Math.Clamp((int)MathF.Ceiling(usableSpan / BucketWidth) + 1, 24, 340);

        _heights = new float[count];
        _targetHeights = new float[count];
        _edgeWeights = new float[count];
        _zoneDeck = new int[ZoneCount];
        _rng = new Random(seed);

        for (var z = 0; z < ZoneCount; z++)
        {
            _zoneDeck[z] = z;
        }

        ShuffleZoneDeck();

        const float cornerBuckets = 1.5f;
        var phase1 = (float)(_rng.NextDouble() * Math.PI * 2.0);
        var phase2 = (float)(_rng.NextDouble() * Math.PI * 2.0);
        var phase3 = (float)(_rng.NextDouble() * Math.PI * 2.0);
        for (var i = 0; i < count; i++)
        {
            var dist = MathF.Min(i, count - 1 - i);
            var t = Math.Clamp((dist + 0.35f) / cornerBuckets, 0f, 1f);
            var edgeFade = t * t * (3f - 2f * t);

            var xPx = i * BucketWidth;
            var wave = 0.50f
                + 0.25f * MathF.Sin(xPx * 0.080f + phase1)
                + 0.16f * MathF.Sin(xPx * 0.155f + phase2)
                + 0.09f * MathF.Sin(xPx * 0.270f + phase3);
            var organicCap = 0.68f + 0.32f * Math.Clamp(wave, 0f, 1f);
            _edgeWeights[i] = edgeFade * organicCap;
        }
    }

    public float GetBucketX(int index)
    {
        if (_heights.Length <= 1)
        {
            return Width * 0.5f;
        }

        var usableSpan = Width - CornerInset * 2f;
        return CornerInset + usableSpan * (index / (float)(_heights.Length - 1));
    }

    /// <summary>
    /// 计算圆角矩形顶边在横坐标 x 处的向下弧度偏移，让积雪严丝合缝包裹左右圆角肩部。
    /// </summary>
    public static float GetBorderBaselineOffset(float x, float width, float cornerRadius)
    {
        if (cornerRadius <= 0.5f)
        {
            return 0f;
        }

        var r = MathF.Min(cornerRadius, width * 0.5f);
        if (x < r)
        {
            var dx = r - x;
            return r - MathF.Sqrt(MathF.Max(0f, r * r - dx * dx));
        }

        if (x > width - r)
        {
            var dx = x - (width - r);
            return r - MathF.Sqrt(MathF.Max(0f, r * r - dx * dx));
        }

        return 0f;
    }

    public bool StepAccumulation(int flakeLandings = 1)
    {
        if (TargetFillRatio >= 0.94f)
        {
            return false;
        }

        for (var k = 0; k < flakeLandings; k++)
        {
            if (_deckCursor >= _zoneDeck.Length)
            {
                ShuffleZoneDeck();
            }

            var zone = _zoneDeck[_deckCursor++];
            var zoneStart = (zone / (float)ZoneCount) * (_targetHeights.Length - 1);
            var zoneEnd = ((zone + 1) / (float)ZoneCount) * (_targetHeights.Length - 1);
            var center = zoneStart + (float)_rng.NextDouble() * MathF.Max(1f, zoneEnd - zoneStart);

            var radius = 2.0f + (float)_rng.NextDouble() * 1.8f;
            var amount = 0.34f + (float)_rng.NextDouble() * 0.26f;
            DepositGaussian(center, amount, radius);
        }

        RelaxSlopes(passes: 2, maxDelta: 0.38f);
        return true;
    }

    /// <summary>
    /// 让显示高度场按指数缓动平滑追赶目标高度场，使每一小块新落积雪柔和隆起、不生硬跳变。
    /// 返回 true 表示本帧有可见变化，false 表示已完全追平目标。
    /// </summary>
    public bool AdvanceDisplay(float lerpFactor = 0.12f)
    {
        var clampedLerp = Math.Clamp(lerpFactor, 0.02f, 1f);
        var changed = false;

        for (var i = 0; i < _heights.Length; i++)
        {
            var diff = _targetHeights[i] - _heights[i];
            if (MathF.Abs(diff) <= 0.004f)
            {
                if (_heights[i] != _targetHeights[i])
                {
                    _heights[i] = _targetHeights[i];
                    changed = true;
                }

                continue;
            }

            _heights[i] += diff * clampedLerp;
            changed = true;
        }

        return changed;
    }

    public void PrepopulateToRatio(float targetFillRatio)
    {
        var clamped = Math.Clamp(targetFillRatio, 0f, 0.94f);
        var guard = 0;
        while (TargetFillRatio < clamped && guard++ < 600)
        {
            if (!StepAccumulation(flakeLandings: 2))
            {
                break;
            }
        }

        Array.Copy(_targetHeights, _heights, _heights.Length);
    }

    public float[] SnapshotAndClear()
    {
        var snapshot = (float[])_heights.Clone();
        Array.Clear(_heights, 0, _heights.Length);
        Array.Clear(_targetHeights, 0, _targetHeights.Length);
        return snapshot;
    }

    private void ShuffleZoneDeck()
    {
        for (var i = _zoneDeck.Length - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (_zoneDeck[i], _zoneDeck[j]) = (_zoneDeck[j], _zoneDeck[i]);
        }

        _deckCursor = 0;
    }

    private void DepositGaussian(float centerBucket, float peakAmount, float radius)
    {
        var start = Math.Max(0, (int)MathF.Floor(centerBucket - radius * 2.2f));
        var end = Math.Min(_targetHeights.Length - 1, (int)MathF.Ceiling(centerBucket + radius * 2.2f));
        var invTwoSigmaSq = 1f / (2f * radius * radius);

        for (var i = start; i <= end; i++)
        {
            var dx = i - centerBucket;
            var weight = MathF.Exp(-dx * dx * invTwoSigmaSq);
            var cap = MaxSnowHeight * _edgeWeights[i];
            if (cap <= 0.01f)
            {
                continue;
            }

            var headroom = Math.Clamp(1f - (_targetHeights[i] / cap), 0.12f, 1f);
            _targetHeights[i] = MathF.Min(cap, _targetHeights[i] + peakAmount * weight * headroom);
        }
    }

    private void RelaxSlopes(int passes, float maxDelta)
    {
        for (var pass = 0; pass < passes; pass++)
        {
            for (var i = 1; i < _targetHeights.Length - 1; i++)
            {
                var leftDiff = _targetHeights[i] - _targetHeights[i - 1];
                if (leftDiff > maxDelta)
                {
                    var transfer = (leftDiff - maxDelta) * 0.28f;
                    _targetHeights[i] -= transfer;
                    _targetHeights[i - 1] = MathF.Min(MaxSnowHeight * _edgeWeights[i - 1], _targetHeights[i - 1] + transfer);
                }

                var rightDiff = _targetHeights[i] - _targetHeights[i + 1];
                if (rightDiff > maxDelta)
                {
                    var transfer = (rightDiff - maxDelta) * 0.28f;
                    _targetHeights[i] -= transfer;
                    _targetHeights[i + 1] = MathF.Min(MaxSnowHeight * _edgeWeights[i + 1], _targetHeights[i + 1] + transfer);
                }
            }
        }
    }
}

/// <summary>
/// 卡片顶边积雪与边角霜花附加行为（统一支持 <see cref="Expander"/> 与普通卡片 <see cref="Border"/>）：
/// - 非节日期间：在 <see cref="OnIsEnabledChanged"/> 入口直接短路返回，不分配附加对象、不挂载任何事件监听（对原皮肤零开销）；
/// - 节日期间：全局共享单一 Win2D <see cref="CompositionGraphicsDevice"/> 与明暗粒子纹理笔刷，页面卸载立即释放卡片层表面。
/// </summary>
public static class SnowCapHelper
{
    private static readonly ConditionalWeakTable<FrameworkElement, SnowCapAttachment> Attachments = new();
    private static readonly ConditionalWeakTable<UIElement, ContainerVisual> ParentHostVisuals = new();
    private static int _seedCounter = 1225;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SnowCapHelper),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) =>
        (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) =>
        obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement target)
        {
            return;
        }

        var enabled = e.NewValue is true;
        if (enabled)
        {
#if !DEBUG
            // Release 非节日期间完全跳过：零对象分配、零事件监听，确保全年常规运行与原版皮肤 100% 无异；
            // Debug 构建允许挂载以便在「测试 → 节日彩蛋」页实时开关预览
            if (SeasonalThemeManager.CurrentState.ActiveEvent != SeasonalEvent.Christmas)
            {
                return;
            }
#endif

            if (!Attachments.TryGetValue(target, out _))
            {
                var seed = Interlocked.Add(ref _seedCounter, 53);
                Attachments.Add(target, new SnowCapAttachment(target, seed));
            }
        }
        else if (Attachments.TryGetValue(target, out var existing))
        {
            existing.Detach();
            Attachments.Remove(target);
        }
    }

    /// <summary>
    /// 全局共享的 Win2D 合成图形设备与 12×12 抖雪粒子纹理笔刷（避免每张卡片各自创建独立设备与纹理）。
    /// </summary>
    private static class SharedGpuResources
    {
        private static Compositor? _compositor;
        private static CanvasDevice? _canvasDevice;
        private static CompositionGraphicsDevice? _graphicsDevice;
        private static CompositionDrawingSurface? _darkGrainSurface;
        private static CompositionDrawingSurface? _lightGrainSurface;
        private static CompositionSurfaceBrush? _darkGrainBrush;
        private static CompositionSurfaceBrush? _lightGrainBrush;

        public static (CompositionGraphicsDevice Device, CompositionSurfaceBrush GrainBrush) Acquire(
            Compositor compositor,
            bool isLight)
        {
            var sharedCanvasDevice = CanvasDevice.GetSharedDevice();
            if (_graphicsDevice is null
                || !ReferenceEquals(_compositor, compositor)
                || !ReferenceEquals(_canvasDevice, sharedCanvasDevice))
            {
                DisposeTextures();
                _graphicsDevice?.Dispose();

                _compositor = compositor;
                _canvasDevice = sharedCanvasDevice;
                _graphicsDevice = CanvasComposition.CreateCompositionGraphicsDevice(compositor, sharedCanvasDevice);
                (_darkGrainSurface, _darkGrainBrush) = CreateGrainBrush(compositor, _graphicsDevice, isLight: false);
                (_lightGrainSurface, _lightGrainBrush) = CreateGrainBrush(compositor, _graphicsDevice, isLight: true);
            }

            var brush = isLight ? _lightGrainBrush! : _darkGrainBrush!;
            return (_graphicsDevice, brush);
        }

        private static (CompositionDrawingSurface Surface, CompositionSurfaceBrush Brush) CreateGrainBrush(
            Compositor compositor,
            CompositionGraphicsDevice device,
            bool isLight)
        {
            const float texSize = 12f;
            var surface = device.CreateDrawingSurface(
                new Size(texSize, texSize),
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                DirectXAlphaMode.Premultiplied);

            using (var ds = CanvasComposition.CreateDrawingSession(surface))
            {
                ds.Clear(Colors.Transparent);
                var center = new Vector2(texSize * 0.5f, texSize * 0.5f);
                var stops = isLight
                    ? new[]
                    {
                        new CanvasGradientStop(0.00f, Color.FromArgb(0xF5, 0xE6, 0xF0, 0xFA)),
                        new CanvasGradientStop(0.55f, Color.FromArgb(0xD0, 0x9C, 0xB8, 0xD4)),
                        new CanvasGradientStop(1.00f, Color.FromArgb(0x00, 0x9C, 0xB8, 0xD4)),
                    }
                    : new[]
                    {
                        new CanvasGradientStop(0.00f, Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)),
                        new CanvasGradientStop(0.58f, Color.FromArgb(0xD8, 0xE2, 0xEE, 0xFA)),
                        new CanvasGradientStop(1.00f, Color.FromArgb(0x00, 0xE2, 0xEE, 0xFA)),
                    };

                using var radial = new CanvasRadialGradientBrush(ds, stops)
                {
                    Center = center,
                    RadiusX = texSize * 0.45f,
                    RadiusY = texSize * 0.45f,
                };
                ds.FillCircle(center, texSize * 0.45f, radial);
            }

            var brush = compositor.CreateSurfaceBrush(surface);
            brush.Stretch = CompositionStretch.Fill;
            return (surface, brush);
        }

        private static void DisposeTextures()
        {
            _darkGrainBrush?.Dispose();
            _darkGrainBrush = null;
            _lightGrainBrush?.Dispose();
            _lightGrainBrush = null;
            _darkGrainSurface?.Dispose();
            _darkGrainSurface = null;
            _lightGrainSurface?.Dispose();
            _lightGrainSurface = null;
        }
    }

    private sealed class SnowCapAttachment
    {
        private const float TopHeadroomDip = 10f;
        private const float DefaultOverlayHeightDip = 72f;
        private const float MaxFullFrostCardHeightDip = 185f;
        private const float TallCardOverlayHeightDip = 96f;
        private const float BaselineY = TopHeadroomDip;
        private const double SizeRebuildThreshold = 10.0;
        private const int FrameIntervalMs = 33;

        private readonly FrameworkElement _target;
        private readonly Expander? _expander;
        private readonly PointerEventHandler? _pointerPressedHandler;
        private readonly int _seed;
        private readonly int _landingIntervalMs;

        private CompositionDrawingSurface? _snowSurface;
        private CanvasRenderTarget? _frostCache;
        private bool _frostCacheIsLight;
        private bool _frostCacheShowBottomLeft;
        private UIElement? _hostParent;
        private ContainerVisual? _rootVisual;
        private SpriteVisual? _snowVisual;
        private ContainerVisual? _dustContainer;
        private SnowHeightfieldEngine? _engine;
        private DispatcherQueueTimer? _accumulateTimer;
        private DispatcherQueueTimer? _dustCleanupTimer;
        private int _msUntilNextLanding;
        private double _lastBuiltWidth;
        private float _lastOverlayHeight = DefaultOverlayHeightDip;
        private bool _drawBottomLeftFrost = true;
        private float _lastScale = 1f;
        private float _lastHostOffsetX = float.NaN;
        private float _lastHostOffsetY = float.NaN;
        private bool _isLoaded;
        private bool _isSubscribedSeasonal;
        private bool _isSubscribedLayoutUpdated;
        private bool _isShakingOff;

        public SnowCapAttachment(FrameworkElement target, int seed)
        {
            _target = target;
            _expander = target as Expander;
            _seed = seed;
            _landingIntervalMs = 320 + (Math.Abs(seed) % 130);

            _target.Loaded += OnLoaded;
            _target.Unloaded += OnUnloaded;
            _target.SizeChanged += OnSizeChanged;
            _target.ActualThemeChanged += OnActualThemeChanged;

            if (_expander is not null)
            {
                _expander.Expanding += OnExpanderExpanding;
                _expander.Collapsed += OnExpanderCollapsed;
            }
            else
            {
                _pointerPressedHandler = OnCardPointerPressed;
                _target.AddHandler(UIElement.PointerPressedEvent, _pointerPressedHandler, handledEventsToo: true);
            }

            if (_target.IsLoaded)
            {
                OnLoaded(_target, new RoutedEventArgs());
            }
        }

        public void Detach()
        {
            _target.Loaded -= OnLoaded;
            _target.Unloaded -= OnUnloaded;
            _target.SizeChanged -= OnSizeChanged;
            _target.ActualThemeChanged -= OnActualThemeChanged;

            if (_expander is not null)
            {
                _expander.Expanding -= OnExpanderExpanding;
                _expander.Collapsed -= OnExpanderCollapsed;
            }
            else if (_pointerPressedHandler is not null)
            {
                _target.RemoveHandler(UIElement.PointerPressedEvent, _pointerPressedHandler);
            }

            UnsubscribeSeasonal();
            TeardownVisuals();
        }

        private static bool IsChristmasActive =>
            SeasonalThemeManager.CurrentState.ActiveEvent == SeasonalEvent.Christmas;

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = true;
            SubscribeSeasonal();
            RebuildIfActive(preserveProgress: false);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = false;
            UnsubscribeSeasonal();
            TeardownVisuals();
        }

        private void SubscribeSeasonal()
        {
            if (_isSubscribedSeasonal)
            {
                return;
            }

            SeasonalThemeManager.StateChanged += OnSeasonalStateChanged;
            _isSubscribedSeasonal = true;
        }

        private void UnsubscribeSeasonal()
        {
            if (!_isSubscribedSeasonal)
            {
                return;
            }

            SeasonalThemeManager.StateChanged -= OnSeasonalStateChanged;
            _isSubscribedSeasonal = false;
        }

        private void OnSeasonalStateChanged(object? sender, SeasonalThemeState state)
        {
            void Refresh()
            {
                if (state.ActiveEvent == SeasonalEvent.Christmas)
                {
                    RebuildIfActive(preserveProgress: false);
                }
                else
                {
                    TeardownVisuals();
                }
            }

            if (_target.DispatcherQueue.HasThreadAccess)
            {
                Refresh();
            }
            else
            {
                _target.DispatcherQueue.TryEnqueue(Refresh);
            }
        }

        private void OnActualThemeChanged(FrameworkElement sender, object args)
        {
            if (_isLoaded && IsChristmasActive)
            {
                InvalidateFrostCache();
                RedrawSnowSurface();
            }
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!_isLoaded || !IsChristmasActive || e.NewSize.Width < 64)
            {
                return;
            }

            var widthChanged = Math.Abs(e.NewSize.Width - _lastBuiltWidth) >= SizeRebuildThreshold;
            if (_isShakingOff && !widthChanged)
            {
                return;
            }

            var (currentHeight, drawBottom) = ResolveOverlayHeightAndBottomFlag();
            var bottomFlagChanged = _expander is null && drawBottom != _drawBottomLeftFrost;
            if (_rootVisual is null
                || widthChanged
                || MathF.Abs(currentHeight - _lastOverlayHeight) >= 2.0f
                || bottomFlagChanged)
            {
                RebuildIfActive(preserveProgress: _engine is not null);
            }
        }

        private (float HeightDip, bool DrawBottomLeft) ResolveOverlayHeightAndBottomFlag()
        {
            if (_expander is not null)
            {
                var headerElement = FindDescendantByName(_expander, "ExpanderHeader", maxDepth: 4);
                if (headerElement is not null && headerElement.ActualHeight >= 40.0)
                {
                    return ((float)Math.Clamp(headerElement.ActualHeight, 44.0, 140.0), !_expander.IsExpanded);
                }

                if (!_expander.IsExpanded && _expander.ActualHeight >= 40.0)
                {
                    return ((float)Math.Clamp(_expander.ActualHeight, 44.0, 140.0), true);
                }

                var fallback = _lastOverlayHeight >= 40f ? _lastOverlayHeight : DefaultOverlayHeightDip;
                return (fallback, !_expander.IsExpanded);
            }

            var actualH = _target.ActualHeight;
            if (actualH is >= 40.0 and <= MaxFullFrostCardHeightDip)
            {
                return ((float)actualH, true);
            }

            if (actualH > MaxFullFrostCardHeightDip)
            {
                return (TallCardOverlayHeightDip, false);
            }

            return (DefaultOverlayHeightDip, true);
        }

        private float ResolveCornerRadiusDip()
        {
            if (_target is Border border && border.CornerRadius.TopLeft > 0)
            {
                return (float)border.CornerRadius.TopLeft;
            }

            if (_target is Control control && control.CornerRadius.TopLeft > 0)
            {
                return (float)control.CornerRadius.TopLeft;
            }

            return 10f;
        }

        private static FrameworkElement? FindDescendantByName(DependencyObject root, string name, int maxDepth)
        {
            if (maxDepth <= 0)
            {
                return null;
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement fe && string.Equals(fe.Name, name, StringComparison.Ordinal))
                {
                    return fe;
                }

                var nested = FindDescendantByName(child, name, maxDepth - 1);
                if (nested is not null)
                {
                    return nested;
                }
            }

            return null;
        }

        private void OnExpanderExpanding(Expander sender, ExpanderExpandingEventArgs args)
        {
            if (UiMotionHelper.IsMotionEnabled())
            {
                TriggerShakeOff();
            }
            else
            {
                RedrawSnowSurface();
            }
        }

        private void OnExpanderCollapsed(Expander sender, ExpanderCollapsedEventArgs args)
        {
            if (UiMotionHelper.IsMotionEnabled())
            {
                TriggerShakeOff();
            }
            else
            {
                RedrawSnowSurface();
            }
        }

        private void OnCardPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (UiMotionHelper.IsMotionEnabled() && _engine is not null && _engine.AverageFillRatio >= 0.14f)
            {
                TriggerShakeOff();
            }
        }

        private void RebuildIfActive(bool preserveProgress)
        {
            if (!_isLoaded || !IsChristmasActive)
            {
                TeardownVisuals();
                return;
            }

            var width = _target.ActualWidth;
            if (width < 64)
            {
                return;
            }

            var previousRatio = preserveProgress && _engine is not null
                ? _engine.AverageFillRatio
                : (SeasonalThemeManager.GetInitialSnowCapFillOverride() ?? 0.0f);

            TeardownVisuals();

            try
            {
                var hostVisual = ElementCompositionPreview.GetElementVisual(_target);
                var compositor = hostVisual.Compositor;
                var isLight = _target.ActualTheme == ElementTheme.Light;
                var (graphicsDevice, _) = SharedGpuResources.Acquire(compositor, isLight);

                _lastBuiltWidth = width;
                (_lastOverlayHeight, _drawBottomLeftFrost) = ResolveOverlayHeightAndBottomFlag();
                _lastScale = (float)Math.Clamp(_target.XamlRoot?.RasterizationScale ?? 1.0, 1.0, 3.0);

                var surfaceHeightDip = TopHeadroomDip + _lastOverlayHeight;
                var pixelW = Math.Max(1, (int)Math.Ceiling(width * _lastScale));
                var pixelH = Math.Max(1, (int)Math.Ceiling(surfaceHeightDip * _lastScale));
                _snowSurface = graphicsDevice.CreateDrawingSurface(
                    new Size(pixelW, pixelH),
                    DirectXPixelFormat.B8G8R8A8UIntNormalized,
                    DirectXAlphaMode.Premultiplied);

                var snowBrush = compositor.CreateSurfaceBrush(_snowSurface);
                snowBrush.Stretch = CompositionStretch.Fill;

                _snowVisual = compositor.CreateSpriteVisual();
                _snowVisual.Size = new Vector2((float)width, surfaceHeightDip);
                _snowVisual.Offset = new Vector3(0f, -TopHeadroomDip, 0f);
                _snowVisual.Brush = snowBrush;

                _dustContainer = compositor.CreateContainerVisual();
                _dustContainer.Size = new Vector2((float)width, 100f);

                _rootVisual = compositor.CreateContainerVisual();
                _rootVisual.Size = new Vector2((float)width, surfaceHeightDip);
                _rootVisual.Children.InsertAtTop(_snowVisual);
                _rootVisual.Children.InsertAtTop(_dustContainer);

                _engine = new SnowHeightfieldEngine(width, _seed);
                if (!UiMotionHelper.IsMotionEnabled())
                {
                    _engine.PrepopulateToRatio(Math.Max(0.75f, previousRatio));
                }
                else if (previousRatio > 0.01f)
                {
                    _engine.PrepopulateToRatio(previousRatio);
                }

                AttachRootVisual(compositor);
                RedrawSnowSurface();

                if (UiMotionHelper.IsMotionEnabled() && _engine.TargetFillRatio < 0.94f)
                {
                    StartAccumulationTimer(initialDelayMs: previousRatio <= 0.01f ? 320 + (Math.Abs(_seed) % 240) : 0);
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.ForContext(typeof(SnowCapHelper)).Debug(ex, "初始化卡片积雪与窗花层失败");
                TeardownVisuals();
            }
        }

        private void AttachRootVisual(Compositor compositor)
        {
            if (_rootVisual is null)
            {
                return;
            }

            // Expander 外层 Visual 不带圆角裁剪，可直接挂接；
            // Border 带 CornerRadius 时会裁掉 y < 0 的顶边积雪，因此挂到未裁剪的父容器并随布局同步偏移
            if (_expander is null && VisualTreeHelper.GetParent(_target) is UIElement parent)
            {
                if (!ParentHostVisuals.TryGetValue(parent, out var hostContainer))
                {
                    hostContainer = compositor.CreateContainerVisual();
                    ElementCompositionPreview.SetElementChildVisual(parent, hostContainer);
                    ParentHostVisuals.Add(parent, hostContainer);
                }

                hostContainer.Children.InsertAtTop(_rootVisual);
                _hostParent = parent;
                _lastHostOffsetX = float.NaN;
                _lastHostOffsetY = float.NaN;
                SyncParentHostOffset();

                if (!_isSubscribedLayoutUpdated)
                {
                    _target.LayoutUpdated += OnTargetLayoutUpdated;
                    _isSubscribedLayoutUpdated = true;
                }
            }
            else
            {
                ElementCompositionPreview.SetElementChildVisual(_target, _rootVisual);
            }
        }

        private void OnTargetLayoutUpdated(object? sender, object e)
        {
            SyncParentHostOffset();
        }

        private void SyncParentHostOffset()
        {
            if (_hostParent is null || _rootVisual is null)
            {
                return;
            }

            if (!_isLoaded || _target.Visibility != Visibility.Visible || _target.ActualWidth < 64)
            {
                _rootVisual.IsVisible = false;
                return;
            }

            try
            {
                var pt = _target.TransformToVisual(_hostParent).TransformPoint(new Point(0, 0));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                {
                    return;
                }

                _rootVisual.IsVisible = true;
                var fx = (float)pt.X;
                var fy = (float)pt.Y;
                if (float.IsNaN(_lastHostOffsetX)
                    || MathF.Abs(fx - _lastHostOffsetX) >= 0.5f
                    || MathF.Abs(fy - _lastHostOffsetY) >= 0.5f)
                {
                    _lastHostOffsetX = fx;
                    _lastHostOffsetY = fy;
                    _rootVisual.Offset = new Vector3(fx, fy, 0f);
                }
            }
            catch
            {
                // 页面卸载过渡期目标可能已脱离父容器，忽略瞬时变换异常
            }
        }

        private void StartAccumulationTimer(int initialDelayMs = 0)
        {
            StopAccumulationTimer();
            _msUntilNextLanding = Math.Max(0, initialDelayMs);

            var timer = _target.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(FrameIntervalMs);
            timer.IsRepeating = true;
            timer.Tick += (_, _) =>
            {
                if (!_isLoaded || !IsChristmasActive || _isShakingOff || _engine is null)
                {
                    StopAccumulationTimer();
                    return;
                }

                var stillLanding = _engine.TargetFillRatio < 0.94f;
                if (stillLanding)
                {
                    _msUntilNextLanding -= FrameIntervalMs;
                    if (_msUntilNextLanding <= 0)
                    {
                        _engine.StepAccumulation(flakeLandings: 1);
                        _msUntilNextLanding = _landingIntervalMs;
                    }
                }

                var moved = _engine.AdvanceDisplay(lerpFactor: 0.12f);
                if (moved)
                {
                    RedrawSnowSurface();
                }

                if (!stillLanding && !moved)
                {
                    StopAccumulationTimer();
                }
            };
            _accumulateTimer = timer;
            timer.Start();
        }

        private void RedrawSnowSurface()
        {
            if (_snowSurface is null || _engine is null)
            {
                return;
            }

            try
            {
                var width = _engine.Width;
                var cornerRadius = ResolveCornerRadiusDip();
                var isLight = _target.ActualTheme == ElementTheme.Light;

                using var ds = CanvasComposition.CreateDrawingSession(_snowSurface);
                ds.Clear(Colors.Transparent);

                if (_engine.MaxCurrentHeight < 0.08f)
                {
                    return;
                }

                ds.Transform = Matrix3x2.CreateScale(_lastScale);
                var fill = _engine.AverageFillRatio;

                DrawCornerFrostRime(ds, width, cornerRadius, fill, isLight);
                DrawSmoothSnowDrift(ds, _engine, cornerRadius, isLight);
            }
            catch (Exception ex)
            {
                Serilog.Log.ForContext(typeof(SnowCapHelper)).Debug(ex, "绘制卡片积雪与边角霜花失败");
            }
        }

        private void DrawSmoothSnowDrift(
            CanvasDrawingSession ds,
            SnowHeightfieldEngine engine,
            float cornerRadius,
            bool isLight)
        {
            var baseY = BaselineY + 0.4f;

            if (isLight)
            {
                using var shadowList = new CanvasCommandList(ds);
                using (var sds = shadowList.CreateDrawingSession())
                {
                    using var shadowGeo = BuildPowderySnowGeometry(sds, engine, baseY + 0.75f, cornerRadius, heightScale: 0.96f, bottomSpread: 1.35f);
                    sds.FillGeometry(shadowGeo, Color.FromArgb(0x46, 0x5A, 0x7E, 0xA4));
                }

                using var shadowBlur = new GaussianBlurEffect
                {
                    Source = shadowList,
                    BlurAmount = 1.05f,
                    BorderMode = EffectBorderMode.Soft,
                };
                ds.DrawImage(shadowBlur);
            }

            // 外层蓬松羽化粉雪（视觉总厚约 5.4px：无顶部硬白线、无底边直切、轻柔垂雪渐变融入卡片顶框）
            using (var outerList = new CanvasCommandList(ds))
            {
                using (var ods = outerList.CreateDrawingSession())
                using (var outerGeo = BuildPowderySnowGeometry(ods, engine, baseY, cornerRadius, heightScale: 1.0f, bottomSpread: 1.35f))
                using (var outerBrush = CreatePowderySnowBrush(ods, baseY, isLight, isCore: false))
                {
                    ods.FillGeometry(outerGeo, outerBrush);
                }

                using var softBlur = new GaussianBlurEffect
                {
                    Source = outerList,
                    BlurAmount = 1.10f,
                    BorderMode = EffectBorderMode.Soft,
                };
                ds.DrawImage(softBlur);
            }

            // 内层纯白柔润粉雪核（与外层自然融合为一体，无分层条带感）
            using (var coreList = new CanvasCommandList(ds))
            {
                using (var cds = coreList.CreateDrawingSession())
                using (var coreGeo = BuildPowderySnowGeometry(cds, engine, baseY, cornerRadius, heightScale: 0.80f, bottomSpread: 0.75f))
                using (var coreBrush = CreatePowderySnowBrush(cds, baseY, isLight, isCore: true))
                {
                    cds.FillGeometry(coreGeo, coreBrush);
                }

                using var coreBlur = new GaussianBlurEffect
                {
                    Source = coreList,
                    BlurAmount = 0.45f,
                    BorderMode = EffectBorderMode.Soft,
                };
                ds.DrawImage(coreBlur);
            }

            DrawSubtleInnerSnowSparkles(ds, engine, baseY, cornerRadius, isLight);
        }

        private static CanvasLinearGradientBrush CreatePowderySnowBrush(
            ICanvasResourceCreator creator,
            float baseY,
            bool isLight,
            bool isCore)
        {
            CanvasGradientStop[] stops;
            if (isLight)
            {
                stops = isCore
                    ? new[]
                    {
                        new CanvasGradientStop(0.00f, Color.FromArgb(0xF6, 0xFF, 0xFF, 0xFF)),
                        new CanvasGradientStop(0.58f, Color.FromArgb(0xDF, 0xF2, 0xF7, 0xFD)),
                        new CanvasGradientStop(0.86f, Color.FromArgb(0x78, 0xCC, 0xDF, 0xF2)),
                        new CanvasGradientStop(1.00f, Color.FromArgb(0x00, 0xBC, 0xD4, 0xEC)),
                    }
                    : new[]
                    {
                        new CanvasGradientStop(0.00f, Color.FromArgb(0xC8, 0xFA, 0xFD, 0xFF)),
                        new CanvasGradientStop(0.62f, Color.FromArgb(0x8C, 0xD8, 0xE8, 0xF8)),
                        new CanvasGradientStop(1.00f, Color.FromArgb(0x00, 0xB8, 0xD0, 0xE8)),
                    };
            }
            else
            {
                stops = isCore
                    ? new[]
                    {
                        new CanvasGradientStop(0.00f, Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF)),
                        new CanvasGradientStop(0.56f, Color.FromArgb(0xBE, 0xEE, 0xF5, 0xFD)),
                        new CanvasGradientStop(0.86f, Color.FromArgb(0x4C, 0xD6, 0xE6, 0xF8)),
                        new CanvasGradientStop(1.00f, Color.FromArgb(0x00, 0xC8, 0xDE, 0xF5)),
                    }
                    : new[]
                    {
                        new CanvasGradientStop(0.00f, Color.FromArgb(0xB4, 0xF8, 0xFB, 0xFF)),
                        new CanvasGradientStop(0.58f, Color.FromArgb(0x74, 0xDE, 0xEC, 0xFA)),
                        new CanvasGradientStop(1.00f, Color.FromArgb(0x00, 0xC8, 0xE0, 0xF6)),
                    };
            }

            return new CanvasLinearGradientBrush(creator, stops)
            {
                StartPoint = new Vector2(0f, baseY - SnowHeightfieldEngine.MaxSnowHeight),
                EndPoint = new Vector2(0f, baseY + 1.6f),
            };
        }

        private static CanvasGeometry BuildPowderySnowGeometry(
            ICanvasResourceCreator creator,
            SnowHeightfieldEngine engine,
            float baseY,
            float cornerRadius,
            float heightScale,
            float bottomSpread)
        {
            var heights = engine.Heights;
            var n = heights.Length;
            var width = engine.Width;

            using var builder = new CanvasPathBuilder(creator);
            var i = 0;
            while (i < n)
            {
                while (i < n && heights[i] < 0.06f)
                {
                    i++;
                }

                if (i >= n)
                {
                    break;
                }

                var start = Math.Max(0, i - 1);
                while (i < n && heights[i] >= 0.06f)
                {
                    i++;
                }

                var end = Math.Min(n - 1, i);
                var count = end - start + 1;
                var topPts = new Vector2[count];
                var botPts = new Vector2[count];

                for (var j = 0; j < count; j++)
                {
                    var idx = start + j;
                    var x = engine.GetBucketX(idx);
                    var yBorder = baseY + SnowHeightfieldEngine.GetBorderBaselineOffset(x, width, cornerRadius);
                    var h = heights[idx] * heightScale;
                    topPts[j] = new Vector2(x, yBorder - h);

                    var drape = h > 0.05f
                        ? MathF.Min(bottomSpread, 0.35f + h * 0.34f)
                        : 0f;
                    botPts[j] = new Vector2(x, yBorder + drape);
                }

                builder.BeginFigure(topPts[0]);
                AddSmoothCurve(builder, topPts, forward: true);
                builder.AddLine(botPts[count - 1]);
                AddSmoothCurve(builder, botPts, forward: false);
                builder.EndFigure(CanvasFigureLoop.Closed);
            }

            return CanvasGeometry.CreatePath(builder);
        }

        private static void AddSmoothCurve(CanvasPathBuilder builder, Vector2[] points, bool forward)
        {
            var count = points.Length;
            if (count < 2)
            {
                return;
            }

            if (forward)
            {
                for (var i = 1; i < count - 1; i++)
                {
                    var mid = (points[i] + points[i + 1]) * 0.5f;
                    builder.AddQuadraticBezier(points[i], mid);
                }

                builder.AddLine(points[count - 1]);
            }
            else
            {
                for (var i = count - 2; i > 0; i--)
                {
                    var mid = (points[i] + points[i - 1]) * 0.5f;
                    builder.AddQuadraticBezier(points[i], mid);
                }

                builder.AddLine(points[0]);
            }
        }

        private void DrawSubtleInnerSnowSparkles(
            CanvasDrawingSession ds,
            SnowHeightfieldEngine engine,
            float baseY,
            float cornerRadius,
            bool isLight)
        {
            var heights = engine.Heights;
            var width = engine.Width;
            var rng = new Random(_seed ^ 0x5A3C);

            for (var i = 1; i < heights.Length - 1; i += 3)
            {
                var h = heights[i];
                if (h < 1.0f)
                {
                    continue;
                }

                var x = engine.GetBucketX(i) + (float)(rng.NextDouble() - 0.5) * 3.0f;
                var yBorder = baseY + SnowHeightfieldEngine.GetBorderBaselineOffset(x, width, cornerRadius);
                var y = yBorder - (float)rng.NextDouble() * h * 0.78f + (float)rng.NextDouble() * 0.5f;
                var radius = 0.50f + (float)rng.NextDouble() * 0.50f;
                var alpha = (byte)(Math.Clamp(h / SnowHeightfieldEngine.MaxSnowHeight, 0.25f, 1f)
                    * (isLight ? (50 + rng.Next(45)) : (48 + rng.Next(55))));
                var col = isLight
                    ? Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)
                    : Color.FromArgb(alpha, 0xF8, 0xFC, 0xFF);
                ds.FillCircle(x, y, radius, col);
            }
        }

        private void DrawCornerFrostRime(
            CanvasDrawingSession ds,
            float width,
            float cornerRadius,
            float fillRatio,
            bool isLight)
        {
            var strength = Math.Clamp(fillRatio * 1.15f, 0f, 1f);
            if (strength < 0.04f)
            {
                return;
            }

            var showBottomLeft = _expander is not null ? !_expander.IsExpanded : _drawBottomLeftFrost;
            var surfaceHeightDip = TopHeadroomDip + _lastOverlayHeight;
            EnsureFrostCache(width, surfaceHeightDip, cornerRadius, isLight, showBottomLeft);
            if (_frostCache is null)
            {
                return;
            }

            var rect = new Rect(0, 0, width, surfaceHeightDip);
            ds.DrawImage(_frostCache, rect, rect, strength);
        }

        private void EnsureFrostCache(
            float width,
            float surfaceHeightDip,
            float cornerRadius,
            bool isLight,
            bool showBottomLeft)
        {
            if (_frostCache is not null
                && _frostCacheIsLight == isLight
                && _frostCacheShowBottomLeft == showBottomLeft)
            {
                return;
            }

            InvalidateFrostCache();

            var canvasDevice = CanvasDevice.GetSharedDevice();
            var dpi = 96f * _lastScale;
            var target = new CanvasRenderTarget(canvasDevice, width, surfaceHeightDip, dpi);

            using (var fds = target.CreateDrawingSession())
            {
                fds.Clear(Colors.Transparent);

                var overlayHeight = _lastOverlayHeight;
                var cornerR = MathF.Max(4f, cornerRadius - 1f);
                var cardRect = new Rect(1f, BaselineY + 1f, MathF.Max(20f, width - 2f), MathF.Max(20f, overlayHeight - 2f));
                using var clipGeo = CanvasGeometry.CreateRoundedRectangle(fds, cardRect, cornerR, cornerR);
                using var layer = fds.CreateLayer(1f, clipGeo);

                using var maskList = new CanvasCommandList(fds);
                using (var mds = maskList.CreateDrawingSession())
                {
                    DrawCornerMaskEllipse(
                        mds,
                        origin: new Vector2(width - 1f, BaselineY + 1f),
                        radiusX: 88f,
                        radiusY: MathF.Min(56f, overlayHeight * 0.78f),
                        peakAlpha: isLight ? 0.50f : 0.62f);

                    if (showBottomLeft)
                    {
                        DrawCornerMaskEllipse(
                            mds,
                            origin: new Vector2(1f, BaselineY + overlayHeight - 1f),
                            radiusX: 54f,
                            radiusY: MathF.Min(38f, overlayHeight * 0.54f),
                            peakAlpha: isLight ? 0.34f : 0.42f);
                    }
                }

                var r = isLight ? 0.46f : 0.88f;
                var g = isLight ? 0.64f : 0.94f;
                var b = isLight ? 0.82f : 1.00f;
                var surfaceSize = new Vector2(width, BaselineY + overlayHeight);

                DrawMaskedFrostNoise(
                    fds,
                    maskList,
                    surfaceSize,
                    TurbulenceEffectNoise.FractalSum,
                    frequency: new Vector2(0.048f, 0.048f),
                    octaves: 4,
                    seed: Math.Abs(_seed) % 997 + 1,
                    r: r,
                    g: g,
                    b: b,
                    gain: 1.85f,
                    bias: -0.32f);

                DrawMaskedFrostNoise(
                    fds,
                    maskList,
                    surfaceSize,
                    TurbulenceEffectNoise.Turbulence,
                    frequency: new Vector2(0.095f, 0.095f),
                    octaves: 3,
                    seed: Math.Abs(_seed * 7 + 13) % 997 + 1,
                    r: isLight ? 0.42f : 0.94f,
                    g: isLight ? 0.60f : 0.97f,
                    b: isLight ? 0.78f : 1.00f,
                    gain: 1.55f,
                    bias: -0.28f);
            }

            _frostCache = target;
            _frostCacheIsLight = isLight;
            _frostCacheShowBottomLeft = showBottomLeft;
        }

        private void InvalidateFrostCache()
        {
            _frostCache?.Dispose();
            _frostCache = null;
        }

        private static void DrawCornerMaskEllipse(
            CanvasDrawingSession ds,
            Vector2 origin,
            float radiusX,
            float radiusY,
            float peakAlpha)
        {
            var a0 = (byte)Math.Clamp(peakAlpha * 255f, 0f, 255f);
            var a1 = (byte)Math.Clamp(peakAlpha * 0.46f * 255f, 0f, 255f);
            var stops = new[]
            {
                new CanvasGradientStop(0.00f, Color.FromArgb(a0, 0xFF, 0xFF, 0xFF)),
                new CanvasGradientStop(0.46f, Color.FromArgb(a1, 0xFF, 0xFF, 0xFF)),
                new CanvasGradientStop(1.00f, Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF)),
            };

            using var brush = new CanvasRadialGradientBrush(ds, stops)
            {
                Center = origin,
                RadiusX = radiusX,
                RadiusY = radiusY,
            };
            ds.FillEllipse(origin, radiusX, radiusY, brush);
        }

        private static void DrawMaskedFrostNoise(
            CanvasDrawingSession ds,
            ICanvasImage alphaMask,
            Vector2 size,
            TurbulenceEffectNoise noiseType,
            Vector2 frequency,
            int octaves,
            int seed,
            float r,
            float g,
            float b,
            float gain,
            float bias)
        {
            using var turbulence = new TurbulenceEffect
            {
                Noise = noiseType,
                Frequency = frequency,
                Octaves = octaves,
                Seed = seed,
                Size = size,
            };

            using var colorized = new ColorMatrixEffect
            {
                Source = turbulence,
                AlphaMode = CanvasAlphaMode.Premultiplied,
                ClampOutput = true,
                ColorMatrix = new Matrix5x4
                {
                    M41 = r * gain,
                    M42 = g * gain,
                    M43 = b * gain,
                    M44 = gain,
                    M51 = r * bias,
                    M52 = g * bias,
                    M53 = b * bias,
                    M54 = bias,
                },
            };

            using var masked = new AlphaMaskEffect
            {
                Source = colorized,
                AlphaMask = alphaMask,
            };

            ds.DrawImage(masked);
        }

        private void TriggerShakeOff()
        {
            if (!_isLoaded
                || !IsChristmasActive
                || _isShakingOff
                || _engine is null
                || _snowVisual is null
                || _dustContainer is null
                || !UiMotionHelper.IsMotionEnabled())
            {
                return;
            }

            if (_engine.MaxCurrentHeight < 0.30f)
            {
                return;
            }

            _isShakingOff = true;
            StopAccumulationTimer();
            StopDustCleanupTimer();

            var snapshot = _engine.SnapshotAndClear();
            var compositor = _snowVisual.Compositor;
            var isLight = _target.ActualTheme == ElementTheme.Light;
            var (_, grainBrush) = SharedGpuResources.Acquire(compositor, isLight);

            var shiverAnim = compositor.CreateScalarKeyFrameAnimation();
            shiverAnim.InsertKeyFrame(0f, 0f);
            shiverAnim.InsertKeyFrame(0.30f, 1.5f);
            shiverAnim.InsertKeyFrame(0.65f, -1.2f);
            shiverAnim.InsertKeyFrame(1f, 0f);
            shiverAnim.Duration = TimeSpan.FromMilliseconds(150);

            var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
            fadeAnim.InsertKeyFrame(0f, 1f);
            fadeAnim.InsertKeyFrame(1f, 0f);
            fadeAnim.Duration = TimeSpan.FromMilliseconds(180);

            _snowVisual.StartAnimation("Offset.X", shiverAnim);
            _snowVisual.StartAnimation("Opacity", fadeAnim);

            SpawnCrispSnowDustCloud(compositor, _dustContainer, grainBrush, _engine, snapshot);

            var timer = _target.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(1550);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _dustCleanupTimer = null;
                _dustContainer?.Children.RemoveAll();

                if (_snowVisual is not null)
                {
                    _snowVisual.StopAnimation("Opacity");
                    _snowVisual.StopAnimation("Offset.X");
                    _snowVisual.Offset = new Vector3(0f, -TopHeadroomDip, 0f);
                    _snowVisual.Opacity = 1f;
                }

                RedrawSnowSurface();
                _isShakingOff = false;

                if (_isLoaded && IsChristmasActive)
                {
                    StartAccumulationTimer(initialDelayMs: 260);
                }
            };
            _dustCleanupTimer = timer;
            timer.Start();
        }

        private static void SpawnCrispSnowDustCloud(
            Compositor compositor,
            ContainerVisual dustContainer,
            CompositionSurfaceBrush grainBrush,
            SnowHeightfieldEngine engine,
            float[] heightSnapshot)
        {
            dustContainer.Children.RemoveAll();

            var totalHeight = 0f;
            for (var i = 0; i < heightSnapshot.Length; i++)
            {
                totalHeight += heightSnapshot[i];
            }

            if (totalHeight <= 0.1f)
            {
                return;
            }

            var fillEstimate = Math.Clamp(totalHeight / (heightSnapshot.Length * SnowHeightfieldEngine.MaxSnowHeight), 0.1f, 1f);
            var particleCount = Math.Clamp(36 + (int)Math.Round(fillEstimate * 44), 36, 80);
            var rng = new Random(unchecked(Environment.TickCount ^ heightSnapshot.Length));

            var puffEase = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 0.88f), new Vector2(0.36f, 1.0f));
            var floatDriftEase = compositor.CreateCubicBezierEasingFunction(new Vector2(0.24f, 0.60f), new Vector2(0.38f, 1.0f));
            var linear = compositor.CreateLinearEasingFunction();

            for (var p = 0; p < particleCount; p++)
            {
                var pick = (float)rng.NextDouble() * totalHeight;
                var bucket = 0;
                var acc = 0f;
                for (var i = 0; i < heightSnapshot.Length; i++)
                {
                    acc += heightSnapshot[i];
                    if (acc >= pick)
                    {
                        bucket = i;
                        break;
                    }
                }

                var localH = heightSnapshot[bucket];
                var startX = engine.GetBucketX(bucket) + (float)((rng.NextDouble() - 0.5) * 6.0);
                var startY = -(float)(rng.NextDouble() * MathF.Max(1.2f, localH));

                var isFineDust = rng.NextDouble() < 0.78;
                var size = isFineDust
                    ? (float)(1.4 + rng.NextDouble() * 1.5)
                    : (float)(2.9 + rng.NextDouble() * 1.4);

                var sprite = compositor.CreateSpriteVisual();
                sprite.Size = new Vector2(size, size);
                sprite.Offset = new Vector3(startX - size * 0.5f, startY, 0f);
                sprite.CenterPoint = new Vector3(size * 0.5f, size * 0.5f, 0f);
                sprite.Brush = grainBrush;
                dustContainer.Children.InsertAtTop(sprite);

                var durationMs = isFineDust ? 720 + rng.Next(620) : 560 + rng.Next(440);
                var delayMs = rng.Next(140);
                var puffUp = startY - (float)(1.4 + rng.NextDouble() * 4.2);
                var driftDown = startY + (float)(isFineDust ? (18.0 + rng.NextDouble() * 42.0) : (28.0 + rng.NextDouble() * 44.0));
                var windX = (float)((rng.NextDouble() - 0.5) * (isFineDust ? 44.0 : 28.0));
                var midX = startX - size * 0.5f + windX * 0.45f;
                var endX = startX - size * 0.5f + windX;

                var yAnim = compositor.CreateScalarKeyFrameAnimation();
                yAnim.InsertKeyFrame(0f, startY);
                yAnim.InsertKeyFrame(0.14f, puffUp, puffEase);
                yAnim.InsertKeyFrame(1f, driftDown, floatDriftEase);
                yAnim.Duration = TimeSpan.FromMilliseconds(durationMs);
                yAnim.DelayTime = TimeSpan.FromMilliseconds(delayMs);

                var xAnim = compositor.CreateScalarKeyFrameAnimation();
                xAnim.InsertKeyFrame(0f, startX - size * 0.5f);
                xAnim.InsertKeyFrame(0.45f, midX, puffEase);
                xAnim.InsertKeyFrame(1f, endX, floatDriftEase);
                xAnim.Duration = TimeSpan.FromMilliseconds(durationMs);
                xAnim.DelayTime = TimeSpan.FromMilliseconds(delayMs);

                var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
                scaleAnim.InsertKeyFrame(0f, Vector3.One);
                scaleAnim.InsertKeyFrame(1f, new Vector3(0.40f, 0.40f, 1f), linear);
                scaleAnim.Duration = TimeSpan.FromMilliseconds(durationMs);
                scaleAnim.DelayTime = TimeSpan.FromMilliseconds(delayMs);

                var peakOpacity = isFineDust ? (float)(0.62 + rng.NextDouble() * 0.34) : (float)(0.78 + rng.NextDouble() * 0.22);
                var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
                opacityAnim.InsertKeyFrame(0f, peakOpacity);
                opacityAnim.InsertKeyFrame(0.58f, peakOpacity * 0.72f, linear);
                opacityAnim.InsertKeyFrame(1f, 0f, linear);
                opacityAnim.Duration = TimeSpan.FromMilliseconds(durationMs);
                opacityAnim.DelayTime = TimeSpan.FromMilliseconds(delayMs);

                sprite.StartAnimation("Offset.Y", yAnim);
                sprite.StartAnimation("Offset.X", xAnim);
                sprite.StartAnimation("Scale", scaleAnim);
                sprite.StartAnimation("Opacity", opacityAnim);
            }
        }

        private void StopAccumulationTimer()
        {
            if (_accumulateTimer is not null)
            {
                _accumulateTimer.Stop();
                _accumulateTimer = null;
            }
        }

        private void StopDustCleanupTimer()
        {
            if (_dustCleanupTimer is not null)
            {
                _dustCleanupTimer.Stop();
                _dustCleanupTimer = null;
            }
        }

        private void TeardownVisuals()
        {
            StopAccumulationTimer();
            StopDustCleanupTimer();
            _isShakingOff = false;
            _engine = null;

            if (_isSubscribedLayoutUpdated)
            {
                _target.LayoutUpdated -= OnTargetLayoutUpdated;
                _isSubscribedLayoutUpdated = false;
            }

            if (_rootVisual is not null)
            {
                _dustContainer?.Children.RemoveAll();
                _snowVisual?.StopAnimation("Opacity");
                _snowVisual?.StopAnimation("Offset.X");

                if (_hostParent is not null)
                {
                    if (ParentHostVisuals.TryGetValue(_hostParent, out var hostContainer))
                    {
                        hostContainer.Children.Remove(_rootVisual);
                        if (hostContainer.Children.Count == 0)
                        {
                            ElementCompositionPreview.SetElementChildVisual(_hostParent, null);
                            ParentHostVisuals.Remove(_hostParent);
                        }
                    }

                    _hostParent = null;
                }
                else
                {
                    ElementCompositionPreview.SetElementChildVisual(_target, null);
                }

                _rootVisual = null;
                _snowVisual = null;
                _dustContainer = null;
            }

            _lastHostOffsetX = float.NaN;
            _lastHostOffsetY = float.NaN;
            InvalidateFrostCache();
            _snowSurface?.Dispose();
            _snowSurface = null;
        }
    }
}
