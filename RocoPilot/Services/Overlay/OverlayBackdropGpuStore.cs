using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Graphics.Canvas;

using Windows.Graphics.DirectX.Direct3D11;
using Windows.UI;

namespace RocoPilot.Services.Overlay;

/// <summary>
/// 共享 Win2D / WGC 的 Direct3D11 设备，并以纯 GPU 双缓冲纹理缓存目标游戏窗口最新帧，
/// 供液态玻璃遮罩在零 CPU 回读开销下执行实时折射渲染。
/// </summary>
public sealed class OverlayBackdropGpuStore(ILogger<OverlayBackdropGpuStore>? logger = null) : IDisposable
{
    private const float SurfaceDpi = 96f;
    // 7ms 间隔避免 60Hz 显示器（~16.6ms，实际抖动 15.5~16.7ms）因 16ms 阈值拍频腰斩到 30 FPS。
    private static readonly TimeSpan MinimumPublishInterval = TimeSpan.FromMilliseconds(7);

    private readonly ILogger _logger = logger ?? NullLogger<OverlayBackdropGpuStore>.Instance;
    private readonly object _deviceLock = new();
    private readonly ConcurrentDictionary<IntPtr, WindowGpuBackdropSlot> _slots = new();

    private CanvasDevice? _device;
    private bool _disposed;

    public event Action<IntPtr>? FrameUpdated;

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

    public IDisposable AcquireConsumer(IntPtr hwnd)
    {
        if (_disposed || hwnd == IntPtr.Zero)
        {
            return NoopDisposable.Instance;
        }

        var slot = _slots.GetOrAdd(hwnd, _ => new WindowGpuBackdropSlot());
        slot.AddConsumer();
        return new ConsumerRegistration(this, hwnd, slot);
    }

    public bool HasActiveConsumers(IntPtr hwnd)
    {
        return !_disposed
            && hwnd != IntPtr.Zero
            && _slots.TryGetValue(hwnd, out var slot)
            && slot.ConsumerCount > 0;
    }

    public bool HasFrame(IntPtr hwnd)
    {
        return !_disposed
            && hwnd != IntPtr.Zero
            && _slots.TryGetValue(hwnd, out var slot)
            && slot.HasFrame;
    }

    /// <summary>
    /// 在 WGC 后台线程将最新游戏帧以纯 GPU 显存拷贝写入后台缓冲并原子切换前台纹理（零 CPU 回读）。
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
            slot.WriteFromBitmap(device, wrapped, width, height);
            FrameUpdated?.Invoke(hwnd);
        }
        catch (Exception ex) when (device.IsDeviceLost(ex.HResult))
        {
            ResetDevice();
        }
        catch (Exception ex)
        {
            _logger.LogTrace(ex, "更新液态玻璃 GPU 背景帧失败");
        }
    }

    public void ClearWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && _slots.TryRemove(hwnd, out var slot))
        {
            slot.Dispose();
        }
    }

    public bool TryRenderWithLatestFrame(IntPtr hwnd, Action<CanvasRenderTarget> renderAction)
    {
        if (_disposed || hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (!_slots.TryGetValue(hwnd, out var slot))
        {
            return false;
        }

        return slot.TryUseFrontTarget(renderAction);
    }

    /// <summary>
    /// 供 WGC 静态画面兜底：从当前 GPU 前台纹理复制一份 CPU <see cref="Windows.Graphics.Imaging.SoftwareBitmap"/>。
    /// </summary>
    public async Task<Windows.Graphics.Imaging.SoftwareBitmap?> TryCopyLatestFrameToSoftwareBitmapAsync(IntPtr hwnd)
    {
        if (_disposed || hwnd == IntPtr.Zero || !_slots.TryGetValue(hwnd, out var slot))
        {
            return null;
        }

        Task<Windows.Graphics.Imaging.SoftwareBitmap>? copyTask = null;
        _ = slot.TryUseFrontTarget(front =>
        {
            copyTask = Windows.Graphics.Imaging.SoftwareBitmap
                .CreateCopyFromSurfaceAsync(front, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore)
                .AsTask();
        });

        if (copyTask is null)
        {
            return null;
        }

        try
        {
            return await copyTask.ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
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
        }
    }

    private void ReleaseConsumer(IntPtr hwnd, WindowGpuBackdropSlot slot)
    {
        if (slot.RemoveConsumer() <= 0)
        {
            slot.ClearSurfaces();
        }
    }

    private sealed class ConsumerRegistration(OverlayBackdropGpuStore store, IntPtr hwnd, WindowGpuBackdropSlot slot) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                store.ReleaseConsumer(hwnd, slot);
            }
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }

    private sealed class WindowGpuBackdropSlot : IDisposable
    {
        private readonly object _surfaceLock = new();
        private readonly object _writeLock = new();

        private CanvasRenderTarget? _frontTarget;
        private CanvasRenderTarget? _backTarget;
        private int _consumerCount;
        private long _lastPublishTimestamp;
        private bool _disposed;

        public int ConsumerCount => Volatile.Read(ref _consumerCount);

        public bool HasFrame
        {
            get
            {
                lock (_surfaceLock)
                {
                    return !_disposed && _frontTarget is not null;
                }
            }
        }

        public void AddConsumer() => Interlocked.Increment(ref _consumerCount);

        public int RemoveConsumer() => Interlocked.Decrement(ref _consumerCount);

        public bool TryReservePublish(long nowTimestamp, TimeSpan minInterval)
        {
            var last = Volatile.Read(ref _lastPublishTimestamp);
            if (last != 0 && Stopwatch.GetElapsedTime(last, nowTimestamp) < minInterval)
            {
                return false;
            }

            return Interlocked.CompareExchange(ref _lastPublishTimestamp, nowTimestamp, last) == last;
        }

        public void WriteFromBitmap(CanvasDevice device, CanvasBitmap source, int width, int height)
        {
            lock (_writeLock)
            {
                if (_disposed || ConsumerCount <= 0)
                {
                    return;
                }

                if (_backTarget is null
                    || (int)_backTarget.SizeInPixels.Width != width
                    || (int)_backTarget.SizeInPixels.Height != height
                    || !ReferenceEquals(_backTarget.Device, device))
                {
                    _backTarget?.Dispose();
                    _backTarget = new CanvasRenderTarget(device, width, height, SurfaceDpi);
                }

                using (var ds = _backTarget.CreateDrawingSession())
                {
                    ds.DrawImage(
                        source,
                        0,
                        0,
                        source.Bounds,
                        1f,
                        CanvasImageInterpolation.NearestNeighbor,
                        CanvasComposite.Copy);
                }

                lock (_surfaceLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    (_frontTarget, _backTarget) = (_backTarget, _frontTarget);
                }
            }
        }

        public bool TryUseFrontTarget(Action<CanvasRenderTarget> renderAction)
        {
            lock (_surfaceLock)
            {
                if (_disposed || _frontTarget is null)
                {
                    return false;
                }

                renderAction(_frontTarget);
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
                }
            }

            front?.Dispose();
            back?.Dispose();
        }

        public void Dispose()
        {
            _disposed = true;
            ClearSurfaces();
        }
    }
}
