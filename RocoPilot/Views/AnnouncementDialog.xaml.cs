using System.Diagnostics;

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using RocoPilot.Contracts.Services;
using RocoPilot.Controls;
using RocoPilot.Core.Announcements;
using RocoPilot.Helpers;

using Windows.System;

namespace RocoPilot.Views;

public sealed partial class AnnouncementDialog : AppContentDialog
{
    private readonly IAnnouncementService _announcementService;
    private readonly HashSet<string> _newlyOpenedUnreadIds;
    private IReadOnlyList<AnnouncementEntry>? _autoPopupFocusEntries;

    public AnnouncementDialog(
        IAnnouncementService announcementService,
        IReadOnlyCollection<string> unreadAnnouncementIdsSnapshot,
        IReadOnlyList<AnnouncementEntry>? autoPopupFocusEntries = null)
    {
        _announcementService = announcementService;
        _newlyOpenedUnreadIds = new HashSet<string>(unreadAnnouncementIdsSnapshot, StringComparer.Ordinal);
        _autoPopupFocusEntries = autoPopupFocusEntries is { Count: > 0 } ? autoPopupFocusEntries : null;
        InitializeComponent();
        ApplyDialogHeaderMode();
        RenderState();
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        _announcementService.StateChanged -= AnnouncementService_StateChanged;
        _announcementService.StateChanged += AnnouncementService_StateChanged;
        if (XamlRoot is not null)
        {
            XamlRoot.Changed -= OnXamlRootChanged;
            XamlRoot.Changed += OnXamlRootChanged;
        }

        UpdateContentBounds();
        RenderState();
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        _announcementService.StateChanged -= AnnouncementService_StateChanged;
        if (XamlRoot is not null)
        {
            XamlRoot.Changed -= OnXamlRootChanged;
        }
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        UpdateContentBounds();
    }

