using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Models.Capture;

namespace RocoPilot.Services;

public sealed class GameWindowService : IGameWindowService
{
    private const int SwRestore = 9;
    private const int SwShow = 5;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private const uint ProcessSynchronize = 0x00100000;
    private const int WindowAlivePollIntervalMs = 250;
    private const int WindowAlivePollIntervalWithHandleMs = 500;
    private const int ProcessAliveCheckTicks = 4;
    private static readonly IntPtr HwndTop = IntPtr.Zero;

    private const string TargetProcessNameWithoutExtension = "NRC-Win64-Shipping";

    private readonly IWindowEnumerationService _windowEnumerationService;

    public string TargetProcessName => $"{TargetProcessNameWithoutExtension}.exe";

    public GameWindowService(IWindowEnumerationService windowEnumerationService)
    {
        _windowEnumerationService = windowEnumerationService;
    }

    public CaptureTargetWindow? FindGameWindow()
    {
        return _windowEnumerationService
            .GetVisibleWindows()
            .Where(IsTargetProcessWindow)
            .OrderByDescending(window => window.Width * window.Height)
            .FirstOrDefault();
    }

    public bool TryBringGameWindowToForeground(CaptureTargetWindow window)
    {
        var hwnd = window.Hwnd;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            return false;
        }

        _ = ShowWindow(hwnd, IsIconic(hwnd) ? SwRestore : SwShow);
        _ = SetWindowPos(
            hwnd,
            HwndTop,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpShowWindow);
        _ = BringWindowToTop(hwnd);
        _ = SetForegroundWindow(hwnd);

        return IsForegroundWindowForSameProcess(hwnd);
    }

    public bool IsGameWindowAlive(CaptureTargetWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (window.Hwnd == IntPtr.Zero && window.ProcessId <= 0)
        {
            return false;
        }

        if (!IsWindowHandleAlive(window))
        {
            return false;
        }

        if (window.ProcessId > 0 && !IsProcessAlive(window.ProcessId, window.ProcessName))
        {
            return false;
        }

        return true;
    }

    public async Task WaitForGameExitAsync(CaptureTargetWindow window, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (window.Hwnd == IntPtr.Zero && window.ProcessId <= 0)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!IsGameWindowAlive(window))
        {
            return;
        }

        ProcessExitWaitHandle? processWaitHandle = null;
        RegisteredWaitHandle? registeredWait = null;
        TaskCompletionSource? processExited = null;

        try
        {
            if (window.ProcessId > 0)
            {
                var rawHandle = OpenProcess(ProcessSynchronize, inheritHandle: false, (uint)window.ProcessId);
                if (rawHandle != IntPtr.Zero && rawHandle != new IntPtr(-1))
                {
                    processWaitHandle = new ProcessExitWaitHandle(new SafeWaitHandle(rawHandle, ownsHandle: true));
                    processExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    registeredWait = ThreadPool.RegisterWaitForSingleObject(
                        processWaitHandle,
                        static (state, _) => ((TaskCompletionSource)state!).TrySetResult(),
                        processExited,
                        Timeout.Infinite,
                        executeOnlyOnce: true);

                    // 打开句柄后再次确认，避免在 OpenProcess 前进程已退出且 PID 被复用。
                    if (!IsGameWindowAlive(window))
                    {
                        return;
                    }
                }
            }

            var pollInterval = TimeSpan.FromMilliseconds(processExited is not null
                ? WindowAlivePollIntervalWithHandleMs
                : WindowAlivePollIntervalMs);
            var pollCount = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                if (processExited is not null)
                {
                    try
                    {
                        await processExited.Task.WaitAsync(pollInterval, cancellationToken).ConfigureAwait(false);
                        return;
                    }
                    catch (TimeoutException)
                    {
                    }
                }
                else
                {
                    await Task.Delay(pollInterval, cancellationToken).ConfigureAwait(false);
                }

                if (!IsWindowHandleAlive(window))
                {
                    return;
                }

                pollCount++;
                var shouldCheckProcess = processExited is null
                    && window.ProcessId > 0
                    && (window.Hwnd == IntPtr.Zero || pollCount % ProcessAliveCheckTicks == 0);
                if (shouldCheckProcess && !IsProcessAlive(window.ProcessId, window.ProcessName))
                {
                    return;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            registeredWait?.Unregister(null);
            processWaitHandle?.Dispose();
        }
    }

    private static bool IsWindowHandleAlive(CaptureTargetWindow window)
    {
        if (window.Hwnd == IntPtr.Zero)
        {
            return true;
        }

        if (!IsWindow(window.Hwnd))
        {
            return false;
        }

        if (window.ProcessId > 0)
        {
            _ = GetWindowThreadProcessId(window.Hwnd, out var ownerProcessId);
            if (ownerProcessId != (uint)window.ProcessId)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsProcessAlive(int processId, string? expectedProcessName)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!string.IsNullOrWhiteSpace(expectedProcessName))
            {
                var expected = Path.GetFileNameWithoutExtension(expectedProcessName);
                var actual = Path.GetFileNameWithoutExtension(process.ProcessName);
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            // 游戏以更高权限运行或受反作弊保护时可能拒绝查询退出状态；
            // GetProcessById 已确认进程仍在进程表中，交由窗口句柄检测兜底。
            return true;
        }
    }

    private sealed class ProcessExitWaitHandle : WaitHandle
    {
        public ProcessExitWaitHandle(SafeWaitHandle handle)
        {
            SafeWaitHandle = handle;
        }
    }

    private static bool IsTargetProcessWindow(CaptureTargetWindow window)
    {
        if (string.IsNullOrWhiteSpace(window.ProcessName))
        {
            return false;
        }

        var processNameWithoutExtension = Path.GetFileNameWithoutExtension(window.ProcessName);
        return string.Equals(
            processNameWithoutExtension,
            TargetProcessNameWithoutExtension,
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsForegroundWindowForSameProcess(IntPtr hwnd)
    {
        var foregroundWindow = GetForegroundWindow();
        if (foregroundWindow == IntPtr.Zero)
        {
            return false;
        }

        if (foregroundWindow == hwnd)
        {
            return true;
        }

        _ = GetWindowThreadProcessId(hwnd, out var targetProcessId);
        if (targetProcessId == 0)
        {
            return false;
        }

        _ = GetWindowThreadProcessId(foregroundWindow, out var foregroundProcessId);
        return foregroundProcessId != 0 && foregroundProcessId == targetProcessId;
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr hwndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);
}
