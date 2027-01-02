using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace RocoPilot.Controls;

public sealed class LightDismissNumberBox : NumberBox
{
    public LightDismissNumberBox() => DefaultStyleKey = typeof(NumberBox);

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("UpDownPopup") is Popup popup)
        {
            popup.ShouldConstrainToRootBounds = true;
            popup.IsLightDismissEnabled = true;
            popup.LightDismissOverlayMode = LightDismissOverlayMode.Off;
        }
    }
}
