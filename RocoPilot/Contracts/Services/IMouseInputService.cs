namespace RocoPilot.Contracts.Services;

public interface IMouseInputService
{
    Task ClickAsync(
        IntPtr hwnd,
        int x,
        int y,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default);

    Task PressAtCurrentPositionAsync(IntPtr hwnd, int holdMs, KeyboardInputMethod method, CancellationToken token,
        int lookDownDistance = 0);

    /// <summary>仅当光标位于未被遮挡的游戏客户区内时原地单击。</summary>
    Task<bool> TryClickAtCurrentPositionAsync(IntPtr hwnd, KeyboardInputMethod method, CancellationToken token)
        => Task.FromResult(false);

    Task MoveVerticallyAsync(IntPtr hwnd, int distance, KeyboardInputMethod method, CancellationToken token);

    Task DragAsync(IntPtr hwnd, int x, int y, int endX, int endY, KeyboardInputMethod method,
        CancellationToken cancellationToken);

    Task ScrollAsync(
        IntPtr hwnd,
        int x,
        int y,
        int delta,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default);

    Task ScrollAtCurrentPositionAsync(
        IntPtr hwnd,
        int delta,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default);

    /// <summary>用真实鼠标点击窗口标题栏右上角的系统关闭按钮（×）。</summary>
    Task ClickWindowCloseButtonAsync(
        IntPtr hwnd,
        KeyboardInputMethod method = KeyboardInputMethod.SendInput,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}
