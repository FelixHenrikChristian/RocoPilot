using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using RocoPilot.Seasonal;

namespace RocoPilot.Views.Test;

public sealed partial class SeasonalTestPage : Page
{
    private bool _isInitializing = true;

    public SeasonalTestPage()
    {
        InitializeComponent();
        SnowInitModeComboBox.SelectedIndex = SeasonalThemeManager.DebugInitialSnowCapFillOverride is >= 0.5f ? 1 : 0;
        _isInitializing = false;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SeasonalThemeManager.StateChanged += OnSeasonalStateChanged;
        RefreshStatusText();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        SeasonalThemeManager.StateChanged -= OnSeasonalStateChanged;
    }

    private void OnSeasonalStateChanged(object? sender, SeasonalThemeState state)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            RefreshStatusText();
        }
        else
        {
            DispatcherQueue.TryEnqueue(RefreshStatusText);
        }
    }

    private void PreviewChristmasButton_Click(object sender, RoutedEventArgs e)
    {
        SeasonalThemeManager.SetDebugOverride(SeasonalEvent.Christmas);
        RefreshStatusText();
    }

    private void DisableSeasonalButton_Click(object sender, RoutedEventArgs e)
    {
        SeasonalThemeManager.SetDebugOverride(SeasonalEvent.None);
        RefreshStatusText();
    }

    private void FollowCalendarButton_Click(object sender, RoutedEventArgs e)
    {
        SeasonalThemeManager.SetDebugOverride(null);
        RefreshStatusText();
    }

    private void SnowInitModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        SeasonalThemeManager.DebugInitialSnowCapFillOverride = SnowInitModeComboBox.SelectedIndex == 1
            ? 0.85f
            : null;

        // 若当前已开启圣诞预览，快速切换一次状态以让本页卡片立即按新初值重绘
        if (SeasonalThemeManager.CurrentState.ActiveEvent == SeasonalEvent.Christmas)
        {
            SeasonalThemeManager.SetDebugOverride(SeasonalEvent.None);
            SeasonalThemeManager.SetDebugOverride(SeasonalEvent.Christmas);
        }
    }

    private void RefreshStatusText()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var naturalEvent = SeasonalThemeManager.ResolveEvent(today);
        var currentEvent = SeasonalThemeManager.CurrentState.ActiveEvent;

        var currentLabel = currentEvent switch
        {
            SeasonalEvent.Christmas => "双旦雪景（生效中）",
            _ => "常态（无节日效果）",
        };
        var naturalLabel = naturalEvent switch
        {
            SeasonalEvent.Christmas => "双旦窗口内（12/22 – 次年 1/3）",
            _ => "非节日窗口（每年 12/22 – 次年 1/3 自动生效）",
        };

        StatusText.Text = $"当前状态：{currentLabel} | 系统日期：{today:yyyy-MM-dd}（{naturalLabel}）。仅在本次 Debug 运行内存生效，不写入设置。";
    }
}