    private void UpdateContentBounds()
    {
        if (XamlRoot is null)
        {
            return;
        }

        AnnouncementScrollViewer.Width = Math.Clamp(XamlRoot.Size.Width - 112, 340, 512);
        AnnouncementScrollViewer.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 280, 220, 420);
    }

    private void AnnouncementService_StateChanged(object? sender, EventArgs e)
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
        await _announcementService.RefreshAsync(notifyIfNew: false);
        await _announcementService.MarkActiveAnnouncementsAsReadAsync();
    }

    private async void OnShowAllAnnouncementsClicked(object sender, RoutedEventArgs e)
    {
        _autoPopupFocusEntries = null;
        await _announcementService.MarkActiveAnnouncementsAsReadAsync();
        ApplyDialogHeaderMode();
        RenderState();
    }

    private void ApplyDialogHeaderMode()
    {
        if (_autoPopupFocusEntries is { Count: > 0 } focusEntries)
        {
            var highest = focusEntries.Max(item => item.Level);
            if (highest == AnnouncementLevel.Urgent)
            {
                Title = "紧急公告";
                Tone = AppDialogTone.Critical;
            }
            else
            {
                Title = "重要公告";
                Tone = AppDialogTone.Caution;
            }

            CloseButtonText = "我知道了";
            CloseButtonStyle = (Style)Application.Current.Resources["DialogPrimaryButtonStyle"];
        }
        else
        {
            Title = "公告";
            Tone = AppDialogTone.Accent;
            CloseButtonText = "关闭";
            CloseButtonStyle = (Style)Application.Current.Resources["DialogButtonStyle"];
        }
    }

    private void RenderState()
    {
        var allActive = _announcementService.ActiveAnnouncements;
        var archived = _announcementService.ArchivedAnnouncements;
        var refreshing = _announcementService.IsRefreshing;
        var isFocusMode = _autoPopupFocusEntries is { Count: > 0 };

        HeaderBanner.Visibility = isFocusMode ? Visibility.Collapsed : Visibility.Visible;
        RefreshButton.IsEnabled = !refreshing;
        RefreshProgressRing.IsActive = refreshing;
        RefreshProgressRing.Visibility = refreshing ? Visibility.Visible : Visibility.Collapsed;
        RefreshIcon.Visibility = refreshing ? Visibility.Collapsed : Visibility.Visible;

        if (!isFocusMode)
        {
            if (allActive.Count == 0 && refreshing)
            {
                SummaryTextBlock.Text = "正在拉取最新公告...";
            }
            else if (allActive.Count == 0)
            {
                SummaryTextBlock.Text = "当前暂无公告";
            }
            else
            {
                var urgentOrImportantCount = allActive.Count(item => item.RequiresAutoPopup);
                SummaryTextBlock.Text = urgentOrImportantCount > 0
                    ? $"当前公告 {allActive.Count} 条 · 重点关注 {urgentOrImportantCount} 条"
                    : $"当前公告 {allActive.Count} 条";
            }

            if (_announcementService.LastSyncedAtUtc is { } synced)
            {
                var localSynced = synced.ToLocalTime();
                var sourceSuffix = _announcementService.SourceUpdatedAtUtc is { } src
                    ? $" · 发布更新 {src.ToLocalTime():MM-dd HH:mm}"
                    : string.Empty;
                SyncTimeTextBlock.Text = $"同步时间 {localSynced:MM-dd HH:mm}{sourceSuffix}";
            }
            else
            {
                SyncTimeTextBlock.Text = "同步 RocoPilot 官方适配进度、已知问题与维护通知";
            }

            if (!string.IsNullOrWhiteSpace(_announcementService.LastError))
            {
                ErrorTextBlock.Text = _announcementService.LastError;
                ErrorBanner.Visibility = Visibility.Visible;
            }
            else
            {
                ErrorBanner.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            ErrorBanner.Visibility = Visibility.Collapsed;
        }

        var itemsToDisplay = isFocusMode ? _autoPopupFocusEntries! : allActive;

        ActiveAnnouncementsPanel.Children.Clear();
        if (itemsToDisplay.Count == 0)
        {
            EmptyTitleTextBlock.Text = refreshing ? "正在从云端同步公告..." : "当前暂无公告";
            EmptySubtitleTextBlock.Text = refreshing
                ? "请稍候，正在拉取最新通知。"
                : "有新的版本适配进度、已知问题或维护通知时会在此显示。";
            EmptyStateCard.Visibility = Visibility.Visible;
            ActiveAnnouncementsPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            EmptyStateCard.Visibility = Visibility.Collapsed;
            ActiveAnnouncementsPanel.Visibility = Visibility.Visible;
            foreach (var entry in itemsToDisplay)
            {
                ActiveAnnouncementsPanel.Children.Add(BuildAnnouncementCard(entry, isArchived: false));
            }
        }

        if (isFocusMode && (allActive.Count > itemsToDisplay.Count || archived.Count > 0))
        {
            var otherCount = Math.Max(0, allActive.Count - itemsToDisplay.Count);
            ShowAllAnnouncementsButton.Content = otherCount > 0
                ? $"查看全部公告（另有 {otherCount} 条当前公告）"
                : $"查看全部与历史公告（共 {allActive.Count + archived.Count} 条）";
            ShowAllAnnouncementsButton.Visibility = Visibility.Visible;
        }
        else
        {
            ShowAllAnnouncementsButton.Visibility = Visibility.Collapsed;
        }

        ArchivedAnnouncementsPanel.Children.Clear();
        if (isFocusMode || archived.Count == 0)
        {
            ArchivedExpander.Visibility = Visibility.Collapsed;
        }
        else
        {
            ArchivedExpander.Visibility = Visibility.Visible;
            ArchivedHeaderTextBlock.Text = $"历史公告（{archived.Count}）";
            foreach (var item in archived)
            {
                ArchivedAnnouncementsPanel.Children.Add(BuildAnnouncementCard(item, isArchived: true));
            }
        }
    }

    private Border BuildAnnouncementCard(AnnouncementEntry entry, bool isArchived)
    {
        var card = new Border
        {
            Style = (Style)Application.Current.Resources["DialogCardStyle"],
            Padding = new Thickness(15, 13, 15, 13),
            Opacity = isArchived ? 0.76 : 1.0
        };

        if (!isArchived)
        {
            if (entry.Level == AnnouncementLevel.Urgent)
            {
                card.BorderBrush = (Brush)Application.Current.Resources["DialogCriticalTintBorderBrush"];
            }
            else if (entry.Level == AnnouncementLevel.Important)
            {
                card.BorderBrush = (Brush)Application.Current.Resources["DialogCautionTintBorderBrush"];
            }
        }

        var rootStack = new StackPanel { Spacing = 9 };

        // 顶部标题与标签栏
        var headerStack = new StackPanel { Spacing = 4 };
        var badgeAndTitlePanel = new StackPanel { Spacing = 6 };

        var badgesRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (isArchived)
        {
            badgesRow.Children.Add(CreatePillBadge(
                "已归档",
                (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
                (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]));
        }
        else
        {
            switch (entry.Level)
            {
                case AnnouncementLevel.Urgent:
                    badgesRow.Children.Add(CreatePillBadge(
                        "紧急",
                        (Brush)Application.Current.Resources["DialogCriticalTintBackgroundBrush"],
                        (Brush)Application.Current.Resources["DialogCriticalTintBorderBrush"],
                        (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"]));
                    break;

                case AnnouncementLevel.Important:
                    badgesRow.Children.Add(CreatePillBadge(
                        "重要",
                        (Brush)Application.Current.Resources["DialogCautionTintBackgroundBrush"],
                        (Brush)Application.Current.Resources["DialogCautionTintBorderBrush"],
                        (Brush)Application.Current.Resources["SystemFillColorCautionBrush"]));
                    break;
            }

            if (entry.IsPinned)
            {
                badgesRow.Children.Add(CreatePillBadge(
                    "置顶",
                    (Brush)Application.Current.Resources["BrandIconTileBackgroundBrush"],
                    (Brush)Application.Current.Resources["BrandIconTileBorderBrush"],
                    (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"]));
            }

            if (_newlyOpenedUnreadIds.Contains(entry.Id))
            {
                badgesRow.Children.Add(CreatePillBadge(
                    "新",
                    (Brush)Application.Current.Resources["BrandIconTileBackgroundBrush"],
                    (Brush)Application.Current.Resources["BrandIconTileBorderBrush"],
                    (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"]));
            }
        }

        var metaTime = FormatMetadataTime(entry);
        if (!string.IsNullOrEmpty(metaTime))
        {
            badgesRow.Children.Add(new TextBlock
            {
                Text = metaTime,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"]
            });
        }

        if (badgesRow.Children.Count > 0)
        {
            badgeAndTitlePanel.Children.Add(badgesRow);
        }

        badgeAndTitlePanel.Children.Add(new TextBlock
        {
            Text = entry.Title,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            LineHeight = 21,
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap
        });

        headerStack.Children.Add(badgeAndTitlePanel);
        rootStack.Children.Add(headerStack);

        rootStack.Children.Add(new Border
        {
            Height = 1,
            Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"]
        });

        // Markdown 正文
        rootStack.Children.Add(AnnouncementMarkdownRenderer.Render(entry.Content));

        // 底部可选跳转链接按钮
        if (!string.IsNullOrWhiteSpace(entry.LinkUrl)
            && Uri.TryCreate(entry.LinkUrl, UriKind.Absolute, out var targetUri)
            && string.Equals(targetUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            var buttonContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6
            };
            buttonContent.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.LinkText) ? "查看详情" : entry.LinkText,
                FontSize = 12
            });
            buttonContent.Children.Add(new FontIcon
            {
                FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Glyph = "\uE8A7"
            });

            var linkButton = new Button
            {
                Style = (Style)Application.Current.Resources["DialogButtonStyle"],
                MinHeight = 28,
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 2, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Content = buttonContent
            };
            ToolTipService.SetToolTip(linkButton, targetUri.AbsoluteUri);
            UiMotionHelper.SetEnablePressScale(linkButton, true);
            linkButton.Click += async (_, _) =>
            {
                await OpenExternalLinkAsync(targetUri);
            };

            rootStack.Children.Add(linkButton);
        }

        card.Child = rootStack;
        return card;
    }

    private static string FormatMetadataTime(AnnouncementEntry entry)
    {
        var parts = new List<string>();
        if (entry.PublishedAtUtc is { } published)
        {
            parts.Add(published.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        }

        if (entry.UpdatedAtUtc is { } updated
            && (entry.PublishedAtUtc is null || updated > entry.PublishedAtUtc.Value.AddMinutes(1)))
        {
            parts.Add($"更新于 {updated.ToLocalTime():MM-dd HH:mm}");
        }

        return string.Join(" · ", parts);
    }

    private static async Task OpenExternalLinkAsync(Uri targetUri)
    {
        try
        {
            if (await Launcher.LaunchUriAsync(targetUri))
            {
                return;
            }
        }
        catch
        {
        }

        try
        {
            Process.Start(new ProcessStartInfo(targetUri.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    private static Border CreatePillBadge(string text, Brush background, Brush border, Brush foreground)
    {
        return new Border
        {
            Padding = new Thickness(6.5, 0.5, 6.5, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = foreground
            }
        };
    }
}
