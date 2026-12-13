using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Graphics.Canvas;

using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.DirectX.Direct3D11;

namespace RocoPilot.Services.Overlay;

/// <summary>
/// 单个液态玻璃遮罩在捕获画面坐标系中所需的局部背景采样区域。
/// </summary>
public readonly record struct OverlayBackdropRegion(
    int SourceOriginX,
    int SourceOriginY,
    int Width,
    int Height,
    int PaddingPx);

/// <summary>
/// 局部背景 ROI GPU 纹理快照，记录该纹理在捕获画面中的实际裁切起点与有效像素尺寸。
/// </summary>
public readonly record struct OverlayBackdropSnapshot(
    CanvasRenderTarget Texture,
    int CopiedOriginX,
    int CopiedOriginY,
    int CopiedWidth,
    int CopiedHeight);

/// <summary>
/// 单个液态玻璃窗口持有的背景消费者句柄：独立维护自身小尺寸 ROI 双缓冲纹理。
/// </summary>
public interface IOverlayBackdropConsumer : IDisposable
{
    bool HasFrame { get; }

    void UpdateRegion(OverlayBackdropRegion region);

    bool TryRenderWithLatestFrame(Action<OverlayBackdropSnapshot> renderAction);
}

/// <summary>
/// 共享 Win2D / WGC 的 Direct3D11 设备，并以纯 GPU 双缓冲小尺寸局部 ROI 纹理缓存每个遮罩窗口背后画面，
/// 供液态玻璃在零 CPU 回读、极低显存与带宽开销下执行约 60 FPS 实时折射渲染。
/// </summary>
public sealed class OverlayBackdropGpuStore(ILogger<OverlayBackdropGpuStore>? logger = null) : IDisposable
{
    private const float SurfaceDpi = 96f;
    private const int TextureBucketPx = 64;
    // 14ms 节流：在 60Hz 显示器（~16.6ms，抖动 15.2~17.5ms）下无拍频掉帧，同时将 120~240Hz 高刷屏的 GPU 拷贝控制在 ~60 FPS。
    internal static readonly TimeSpan MinimumPublishInterval = TimeSpan.FromMilliseconds(14);

    private readonly ILogger _logger = logger ?? NullLogger<OverlayBackdropGpuStore>.Instance;
    private readonly object _deviceLock = new();
    private readonly ConcurrentDictionary<IntPtr, WindowGpuBackdropSlot> _slots = new();

    private CanvasDevice? _device;
    private bool _disposed;

    public event Action<IntPtr>? FrameUpdated;

    public event Action? DeviceReset;

