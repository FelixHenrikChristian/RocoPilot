using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RocoPilot.Controls;
using RocoPilot.Models.Encounters;

namespace RocoPilot.Views;

public sealed partial class EncounterSeasonReminderDialog : AppContentDialog
{
    public EncounterSeasonReminder Reminder { get; }

    public string SeasonNameDisplay => $"{Reminder.SeasonId} 赛季";

    public string EndDateDisplay => $"结束日期 {Reminder.EndDate:yyyy-MM-dd}";

    public EncounterSeasonReminderDialog(EncounterSeasonReminder reminder)
    {
        Reminder = reminder;
        InitializeComponent();
        Loaded += (_, _) => UpdateContentBounds();
    }

    private void UpdateContentBounds()
    {
        if (XamlRoot is null) return;

        ReminderContent.Width = Math.Min(420, Math.Max(260, XamlRoot.Size.Width - 96));
        ReminderScrollViewer.MaxHeight = Math.Min(460, Math.Max(140, XamlRoot.Size.Height - 200));
    }
}
