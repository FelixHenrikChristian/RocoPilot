using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using RocoPilot.Helpers;
using RocoPilot.Models.Capture;
using RocoPilot.Models.Overlay;
using RocoPilot.Rendering;
using RocoPilot.Services;
using RocoPilot.Services.Overlay;

using Windows.Graphics;
using Windows.Foundation;
using Windows.UI;

namespace RocoPilot.Views.Windows;

public sealed partial class InfoOverlayWindow : WindowEx
{
    private const int OverlayWidth = 344;
    private const int MinOverlayHeight = 80;
    private const int DefaultMargin = 16;
    private const int MaxVisibleCounters = 5;

    private static readonly TimeSpan FollowInterval = TimeSpan.FromMilliseconds(250);
    private static readonly Color IslandStatusForeground = Color.FromArgb(0xFF, 0x34, 0xD3, 0x99);
    private static readonly Color CounterPrimaryForeground = Color.FromArgb(0xFF, 0xF8, 0xFA, 0xFC);
    private static readonly Color CounterSecondaryForeground = Color.FromArgb(0xFF, 0xA8, 0xB3, 0xC5);

    private BrandPaletteColors _paletteColors = AppAccentPaletteManager.AmberPalette;
    private Color _accentPrimaryColor = AppAccentPaletteManager.AmberPalette.DarkTextPrimary;
    private Color _accentFillColor = AppAccentPaletteManager.AmberPalette.DarkFillDefault;
    private int _opacityPercent = InfoOverlayAppearance.DefaultOpacityPercent;
    private int _liquidGlassTintPercent = InfoOverlayAppearance.DefaultLiquidGlassTintPercent;
    private double _liquidGlassBlurPx = InfoOverlayAppearance.DefaultLiquidGlassBlurPx;
    private InfoOverlayMaterial _material = InfoOverlayAppearance.DefaultMaterial;

    private readonly CaptureTargetWindow _targetWindow;
    private readonly DispatcherQueueTimer _followTimer;
    private readonly DispatcherQueueTimer _glassDynamicsTimer;
    private readonly IntPtr _hwnd;
    private readonly bool _isIsland;
    private readonly OverlayBackdropGpuStore? _gpuBackdropStore;
    private readonly LiquidGlassOverlayRenderer _liquidGlassRenderer = new();
    private readonly LiquidGlassDynamicsController _glassDynamics = new();

    private IDisposable? _messageHook;
    private IOverlayBackdropConsumer? _gpuBackdropConsumer;
    private int _gpuInvalidationPending;
    private bool _isGpuBackdropActive;
    private long _lastGlassDynamicsTimestamp;
    private int? _lastCounterTotal;
    private RectInt32 _currentClientBounds;
    private RectInt32 _currentOverlayBounds;
    private WindowPoint _dragStartCursorPosition;
    private RectInt32 _dragStartOverlayBounds;
    private int _overlayOffsetX;
    private int _overlayOffsetY;
    private int _lastMagicPointCount;
    private int _lastMagicPointMaximum = 6;
    private IReadOnlyList<InfoOverlayCounter>? _renderedCounters;
    private IReadOnlyDictionary<string, string> _avatarPaths = new Dictionary<string, string>();
    private readonly Dictionary<string, BitmapImage> _avatarImages = new(StringComparer.OrdinalIgnoreCase);
    private bool _hasActivated;
    private bool _hasUserPositioned;
    private bool _isLocked;
    private bool _isClosed;
    private bool _isDragging;
    private bool _isOverlayVisible;
    private bool _isEncounterPanelVisible = true;

    public InfoOverlayWindow(
        CaptureTargetWindow targetWindow,
        bool isLocked,
        bool isEncounterStatisticsEnabled,
        bool isAutoBattleEnabled,
        bool isIsland = false,
        OverlayBackdropGpuStore? gpuBackdropStore = null)
    {
        _targetWindow = targetWindow;
        _isLocked = isLocked;
        _isIsland = isIsland;
        _gpuBackdropStore = gpuBackdropStore;

        InitializeComponent();
        ConfigureLiquidGlassCanvas();
        InfoOuterRim.Visibility = isIsland ? Visibility.Collapsed : Visibility.Visible;
        IslandOuterRim.Visibility = isIsland ? Visibility.Visible : Visibility.Collapsed;
        ApplyPaletteColors(AppAccentPaletteManager.CurrentPaletteColors);
        AppAccentPaletteManager.PaletteChanged += OnPaletteChanged;
        UpdateTaskIndicators(isEncounterStatisticsEnabled, isAutoBattleEnabled);

        SystemBackdrop = new TransparentTintBackdrop(Color.FromArgb(0, 0, 0, 0));
        Title = "RocoPilot Info Overlay";
        AppWindow.Title = Title;
        ConfigurePresenter();

        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ApplyLockState(show: false);

        var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _followTimer = dispatcherQueue.CreateTimer();
        _followTimer.Interval = FollowInterval;
        _followTimer.Tick += FollowTimer_Tick;
        _glassDynamicsTimer = dispatcherQueue.CreateTimer();
        _glassDynamicsTimer.Interval = TimeSpan.FromMilliseconds(16);
        _glassDynamicsTimer.Tick += GlassDynamicsTimer_Tick;
        if (isIsland) InitializeIsland();

        Closed += InfoOverlayWindow_Closed;
    }

