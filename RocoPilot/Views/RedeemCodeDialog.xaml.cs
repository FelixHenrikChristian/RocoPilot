using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Contracts.Services;
using RocoPilot.Controls;
using RocoPilot.Core.RedeemCodes;
using RocoPilot.Helpers;

using Windows.ApplicationModel.DataTransfer;

namespace RocoPilot.Views;

public sealed partial class RedeemCodeDialog : AppContentDialog
{
    private readonly IRedeemCodeService _redeemCodeService;
    private readonly bool _isRealtimeCaptureRunning;
    private readonly bool _isOtherIndependentTaskRunning;
    private readonly HashSet<string> _newlyOpenedUnreadIds;

    public IReadOnlyList<RedeemCodeEntry> CodesToRedeem { get; private set; } = [];

    public RedeemCodeDialog(
        IRedeemCodeService redeemCodeService,
        bool isRealtimeCaptureRunning,
        bool isOtherIndependentTaskRunning,
        IReadOnlyCollection<string> unreadCodeIdsSnapshot)
    {
        _redeemCodeService = redeemCodeService;
        _isRealtimeCaptureRunning = isRealtimeCaptureRunning;
        _isOtherIndependentTaskRunning = isOtherIndependentTaskRunning;
        _newlyOpenedUnreadIds = new HashSet<string>(unreadCodeIdsSnapshot, StringComparer.Ordinal);
        InitializeComponent();
        RenderState();
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        _redeemCodeService.StateChanged -= RedeemCodeService_StateChanged;
        _redeemCodeService.StateChanged += RedeemCodeService_StateChanged;
        RenderState();
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        _redeemCodeService.StateChanged -= RedeemCodeService_StateChanged;
    }

