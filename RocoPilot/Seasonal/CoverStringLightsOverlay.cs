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

/// <summary>
/// 单颗顶部挂灯的纯布局数据（纯值对象，便于单元测试且不依赖 UI 线程）。
/// </summary>
public readonly record struct StringLightBulbSpec(
    double X,
    double Y,
    double TiltDegrees,
    int ColorIndex,
    int TwinkleGroup,
    double PeriodSeconds,
    double DelaySeconds);

/// <summary>
/// 启动页封面顶部弧形灯串的纯几何计算引擎（零 UI 依赖）。
/// </summary>
public static class StringLightsLayoutEngine
{
    public static (IReadOnlyList<(double X0, double X1, double SagY)> Swags, IReadOnlyList<StringLightBulbSpec> Bulbs) GenerateLayout(double width)
    {
        var w = Math.Max(200.0, width);
        // 4 段柔和垂弧：左右两端略浅以避开左上「待机中」胶囊与右上礼包按钮，中间两段更舒展
        var swags = new (double X0, double X1, double SagY)[]
        {
            (0.0, w * 0.24, 9.5),
            (w * 0.24, w * 0.50, 14.5),
            (w * 0.50, w * 0.76, 14.5),
            (w * 0.76, w, 9.5),
        };

        var bulbsPerSwag = w >= 620.0 ? 5 : 4;
        var bulbs = new List<StringLightBulbSpec>(swags.Length * bulbsPerSwag);
        var colorIdx = 0;

        for (var s = 0; s < swags.Length; s++)
        {
            var (x0, x1, sagY) = swags[s];
            var span = x1 - x0;

            for (var i = 0; i < bulbsPerSwag; i++)
            {
                var u = (i + 0.65) / (bulbsPerSwag + 0.30);
                var x = x0 + span * u;
                var y = 4.0 * sagY * u * (1.0 - u);
                var dyDx = (4.0 * sagY * (1.0 - 2.0 * u)) / Math.Max(1.0, span);
                var tilt = Math.Clamp(Math.Atan(dyDx) * (180.0 / Math.PI) * 0.45, -12.0, 12.0);

                var group = colorIdx % 3;
                var period = group switch
                {
                    0 => 2.4,
                    1 => 3.1,
                    _ => 2.75,
                };
                var delay = (group * 0.78) + ((colorIdx % 5) * 0.22);

                bulbs.Add(new StringLightBulbSpec(
                    X: x,
                    Y: y,
                    TiltDegrees: tilt,
                    ColorIndex: colorIdx % 5,
                    TwinkleGroup: group,
                    PeriodSeconds: period,
                    DelaySeconds: delay));
                colorIdx++;
            }
        }

        return (swags, bulbs);
    }
}

/// <summary>
/// 启动页封面顶边悬挂的圣诞闪烁小彩灯：
/// 非节日期间保持折叠空壳（零子元素、零尺寸监听、零渲染开销）；节日期间使用 GPU 合成动画交替闪烁。
/// </summary>
public sealed class CoverStringLightsOverlay : Grid
{
    private const double StripHeight = 44.0;
    private const double SizeRebuildThreshold = 12.0;

    private static readonly Color WireColor = Color.FromArgb(0xC8, 0x16, 0x22, 0x1D);
    private static readonly Color SocketColor = Color.FromArgb(0xFF, 0x2A, 0x33, 0x2E);
    private static readonly Color[] BulbColors =
    [
        Color.FromArgb(0xFF, 0xFF, 0xE0, 0x7A), // 暖烛金
        Color.FromArgb(0xFF, 0xFF, 0x5A, 0x67), // 圣诞浆果红
        Color.FromArgb(0xFF, 0x58, 0xE0, 0x9C), // 松针翡翠绿
        Color.FromArgb(0xFF, 0xFF, 0xAC, 0x52), // 姜饼暖琥珀
        Color.FromArgb(0xFF, 0x82, 0xD4, 0xFF), // 冰霜浅天蓝
    ];

    private readonly List<UIElement> _animatedElements = [];
    private Canvas? _canvas;
    private SeasonalThemeState _seasonalState = SeasonalThemeManager.CurrentState;
    private double _lastBuiltWidth;
    private bool _isLoaded;
    private bool _isSubscribedSeasonal;
    private bool _isSubscribedSizeChanged;