    public void ShowOverlay()
    {
        if (_isClosed)
        {
            return;
        }

        if (UpdateOverlayState(forceMove: true))
        {
            ApplyLockState();
        }

        _followTimer.Start();
    }

    public void ResetPosition()
    {
        _hasUserPositioned = false;
        UpdateOverlayState(forceMove: true);
    }

    public void SetLocked(bool isLocked)
    {
        if (_isClosed || _isLocked == isLocked)
        {
            return;
        }

        _isLocked = isLocked;

        if (_isDragging)
        {
            _isDragging = false;
            OverlayRoot.ReleasePointerCaptures();
        }

        ApplyLockState(show: _isOverlayVisible);
        UpdateOverlayState(forceMove: true);
    }

    public void SetEncounterPanelVisible(bool isVisible)
    {
        if (_isClosed || _isIsland || _isEncounterPanelVisible == isVisible) return;
        _isEncounterPanelVisible = isVisible;
        UpdateOverlayState(forceMove: true);
    }

    public void SetOpacity(int opacityPercent)
    {
        if (_isClosed) return;
        var clamped = InfoOverlayAppearance.ClampOpacityPercent(opacityPercent);
        if (_opacityPercent == clamped) return;
        _opacityPercent = clamped;
        ApplyGlassAppearance();
        InvalidateLiquidGlassCanvas();
    }

    public void SetMaterial(InfoOverlayMaterial material)
    {
        if (_isClosed || !Enum.IsDefined(material) || _material == material) return;
        _material = material;
        if (!IsLiquidGlassSelected)
        {
            _glassDynamicsTimer.Stop();
            _glassDynamics.Reset();
        }
        else
        {
            EnsureLiquidGlassCanvasDevice();
        }

        SyncGpuBackdropSubscription();
        SyncGpuBackdropRegion();
        ApplyGlassAppearance();
        InvalidateLiquidGlassCanvas();
    }

    public void SetLiquidGlassAppearance(int tintPercent, double blurPx)
    {
        if (_isClosed) return;
        var clampedTint = InfoOverlayAppearance.ClampLiquidGlassTintPercent(tintPercent);
        var clampedBlur = InfoOverlayAppearance.ClampLiquidGlassBlurPx(blurPx);
        if (_liquidGlassTintPercent == clampedTint && Math.Abs(_liquidGlassBlurPx - clampedBlur) < 1e-6)
        {
            return;
        }

        _liquidGlassTintPercent = clampedTint;
        _liquidGlassBlurPx = clampedBlur;
        InvalidateLiquidGlassCanvas();
    }

    public void UpdateSnapshot(InfoOverlaySnapshot snapshot)
    {
        if (_isClosed) return;
        if (_isIsland) { UpdateIslandSnapshot(snapshot); return; }
        var recordTime = snapshot.LatestRecordUpdatedAt;
        RecentRecordTimeText.Visibility = recordTime.HasValue ? Visibility.Visible : Visibility.Collapsed;
        RecentRecordTimeText.Text = recordTime.HasValue
            ? $"最新记录更新于 {recordTime.Value.ToLocalTime():HH:mm:ss}"
            : string.Empty;
        ToolTipService.SetToolTip(RecentRecordTimeText,
            recordTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));

        var visibleCounters = snapshot.Counters
            .OrderByDescending(counter => counter.LastCountedAt)
            .Take(MaxVisibleCounters)
            .ToList();