    private void RedeemCodeService_StateChanged(object? sender, EventArgs e)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            RenderState();
        }
        else
        {
            DispatcherQueue.TryEnqueue(RenderState);
        }
    }

    private async void OnRefreshClicked(object sender, RoutedEventArgs e)
    {
        await _redeemCodeService.RefreshAsync(notifyIfNew: false);
        await _redeemCodeService.MarkActiveCodesAsReadAsync();
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var pending = _redeemCodeService.GetPendingRedeemCodes();
        CodesToRedeem = pending.Count > 0 ? pending : _redeemCodeService.ActiveCodes;
    }

    private void RenderState()
    {
        var active = _redeemCodeService.ActiveCodes;
        var expired = _redeemCodeService.ExpiredCodes;
        var pending = _redeemCodeService.GetPendingRedeemCodes();
        var refreshing = _redeemCodeService.IsRefreshing;

        RefreshButton.IsEnabled = !refreshing;
        RefreshProgressRing.IsActive = refreshing;
        RefreshProgressRing.Visibility = refreshing ? Visibility.Visible : Visibility.Collapsed;
        RefreshIcon.Visibility = refreshing ? Visibility.Collapsed : Visibility.Visible;

        if (active.Count == 0 && refreshing)
        {
            SummaryTextBlock.Text = "正在拉取兑换码...";
        }
        else if (active.Count == 0)
        {
            SummaryTextBlock.Text = "暂无可用兑换码";
        }
        else if (pending.Count == 0)
        {
            SummaryTextBlock.Text = $"可用 {active.Count} 条 · 已全部兑换";
        }
        else
        {
            SummaryTextBlock.Text = $"可用 {active.Count} 条 · 待兑换 {pending.Count} 条";
        }

        if (_redeemCodeService.LastSyncedAtUtc is { } synced)
        {
            var localSynced = synced.ToLocalTime();
            var sourceSuffix = _redeemCodeService.SourceUpdatedAtUtc is { } src
                ? $" · 来源更新 {src.ToLocalTime():MM-dd HH:mm}"
                : string.Empty;
            SyncTimeTextBlock.Text = $"同步时间 {localSynced:MM-dd HH:mm}{sourceSuffix}";
        }
        else
        {
            SyncTimeTextBlock.Text = "点击右侧刷新从云端拉取最新兑换码";
        }

        if (!string.IsNullOrWhiteSpace(_redeemCodeService.LastError))
        {
            ErrorTextBlock.Text = _redeemCodeService.LastError;
            ErrorBanner.Visibility = Visibility.Visible;
        }
        else
        {
            ErrorBanner.Visibility = Visibility.Collapsed;
        }

        AutoRedeemHintTextBlock.Text = !_isRealtimeCaptureRunning
            ? "自动一键兑换需先在启动页点击「启动」；也可直接复制后前往游戏内输入。"
            : _isOtherIndependentTaskRunning
                ? "当前有其他独立任务正在运行，请先停止后再启动一键兑换。"
                : "一键兑换会自动打开游戏设置 → 用户 → 兑换码依次领取，完成后返回大世界；奖励将发至游戏内邮箱。";

        if (active.Count == 0)
        {
            PrimaryButtonText = "一键兑换";
            IsPrimaryButtonEnabled = false;
        }
        else if (pending.Count > 0)
        {
            PrimaryButtonText = $"一键兑换（{pending.Count}）";
            IsPrimaryButtonEnabled = !refreshing && _isRealtimeCaptureRunning && !_isOtherIndependentTaskRunning;
        }
        else
        {
            PrimaryButtonText = "重新兑换全部";
            IsPrimaryButtonEnabled = !refreshing && _isRealtimeCaptureRunning && !_isOtherIndependentTaskRunning;
        }

        ActiveCodesPanel.Children.Clear();
        if (active.Count == 0)
        {
            EmptyActiveTextBlock.Text = refreshing
                ? "正在从云端同步兑换码，请稍候..."
                : "当前暂无可用兑换码，可点击右上角刷新重试。";
            EmptyActiveTextBlock.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyActiveTextBlock.Visibility = Visibility.Collapsed;
            for (var i = 0; i < active.Count; i++)
            {
                if (i > 0)
                {
                    ActiveCodesPanel.Children.Add(CreateRowDivider());
                }

                ActiveCodesPanel.Children.Add(BuildActiveCodeRow(active[i]));
            }
        }

        ExpiredCodesPanel.Children.Clear();
        if (expired.Count == 0)
        {
            ExpiredExpander.Visibility = Visibility.Collapsed;
        }
        else
        {
            ExpiredExpander.Visibility = Visibility.Visible;
            ExpiredHeaderTextBlock.Text = $"历史失效兑换码（{expired.Count}）";
            for (var i = 0; i < expired.Count; i++)
            {
                if (i > 0)
                {
                    ExpiredCodesPanel.Children.Add(CreateRowDivider());
                }

                ExpiredCodesPanel.Children.Add(BuildExpiredCodeRow(expired[i]));
            }
        }
    }

    private Grid BuildActiveCodeRow(RedeemCodeEntry entry)
    {
        var isRedeemed = _redeemCodeService.IsRedeemed(entry.Id);
        var isNew = _newlyOpenedUnreadIds.Contains(entry.Id);

        var row = new Grid
        {
            Padding = new Thickness(14, 9, 12, 9),
            ColumnSpacing = 12
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };

        var titleLine = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        titleLine.Children.Add(new TextBlock
        {
            Text = entry.Code,
            FontSize = 13.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            IsTextSelectionEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = isRedeemed ? 0.68 : 1.0
        });

        if (isNew)
        {
            titleLine.Children.Add(CreatePillBadge(
                "新",
                (Brush)Application.Current.Resources["BrandIconTileBackgroundBrush"],
                (Brush)Application.Current.Resources["BrandIconTileBorderBrush"],
                (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"]));
        }

        if (isRedeemed)
        {
            titleLine.Children.Add(CreatePillBadge(
                "已兑换",
                (Brush)Application.Current.Resources["DialogSuccessTintBackgroundBrush"],
                (Brush)Application.Current.Resources["DialogSuccessTintBorderBrush"],
                (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"]));
        }

        if (!string.IsNullOrWhiteSpace(entry.CreatedDate))
        {
            titleLine.Children.Add(new TextBlock
            {
                Text = entry.CreatedDate,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"]
            });
        }

        left.Children.Add(titleLine);

        var subline = BuildSubtitleText(entry);
        if (!string.IsNullOrEmpty(subline))
        {
            left.Children.Add(new TextBlock
            {
                Text = subline,
                FontSize = 12,
                LineHeight = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                Opacity = isRedeemed ? 0.72 : 1.0
            });
        }

        var copyLabel = new TextBlock { Text = "复制", FontSize = 12 };
        var copyIcon = new FontIcon
        {
            FontFamily = (FontFamily)Application.Current.Resources["AppIconFont"],
            FontSize = 12.5,
            Glyph = (string)Application.Current.Resources["CopyGlyph"]
        };
        var copyContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        copyContent.Children.Add(copyIcon);
        copyContent.Children.Add(copyLabel);

        var copyButton = new Button
        {
            Style = (Style)Application.Current.Resources["DialogButtonStyle"],
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = copyContent
        };
        UiMotionHelper.SetEnablePressScale(copyButton, true);
        copyButton.Click += async (_, _) =>
        {
            CopyTextToClipboard(entry.Code);
            copyLabel.Text = "已复制";
            await Task.Delay(1400);
            if (IsLoaded)
            {
                copyLabel.Text = "复制";
            }
        };

        Grid.SetColumn(left, 0);
        Grid.SetColumn(copyButton, 1);
        row.Children.Add(left);
        row.Children.Add(copyButton);
        return row;
    }

    private static StackPanel BuildExpiredCodeRow(RedeemCodeEntry entry)
    {
        var stack = new StackPanel
        {
            Padding = new Thickness(14, 7, 14, 7),
            Spacing = 2,
            Opacity = 0.68
        };

        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        topRow.Children.Add(new TextBlock
        {
            Text = entry.Code,
            FontSize = 12.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        topRow.Children.Add(CreatePillBadge(
            "已失效",
            (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]));
        if (!string.IsNullOrWhiteSpace(entry.CreatedDate))
        {
            topRow.Children.Add(new TextBlock
            {
                Text = entry.CreatedDate,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"]
            });
        }

        stack.Children.Add(topRow);

        var subline = BuildSubtitleText(entry);
        if (!string.IsNullOrEmpty(subline))
        {
            stack.Children.Add(new TextBlock
            {
                Text = subline,
                FontSize = 11.5,
                LineHeight = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
        }

        return stack;
    }

    private static Border CreateRowDivider()
    {
        return new Border
        {
            Height = 1,
            Margin = new Thickness(14, 0, 14, 0),
            Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"]
        };
    }

    private static Border CreatePillBadge(string text, Brush background, Brush border, Brush foreground)
    {
        return new Border
        {
            Padding = new Thickness(6, 0.5, 6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = foreground
            }
        };
    }

    private static string BuildSubtitleText(RedeemCodeEntry entry)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.Reward))
        {
            parts.Add(entry.Reward);
        }

        if (!string.IsNullOrWhiteSpace(entry.Note))
        {
            parts.Add(entry.Note);
        }
        else if (entry.ExpiresAtUtc is { } expiresAt)
        {
            parts.Add($"有效期至 {expiresAt.ToLocalTime():yyyy-MM-dd HH:mm}");
        }

        return string.Join(" · ", parts);
    }

    private static void CopyTextToClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }
}