    public CanvasDevice? TryGetSharedCanvasDevice()
    {
        lock (_deviceLock)
        {
            if (_disposed)
            {
                return null;
            }

            if (_device is not null)
            {
                return _device;
            }

            try
            {
                _device = new CanvasDevice(forceSoftwareRenderer: false);
                _device.DeviceLost += OnDeviceLost;
                return _device;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "初始化共享 Win2D GPU 设备失败，液态玻璃将自动降级");
                return null;
            }
        }
    }

    public IDirect3DDevice? TryGetSharedDirect3DDevice() => TryGetSharedCanvasDevice();

    public IOverlayBackdropConsumer AcquireConsumer(IntPtr hwnd)
    {
        if (_disposed || hwnd == IntPtr.Zero)
        {
            return NoopConsumer.Instance;
        }

        var slot = _slots.GetOrAdd(hwnd, _ => new WindowGpuBackdropSlot());
        var consumer = new RoiConsumerSlot(this, hwnd, slot);
        slot.AddConsumer(consumer);
        return consumer;
    }

    public bool HasActiveConsumers(IntPtr hwnd)
    {
        return !_disposed
            && hwnd != IntPtr.Zero
            && _slots.TryGetValue(hwnd, out var slot)
            && slot.ConsumerCount > 0;
    }

    /// <summary>
    /// 在 WGC 后台线程将最新游戏帧中每个活跃遮罩窗口背后的局部 ROI 区域做纯 GPU 显存拷贝（零 CPU 回读、无全屏纹理分配）。
    /// </summary>
    public void PublishSurface(IntPtr hwnd, IDirect3DSurface surface, int width, int height)
    {
        if (_disposed || hwnd == IntPtr.Zero || width <= 0 || height <= 0)
        {
            return;
        }

        if (!_slots.TryGetValue(hwnd, out var slot) || slot.ConsumerCount <= 0)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (!slot.TryReservePublish(now, MinimumPublishInterval))
        {
            return;
        }

        var device = TryGetSharedCanvasDevice();
        if (device is null)
        {
            return;
        }

        try
        {
            using var wrapped = CanvasBitmap.CreateFromDirect3D11Surface(device, surface, SurfaceDpi);
            var safeWidth = Math.Min(width, (int)wrapped.SizeInPixels.Width);
            var safeHeight = Math.Min(height, (int)wrapped.SizeInPixels.Height);
            if (safeWidth > 0 && safeHeight > 0 && slot.WriteRegionsFromBitmap(device, wrapped, safeWidth, safeHeight))
            {
                FrameUpdated?.Invoke(hwnd);
            }
        }
        catch (Exception ex) when (device.IsDeviceLost(ex.HResult))
        {
            ResetDevice();
        }
        catch (Exception ex)
        {
            _logger.LogTrace(ex, "更新液态玻璃 GPU 局部背景帧失败");
        }
    }

    public void ClearWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && _slots.TryRemove(hwnd, out var slot))
        {
            slot.Dispose();
        }
    }

    /// <summary>
    /// 将遮罩窗口请求的捕获坐标 ROI 安全裁剪到游戏帧边界内，返回实际需拷贝的像素矩形。
    /// </summary>
    internal static RectInt32 ClampCopyRegion(OverlayBackdropRegion region, int frameWidth, int frameHeight)
    {
        if (frameWidth <= 0 || frameHeight <= 0 || region.Width <= 0 || region.Height <= 0)
        {
            return default;
        }

        var pad = Math.Max(0, region.PaddingPx);
        var left = Math.Clamp(region.SourceOriginX - pad, 0, Math.Max(0, frameWidth - 1));
        var top = Math.Clamp(region.SourceOriginY - pad, 0, Math.Max(0, frameHeight - 1));
        var right = Math.Clamp(region.SourceOriginX + region.Width + pad, left + 1, frameWidth);
        var bottom = Math.Clamp(region.SourceOriginY + region.Height + pad, top + 1, frameHeight);
        return new RectInt32(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    /// <summary>
    /// 将 ROI 纹理分配尺寸按 64px 分桶向上取整，避免灵动岛展开/收起弹簧动画期间逐帧反复分配与销毁显存纹理。
    /// </summary>
    internal static int ComputeBucketSize(int requiredPixels)
    {
        var clamped = Math.Max(1, requiredPixels);
        return ((clamped + TextureBucketPx - 1) / TextureBucketPx) * TextureBucketPx;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var slot in _slots.Values)
        {
            slot.Dispose();
        }

        _slots.Clear();
        ResetDevice();
    }

    private void OnDeviceLost(CanvasDevice sender, object args)
    {
        ResetDevice();
    }

    private void ResetDevice()
    {
        foreach (var slot in _slots.Values)
        {
            slot.ClearSurfaces();
        }

        CanvasDevice? previous;
        lock (_deviceLock)
        {
            previous = _device;
            _device = null;
        }

        if (previous is not null)
        {
            previous.DeviceLost -= OnDeviceLost;
            try
            {
                previous.Dispose();
            }
            catch
            {
            }

            if (!_disposed)
            {
                DeviceReset?.Invoke();
            }
        }
    }

    private void ReleaseConsumer(IntPtr hwnd, WindowGpuBackdropSlot slot, RoiConsumerSlot consumer)
    {
        slot.RemoveConsumer(consumer);
    }

    private sealed class NoopConsumer : IOverlayBackdropConsumer
    {
        public static readonly NoopConsumer Instance = new();
        public bool HasFrame => false;
        public void UpdateRegion(OverlayBackdropRegion region) { }
        public bool TryRenderWithLatestFrame(Action<OverlayBackdropSnapshot> renderAction) => false;
        public void Dispose() { }
    }

    private sealed class RoiConsumerSlot(
        OverlayBackdropGpuStore store,
        IntPtr hwnd,
        WindowGpuBackdropSlot parentSlot) : IOverlayBackdropConsumer
    {
        private readonly object _regionLock = new();
        private readonly object _surfaceLock = new();
        private readonly object _writeLock = new();

        private OverlayBackdropRegion _region;
        private CanvasRenderTarget? _frontTarget;
        private int _frontOriginX;
        private int _frontOriginY;
        private int _frontCopiedWidth;
        private int _frontCopiedHeight;
        private CanvasRenderTarget? _backTarget;
        private int _disposed;

        public bool HasFrame
        {
            get
            {
                lock (_surfaceLock)
                {
                    return Volatile.Read(ref _disposed) == 0 && _frontTarget is not null;
                }
            }
        }

        public void UpdateRegion(OverlayBackdropRegion region)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            lock (_regionLock)
            {
                _region = region;
            }
        }

        public bool TryWriteFromBitmap(CanvasDevice device, CanvasBitmap source, int frameWidth, int frameHeight)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return false;
            }

            OverlayBackdropRegion region;
            lock (_regionLock)
            {
                region = _region;
            }

            var copyRect = ClampCopyRegion(region, frameWidth, frameHeight);
            if (copyRect.Width <= 0 || copyRect.Height <= 0)
            {
                return false;
            }

            lock (_writeLock)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return false;
                }

                var requiredW = ComputeBucketSize(copyRect.Width);
                var requiredH = ComputeBucketSize(copyRect.Height);
                var needsAllocate = _backTarget is null
                    || !ReferenceEquals(_backTarget.Device, device)
                    || (int)_backTarget.SizeInPixels.Width < copyRect.Width
                    || (int)_backTarget.SizeInPixels.Height < copyRect.Height
                    || (int)_backTarget.SizeInPixels.Width > requiredW * 2
                    || (int)_backTarget.SizeInPixels.Height > requiredH * 2;

                if (needsAllocate)
                {
                    _backTarget?.Dispose();
                    _backTarget = new CanvasRenderTarget(device, requiredW, requiredH, SurfaceDpi);
                }

                using (var ds = _backTarget!.CreateDrawingSession())
                {
                    ds.Units = CanvasUnits.Pixels;
                    ds.DrawImage(
                        source,
                        new Rect(0, 0, copyRect.Width, copyRect.Height),
                        new Rect(copyRect.X, copyRect.Y, copyRect.Width, copyRect.Height),
                        1f,
                        CanvasImageInterpolation.NearestNeighbor,
                        CanvasComposite.Copy);
                }

                lock (_surfaceLock)
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        return false;
                    }

                    (_frontTarget, _backTarget) = (_backTarget, _frontTarget);
                    _frontOriginX = copyRect.X;
                    _frontOriginY = copyRect.Y;
                    _frontCopiedWidth = copyRect.Width;
                    _frontCopiedHeight = copyRect.Height;
                }

                return true;
            }
        }

        public bool TryRenderWithLatestFrame(Action<OverlayBackdropSnapshot> renderAction)
        {
            lock (_surfaceLock)
            {
                if (Volatile.Read(ref _disposed) != 0 || _frontTarget is null || _frontCopiedWidth <= 0 || _frontCopiedHeight <= 0)
                {
                    return false;
                }

                renderAction(new OverlayBackdropSnapshot(
                    _frontTarget,
                    _frontOriginX,
                    _frontOriginY,
                    _frontCopiedWidth,
                    _frontCopiedHeight));
                return true;
            }
        }

        public void ClearSurfaces()
        {
            CanvasRenderTarget? front;
            CanvasRenderTarget? back;
            lock (_writeLock)
            {
                lock (_surfaceLock)
                {
                    front = _frontTarget;
                    back = _backTarget;
                    _frontTarget = null;
                    _backTarget = null;
                    _frontOriginX = 0;
                    _frontOriginY = 0;
                    _frontCopiedWidth = 0;
                    _frontCopiedHeight = 0;
                }
            }

            front?.Dispose();
            back?.Dispose();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                store.ReleaseConsumer(hwnd, parentSlot, this);
                ClearSurfaces();
            }
        }
    }

    private sealed class WindowGpuBackdropSlot : IDisposable
    {
        private readonly object _consumersLock = new();
        private readonly List<RoiConsumerSlot> _consumers = [];

        private long _lastPublishTimestamp;
        private bool _disposed;

        public int ConsumerCount
        {
            get
            {
                lock (_consumersLock)
                {
                    return _disposed ? 0 : _consumers.Count;
                }
            }
        }

        public void AddConsumer(RoiConsumerSlot consumer)
        {
            lock (_consumersLock)
            {
                if (!_disposed)
                {
                    _consumers.Add(consumer);
                }
            }
        }

        public void RemoveConsumer(RoiConsumerSlot consumer)
        {
            lock (_consumersLock)
            {
                _consumers.Remove(consumer);
            }
        }

        public bool TryReservePublish(long nowTimestamp, TimeSpan minInterval)
        {
            var last = Volatile.Read(ref _lastPublishTimestamp);
            if (last != 0 && Stopwatch.GetElapsedTime(last, nowTimestamp) < minInterval)
            {
                return false;
            }

            return Interlocked.CompareExchange(ref _lastPublishTimestamp, nowTimestamp, last) == last;
        }

        public bool WriteRegionsFromBitmap(CanvasDevice device, CanvasBitmap source, int width, int height)
        {
            RoiConsumerSlot[] snapshot;
            lock (_consumersLock)
            {
                if (_disposed || _consumers.Count == 0)
                {
                    return false;
                }

                snapshot = [.. _consumers];
            }

            var updatedAny = false;
            foreach (var consumer in snapshot)
            {
                if (consumer.TryWriteFromBitmap(device, source, width, height))
                {
                    updatedAny = true;
                }
            }

            return updatedAny;
        }

        public void ClearSurfaces()
        {
            RoiConsumerSlot[] snapshot;
            lock (_consumersLock)
            {
                snapshot = [.. _consumers];
            }

            foreach (var consumer in snapshot)
            {
                consumer.ClearSurfaces();
            }
        }

        public void Dispose()
        {
            RoiConsumerSlot[] snapshot;
            lock (_consumersLock)
            {
                _disposed = true;
                snapshot = [.. _consumers];
                _consumers.Clear();
            }

            foreach (var consumer in snapshot)
            {
                consumer.ClearSurfaces();
            }
        }
    }
}
