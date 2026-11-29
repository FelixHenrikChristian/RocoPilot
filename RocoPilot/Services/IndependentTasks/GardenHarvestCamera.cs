using RocoPilot.Contracts.Services;

namespace RocoPilot.Services.IndependentTasks;

internal sealed class GardenHarvestCamera(IMouseInputService mouse, nint hwnd, KeyboardInputMethod method)
{
    public const int LookDownDistance = 960;
    private const int AimHoldMs = 1800;
    private const int RestoreStepDistance = 120;
    private const int RestoreMoveIntervalMs = 55;
    public const int RecallSettleMs = 1550;

    private int _remainingRaiseDistance;

    public async Task ThrowAsync(CancellationToken token)
    {
        await mouse.PressAtCurrentPositionAsync(hwnd, AimHoldMs, method, token, lookDownDistance: LookDownDistance);
        _remainingRaiseDistance = LookDownDistance;
    }

    public Task RecallAsync(CancellationToken token) => mouse.PressAtCurrentPositionAsync(hwnd, 80, method, token);

    public async Task RestoreAsync(CancellationToken token)
    {
        while (_remainingRaiseDistance > 0)
        {
            var distance = Math.Min(_remainingRaiseDistance, RestoreStepDistance);
            await mouse.MoveVerticallyAsync(hwnd, -distance, method, token);
            // 切出游戏后接着抬剩余的距离，已发送的移动不再重复。
            _remainingRaiseDistance -= distance;
            await Task.Delay(RestoreMoveIntervalMs, token);
        }
    }
}
