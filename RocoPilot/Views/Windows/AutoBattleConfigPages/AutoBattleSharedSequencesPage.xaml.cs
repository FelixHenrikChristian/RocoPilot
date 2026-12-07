using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace RocoPilot.Views.Windows.AutoBattleConfigPages;

public sealed partial class AutoBattleSharedSequencesPage : Page
{
    internal AutoBattleConfigEditor Editor
    {
        get;
    }

    internal AutoBattleSharedSequencesPage(AutoBattleConfigEditor editor)
    {
        Editor = editor;
        InitializeComponent();
    }

    private void AddPresetButton_Click(object sender, RoutedEventArgs e)
    {
        Editor.AddSharedPreset();
    }

    private void AddTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string payload })
        {
            var separatorIndex = payload.IndexOf('|');
            if (separatorIndex > 0 && separatorIndex < payload.Length - 1)
            {
                Editor.AddSharedPreset(payload[..separatorIndex], payload[(separatorIndex + 1)..]);
            }
        }
    }

    private void DeletePresetButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AutoBattlePresetEditorItem preset })
        {
            Editor.RemoveSharedPreset(preset);
        }
    }
}
