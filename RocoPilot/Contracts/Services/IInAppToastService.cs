using Microsoft.UI.Xaml.Controls;

namespace RocoPilot.Contracts.Services;

public sealed record InAppToastItem(
    Guid Id,
    InfoBarSeverity Severity,
    string Title,
    string Message,
    TimeSpan Duration);

public interface IInAppToastService
{
    event EventHandler<InAppToastItem>? ToastRequested;

    event EventHandler<Guid>? ToastDismissRequested;

    Guid Show(
        InfoBarSeverity severity,
        string title,
        string message,
        TimeSpan? duration = null);

    void Dismiss(Guid id);
}
