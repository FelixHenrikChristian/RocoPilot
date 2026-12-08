namespace RocoPilot.Models.Runtime;

public enum RuntimeStopReason
{
    None,
    Manual,
    GameExited
}

public sealed class RuntimeTaskStateChangedEventArgs(
    bool isRunning,
    RuntimeStopReason stopReason = RuntimeStopReason.None) : EventArgs
{
    public bool IsRunning { get; } = isRunning;

    public RuntimeStopReason StopReason { get; } = stopReason;
}
