using System.Numerics;
using System.Runtime.CompilerServices;

using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;

using Windows.UI.ViewManagement;

namespace RocoPilot.Helpers;

/// <summary>
/// 基于 WinUI 3 Composition 的克制微动效工具（页面轻缓入场、状态灯柔和呼吸、微触感按压反馈），
/// 自动遵循 Windows「动画效果」无障碍设置。
/// </summary>
public static class UiMotionHelper
{
    private static readonly ConditionalWeakTable<UIElement, PressScaleAttachment> PressAttachments = new();
    private static UISettings? _uiSettings;

    public static readonly DependencyProperty EnablePressScaleProperty =
        DependencyProperty.RegisterAttached(
            "EnablePressScale",
            typeof(bool),
            typeof(UiMotionHelper),
            new PropertyMetadata(false, OnEnablePressScaleChanged));

    public static bool GetEnablePressScale(DependencyObject obj) =>
        (bool)obj.GetValue(EnablePressScaleProperty);

    public static void SetEnablePressScale(DependencyObject obj, bool value) =>
        obj.SetValue(EnablePressScaleProperty, value);

    public static bool IsMotionEnabled()
    {
        try
        {
            _uiSettings ??= new UISettings();
            return _uiSettings.AnimationsEnabled;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 页面切入时的克制淡入与 8px 上浮过渡（约 220ms，Fluent 减速曲线）。
    /// </summary>
    public static void AnimatePageEntrance(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!IsMotionEnabled())
        {
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation.Y");
            visual.Opacity = 1f;
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var compositor = visual.Compositor;
        var decelerate = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.InsertKeyFrame(0f, 0f);
        opacityAnimation.InsertKeyFrame(1f, 1f, decelerate);
        opacityAnimation.Duration = TimeSpan.FromMilliseconds(210);

        var offsetAnimation = compositor.CreateScalarKeyFrameAnimation();
        offsetAnimation.InsertKeyFrame(0f, 8f);
        offsetAnimation.InsertKeyFrame(1f, 0f, decelerate);
        offsetAnimation.Duration = TimeSpan.FromMilliseconds(230);

        visual.StartAnimation("Opacity", opacityAnimation);
        visual.StartAnimation("Translation.Y", offsetAnimation);
    }

    /// <summary>
    /// 顶部悬浮通知入场时的轻缓淡入与 6px 下滑过渡（约 180ms，Fluent 减速曲线）。
    /// </summary>
    public static void AnimateToastEntrance(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!IsMotionEnabled())
        {
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation.Y");
            visual.Opacity = 1f;
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var compositor = visual.Compositor;
        var decelerate = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.InsertKeyFrame(0f, 0f);
        opacityAnimation.InsertKeyFrame(1f, 1f, decelerate);
        opacityAnimation.Duration = TimeSpan.FromMilliseconds(170);

        var offsetAnimation = compositor.CreateScalarKeyFrameAnimation();
        offsetAnimation.InsertKeyFrame(0f, -6f);
        offsetAnimation.InsertKeyFrame(1f, 0f, decelerate);
        offsetAnimation.Duration = TimeSpan.FromMilliseconds(190);

        visual.StartAnimation("Opacity", opacityAnimation);
        visual.StartAnimation("Translation.Y", offsetAnimation);
    }

    /// <summary>
    /// 控制状态灯外圈光晕的柔和呼吸脉冲（GPU 合成线程驱动，无 UI 定时器开销）。
    /// </summary>
    public static void SetBreathing(UIElement haloElement, bool isActive)
    {
        var visual = ElementCompositionPreview.GetElementVisual(haloElement);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");

        if (!isActive)
        {
            visual.Opacity = 0f;
            visual.Scale = Vector3.One;
            return;
        }

        if (!IsMotionEnabled())
        {
            visual.Opacity = 0.45f;
            visual.Scale = Vector3.One;
            return;
        }

        var (width, height) = ResolveElementDimensions(haloElement);
        visual.CenterPoint = new Vector3(width / 2f, height / 2f, 0f);

        var compositor = visual.Compositor;
        var easeInOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.42f, 0f),
            new Vector2(0.58f, 1f));

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.InsertKeyFrame(0f, 0.22f);
        opacityAnimation.InsertKeyFrame(0.5f, 0.78f, easeInOut);
        opacityAnimation.InsertKeyFrame(1f, 0.22f, easeInOut);
        opacityAnimation.Duration = TimeSpan.FromMilliseconds(2400);
        opacityAnimation.IterationBehavior = AnimationIterationBehavior.Forever;

        var scaleAnimation = compositor.CreateVector3KeyFrameAnimation();
        scaleAnimation.InsertKeyFrame(0f, new Vector3(0.90f, 0.90f, 1f));
        scaleAnimation.InsertKeyFrame(0.5f, new Vector3(1.30f, 1.30f, 1f), easeInOut);
        scaleAnimation.InsertKeyFrame(1f, new Vector3(0.90f, 0.90f, 1f), easeInOut);
        scaleAnimation.Duration = TimeSpan.FromMilliseconds(2400);
        scaleAnimation.IterationBehavior = AnimationIterationBehavior.Forever;

        visual.StartAnimation("Opacity", opacityAnimation);
        visual.StartAnimation("Scale", scaleAnimation);
    }

