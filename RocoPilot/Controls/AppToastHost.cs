using System.Diagnostics;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

using RocoPilot.Contracts.Services;
using RocoPilot.Helpers;
using RocoPilot.Services;

namespace RocoPilot.Controls;

/// <summary>
/// 应用内顶部悬浮通知栈：多条通知同时展示并垂直排开，新通知在最上方，旧通知顺延往下排，各自独立倒计时关闭。
/// </summary>
public sealed class AppToastHost : Grid
{
    private const int DefaultMaxVisibleCount = 5;
    private static readonly TimeSpan MinResumeDuration = TimeSpan.FromMilliseconds(1200);

    private readonly StackPanel _stackPanel;
    private readonly AppToastStack<ToastEntry> _stack = new(DefaultMaxVisibleCount);
    private IInAppToastService? _service;
    private bool _isSubscribed;

    public AppToastHost()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(24, 16, 24, 0);
        MaxWidth = 440;

        _stackPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            ChildrenTransitions = new TransitionCollection
            {
                new RepositionThemeTransition()
            }
        };

        Children.Add(_stackPanel);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void Attach(IInAppToastService service)
    {
        ArgumentNullException.ThrowIfNull(service);

        if (ReferenceEquals(_service, service))
        {
            Subscribe();
            return;
        }

        Detach();
        _service = service;
        Subscribe();
    }

    public void Detach()
    {
        Unsubscribe();
        _service = null;
    }

    public Guid Show(
        InfoBarSeverity severity,
        string title,
        string message,
        TimeSpan? duration = null)
    {
        var item = new InAppToastItem(
            Guid.NewGuid(),
            severity,
            title ?? string.Empty,
            message ?? string.Empty,
            ResolveDuration(duration));

        Show(item);
        return item.Id;
    }

    public void Show(InAppToastItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (DispatcherQueue.HasThreadAccess)
        {
            ShowCore(item);
            return;
        }

        DispatcherQueue.TryEnqueue(() => ShowCore(item));
    }

    public void Dismiss(Guid id)
    {
        if (id == Guid.Empty)
        {
            return;
        }

        if (DispatcherQueue.HasThreadAccess)
        {
            DismissCore(id);
            return;
        }

        DispatcherQueue.TryEnqueue(() => DismissCore(id));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Subscribe();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unsubscribe();
        ClearAll();
    }

    private void Subscribe()
    {
        if (_service is null || _isSubscribed)
        {
            return;
        }

        _service.ToastRequested += Service_ToastRequested;
        _service.ToastDismissRequested += Service_ToastDismissRequested;
        _isSubscribed = true;
    }

    private void Unsubscribe()
    {
        if (_service is null || !_isSubscribed)
        {
            return;
        }

        _service.ToastRequested -= Service_ToastRequested;
        _service.ToastDismissRequested -= Service_ToastDismissRequested;
        _isSubscribed = false;
    }

    private void Service_ToastRequested(object? sender, InAppToastItem item)
    {
        Show(item);
    }

    private void Service_ToastDismissRequested(object? sender, Guid id)
    {
        Dismiss(id);
    }

    private void ShowCore(InAppToastItem item)
    {
        var infoBar = new InfoBar
        {
            Style = (Style)Application.Current.Resources["AppToastStyle"],
            Margin = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Severity = item.Severity,
            Title = item.Title,
            Message = item.Message,
            IsOpen = true
        };

        var duration = ResolveDuration(item.Duration);
        var entry = new ToastEntry(item.Id, infoBar);
        var evicted = _stack.Push(entry);
        foreach (var oldEntry in evicted)
        {
            RemoveVisualEntry(oldEntry);
        }

        _stackPanel.Children.Insert(0, infoBar);
        UiMotionHelper.AnimateToastEntrance(infoBar);

        if (duration > TimeSpan.Zero)
        {
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = duration;
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                RemoveEntry(entry);
            };
            entry.Timer = timer;
            entry.RemainingDuration = duration;
            entry.StartedTimestamp = Stopwatch.GetTimestamp();
            entry.PointerEnteredHandler = (_, _) => PauseAutoClose(entry);
            entry.PointerExitedHandler = (_, _) => ResumeAutoClose(entry);
            infoBar.PointerEntered += entry.PointerEnteredHandler;
            infoBar.PointerExited += entry.PointerExitedHandler;
            timer.Start();
        }
    }

    private static void PauseAutoClose(ToastEntry entry)
    {
        if (entry.IsPaused || entry.Timer is not { } timer)
        {
            return;
        }

        timer.Stop();
        var elapsed = Stopwatch.GetElapsedTime(entry.StartedTimestamp);
        var remaining = entry.RemainingDuration - elapsed;
        entry.RemainingDuration = remaining > MinResumeDuration ? remaining : MinResumeDuration;
        entry.IsPaused = true;
    }

    private static void ResumeAutoClose(ToastEntry entry)
    {
        if (!entry.IsPaused || entry.Timer is not { } timer)
        {
            return;
        }

        entry.IsPaused = false;
        entry.StartedTimestamp = Stopwatch.GetTimestamp();
        timer.Interval = entry.RemainingDuration;
        timer.Start();
    }

    private void DismissCore(Guid id)
    {
        var entry = _stack.RemoveFirst(candidate => candidate.Id == id);
        if (entry is not null)
        {
            RemoveVisualEntry(entry);
        }
    }

    private void RemoveEntry(ToastEntry entry)
    {
        if (_stack.Remove(entry))
        {
            RemoveVisualEntry(entry);
        }
    }

    private void ClearAll()
    {
        foreach (var entry in _stack.Clear())
        {
            RemoveVisualEntry(entry);
        }
    }

    private void RemoveVisualEntry(ToastEntry entry)
    {
        entry.Timer?.Stop();
        entry.Timer = null;
        if (entry.PointerEnteredHandler is not null)
        {
            entry.InfoBar.PointerEntered -= entry.PointerEnteredHandler;
            entry.PointerEnteredHandler = null;
        }

        if (entry.PointerExitedHandler is not null)
        {
            entry.InfoBar.PointerExited -= entry.PointerExitedHandler;
            entry.PointerExitedHandler = null;
        }

        entry.InfoBar.IsOpen = false;
        _stackPanel.Children.Remove(entry.InfoBar);
    }

    private static TimeSpan ResolveDuration(TimeSpan? duration)
    {
        if (duration is { } custom && custom > TimeSpan.Zero)
        {
            return custom;
        }

        if (Application.Current?.Resources.TryGetValue("InfoBarAutoCloseDelayMilliseconds", out var value) == true
            && value is int milliseconds
            && milliseconds > 0)
        {
            return TimeSpan.FromMilliseconds(milliseconds);
        }

        return InAppToastService.DefaultDuration;
    }

    private sealed class ToastEntry(Guid id, InfoBar infoBar)
    {
        public Guid Id { get; } = id;

        public InfoBar InfoBar { get; } = infoBar;

        public DispatcherQueueTimer? Timer { get; set; }

        public TimeSpan RemainingDuration { get; set; }

        public long StartedTimestamp { get; set; }

        public bool IsPaused { get; set; }

        public PointerEventHandler? PointerEnteredHandler { get; set; }

        public PointerEventHandler? PointerExitedHandler { get; set; }
    }
}
