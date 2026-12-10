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
            ? "自动一键兑换需先在启动页点击「启动」；也可以直接点击下方复制按钮手动去游戏内输入。"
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
            EmptyActiveBorder.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyActiveBorder.Visibility = Visibility.Collapsed;
            foreach (var entry in active)
            {
                ActiveCodesPanel.Children.Add(BuildActiveCodeCard(entry));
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
            foreach (var entry in expired)
            {
                ExpiredCodesPanel.Children.Add(BuildExpiredCodeCard(entry));
            }
        }
    }

    private Border BuildActiveCodeCard(RedeemCodeEntry entry)
    {
        var isRedeemed = _redeemCodeService.IsRedeemed(entry.Id);
        var isNew = _newlyOpenedUnreadIds.Contains(entry.Id);

        var topGrid = new Grid { ColumnSpacing = 8 };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titlePanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        var codeText = new TextBlock
        {
            Text = entry.Code,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            IsTextSelectionEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = isRedeemed ? 0.72 : 1.0
        };
        titlePanel.Children.Add(codeText);

        if (isNew)
        {
            titlePanel.Children.Add(CreatePillBadge(
                "新",
                (Brush)Application.Current.Resources["BrandIconTileBackgroundBrush"],
                (Brush)Application.Current.Resources["BrandIconTileBorderBrush"],
                (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"]));
        }

        if (isRedeemed)
        {
            titlePanel.Children.Add(CreatePillBadge(
                "已兑换",
                (Brush)Application.Current.Resources["DialogSuccessTintBackgroundBrush"],
                (Brush)Application.Current.Resources["DialogSuccessTintBorderBrush"],
                (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"]));
        }

        var actionsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        var markButton = new Button
        {
            Style = (Style)Application.Current.Resources["DialogHeaderIconButtonStyle"],
            Content = new FontIcon
            {
                FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                FontSize = 14,
                Glyph = isRedeemed ? "\uE73E" : "\uE91F",
                Foreground = isRedeemed
                    ? (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"]
                    : (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            }
        };
        ToolTipService.SetToolTip(markButton, isRedeemed ? "取消已兑换标记" : "标记为已兑换");
        UiMotionHelper.SetEnablePressScale(markButton, true);
        markButton.Click += async (_, _) => await _redeemCodeService.ToggleCodeRedeemedAsync(entry.Id);

        var copyLabel = new TextBlock { Text = "复制", FontSize = 12 };
        var copyIcon = new FontIcon
        {
            FontFamily = (FontFamily)Application.Current.Resources["AppIconFont"],
            FontSize = 13,
            Glyph = (string)Application.Current.Resources["CopyGlyph"]
        };
        var copyContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        copyContent.Children.Add(copyIcon);
        copyContent.Children.Add(copyLabel);

        var copyButton = new Button
        {
            Style = (Style)Application.Current.Resources["DialogButtonStyle"],
            MinHeight = 30,
            Padding = new Thickness(10, 4, 10, 4),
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

        actionsPanel.Children.Add(markButton);
        actionsPanel.Children.Add(copyButton);

        Grid.SetColumn(titlePanel, 0);
        Grid.SetColumn(actionsPanel, 1);
        topGrid.Children.Add(titlePanel);
        topGrid.Children.Add(actionsPanel);

        var stack = new StackPanel { Spacing = 5 };
        stack.Children.Add(topGrid);

        if (!string.IsNullOrWhiteSpace(entry.Reward))
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"奖励：{entry.Reward}",
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"],
                Opacity = isRedeemed ? 0.72 : 0.92
            });
        }

        var meta = BuildMetaCaption(entry);
        if (!string.IsNullOrEmpty(meta))
        {
            stack.Children.Add(new TextBlock
            {
                Text = meta,
                Style = (Style)Application.Current.Resources["DialogCaptionTextStyle"]
            });
        }

        return new Border
        {
            Style = (Style)Application.Current.Resources["PresetRowStyle"],
            Child = stack
        };
    }

    private static Border BuildExpiredCodeCard(RedeemCodeEntry entry)
    {
        var stack = new StackPanel { Spacing = 3, Opacity = 0.68 };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        topRow.Children.Add(new TextBlock
        {
            Text = entry.Code,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        topRow.Children.Add(CreatePillBadge(
            "已失效",
            (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]));
        stack.Children.Add(topRow);

        if (!string.IsNullOrWhiteSpace(entry.Reward))
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"奖励：{entry.Reward}",
                Style = (Style)Application.Current.Resources["DialogCaptionTextStyle"]
            });
        }

        var meta = BuildMetaCaption(entry);
        if (!string.IsNullOrEmpty(meta))
        {
            stack.Children.Add(new TextBlock
            {
                Text = meta,
                Style = (Style)Application.Current.Resources["DialogDescriptionTextStyle"]
            });
        }

        return new Border
        {
            Padding = new Thickness(12, 9, 12, 9),
            Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = stack
        };
    }

    private static Border CreatePillBadge(string text, Brush background, Brush border, Brush foreground)
    {
        return new Border
        {
            Padding = new Thickness(7, 1, 7, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = foreground
            }
        };
    }

    private static string BuildMetaCaption(RedeemCodeEntry entry)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.CreatedDate))
        {
            parts.Add($"收录 {entry.CreatedDate}");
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