    public CoverStringLightsOverlay()
    {
        Height = StripHeight;
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Stretch;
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
                Height = StripHeight,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
            };
            Children.Add(_canvas);
        }

        if (!_isSubscribedSizeChanged)
        {
            SizeChanged += OnSizeChanged;
            _isSubscribedSizeChanged = true;
        }

        Visibility = Visibility.Visible;
        Rebuild(force: true);
    }

    private void Deactivate()
    {
        if (_isSubscribedSizeChanged)
        {
            SizeChanged -= OnSizeChanged;
            _isSubscribedSizeChanged = false;
        }

        ClearLights();
        if (_canvas is not null)
        {
            Children.Remove(_canvas);
            _canvas = null;
        }

        Clip = null;
        _lastBuiltWidth = 0;
        Visibility = Visibility.Collapsed;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isLoaded || !IsChristmasActive)
        {
            return;
        }

        var width = e.NewSize.Width;
        if (width < 120)
        {
            return;
        }

        Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, StripHeight) };

        if (Math.Abs(width - _lastBuiltWidth) >= SizeRebuildThreshold)
        {
            Rebuild(force: true);
        }
    }

    private void Rebuild(bool force)
    {
        if (!_isLoaded || !IsChristmasActive || _canvas is null)
        {
            return;
        }

        var width = ActualWidth;
        if (width < 120)
        {
            return;
        }

        if (!force && _animatedElements.Count > 0 && Math.Abs(width - _lastBuiltWidth) < SizeRebuildThreshold)
        {
            return;
        }

        ClearLights();
        _lastBuiltWidth = width;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, StripHeight) };

        var (swags, bulbs) = StringLightsLayoutEngine.GenerateLayout(width);
        var isMotionEnabled = UiMotionHelper.IsMotionEnabled();

        var wireGeometry = new PathGeometry();
        foreach (var (x0, x1, sagY) in swags)
        {
            var figure = new PathFigure
            {
                StartPoint = new Point(x0, 0.5),
                IsClosed = false,
                IsFilled = false,
            };
            figure.Segments.Add(new QuadraticBezierSegment
            {
                Point1 = new Point((x0 + x1) * 0.5, 0.5 + sagY * 2.0),
                Point2 = new Point(x1, 0.5),
            });
            wireGeometry.Figures.Add(figure);
        }

        _canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = wireGeometry,
            Stroke = new SolidColorBrush(WireColor),
            StrokeThickness = 1.4,
            IsHitTestVisible = false,
        });

        var socketBrush = new SolidColorBrush(SocketColor);
        foreach (var spec in bulbs)
        {
            var color = BulbColors[spec.ColorIndex % BulbColors.Length];
            AddBulb(spec, color, socketBrush, isMotionEnabled);
        }
    }

    private void AddBulb(StringLightBulbSpec spec, Color color, SolidColorBrush socketBrush, bool isMotionEnabled)
    {
        if (_canvas is null)
        {
            return;
        }

        const double haloSize = 24.0;
        var bulbCenterY = spec.Y + 6.5;

        var halo = new Ellipse
        {
            Width = haloSize,
            Height = haloSize,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Offset = 0, Color = Color.FromArgb(0xB8, color.R, color.G, color.B) },
                    new GradientStop { Offset = 0.42, Color = Color.FromArgb(0x4E, color.R, color.G, color.B) },
                    new GradientStop { Offset = 1, Color = Color.FromArgb(0x00, color.R, color.G, color.B) },
                },
            },
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(halo, spec.X - haloSize / 2.0);
        Canvas.SetTop(halo, bulbCenterY - haloSize / 2.0);
        _canvas.Children.Add(halo);

        var fixture = new Grid
        {
            Width = 7.0,
            Height = 11.5,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.1),
            RenderTransform = new RotateTransform { Angle = spec.TiltDegrees },
        };

        fixture.Children.Add(new Border
        {
            Width = 3.6,
            Height = 3.0,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(1.0),
            Background = socketBrush,
        });

        var glassBulb = new Grid
        {
            Width = 5.6,
            Height = 8.4,
            Margin = new Thickness(0, 2.5, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        glassBulb.Children.Add(new Ellipse
        {
            Width = 5.6,
            Height = 8.4,
            Fill = new SolidColorBrush(color),
        });
        glassBulb.Children.Add(new Ellipse
        {
            Width = 2.4,
            Height = 4.0,
            Margin = new Thickness(0, 1.4, 0.6, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Fill = new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)),
        });

        fixture.Children.Add(glassBulb);
        Canvas.SetLeft(fixture, spec.X - 3.5);
        Canvas.SetTop(fixture, spec.Y);
        _canvas.Children.Add(fixture);

        if (!isMotionEnabled)
        {
            halo.Opacity = 0.68;
            glassBulb.Opacity = 0.92;
            return;
        }

        StartTwinkle(halo, spec.PeriodSeconds, spec.DelaySeconds, minOpacity: 0.16f, maxOpacity: 0.96f);
        StartTwinkle(glassBulb, spec.PeriodSeconds, spec.DelaySeconds, minOpacity: 0.48f, maxOpacity: 1.0f);
        _animatedElements.Add(halo);
        _animatedElements.Add(glassBulb);
    }

    private static void StartTwinkle(
        UIElement element,
        double periodSec,
        double delaySec,
        float minOpacity,
        float maxOpacity)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0f), new Vector2(0.58f, 1f));

        var anim = compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(0f, minOpacity);
        anim.InsertKeyFrame(0.45f, maxOpacity, ease);
        anim.InsertKeyFrame(1f, minOpacity, ease);
        anim.Duration = TimeSpan.FromSeconds(periodSec);
        anim.DelayTime = TimeSpan.FromSeconds(delaySec % periodSec);
        anim.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation("Opacity", anim);
    }

    private void ClearLights()
    {
        foreach (var el in _animatedElements)
        {
            var visual = ElementCompositionPreview.GetElementVisual(el);
            visual.StopAnimation("Opacity");
        }

        _animatedElements.Clear();
        _canvas?.Children.Clear();
    }
}
