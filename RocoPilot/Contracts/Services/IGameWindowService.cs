using RocoPilot.Models.Capture;

namespace RocoPilot.Contracts.Services;

public interface IGameWindowService
{
    string TargetProcessName
    {
        get;
    }

    CaptureTargetWindow? FindGameWindow();

    bool TryBringGameWindowToForeground(CaptureTargetWindow window);

    bool IsGameWindowAlive(CaptureTargetWindow window);

    Task WaitForGameExitAsync(CaptureTargetWindow window, CancellationToken cancellationToken = default);
}