        RenderCounters(visibleCounters);
    }

    public void SetAvatarPaths(IReadOnlyDictionary<string, string> avatarPaths)
    {
        if (_isClosed) return;
        _avatarPaths = avatarPaths;
        _avatarImages.Clear();
        if (_isIsland) RefreshIslandAvatar();
        else RenderCounters(_renderedCounters ?? [], force: true);
    }

    public void UpdateTaskIndicators(bool isEncounterStatisticsEnabled, bool isAutoBattleEnabled)
    {
        if (_isIsland)
        {
            _islandSnapshot = _islandSnapshot with { IsAutoBattleEnabled = isAutoBattleEnabled };
            IslandStatusText.Text = _islandSnapshot.MainStatusText;
        }
    }
    private void ConfigurePresenter()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            presenter = OverlappedPresenter.Create();
            AppWindow.SetPresenter(presenter);
        }

        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        try
        {
            // 部分桌面/精简 shell 环境不支持 ITaskbarList，后续 ApplyTransparentOverlayStyles 的 WS_EX_TOOLWINDOW 会兜底隐藏任务栏与 Alt+Tab 入口。
            AppWindow.IsShownInSwitchers = false;
        }
        catch (NotImplementedException)
        {
        }
    }

    private void ApplyLockState(bool show = true)
    {
        if (_isLocked && _messageHook is null)
        {
            _messageHook = TransparentOverlayWindowHelper.InstallMessageHook(_hwnd);
        }
        else if (!_isLocked && _messageHook is not null)
        {
            _messageHook.Dispose();
            _messageHook = null;
        }

        TransparentOverlayWindowHelper.ApplyTransparentOverlayStyles(_hwnd, topMost: true, passThrough: _isLocked, show);
    }

    private void FollowTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (!_isDragging)
        {
            if (_isIsland) RefreshIslandPresentation();
            UpdateOverlayState();
        }

        UpdateCursorLightTarget(startTimerIfMoving: true);
    }

    private void GlassDynamicsTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_isClosed || !_isOverlayVisible || !_isGpuBackdropActive)
        {
            _glassDynamicsTimer.Stop();
            return;
        }

        UpdateCursorLightTarget(startTimerIfMoving: false);
        StepGlassDynamics();
        LiquidGlassCanvas.Invalidate();
        if (!_glassDynamics.IsAnimating)
        {
            _glassDynamicsTimer.Stop();
        }
    }

    private void TriggerGlassPulse(LiquidGlassPulseKind kind, Color? tintColor = null)
    {
        if (_isClosed || !_isOverlayVisible || !_isGpuBackdropActive)
        {
            return;
        }

        _glassDynamics.TriggerPulse(kind, tintColor, UiMotionHelper.IsMotionEnabled());
        if (_glassDynamics.IsAnimating)
        {
            StartGlassDynamicsTimer();
            LiquidGlassCanvas.Invalidate();
        }
    }

    private void UpdateCursorLightTarget(bool startTimerIfMoving)
    {
        if (_isClosed
            || !_isOverlayVisible
            || !_isGpuBackdropActive
            || _currentOverlayBounds.Width <= 0
            || _currentOverlayBounds.Height <= 0
            || !GetCursorPos(out var cursor))
        {
            return;
        }

        var centerX = _currentOverlayBounds.X + _currentOverlayBounds.Width * 0.5f;
        var centerY = _currentOverlayBounds.Y + _currentOverlayBounds.Height * 0.5f;
        var needsMove = _glassDynamics.UpdateCursorTarget(
            centerX,
            centerY,
            cursor.X,
            cursor.Y,
            UiMotionHelper.IsMotionEnabled());
        if (needsMove && startTimerIfMoving)
        {
            StartGlassDynamicsTimer();
        }
    }

    private void StartGlassDynamicsTimer()
    {
        if (!_glassDynamicsTimer.IsRunning)
        {
            _lastGlassDynamicsTimestamp = Stopwatch.GetTimestamp();
            _glassDynamicsTimer.Start();
        }
    }

    private void StepGlassDynamics()
    {
        var now = Stopwatch.GetTimestamp();
        var dt = _lastGlassDynamicsTimestamp == 0
            ? 1.0 / 60.0
            : Stopwatch.GetElapsedTime(_lastGlassDynamicsTimestamp, now).TotalSeconds;
        _lastGlassDynamicsTimestamp = now;
        if (dt > 0)
        {
            _glassDynamics.Step(dt);
        }
    }

    private bool UpdateOverlayState(bool forceMove = false)
    {
        if (_isClosed
            // 奇遇计数面板关闭后，记录窗口无任何内容，整窗隐藏。
            || (!_isIsland && !_isEncounterPanelVisible)
            || !TransparentOverlayWindowHelper.ShouldShowOverlay(_targetWindow.Hwnd, _targetWindow.ProcessId, _isOverlayVisible)
            || !TransparentOverlayWindowHelper.TryGetClientScreenBounds(_targetWindow.Hwnd, out var clientBounds)
            || clientBounds.Width <= 0
            || clientBounds.Height <= 0)
        {
            HideOverlay();
            return false;
        }

        _currentClientBounds = clientBounds;
        var overlaySize = GetOverlayPixelSize(clientBounds);
        var nextBounds = _hasUserPositioned
            ? ClampToClient(
                clientBounds,
                clientBounds.X + _overlayOffsetX - (_isIsland ? overlaySize.Width / 2 : 0),
                clientBounds.Y + _overlayOffsetY,
                overlaySize.Width,
                overlaySize.Height)
            : GetDefaultOverlayBounds(clientBounds, overlaySize);

        if (!_hasActivated)
        {
            AppWindow.MoveAndResize(nextBounds);
            Activate();
            _hasActivated = true;
            TransparentOverlayWindowHelper.ApplyTransparentOverlayStyles(_hwnd, topMost: true, passThrough: _isLocked);
        }

        if (forceMove || !SameBounds(_currentOverlayBounds, nextBounds))
        {
            AppWindow.MoveAndResize(nextBounds);
            _currentOverlayBounds = nextBounds;
        }

        TransparentOverlayWindowHelper.MoveTopMostNoActivate(_hwnd, nextBounds);
        _currentOverlayBounds = nextBounds;
        var wasVisible = _isOverlayVisible;
        _isOverlayVisible = true;
        if (!wasVisible)
        {
            SyncGpuBackdropSubscription();
            ApplyGlassAppearance();
        }

        SyncGpuBackdropRegion();

        if (_isIsland && !wasVisible)
        {
            UiMotionHelper.SetBreathing(IslandStatusDotHalo, isActive: _islandStatusBreathing);
        }

        if (_isGpuBackdropActive)
        {
            InvalidateLiquidGlassCanvas();
        }

        return true;
    }

    private SizeInt32 GetOverlayPixelSize(RectInt32 clientBounds)
    {
        var rasterizationScale = OverlayRoot.XamlRoot?.RasterizationScale ?? 1d;
        if (rasterizationScale <= 0)
        {
            rasterizationScale = 1d;
        }

        var availableWidth = Math.Max(120, clientBounds.Width - DefaultMargin * 2);
        var availableHeight = Math.Max(120, clientBounds.Height - DefaultMargin * 2);
        if (_isIsland)
            return new SizeInt32(Math.Min((int)Math.Ceiling(_islandWidth * rasterizationScale), availableWidth),
                Math.Min((int)Math.Ceiling(_islandHeight * rasterizationScale), availableHeight));
        var width = Math.Min((int)Math.Ceiling(OverlayWidth * rasterizationScale), availableWidth);
        // 记录列表独立测量，灵动岛伸缩不会改变它的位置。
        InfoOuterRim.Measure(new Size(width / rasterizationScale, double.PositiveInfinity));
        var height = Math.Min(availableHeight, (int)Math.Ceiling(
            Math.Max(MinOverlayHeight, InfoOuterRim.DesiredSize.Height) * rasterizationScale));

        return new SizeInt32(width, height);
    }

    private RectInt32 GetDefaultOverlayBounds(RectInt32 clientBounds, SizeInt32 overlaySize)
    {
        var x = _isIsland ? clientBounds.X + (clientBounds.Width - overlaySize.Width) / 2
            : clientBounds.X + clientBounds.Width - overlaySize.Width - DefaultMargin;
        var y = _isIsland ? clientBounds.Y + DefaultMargin : clientBounds.Y + (clientBounds.Height - overlaySize.Height) / 2;
        return ClampToClient(clientBounds, x, y, overlaySize.Width, overlaySize.Height);
    }

    private static RectInt32 ClampToClient(RectInt32 clientBounds, int x, int y, int width, int height)
    {
        var maxX = clientBounds.X + Math.Max(0, clientBounds.Width - width);
        var maxY = clientBounds.Y + Math.Max(0, clientBounds.Height - height);
        var clampedX = Math.Clamp(x, clientBounds.X, maxX);
        var clampedY = Math.Clamp(y, clientBounds.Y, maxY);
        return new RectInt32(clampedX, clampedY, width, height);
    }

    private void HideOverlay()
    {
        if (!_isOverlayVisible)
        {
            return;
        }

        if (_isIsland)
        {
            UiMotionHelper.SetBreathing(IslandStatusDotHalo, isActive: false);
        }

        TransparentOverlayWindowHelper.HideWindow(_hwnd);
        _isOverlayVisible = false;
        _glassDynamicsTimer.Stop();
        _glassDynamics.Reset();
        SyncGpuBackdropSubscription();
    }

    private void OnPaletteChanged(object? sender, BrandPaletteColors colors)
    {
        if (_isClosed)
        {
            return;
        }

        if (DispatcherQueue.HasThreadAccess)
        {
            ApplyPaletteColors(colors);
        }
        else
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isClosed)
                {
                    ApplyPaletteColors(colors);
                }
            });
        }
    }

    private void ApplyPaletteColors(BrandPaletteColors colors)
    {
        _paletteColors = colors;
        _accentPrimaryColor = colors.DarkTextPrimary;
        _accentFillColor = colors.DarkFillDefault;
        ApplyGlassAppearance();
    }

    private void ConfigureLiquidGlassCanvas()
    {
        EnsureLiquidGlassCanvasDevice();
    }

    private bool EnsureLiquidGlassCanvasDevice()
    {
        if (_isClosed || _gpuBackdropStore?.TryGetSharedCanvasDevice() is not { } sharedDevice)
        {
            return false;
        }

        if (!ReferenceEquals(LiquidGlassCanvas.CustomDevice, sharedDevice))
        {
            LiquidGlassCanvas.UseSharedDevice = false;
            LiquidGlassCanvas.CustomDevice = sharedDevice;
        }

        return true;
    }

    private bool IsLiquidGlassSelected => InfoOverlayAppearance.IsLiquidGlass(_material);

    private void SyncGpuBackdropSubscription()
    {
        var shouldSubscribe = !_isClosed
            && _isOverlayVisible
            && IsLiquidGlassSelected
            && _gpuBackdropStore is not null
            && EnsureLiquidGlassCanvasDevice();

        if (shouldSubscribe)
        {
            if (_gpuBackdropConsumer is null)
            {
                _gpuBackdropConsumer = _gpuBackdropStore!.AcquireConsumer(_targetWindow.Hwnd);
                _gpuBackdropStore.FrameUpdated += OnGpuBackdropFrameUpdated;
                _gpuBackdropStore.DeviceReset += OnGpuBackdropDeviceReset;
            }

            SyncGpuBackdropRegion();
        }
        else if (_gpuBackdropConsumer is not null)
        {
            _gpuBackdropStore!.FrameUpdated -= OnGpuBackdropFrameUpdated;
            _gpuBackdropStore.DeviceReset -= OnGpuBackdropDeviceReset;
            _gpuBackdropConsumer.Dispose();
            _gpuBackdropConsumer = null;
        }
    }

    private void OnGpuBackdropDeviceReset()
    {
        if (_isClosed)
        {
            return;
        }

        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
        {
            if (_isClosed)
            {
                return;
            }

            _glassDynamicsTimer.Stop();
            _glassDynamics.Reset();
            EnsureLiquidGlassCanvasDevice();
            ApplyGlassAppearance();
        });
    }

    private void SyncGpuBackdropRegion()
    {
        var consumer = _gpuBackdropConsumer;
        if (_isClosed || consumer is null || !_isOverlayVisible || _currentOverlayBounds.Width <= 0 || _currentOverlayBounds.Height <= 0)
        {
            return;
        }

        var scale = (float)(OverlayRoot.XamlRoot?.RasterizationScale ?? 1d);
        if (scale <= 0f)
        {
            scale = 1f;
        }

        var insetPx = (int)Math.Round(scale);
        var widthPx = Math.Max(2, _currentOverlayBounds.Width - insetPx * 2);
        var heightPx = Math.Max(2, _currentOverlayBounds.Height - insetPx * 2);
        if (!TransparentOverlayWindowHelper.TryGetCaptureOrigin(_targetWindow.Hwnd, out var captureOriginX, out var captureOriginY))
        {
            captureOriginX = _currentClientBounds.X;
            captureOriginY = _currentClientBounds.Y;
        }

        var sourceOriginX = _currentOverlayBounds.X + insetPx - captureOriginX;
        var sourceOriginY = _currentOverlayBounds.Y + insetPx - captureOriginY;
        // 额外多留 12px 缓冲余量，避免拖动或动画瞬间微移触发 ROI 边缘裁切。
        var paddingPx = LiquidGlassOverlayRenderer.GetRequiredPaddingPx(scale) + (int)MathF.Ceiling(12f * scale);
        consumer.UpdateRegion(new OverlayBackdropRegion(sourceOriginX, sourceOriginY, widthPx, heightPx, paddingPx));
    }

    private void OnGpuBackdropFrameUpdated(IntPtr hwnd)
    {
        if (_isClosed || hwnd != _targetWindow.Hwnd || !IsLiquidGlassSelected || !_isOverlayVisible)
        {
            return;
        }

        if (Interlocked.Exchange(ref _gpuInvalidationPending, 1) != 0)
        {
            return;
        }

        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.High, () =>
        {
            Volatile.Write(ref _gpuInvalidationPending, 0);
            if (_isClosed || !IsLiquidGlassSelected || !_isOverlayVisible)
            {
                return;
            }

            EnsureLiquidGlassCanvasDevice();
            if (!_isGpuBackdropActive && _gpuBackdropConsumer?.HasFrame == true)
            {
                ApplyGlassAppearance();
            }

            LiquidGlassCanvas.Invalidate();
        });
    }

    private void InvalidateLiquidGlassCanvas()
    {
        if (!_isClosed && _isGpuBackdropActive && LiquidGlassCanvas.Visibility == Visibility.Visible)
        {
            LiquidGlassCanvas.Invalidate();
        }
    }

    private void LiquidGlassCanvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var consumer = _gpuBackdropConsumer;
        if (_isClosed || !_isGpuBackdropActive || consumer is null)
        {
            return;
        }

        try
        {
            var scale = (float)(OverlayRoot.XamlRoot?.RasterizationScale ?? 1d);
            if (scale <= 0f)
            {
                scale = 1f;
            }

            var insetPx = (int)Math.Round(scale);
            var widthPx = sender.Size.Width > 0
                ? (float)sender.ConvertDipsToPixels((float)sender.Size.Width, Microsoft.Graphics.Canvas.CanvasDpiRounding.Round)
                : Math.Max(0f, _currentOverlayBounds.Width - insetPx * 2f);
            var heightPx = sender.Size.Height > 0
                ? (float)sender.ConvertDipsToPixels((float)sender.Size.Height, Microsoft.Graphics.Canvas.CanvasDpiRounding.Round)
                : Math.Max(0f, _currentOverlayBounds.Height - insetPx * 2f);
            if (widthPx < 2f || heightPx < 2f)
            {
                return;
            }

            if (!TransparentOverlayWindowHelper.TryGetCaptureOrigin(_targetWindow.Hwnd, out var captureOriginX, out var captureOriginY))
            {
                captureOriginX = _currentClientBounds.X;
                captureOriginY = _currentClientBounds.Y;
            }

            var sourceOriginX = _currentOverlayBounds.X + insetPx - captureOriginX;
            var sourceOriginY = _currentOverlayBounds.Y + insetPx - captureOriginY;
            var cornerRadiusPx = (float)((_isIsland ? _islandCornerRadius : 20d) * scale);

            UpdateCursorLightTarget(startTimerIfMoving: false);
            StepGlassDynamics();
            var dynamicFrame = _glassDynamics.GetFrameState(widthPx, heightPx);

            _ = consumer.TryRenderWithLatestFrame(backdropSnapshot =>
            {
                _liquidGlassRenderer.Draw(
                    args.DrawingSession,
                    backdropSnapshot,
                    sourceOriginX,
                    sourceOriginY,
                    widthPx,
                    heightPx,
                    cornerRadiusPx,
                    scale,
                    _liquidGlassTintPercent,
                    _liquidGlassBlurPx,
                    dynamicFrame);
            });
        }
        catch
        {
            // GPU 设备丢失或窗口尺寸切换竞态时静默跳过当前帧，避免影响主进程。
        }
    }

    private void ApplyGlassAppearance()
    {
        var useGpuLiquidGlass = IsLiquidGlassSelected
            && _gpuBackdropStore is not null
            && LiquidGlassCanvas.CustomDevice is not null
            && _gpuBackdropConsumer?.HasFrame == true;

        _isGpuBackdropActive = useGpuLiquidGlass;
        LiquidGlassCanvas.Visibility = useGpuLiquidGlass ? Visibility.Visible : Visibility.Collapsed;

        if (useGpuLiquidGlass)
        {
            // GPU Shader 已渲染完整折射基底、色散与 iOS 亚像素高光边缘，XAML 仅保留极轻防白底融合轮廓。
            var transparent = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            var subtleRim = new SolidColorBrush(Color.FromArgb(0x2A, 0x00, 0x00, 0x00));
            InfoOuterRim.BorderBrush = subtleRim;
            IslandOuterRim.BorderBrush = subtleRim;
            InfoPanel.Background = transparent;
            IslandPanel.Background = transparent;
            InfoPanel.BorderBrush = transparent;
            IslandPanel.BorderBrush = transparent;
            InfoTopSheen.Visibility = Visibility.Collapsed;
            IslandTopSheen.Visibility = Visibility.Collapsed;
        }
        else
        {
            var classicRim = new SolidColorBrush(InfoOverlayAppearance.ContrastOuterRimColor);
            InfoOuterRim.BorderBrush = classicRim;
            IslandOuterRim.BorderBrush = classicRim;
            InfoPanel.Background = InfoPanelBgBrush;
            IslandPanel.Background = IslandPanelBgBrush;
            InfoPanel.BorderBrush = InfoPanelBorderBrush;
            IslandPanel.BorderBrush = IslandPanelBorderBrush;
            InfoTopSheen.Visibility = Visibility.Visible;
            IslandTopSheen.Visibility = Visibility.Visible;

            var (infoTop, infoBottom) = InfoOverlayAppearance.ResolveGlassBackgroundColors(_opacityPercent, isIsland: false);
            var (islandTop, islandBottom) = InfoOverlayAppearance.ResolveGlassBackgroundColors(_opacityPercent, isIsland: true);

            UpdateDualStopBrush(InfoPanelBgBrush, infoTop, infoBottom);
            UpdateDualStopBrush(IslandPanelBgBrush, islandTop, islandBottom);

            ApplyFresnelBorderStops(InfoPanelBorderBrush, 0x6E, 0x34);
            ApplyFresnelBorderStops(IslandPanelBorderBrush, 0x74, 0x3C);

            UpdateTopSheenBrush(InfoTopSheenBrush);
            UpdateTopSheenBrush(IslandTopSheenBrush);
        }

        var accentBrush = new SolidColorBrush(_accentPrimaryColor);
        IslandMagicHeartPath.Fill = accentBrush;
        IslandMagicText.Foreground = accentBrush;
        IslandAvatar.Background = new SolidColorBrush(Color.FromArgb(0x1C, _accentFillColor.R, _accentFillColor.G, _accentFillColor.B));
        IslandAvatar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x3E, _accentPrimaryColor.R, _accentPrimaryColor.G, _accentPrimaryColor.B));

        if (_isIsland)
        {
            RefreshIslandAvatar();
        }
        else if (_renderedCounters is not null)
        {
            RenderCounters(_renderedCounters, force: true);
        }

        if (useGpuLiquidGlass)
        {
            InvalidateLiquidGlassCanvas();
        }
    }

    private static void UpdateDualStopBrush(LinearGradientBrush brush, Color topColor, Color bottomColor)
    {
        if (brush.GradientStops.Count < 2)
        {
            return;
        }

        brush.GradientStops[0].Color = topColor;
        brush.GradientStops[1].Color = bottomColor;
    }

    private void ApplyFresnelBorderStops(LinearGradientBrush brush, byte topLeftAlpha, byte bottomRightAlpha)
    {
        if (brush.GradientStops.Count == 0)
        {
            return;
        }

        brush.GradientStops[0].Color = InfoOverlayAppearance.WithAlpha(_paletteColors.AccentLight3, topLeftAlpha);
        if (brush.GradientStops.Count > 3)
        {
            brush.GradientStops[3].Color = InfoOverlayAppearance.WithAlpha(_paletteColors.Accent, bottomRightAlpha);
        }
    }

    private void UpdateTopSheenBrush(LinearGradientBrush brush)
    {
        if (brush.GradientStops.Count < 2)
        {
            return;
        }

        brush.GradientStops[0].Color = InfoOverlayAppearance.WithAlpha(_paletteColors.AccentLight3, 0x2C);
        brush.GradientStops[1].Color = InfoOverlayAppearance.WithAlpha(_paletteColors.AccentLight3, 0x00);
    }

    private void RenderCounters(IReadOnlyList<InfoOverlayCounter> counters, bool force = false)
    {
        if (!force && _renderedCounters is not null && _renderedCounters.SequenceEqual(counters)) return;
        var nextTotal = counters.Sum(counter => counter.PollutionCount);
        var counterIncreased = !force && _lastCounterTotal.HasValue && nextTotal > _lastCounterTotal.Value;
        _lastCounterTotal = nextTotal;
        _renderedCounters = counters.ToArray();
        CounterList.Children.Clear();
        if (counters.Count == 0)
        {
            CounterList.Children.Add(new TextBlock
            {
                Text = "暂无奇遇记录",
                FontSize = 12,
                Foreground = new SolidColorBrush(CounterSecondaryForeground)
            });
            return;
        }
        for (var index = 0; index < counters.Count; index++)
        {
            CounterList.Children.Add(CreateCounterRow(counters[index], index + 1));
        }

        if (counterIncreased)
        {
            TriggerGlassPulse(LiquidGlassPulseKind.Subtle, _accentPrimaryColor);
        }
    }

    private Border CreateCounterRow(InfoOverlayCounter counter, int rank)
    {
        var featured = rank == 1;
        var row = new Grid { ColumnSpacing = 8, Height = featured ? 38 : 26 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var rankText = new TextBlock
        {
            Text = rank.ToString("00"),
            FontSize = 10,
            FontWeight = featured ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = new SolidColorBrush(featured ? _accentPrimaryColor : CounterSecondaryForeground),
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(rankText, FontNumeralAlignment.Tabular);
        row.Children.Add(rankText);
        var avatar = CreateCounterAvatar(counter.CreatureName, featured ? 36 : 24, featured ? 10 : 7);
        Grid.SetColumn(avatar, 1);
        row.Children.Add(avatar);
        var name = new TextBlock
        {
            Text = counter.CreatureName,
            FontSize = featured ? 15 : 12,
            FontWeight = featured ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = new SolidColorBrush(CounterPrimaryForeground),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(name, counter.CreatureName);
        Grid.SetColumn(name, 2);
        row.Children.Add(name);
        var secondaryCountColor = InfoOverlayAppearance.WithAlpha(_accentPrimaryColor, 0xCC);
        var count = new TextBlock
        {
            Text = counter.PollutionCount.ToString(),
            FontSize = featured ? GetFeaturedCounterFontSize(counter.PollutionCount) : 13,
            FontWeight = featured ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = new SolidColorBrush(featured ? _accentPrimaryColor : secondaryCountColor),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right
        };
        Typography.SetNumeralAlignment(count, FontNumeralAlignment.Tabular);
        Grid.SetColumn(count, 3);
        row.Children.Add(count);

        return new Border
        {
            Padding = featured ? new Thickness(8, 5, 10, 5) : new Thickness(8, 2, 10, 2),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Background = featured
                ? new SolidColorBrush(Color.FromArgb(0x16, _accentFillColor.R, _accentFillColor.G, _accentFillColor.B))
                : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
            BorderBrush = featured
                ? new SolidColorBrush(Color.FromArgb(0x28, _accentPrimaryColor.R, _accentPrimaryColor.G, _accentPrimaryColor.B))
                : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
            Child = row
        };
    }

    private Border CreateCounterAvatar(string creatureName, double size, double? cornerRadius = null)
    {
        var avatar = new Border
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = cornerRadius.HasValue
                ? new CornerRadius(cornerRadius.Value)
                : (CornerRadius)Application.Current.Resources[size > 30 ? "OverlayCornerRadius" : "ControlCornerRadius"],
            Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
            Child = CreateAvatarPlaceholder(size)
        };
        var key = TextMatchingHelper.NormalizeSpiritNameForMatching(creatureName);
        if (_avatarPaths.TryGetValue(key, out var path) && Uri.TryCreate(path, UriKind.Absolute, out var uri))
        {
            if (!_avatarImages.TryGetValue(path, out var source))
            {
                source = new BitmapImage(uri);
                _avatarImages[path] = source;
            }
            var image = new Image { Width = size - 4, Height = size - 4, Stretch = Stretch.Uniform, Source = source };
            image.ImageFailed += (_, _) => avatar.Child = CreateAvatarPlaceholder(size);
            avatar.Child = image;
        }
        return avatar;
    }

    private static FontIcon CreateAvatarPlaceholder(double size) => new()
    {
        Glyph = "\uE77B",
        FontFamily = new FontFamily("Segoe Fluent Icons"),
        FontSize = size / 2,
        Foreground = new SolidColorBrush(CounterSecondaryForeground)
    };

    private static double GetFeaturedCounterFontSize(int count) => count switch
    {
        >= 10000 => 18,
        >= 1000 => 20,
        _ => 24
    };

    private void OverlayRoot_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_isLocked || _isClosed || !GetCursorPos(out _dragStartCursorPosition))
        {
            return;
        }

        _dragStartOverlayBounds = _currentOverlayBounds;
        _isDragging = true;
        OverlayRoot.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OverlayRoot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || _isLocked || _isClosed || !GetCursorPos(out var cursorPosition))
        {
            return;
        }

        var x = _dragStartOverlayBounds.X + cursorPosition.X - _dragStartCursorPosition.X;
        var y = _dragStartOverlayBounds.Y + cursorPosition.Y - _dragStartCursorPosition.Y;
        var nextBounds = ClampToClient(
            _currentClientBounds,
            x,
            y,
            _dragStartOverlayBounds.Width,
            _dragStartOverlayBounds.Height);

        _hasUserPositioned = true;
        _overlayOffsetX = nextBounds.X - _currentClientBounds.X + (_isIsland ? nextBounds.Width / 2 : 0);
        _overlayOffsetY = nextBounds.Y - _currentClientBounds.Y;
        _currentOverlayBounds = nextBounds;

        AppWindow.MoveAndResize(nextBounds);
        TransparentOverlayWindowHelper.MoveTopMostNoActivate(_hwnd, nextBounds);
        SyncGpuBackdropRegion();
        InvalidateLiquidGlassCanvas();
        e.Handled = true;
    }

    private void OverlayRoot_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        OverlayRoot.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void InfoOverlayWindow_Closed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        AppAccentPaletteManager.PaletteChanged -= OnPaletteChanged;
        if (_isIsland)
        {
            UiMotionHelper.SetBreathing(IslandStatusDotHalo, isActive: false);
        }

        _followTimer.Stop();
        _glassDynamicsTimer.Stop();
        _islandAnimationTimer?.Stop();
        _glassDynamics.Reset();
        _messageHook?.Dispose();
        SyncGpuBackdropSubscription();
        LiquidGlassCanvas.Draw -= LiquidGlassCanvas_Draw;
        LiquidGlassCanvas.RemoveFromVisualTree();
        _liquidGlassRenderer.Dispose();
    }

    private static bool SameBounds(RectInt32 left, RectInt32 right)
    {
        return left.X == right.X
            && left.Y == right.Y
            && left.Width == right.Width
            && left.Height == right.Height;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out WindowPoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPoint
    {
        public int X;
        public int Y;
    }
}
