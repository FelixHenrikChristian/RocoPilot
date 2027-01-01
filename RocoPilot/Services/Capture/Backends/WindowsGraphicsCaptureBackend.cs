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
    private static readonly TimeSpan SessionOperationTimeout = TimeSpan.FromSeconds(3);
    private readonly ILogger _logger = logger ?? NullLogger<WindowsGraphicsCaptureBackend>.Instance;
    private readonly OverlayBackdropGpuStore? _gpuBackdropStore = gpuBackdropStore;

    // 截图每秒约 10 次，同一种故障不逐次记录。
    private readonly RepeatedFailureGate _captureFailures = new(TimeSpan.FromSeconds(30));

    // 只把会话的创建和关闭排到同一个后台线程。取帧、等待首帧和转换都不占用这个线程。
    private readonly Dictionary<IntPtr, Task<CaptureSessionState>> _sessions = new();
    private readonly BlockingCollection<Action> _sessionWork = new();
    private Thread? _sessionThread;

    private IDirect3DDevice? _ownedDevice;
    private volatile bool _disposed;

    public CaptureMethod Method => CaptureMethod.WindowsGraphicsCapture;

    public CapturedFrame? Capture(CaptureTargetWindow targetWindow)
    {
        if (_disposed || targetWindow.Hwnd == IntPtr.Zero || !GraphicsCaptureSession.IsSupported())
        {
            return null;
        }

        try
        {
            // 系统关闭上次会话时也可能阻塞，不能让下一次启动无限等待。
            var session = GetOrCreateSession(targetWindow.Hwnd)
                .WaitAsync(SessionOperationTimeout)
                .GetAwaiter().GetResult();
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
            RemoveSession(targetWindow.Hwnd);
            _gpuBackdropStore?.ClearWindow(targetWindow.Hwnd);
        }
    }

    public void Dispose()
    {
        lock (_sessions)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var session in _sessions.Values)
            {
                QueueClose(session);
            }

            _sessions.Clear();
            if (_sessionThread is null)
            {
                _sessionWork.Dispose();
                return;
            }

            _sessionWork.Add(() => _ownedDevice?.Dispose());
            _sessionWork.CompleteAdding();
        }

        if (!_sessionThread.Join(SessionOperationTimeout))
        {
            _logger.LogWarning("等待 Windows Graphics Capture 线程退出超时，将在后台继续释放资源");
        }
    }

    private Task<CaptureSessionState> GetOrCreateSession(IntPtr hwnd)
    {
        lock (_sessions)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_sessions.TryGetValue(hwnd, out var existing))
            {
                return existing;
            }

            if (_sessionThread is null)
            {
                var thread = new Thread(ProcessSessionWork) { IsBackground = true, Name = "RocoPilot WGC" };
                thread.Start();
                _sessionThread = thread;
            }

            var ready = new TaskCompletionSource<CaptureSessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
            _sessions.Add(hwnd, ready.Task);
            _sessionWork.Add(() => CreateSession(hwnd, ready));
            return ready.Task;
        }
    }

    private void CreateSession(IntPtr hwnd, TaskCompletionSource<CaptureSessionState> ready)
    {
        // 上次关闭耗时较长时，排队中的请求可能已经超时并释放。
        lock (_sessions)
        {
            if (!_sessions.TryGetValue(hwnd, out var current) || current != ready.Task)
            {
                ready.SetCanceled();
                return;
            }
        }

        try
        {
            var device = _gpuBackdropStore?.TryGetSharedDirect3DDevice();
            if (device is null)
            {
                device = _ownedDevice ??= Direct3D11DeviceFactory.CreateDevice();
            }

            ready.SetResult(new CaptureSessionState(hwnd, device, _gpuBackdropStore,
                () => RemoveSession(hwnd, ready.Task)));
        }
        catch (Exception ex)
        {
            RemoveSession(hwnd, ready.Task);
            ready.SetException(ex);
        }
    }

    private void RemoveSession(IntPtr hwnd, Task<CaptureSessionState>? expected = null)
    {
        lock (_sessions)
        {
            // 旧窗口的延迟回调不能关闭同一 HWND 上已重建的会话。
            if (!_sessions.TryGetValue(hwnd, out var current)
                || (expected is not null && current != expected))
            {
                return;
            }

            _sessions.Remove(hwnd);
            QueueClose(current);
        }
    }

    private void QueueClose(Task<CaptureSessionState> session)
    {
        // 与创建按顺序入队，界面线程和 WGC 回调都不等待系统关闭会话。
        _sessionWork.Add(() =>
        {
            if (session.IsCompletedSuccessfully)
            {
                session.Result.Dispose();
            }
        });
    }

    private void ProcessSessionWork()
    {
        using var queue = _sessionWork;
        foreach (var work in queue.GetConsumingEnumerable())
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "释放 Windows Graphics Capture 资源失败");
            }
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
        private readonly Action _removeSession;
        private readonly Direct3D11CaptureFramePool _framePool;
        private readonly GraphicsCaptureItem _item;
        private readonly GraphicsCaptureSession _session;
        private readonly ManualResetEventSlim _firstFrameReady = new(false);
        private readonly CancellationTokenSource _disposeCts = new();
        private readonly object _frameLock = new();
        private readonly object _pendingCpuFrameLock = new();

        private CapturedFrame? _latestFrame;
        private Direct3D11CaptureFrame? _pendingStaticCpuFrame;
        private int _conversionPending;
        private int _frameArrivedWhileConverting;
        private int _deferredCpuSyncScheduled;
        private long _lastFrameConversionTimestamp;
        private volatile bool _disposed;

        public CaptureSessionState(
            IntPtr hwnd,
            IDirect3DDevice device,
            OverlayBackdropGpuStore? gpuBackdropStore,
            Action removeSession)
        {
            _hwnd = hwnd;
            _gpuBackdropStore = gpuBackdropStore;
            _removeSession = removeSession;
            _item = GraphicsCaptureItemInterop.CreateForWindow(hwnd);

            // 4 帧缓冲池：保障 1 帧供后台异步 CPU 识别回读、1 帧保留静态尾帧兜底、
            // 其余 2 帧供 WGC 写入与 60 FPS GPU 局部 ROI 拷贝，彼此互不饥饿阻塞。
            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                device,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                4,
                _item.Size);

            try
            {
                _session = _framePool.CreateCaptureSession(_item);
                _framePool.FrameArrived += FramePool_FrameArrived;
                _item.Closed += Item_Closed;

                // 点击后光标可能停在下一步按钮上，识别帧不应包含遮挡文字的系统光标。
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                    _session.IsCursorCaptureEnabled = false;
                TryDisableCaptureBorder(_session);
                _session.StartCapture();
            }
            catch
            {
                Dispose();
                throw;
            }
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
            CapturedFrame? latestFrame;
            lock (_frameLock)
            {
                latestFrame = _latestFrame;
                _latestFrame = null;
            }

            // 按声明的逆序关闭，即使系统关闭会话时抛错，也要归还帧池和缓存帧。
            using var ready = _firstFrameReady;
            using var latest = latestFrame;
            using var pool = _framePool;
            using var session = _session;
            using var pending = TakePendingStaticCpuFrame();
            _framePool.FrameArrived -= FramePool_FrameArrived;
            _item.Closed -= Item_Closed;
        }

        private void Item_Closed(GraphicsCaptureItem sender, object args)
        {
            _removeSession();
        }

        private async void FramePool_FrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            if (_disposed)
            {
                return;
            }

            // 液态玻璃开启时，GPU 折射帧流与 CPU 识别回读双向解耦：
            // 1. CPU 识别（P0）直接读取原始 WGC Direct3D11CaptureFrame，与 OverlayBackdropGpuStore 零依赖；
            // 2. GPU 液态玻璃只做亚毫秒级局部 ROI 拷贝，异常被隔离且绝不会中断 WGC 会话或识别帧更新。
            if (_gpuBackdropStore?.HasActiveConsumers(_hwnd) == true)
            {
                Direct3D11CaptureFrame? latestRawFrame = null;
                try
                {
                    while (sender.TryGetNextFrame() is { } next)
                    {
                        latestRawFrame?.Dispose();
                        latestRawFrame = next;
                    }
                }
                catch
                {
                    latestRawFrame?.Dispose();
                    if (!_disposed)
                    {
                        _removeSession();
                    }

                    return;
                }

                if (latestRawFrame is null)
                {
                    return;
                }

                if (_disposed)
                {
                    latestRawFrame.Dispose();
                    return;
                }

                try
                {
                    _gpuBackdropStore.PublishSurface(
                        _hwnd,
                        latestRawFrame.Surface,
                        latestRawFrame.ContentSize.Width,
                        latestRawFrame.ContentSize.Height);
                }
                catch
                {
                    // GPU 液态玻璃渲染异常必须彻底隔离，绝不影响 P0 CPU 识别链路。
                }

                DispatchCpuConversionFromRawFrame(latestRawFrame);
                return;
            }

            // 未开启液态玻璃时，走原始 100ms 识别节流路径，零额外 GPU 拷贝。
            if (Interlocked.Exchange(ref _conversionPending, 1) != 0)
            {
                Volatile.Write(ref _frameArrivedWhileConverting, 1);
                return;
            }

            DisposePendingStaticCpuFrame();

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
                    _removeSession();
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

        private void DispatchCpuConversionFromRawFrame(Direct3D11CaptureFrame frame)
        {
            if (_disposed)
            {
                frame.Dispose();
                return;
            }

            var remaining = GetRemainingConversionDelay();
            if (remaining <= TimeSpan.Zero && Interlocked.Exchange(ref _conversionPending, 1) == 0)
            {
                // 已有更新的原始帧即将立即转换，清理旧的静态兜底帧并直接消费当前帧。
                DisposePendingStaticCpuFrame();
                StartDirectCpuConversion(frame);
                return;
            }

            // 未满 100ms 识别间隔或上一次 CPU 回读仍在进行：仅保留最新 1 帧作为静态尾帧兜底，
            // 旧帧立即归还给帧池，并在剩余间隔结束后自动转换，避免静止画面丢失尾帧。
            StorePendingStaticCpuFrame(frame);
            ScheduleDeferredRawCpuConversion(remaining > TimeSpan.Zero ? remaining : MinimumFrameConversionInterval);
        }

        private void StartDirectCpuConversion(Direct3D11CaptureFrame frame)
        {
            Volatile.Write(ref _lastFrameConversionTimestamp, Stopwatch.GetTimestamp());
            _ = Task.Run(async () =>
            {
                try
                {
                    using (frame)
                    {
                        if (_disposed)
                        {
                            return;
                        }

                        var capturedFrame = await CreateCapturedFrameAsync(frame).ConfigureAwait(false);
                        PublishCapturedFrame(capturedFrame);
                    }
                }
                catch
                {
                    // 单帧回读失败不影响后续帧；若窗口真正关闭由 Item_Closed 处理。
                }
                finally
                {
                    Volatile.Write(ref _conversionPending, 0);
                    TryPumpPendingStaticCpuFrame();
                }
            }, CancellationToken.None);
        }

        private void StorePendingStaticCpuFrame(Direct3D11CaptureFrame frame)
        {
            Direct3D11CaptureFrame? previous = null;
            var accepted = false;
            lock (_pendingCpuFrameLock)
            {
                if (!_disposed)
                {
                    previous = _pendingStaticCpuFrame;
                    _pendingStaticCpuFrame = frame;
                    accepted = true;
                }
            }

            previous?.Dispose();
            if (!accepted)
            {
                frame.Dispose();
            }
        }

        private Direct3D11CaptureFrame? TakePendingStaticCpuFrame()
        {
            lock (_pendingCpuFrameLock)
            {
                var frame = _pendingStaticCpuFrame;
                _pendingStaticCpuFrame = null;
                return frame;
            }
        }

        private bool HasPendingStaticCpuFrame()
        {
            lock (_pendingCpuFrameLock)
            {
                return !_disposed && _pendingStaticCpuFrame is not null;
            }
        }

        private void DisposePendingStaticCpuFrame()
        {
            TakePendingStaticCpuFrame()?.Dispose();
        }

        private void TryPumpPendingStaticCpuFrame()
        {
            if (_disposed)
            {
                return;
            }

            if (!HasPendingStaticCpuFrame())
            {
                // 若在刚关闭液态玻璃的一瞬间有帧到达被标记为 _frameArrivedWhileConverting，顺手排空帧池兜底。
                if (Interlocked.Exchange(ref _frameArrivedWhileConverting, 0) != 0)
                {
                    Direct3D11CaptureFrame? drained = null;
                    try
                    {
                        while (_framePool.TryGetNextFrame() is { } next)
                        {
                            drained?.Dispose();
                            drained = next;
                        }
                    }
                    catch
                    {
                        drained?.Dispose();
                        return;
                    }

                    if (drained is not null)
                    {
                        DispatchCpuConversionFromRawFrame(drained);
                    }
                }

                return;
            }

            var remaining = GetRemainingConversionDelay();
            if (remaining > TimeSpan.Zero)
            {
                ScheduleDeferredRawCpuConversion(remaining);
                return;
            }

            if (Interlocked.Exchange(ref _conversionPending, 1) != 0)
            {
                return;
            }

            var pendingFrame = TakePendingStaticCpuFrame();
            if (pendingFrame is null || _disposed)
            {
                pendingFrame?.Dispose();
                Volatile.Write(ref _conversionPending, 0);
                return;
            }

            StartDirectCpuConversion(pendingFrame);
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

        private void ScheduleDeferredRawCpuConversion(TimeSpan delay)
        {
            if (_disposed || Interlocked.Exchange(ref _deferredCpuSyncScheduled, 1) != 0)
            {
                return;
            }

            var token = _disposeCts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    Volatile.Write(ref _deferredCpuSyncScheduled, 0);
                }

                if (!_disposed)
                {
                    TryPumpPendingStaticCpuFrame();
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
