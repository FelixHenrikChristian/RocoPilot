using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace RocoPilot.Controls;

/// <summary>
/// 统计列表行容器：保留原有双击/右键交互，同时通过标准 UI Automation IInvokeProvider 与键盘回车支持打开详情。
/// </summary>
public sealed class InteractiveRowPresenter : ContentControl
{
    public event EventHandler? Invoked;

    public InteractiveRowPresenter()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = false;
        KeyDown += OnKeyDown;
    }

    internal void RaiseInvoked() => Invoked?.Invoke(this, EventArgs.Empty);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            RaiseInvoked();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new InteractiveRowAutomationPeer(this);

    private sealed class InteractiveRowAutomationPeer(InteractiveRowPresenter owner)
        : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.ListItem;

        protected override object? GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

        public void Invoke() => owner.RaiseInvoked();
    }
}
