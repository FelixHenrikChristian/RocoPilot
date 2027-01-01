using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RocoPilot.Contracts.Services;

using InterceptionInput = InputInterceptorNS.InputInterceptor;
using InterceptionMouseFilter = InputInterceptorNS.MouseFilter;
using InterceptionMouseHook = InputInterceptorNS.MouseHook;
using InterceptionMouseState = InputInterceptorNS.MouseState;

namespace RocoPilot.Services;

public sealed class MouseInputService(
    IKeyboardInputService keyboardInputService,
    ILogger<MouseInputService>? logger = null) : IMouseInputService, IDisposable
{
    private readonly ILogger _logger = logger ?? NullLogger<MouseInputService>.Instance;

    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventWheel = 0x0800;

    private readonly SemaphoreSlim _inputGate = new(1, 1);
    private readonly object _interceptionSyncRoot = new();
    private InterceptionMouseHook? _mouseHook;

    public Task ClickAsync(
        IntPtr hwnd,
        int x,
        int y,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("鼠标点击 ({X},{Y})（{Method}）", x, y, method);
        return PressAsync(hwnd, new WindowPoint { X = x, Y = y }, null, 50, method, cancellationToken);
    }

    public Task DragAsync(IntPtr hwnd, int x, int y, int endX, int endY, KeyboardInputMethod method,
        CancellationToken cancellationToken)
    {
        _logger.LogDebug("鼠标拖动 ({X},{Y}) → ({EndX},{EndY})（{Method}）", x, y, endX, endY, method);
        return PressAsync(hwnd, new WindowPoint { X = x, Y = y }, new WindowPoint { X = endX, Y = endY }, 50, method, cancellationToken);
    }

    public Task PressAtCurrentPositionAsync(IntPtr hwnd, int holdMs, KeyboardInputMethod method, CancellationToken token,
        int lookDownDistance = 0)
    {
        _logger.LogDebug("鼠标在当前位置按住 {HoldMs} ms（{Method}），向下移动 {Distance}", holdMs, method, lookDownDistance);
        return PressAsync(hwnd, null, null, holdMs, method, token, lookDownDistance);
    }

    public async Task MoveVerticallyAsync(IntPtr hwnd, int distance, KeyboardInputMethod method, CancellationToken token)
    {
        await _inputGate.WaitAsync(token);
        try
        {
            MoveVertically(GetMouseHook(method), hwnd, distance);
        }
        finally
        {
            _inputGate.Release();
        }
    }

    private void MoveVertically(InterceptionMouseHook? hook, IntPtr hwnd, int distance)
    {
        EnsureForeground(hwnd);
        if (hook is null)
        {
            var input = new InputEnvelope { Type = 0, Mouse = new MouseInput { Flags = MouseEventMove, Y = distance } };
            if (SendInput(1, [input], Marshal.SizeOf<InputEnvelope>()) != 1)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return;
        }
        var stroke = new InputInterceptorNS.Stroke();
        stroke.Mouse.Y = distance;
        lock (_interceptionSyncRoot)
        {
            var device = hook.Device == -1 ? hook.RandomDevice : hook.Device;
            if (InterceptionInput.Send(hook.Context, device, ref stroke, 1) != 1)
                throw new InvalidOperationException("Interception 视角移动失败。");
        }
    }

    public Task<bool> TryClickAtCurrentPositionAsync(IntPtr hwnd, KeyboardInputMethod method, CancellationToken token)
        => PressAsync(hwnd, null, null, 50, method, token, requireClientPosition: true);

    private async Task<bool> PressAsync(IntPtr hwnd, WindowPoint? start, WindowPoint? end, int holdMs, KeyboardInputMethod method,
        CancellationToken cancellationToken, int lookDownDistance = 0, bool requireClientPosition = false)
    {
        await _inputGate.WaitAsync(cancellationToken);
        try
        {
            var hook = GetMouseHook(method);
            if (start is { } point)
            {
                MoveCursorToClientPoint(hook, hwnd, point.X, point.Y);
                await Task.Delay(50, cancellationToken);
            }
            EnsureForeground(hwnd);
            cancellationToken.ThrowIfCancellationRequested();
            if (requireClientPosition && !IsCursorOverClient(hwnd)) return false;
            SendMouseInput(hook, MouseEventLeftDown, InterceptionMouseState.LeftButtonDown);
            try
            {
                if (lookDownDistance > 0)
                {
                    // 等长按瞄准的镜头拉近后，再分次向下移动。剩余按住时间留给镜头跟上。
                    var aimDelay = holdMs / 2;
                    await Task.Delay(aimDelay, cancellationToken);
                    holdMs -= aimDelay;
                    const int maxStepDistance = 120;
                    var stepCount = (lookDownDistance - 1) / maxStepDistance + 1;
                    var moveInterval = holdMs / stepCount / 2;
                    for (var remaining = lookDownDistance; remaining > 0; remaining -= maxStepDistance)
                    {
                        MoveVertically(hook, hwnd, Math.Min(remaining, maxStepDistance));
                        await Task.Delay(moveInterval, cancellationToken);
                        holdMs -= moveInterval;
                    }
                }
                await Task.Delay(holdMs, cancellationToken);
                if (end is { } target && start is { X: var x, Y: var y })
                {
                    const int steps = 5;
                    for (var i = 1; i <= steps; i++)
                    {
                        MoveCursorToClientPoint(hook, hwnd, x + (target.X - x) * i / steps, y + (target.Y - y) * i / steps);
                        await Task.Delay(80, cancellationToken);
                    }
                }
            }
            finally
            {
                SendMouseInput(hook, MouseEventLeftUp, InterceptionMouseState.LeftButtonUp);
            }
            return true;
        }
        finally
        {
            _inputGate.Release();
        }
    }

    private static bool IsCursorOverClient(IntPtr hwnd)
    {
        return GetCursorPos(out var point)
            && GetAncestor(WindowFromPoint(point), 2) == GetAncestor(hwnd, 2)
            && ScreenToClient(hwnd, ref point)
            && GetClientRect(hwnd, out var bounds)
            && point.X >= 0 && point.X < bounds.Right && point.Y >= 0 && point.Y < bounds.Bottom;
    }

    public Task ScrollAsync(
        IntPtr hwnd,
        int x,
        int y,
        int delta,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("鼠标滚轮 {Delta}，位置 ({X},{Y})（{Method}）", delta, x, y, method);
        return ScrollCoreAsync(hwnd, delta, method, new WindowPoint { X = x, Y = y }, cancellationToken);
    }

    public Task ScrollAtCurrentPositionAsync(
        IntPtr hwnd,
        int delta,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("鼠标滚轮 {Delta}，当前位置（{Method}）", delta, method);
        return ScrollCoreAsync(hwnd, delta, method, null, cancellationToken);
    }

    private async Task ScrollCoreAsync(
        IntPtr hwnd,
        int delta,
        KeyboardInputMethod method,
        WindowPoint? point,
        CancellationToken cancellationToken)
    {
        if (delta is < short.MinValue or > short.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(delta));
        }

        await _inputGate.WaitAsync(cancellationToken);
        try
        {
            var hook = GetMouseHook(method);
            if (point is { } clientPoint)
            {
                MoveCursorToClientPoint(hook, hwnd, clientPoint.X, clientPoint.Y);
                // 等游戏完成鼠标悬停更新，避免滚动仍落在上一次的奖励栏。
                await Task.Delay(50, cancellationToken);
            }

            EnsureForeground(hwnd);
            SendMouseInput(hook, MouseEventWheel, InterceptionMouseState.ScrollVertical, (short)delta);
        }
        finally
        {
            _inputGate.Release();
        }
    }

    public void Dispose()
    {
        lock (_interceptionSyncRoot)
        {
            _mouseHook?.Dispose();
            _mouseHook = null;
        }
    }

    public async Task ClickWindowCloseButtonAsync(
        IntPtr hwnd,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default)
    {
        await _inputGate.WaitAsync(cancellationToken);
        try
        {
            var hook = GetMouseHook(method);
            EnsureForeground(hwnd);
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                throw new InvalidOperationException("目标窗口不可见。");
            }

            var previousContext = SetThreadDpiAwarenessContext(new IntPtr(-4));
            WindowPoint point;
            try
            {
                point = GetCloseButtonScreenPoint(hwnd);
                _logger.LogDebug("点击窗口关闭按钮，屏幕 ({X},{Y})（{Method}）", point.X, point.Y, method);
                MoveCursorToScreenPoint(hook, hwnd, point);
            }
            finally
            {
                if (previousContext != IntPtr.Zero)
                {
                    _ = SetThreadDpiAwarenessContext(previousContext);
                }
            }

            await Task.Delay(50, cancellationToken);
            EnsureForeground(hwnd);
            SendMouseInput(hook, MouseEventLeftDown, InterceptionMouseState.LeftButtonDown);
            try
            {
                await Task.Delay(50, cancellationToken);
            }
            finally
            {
                SendMouseInput(hook, MouseEventLeftUp, InterceptionMouseState.LeftButtonUp);
            }
        }
        finally
        {
            _inputGate.Release();
        }
    }

    // 调用方须已切到物理像素 DPI 上下文。优先取 DWM 报告的标题栏按钮区，关闭按钮始终在最右侧。
    private static WindowPoint GetCloseButtonScreenPoint(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var windowRect))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        if (DwmGetWindowAttribute(hwnd, DwmwaCaptionButtonBounds, out var buttons, Marshal.SizeOf<WindowRect>()) == 0
            && buttons.Right > buttons.Left
            && buttons.Bottom > buttons.Top)
        {
            var height = buttons.Bottom - buttons.Top;
            var inset = Math.Min((int)Math.Round(height * 0.7), Math.Max(2, (buttons.Right - buttons.Left) / 2));
            return new WindowPoint
            {
                X = windowRect.Left + buttons.Right - inset,
                Y = windowRect.Top + buttons.Top + height / 2
            };
        }

        var clientOrigin = new WindowPoint();
        if (!GetClientRect(hwnd, out var clientRect) || !ClientToScreen(hwnd, ref clientOrigin))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var captionHeight = clientOrigin.Y - windowRect.Top;
        if (captionHeight < 8)
        {
            throw new InvalidOperationException("窗口没有标题栏，无法点击关闭按钮。");
        }

        return new WindowPoint
        {
            X = clientOrigin.X + clientRect.Right - (int)Math.Round(captionHeight * 0.7),
            Y = windowRect.Top + captionHeight / 2
        };
    }

    private InterceptionMouseHook? GetMouseHook(KeyboardInputMethod method)
    {
        if (method is KeyboardInputMethod.PostMessage or KeyboardInputMethod.SendInput)
        {
            return null;
        }

        if (method != KeyboardInputMethod.Interception)
        {
            throw new InvalidOperationException($"不支持的鼠标输入方式：{method}");
        }

        lock (_interceptionSyncRoot)
        {
            if (_mouseHook?.CanSimulateInput == true)
            {
                return _mouseHook;
            }

            _mouseHook?.Dispose();
            _mouseHook = null;
            if (!InterceptionInput.CheckDriverInstalled())
            {
                throw new InvalidOperationException("Interception 驱动未安装或尚未重启。请先安装驱动并重启电脑。");
            }

            if (InterceptionInput.Disposed && !InterceptionInput.Initialize())
            {
                throw new InvalidOperationException("Interception 初始化失败。请确认安装驱动后已重启电脑。");
            }

            var hook = new InterceptionMouseHook(InterceptionMouseFilter.None);
            if (!hook.CanSimulateInput)
            {
                hook.Dispose();
                throw new InvalidOperationException("Interception 未找到可用鼠标设备。请移动鼠标后重试。");
            }

            _mouseHook = hook;
            return hook;
        }
    }

    private void SendMouseInput(InterceptionMouseHook? hook, uint flags, InterceptionMouseState state, short delta = 0)
    {
        if (hook is not null)
        {
            lock (_interceptionSyncRoot)
            {
                if (!hook.SetMouseState(state, delta))
                {
                    throw new InvalidOperationException("Interception 鼠标输入发送失败。");
                }
            }

            return;
        }

        var inputs = new[]
        {
            new InputEnvelope
            {
                Type = 0,
                Mouse = new MouseInput { Flags = flags, MouseData = unchecked((uint)delta) }
            }
        };
        if (SendInput(1, inputs, Marshal.SizeOf<InputEnvelope>()) != 1)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private void EnsureForeground(IntPtr hwnd)
    {
        if (!keyboardInputService.IsWindowForeground(hwnd))
        {
            throw new InvalidOperationException("目标游戏窗口未处于前台，鼠标输入已取消。");
        }
    }

    private void MoveCursorToClientPoint(InterceptionMouseHook? hook, IntPtr hwnd, int x, int y)
    {
        EnsureForeground(hwnd);
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
        {
            throw new InvalidOperationException("目标游戏窗口不可见。");
        }

        // 截图坐标是物理客户区像素；此上下文必须在同一线程同步恢复。
        var previousContext = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            if (!GetClientRect(hwnd, out var bounds))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            if (x < 0 || y < 0 || x >= bounds.Right || y >= bounds.Bottom)
            {
                throw new ArgumentOutOfRangeException(nameof(x), "鼠标位置超出游戏客户区。");
            }

            var point = new WindowPoint { X = x, Y = y };
            if (!ClientToScreen(hwnd, ref point))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            MoveCursorToScreenPoint(hook, hwnd, point);
        }
        finally
        {
            if (previousContext != IntPtr.Zero)
            {
                _ = SetThreadDpiAwarenessContext(previousContext);
            }
        }
    }

    // 调用方须已切到物理像素 DPI 上下文。
    private void MoveCursorToScreenPoint(InterceptionMouseHook? hook, IntPtr hwnd, WindowPoint point)
    {
            if (GetAncestor(WindowFromPoint(point), 2) != GetAncestor(hwnd, 2))
            {
                throw new InvalidOperationException("鼠标目标位置被其他窗口遮挡，请切回游戏后重试。");
            }

            if (hook is null)
            {
                if (!SetCursorPos(point.X, point.Y))
                    throw new InvalidOperationException($"Windows 无法移动鼠标至屏幕 ({point.X}, {point.Y})。请检查游戏与助手的运行权限。");
            }
            else
            {
                // 库内的绝对移动只映射主屏。驱动使用虚拟桌面坐标才能覆盖副屏和负坐标。
                var stroke = new InputInterceptorNS.Stroke();
                stroke.Mouse.Flags = InputInterceptorNS.MouseFlags.MoveAbsolute | InputInterceptorNS.MouseFlags.VirtualDesktop;
                stroke.Mouse.X = AbsoluteCoordinate(point.X, GetSystemMetrics(76), GetSystemMetrics(78));
                stroke.Mouse.Y = AbsoluteCoordinate(point.Y, GetSystemMetrics(77), GetSystemMetrics(79));
                lock (_interceptionSyncRoot)
                {
                    var device = hook.Device == -1 ? hook.RandomDevice : hook.Device;
                    if (InterceptionInput.Send(hook.Context, device, ref stroke, 1) != 1)
                        throw new InvalidOperationException("Interception 鼠标移动发送失败。");
                }
            }

            var timer = Stopwatch.StartNew();
            WindowPoint actual;
            do
            {
                if (!GetCursorPos(out actual)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (actual.X == point.X && actual.Y == point.Y) return;
                Thread.Sleep(5);
            } while (timer.ElapsedMilliseconds < 150);
            throw new InvalidOperationException($"鼠标未到达目标：屏幕 ({point.X}, {point.Y})，实际 ({actual.X}, {actual.Y})。");
    }

    private static int AbsoluteCoordinate(int coordinate, int origin, int span)
        => Math.Clamp((int)((coordinate - origin + 0.5) * 65536 / span), 0, 65535);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, InputEnvelope[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hwnd, out WindowRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out WindowRect value, int size);

    private const int DwmwaCaptionButtonBounds = 5;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ClientToScreen(IntPtr hwnd, ref WindowPoint point);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hwnd, ref WindowPoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(WindowPoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out WindowPoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputEnvelope
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }
}
