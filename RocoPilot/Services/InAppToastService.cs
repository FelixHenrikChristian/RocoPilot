using Microsoft.UI.Xaml.Controls;

using RocoPilot.Contracts.Services;

namespace RocoPilot.Services;

public sealed class InAppToastService : IInAppToastService
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMilliseconds(3000);

    public event EventHandler<InAppToastItem>? ToastRequested;

    public event EventHandler<Guid>? ToastDismissRequested;

    public Guid Show(
        InfoBarSeverity severity,
        string title,
        string message,
        TimeSpan? duration = null)
    {
        var effectiveDuration = duration is { } custom && custom > TimeSpan.Zero
            ? custom
            : DefaultDuration;

        var item = new InAppToastItem(
            Guid.NewGuid(),
            severity,
            title ?? string.Empty,
            message ?? string.Empty,
            effectiveDuration);

        ToastRequested?.Invoke(this, item);
        return item.Id;
    }

    public void Dismiss(Guid id)
    {
        if (id == Guid.Empty)
        {
            return;
        }

        ToastDismissRequested?.Invoke(this, id);
    }
}
