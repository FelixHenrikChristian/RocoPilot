using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RocoPilot.Models.Capture;
using RocoPilot.Services.Logging;
using RocoPilot.Services.Overlay;

using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Foundation.Metadata;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace RocoPilot.Services.Capture.Backends;

public sealed class WindowsGraphicsCaptureBackend(
    ILogger<WindowsGraphicsCaptureBackend>? logger = null,
    OverlayBackdropGpuStore? gpuBackdropStore = null)
    : ICaptureBackend, IDisposable
{
    private readonly ILogger _logger = logger ?? NullLogger<WindowsGraphicsCaptureBackend>.Instance;
    private readonly OverlayBackdropGpuStore? _gpuBackdropStore = gpuBackdropStore;

    // 截图每秒约 10 次，同一种故障不逐次记录。
    private readonly RepeatedFailureGate _captureFailures = new(TimeSpan.FromSeconds(30));
    private readonly ConcurrentDictionary<IntPtr, CaptureSessionState> _sessions = new();
    private readonly object _deviceLock = new();

    private IDirect3DDevice? _ownedDevice;
    private bool _disposed;

    public CaptureMethod Method => CaptureMethod.WindowsGraphicsCapture;

    public CapturedFrame? Capture(CaptureTargetWindow targetWindow)
    {
        if (_disposed || targetWindow.Hwnd == IntPtr.Zero || !GraphicsCaptureSession.IsSupported())
        {
            return null;
        }

        try
        {
            var session = _sessions.GetOrAdd(
                targetWindow.Hwnd,
                hwnd => new CaptureSessionState(hwnd, GetOrCreateDevice(), _gpuBackdropStore, RemoveSession));

            var frame = session.GetLatestFrame();
            if (frame is not null)
            {
                _captureFailures.Reset();
            }

            return frame;
        }
        catch (Exception ex)
        {
            // 调用方只知道“没有画面”并据此告警，具体原因留在这里。
            if (_captureFailures.TryEnter(out var skipped))
            {
                _logger.LogDebug(ex, "Windows Graphics Capture 截图出错{Repeat}", RepeatedFailureGate.Describe(skipped));
            }

            return null;
        }
    }

    public void Release(CaptureTargetWindow targetWindow)
    {
        if (targetWindow.Hwnd != IntPtr.Zero)
        {
            if (_sessions.TryRemove(targetWindow.Hwnd, out var session))
            {
                session.Dispose();
            }

            _gpuBackdropStore?.ClearWindow(targetWindow.Hwnd);
        }
    }

    public void Dispose()
    {
        _disposed = true;

        foreach (var session in _sessions.Values)
        {
            session.Dispose();
        }

        _sessions.Clear();
        _ownedDevice?.Dispose();
        _ownedDevice = null;
    }

    private IDirect3DDevice GetOrCreateDevice()
    {
        lock (_deviceLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_gpuBackdropStore?.TryGetSharedDirect3DDevice() is { } sharedDevice)
            {
                return sharedDevice;
            }

            return _ownedDevice ??= Direct3D11DeviceFactory.CreateDevice();
        }
    }

    private void RemoveSession(IntPtr hwnd, CaptureSessionState session)
    {
        if (_sessions.TryGetValue(hwnd, out var current)
            && ReferenceEquals(current, session)
            && _sessions.TryRemove(hwnd, out var removed))
        {
            removed.Dispose();
            _logger.LogDebug("Windows Graphics Capture 会话已关闭，下次截图时重新建立");
        }
    }

    private sealed class CaptureSessionState : IDisposable
    {
        private static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromMilliseconds(800);
        private static readonly TimeSpan MinimumFrameConversionInterval = TimeSpan.FromMilliseconds(100);
        private static readonly object BorderlessAccessLock = new();
        private static AppCapabilityAccessStatus? _borderlessAccessStatus;

        private readonly IntPtr _hwnd;
        private readonly OverlayBackdropGpuStore? _gpuBackdropStore;
        private readonly Action<IntPtr, CaptureSessionState> _removeSession;
        private readonly Direct3D11CaptureFramePool _framePool;
        private readonly GraphicsCaptureItem _item;
        private readonly GraphicsCaptureSession _session;
        private readonly ManualResetEventSlim _firstFrameReady = new(false);
        private readonly CancellationTokenSource _disposeCts = new();
        private readonly object _frameLock = new();

        private CapturedFrame? _latestFrame;
        private int _conversionPending;
        private int _frameArrivedWhileConverting;
        private int _deferredCpuSyncScheduled;
        private long _lastFrameConversionTimestamp;
        private bool _disposed;

        public CaptureSessionState(
            IntPtr hwnd,
            IDirect3DDevice device,
            OverlayBackdropGpuStore? gpuBackdropStore,
            Action<IntPtr, CaptureSessionState> removeSession)
        {
            _hwnd = hwnd;
            _gpuBackdropStore = gpuBackdropStore;
            _removeSession = removeSession;
            _item = GraphicsCaptureItemInterop.CreateForWindow(hwnd);

            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                device,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                3,
                _item.Size);

            _framePool.FrameArrived += FramePool_FrameArrived;
            _item.Closed += Item_Closed;

            _session = _framePool.CreateCaptureSession(_item);
            // 点击后光标可能停在下一步按钮上；识别帧不应包含遮挡文字的系统光标。
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                _session.IsCursorCaptureEnabled = false;
            TryDisableCaptureBorder(_session);
            _session.StartCapture();
        }

        public CapturedFrame? GetLatestFrame()
        {
            if (_disposed)
            {
                return null;
            }

            lock (_frameLock)
            {
                if (_latestFrame is not null)
                {
                    return _latestFrame.AddReference();
                }
            }

            try
            {
                _ = _firstFrameReady.Wait(FirstFrameTimeout);
            }
            catch (ObjectDisposedException)
            {
                return null;
            }

            lock (_frameLock)
            {
                return _latestFrame?.AddReference();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _disposeCts.Cancel();
            _firstFrameReady.Set();
            _framePool.FrameArrived -= FramePool_FrameArrived;
            _item.Closed -= Item_Closed;
            _session.Dispose();
            _framePool.Dispose();
            _firstFrameReady.Dispose();

            CapturedFrame? latestFrame;
            lock (_frameLock)
            {
                latestFrame = _latestFrame;
                _latestFrame = null;
            }

            latestFrame?.Dispose();
        }

        private void Item_Closed(GraphicsCaptureItem sender, object args)
        {
            _removeSession(_hwnd, this);
        }

        private async void FramePool_FrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            if (_disposed)
            {
                return;
            }

            // 液态玻璃开启时，GPU 折射帧流必须与 CPU 识别回读彻底解耦：
            // 无论当前是否正在做 15~40ms 的 CPU 识别帧转换，都第一时间取出最新帧做纯 GPU 显存拷贝并立即归还帧池。
            if (_gpuBackdropStore?.HasActiveConsumers(_hwnd) == true)
            {
                Direct3D11CaptureFrame? latestGpuFrame = null;
                try
                {
                    while (sender.TryGetNextFrame() is { } next)
                    {
                        latestGpuFrame?.Dispose();
                        latestGpuFrame = next;
                    }

                    if (latestGpuFrame is null || _disposed)
                    {
                        return;
                    }

                    _gpuBackdropStore.PublishSurface(
                        _hwnd,
                        latestGpuFrame.Surface,
                        latestGpuFrame.ContentSize.Width,
                        latestGpuFrame.ContentSize.Height);
                }
                catch
                {
                    if (!_disposed)
                    {
                        _removeSession(_hwnd, this);
                    }

                    return;
                }
                finally
                {
                    latestGpuFrame?.Dispose();
                }

                TriggerBackgroundCpuConversionFromGpuStore();
                return;
            }

            // 未开启液态玻璃时，走原始 100ms 识别节流路径，零额外 GPU 拷贝。
            if (Interlocked.Exchange(ref _conversionPending, 1) != 0)
            {
                Volatile.Write(ref _frameArrivedWhileConverting, 1);
                return;
            }

            Direct3D11CaptureFrame? frame = null;
            var disposeToken = _disposeCts.Token;
            var ownsConversion = true;

            try
            {
                while (!_disposed)
                {
                    Volatile.Write(ref _frameArrivedWhileConverting, 0);

                    while (sender.TryGetNextFrame() is { } next)
                    {
                        frame?.Dispose();
                        frame = next;
                    }

                    if (frame is not null)
                    {
                        var remaining = GetRemainingConversionDelay();
                        if (remaining > TimeSpan.Zero)
                        {
                            await Task.Delay(remaining, disposeToken).ConfigureAwait(false);
                            if (_disposed)
                            {
                                break;
                            }

                            while (sender.TryGetNextFrame() is { } newer)
                            {
                                frame.Dispose();
                                frame = newer;
                            }
                        }

                        Volatile.Write(ref _lastFrameConversionTimestamp, Stopwatch.GetTimestamp());
                        var capturedFrame = await CreateCapturedFrameAsync(frame).ConfigureAwait(false);
                        frame.Dispose();
                        frame = null;

                        PublishCapturedFrame(capturedFrame);
                    }

                    if (Volatile.Read(ref _frameArrivedWhileConverting) != 0)
                    {
                        continue;
                    }

                    // 先释放转换权，再复查释放前后是否有新帧到达，避免新帧标记落在两者之间被遗漏。
                    ownsConversion = false;
                    Volatile.Write(ref _conversionPending, 0);
                    if (_disposed
                        || Volatile.Read(ref _frameArrivedWhileConverting) == 0
                        || Interlocked.Exchange(ref _conversionPending, 1) != 0)
                    {
                        return;
                    }

                    ownsConversion = true;
                }
            }
            catch (OperationCanceledException) when (_disposed)
            {
            }
            catch
            {
                if (!_disposed)
                {
                    _removeSession(_hwnd, this);
                }
            }
            finally
            {
                frame?.Dispose();
                if (ownsConversion)
                {
                    Volatile.Write(ref _conversionPending, 0);
                }
            }
        }

        private void TriggerBackgroundCpuConversionFromGpuStore()
        {
            var remaining = GetRemainingConversionDelay();
            if (remaining > TimeSpan.Zero)
            {
                ScheduleDeferredCpuConversion(remaining);
                return;
            }

            if (Interlocked.Exchange(ref _conversionPending, 1) != 0)
            {
                ScheduleDeferredCpuConversion(MinimumFrameConversionInterval);
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await ConvertLatestGpuBackdropFrameAsync().ConfigureAwait(false);
                }
                finally
                {
                    Volatile.Write(ref _conversionPending, 0);
                }
            }, CancellationToken.None);
        }

        private async Task ConvertLatestGpuBackdropFrameAsync()
        {
            if (_disposed || _gpuBackdropStore is null)
            {
                return;
            }

            using var sourceBitmap = await _gpuBackdropStore
                .TryCopyLatestFrameToSoftwareBitmapAsync(_hwnd)
                .ConfigureAwait(false);
            if (_disposed || sourceBitmap is null)
            {
                return;
            }

            Volatile.Write(ref _lastFrameConversionTimestamp, Stopwatch.GetTimestamp());
            var capturedFrame = ConvertSoftwareBitmapToCapturedFrame(sourceBitmap);
            PublishCapturedFrame(capturedFrame);
        }

        private void PublishCapturedFrame(CapturedFrame capturedFrame)
        {
            CapturedFrame? previousFrame = null;
            var disposeCapturedFrame = false;

            lock (_frameLock)
            {
                if (_disposed)
                {
                    disposeCapturedFrame = true;
                }
                else
                {
                    previousFrame = _latestFrame;
                    _latestFrame = capturedFrame;
                }
            }

            previousFrame?.Dispose();
            if (disposeCapturedFrame)
            {
                capturedFrame.Dispose();
                return;
            }

            try
            {
                _firstFrameReady.Set();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private TimeSpan GetRemainingConversionDelay()
        {
            lock (_frameLock)
            {
                if (_latestFrame is null)
                {
                    return TimeSpan.Zero;
                }
            }

            var lastFrameConversionTimestamp = Volatile.Read(ref _lastFrameConversionTimestamp);
            if (lastFrameConversionTimestamp == 0)
            {
                return TimeSpan.Zero;
            }

            var elapsed = Stopwatch.GetElapsedTime(lastFrameConversionTimestamp, Stopwatch.GetTimestamp());
            return elapsed < MinimumFrameConversionInterval
                ? MinimumFrameConversionInterval - elapsed
                : TimeSpan.Zero;
        }

        private void ScheduleDeferredCpuConversion(TimeSpan delay)
        {
            if (_disposed || _gpuBackdropStore is null || Interlocked.Exchange(ref _deferredCpuSyncScheduled, 1) != 0)
            {
                return;
            }

            var capturedTimestamp = Volatile.Read(ref _lastFrameConversionTimestamp);
            var token = _disposeCts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, token).ConfigureAwait(false);
                    if (_disposed || Volatile.Read(ref _lastFrameConversionTimestamp) != capturedTimestamp)
                    {
                        return;
                    }

                    if (Interlocked.Exchange(ref _conversionPending, 1) != 0)
                    {
                        return;
                    }

                    try
                    {
                        await ConvertLatestGpuBackdropFrameAsync().ConfigureAwait(false);
                    }
                    finally
                    {
                        Volatile.Write(ref _conversionPending, 0);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch
                {
                }
                finally
                {
                    Volatile.Write(ref _deferredCpuSyncScheduled, 0);
                }
            }, CancellationToken.None);
        }

        private static async Task<CapturedFrame> CreateCapturedFrameAsync(Direct3D11CaptureFrame frame)
        {
            using var sourceBitmap = await SoftwareBitmap
                .CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
                .AsTask()
                .ConfigureAwait(false);

            return ConvertSoftwareBitmapToCapturedFrame(sourceBitmap);
        }

        private static CapturedFrame ConvertSoftwareBitmapToCapturedFrame(SoftwareBitmap sourceBitmap)
        {
            SoftwareBitmap? convertedBitmap = null;
            try
            {
                var bitmap = sourceBitmap;
                if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8
                    || bitmap.BitmapAlphaMode != BitmapAlphaMode.Ignore)
                {
                    convertedBitmap = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                    bitmap = convertedBitmap;
                }

                var capturedFrame = CapturedFrame.RentBgra32(bitmap.PixelWidth, bitmap.PixelHeight);
                bitmap.CopyToBuffer(capturedFrame.Pixels.AsBuffer(0, capturedFrame.PixelByteLength));
                ForceOpaqueAlpha(capturedFrame.Pixels, capturedFrame.PixelByteLength);
                return capturedFrame;
            }
            finally
            {
                convertedBitmap?.Dispose();
            }
        }

        private static void ForceOpaqueAlpha(byte[] pixels, int pixelByteLength)
        {
            for (var i = 3; i < pixelByteLength; i += 4)
            {
                pixels[i] = 255;
            }
        }

        private static void TryDisableCaptureBorder(GraphicsCaptureSession session)
        {
            try
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)
                    || !IsBorderlessCaptureApiPresent())
                {
                    return;
                }

                if (IsBorderlessAccessAllowed())
                {
                    session.IsBorderRequired = false;
                }
            }
            catch
            {
            }
        }

        private static bool IsBorderlessCaptureApiPresent()
        {
            return ApiInformation.IsTypePresent("Windows.Graphics.Capture.GraphicsCaptureAccess")
                && ApiInformation.IsEnumNamedValuePresent(
                    "Windows.Graphics.Capture.GraphicsCaptureAccessKind",
                    nameof(GraphicsCaptureAccessKind.Borderless))
                && ApiInformation.IsPropertyPresent(
                    "Windows.Graphics.Capture.GraphicsCaptureSession",
                    nameof(GraphicsCaptureSession.IsBorderRequired));
        }

        private static bool IsBorderlessAccessAllowed()
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            {
                return false;
            }

            lock (BorderlessAccessLock)
            {
                if (_borderlessAccessStatus.HasValue)
                {
                    return _borderlessAccessStatus.Value == AppCapabilityAccessStatus.Allowed;
                }

                _borderlessAccessStatus = GraphicsCaptureAccess
                    .RequestAccessAsync(GraphicsCaptureAccessKind.Borderless)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                return _borderlessAccessStatus.Value == AppCapabilityAccessStatus.Allowed;
            }
        }
    }
}