    /// <summary>
    /// 按钮或列表行的克制按压缩放微触感。
    /// </summary>
    public static void AnimatePressScale(UIElement element, bool isPressed, float pressedScale = 0.985f)
    {
        if (!IsMotionEnabled())
        {
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(element);
        var (width, height) = ResolveElementDimensions(element);
        if (width > 0 && height > 0)
        {
            visual.CenterPoint = new Vector3(width / 2f, height / 2f, 0f);
        }

        var compositor = visual.Compositor;
        var animation = compositor.CreateVector3KeyFrameAnimation();
        if (isPressed)
        {
            var ease = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.2f, 0f),
                new Vector2(0.4f, 1f));
            animation.InsertKeyFrame(1f, new Vector3(pressedScale, pressedScale, 1f), ease);
            animation.Duration = TimeSpan.FromMilliseconds(90);
        }
        else
        {
            var easeOut = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 1f));
            animation.InsertKeyFrame(1f, Vector3.One, easeOut);
            animation.Duration = TimeSpan.FromMilliseconds(170);
        }

        visual.StartAnimation("Scale", animation);
    }

    private static (float Width, float Height) ResolveElementDimensions(UIElement element)
    {
        if (element is FrameworkElement fe)
        {
            var w = fe.ActualWidth > 0 ? fe.ActualWidth : (!double.IsNaN(fe.Width) ? fe.Width : 0);
            var h = fe.ActualHeight > 0 ? fe.ActualHeight : (!double.IsNaN(fe.Height) ? fe.Height : 0);
            return ((float)w, (float)h);
        }

        return (0f, 0f);
    }

    private static void OnEnablePressScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        var enabled = e.NewValue is true;
        if (enabled)
        {
            if (!PressAttachments.TryGetValue(element, out _))
            {
                PressAttachments.Add(element, new PressScaleAttachment(element));
            }
        }
        else if (PressAttachments.TryGetValue(element, out var attachment))
        {
            attachment.Detach();
            PressAttachments.Remove(element);
        }
    }

    private sealed class PressScaleAttachment
    {
        private readonly UIElement _element;
        private readonly PointerEventHandler _pressedHandler;
        private readonly PointerEventHandler _releasedHandler;
        private readonly PointerEventHandler _canceledHandler;
        private readonly PointerEventHandler _captureLostHandler;
        private readonly PointerEventHandler _exitedHandler;
        private bool _isPressed;

        public PressScaleAttachment(UIElement element)
        {
            _element = element;
            _pressedHandler = OnPointerPressed;
            _releasedHandler = OnPointerReset;
            _canceledHandler = OnPointerReset;
            _captureLostHandler = OnPointerReset;
            _exitedHandler = OnPointerReset;

            _element.AddHandler(UIElement.PointerPressedEvent, _pressedHandler, handledEventsToo: true);
            _element.AddHandler(UIElement.PointerReleasedEvent, _releasedHandler, handledEventsToo: true);
            _element.AddHandler(UIElement.PointerCanceledEvent, _canceledHandler, handledEventsToo: true);
            _element.AddHandler(UIElement.PointerCaptureLostEvent, _captureLostHandler, handledEventsToo: true);
            _element.PointerExited += _exitedHandler;
        }

        public void Detach()
        {
            _element.RemoveHandler(UIElement.PointerPressedEvent, _pressedHandler);
            _element.RemoveHandler(UIElement.PointerReleasedEvent, _releasedHandler);
            _element.RemoveHandler(UIElement.PointerCanceledEvent, _canceledHandler);
            _element.RemoveHandler(UIElement.PointerCaptureLostEvent, _captureLostHandler);
            _element.PointerExited -= _exitedHandler;
        }

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var props = e.GetCurrentPoint(_element).Properties;
            if (!props.IsLeftButtonPressed && e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
            {
                return;
            }

            _isPressed = true;
            AnimatePressScale(_element, isPressed: true);
        }

        private void OnPointerReset(object sender, PointerRoutedEventArgs e)
        {
            if (!_isPressed)
            {
                return;
            }

            _isPressed = false;
            AnimatePressScale(_element, isPressed: false);
        }
    }
}
