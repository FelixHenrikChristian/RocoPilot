using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using Microsoft.Web.WebView2.Core;

using RocoPilot.Contracts.Services;
using RocoPilot.Helpers;
using RocoPilot.Models;
using RocoPilot.Services;

using Serilog;

namespace RocoPilot.Views;

public sealed partial class UpdateWindow : WindowEx
{
    private const string WebView2UserDataFolderEnvironmentVariable = "WEBVIEW2_USER_DATA_FOLDER";

    public enum UpdateResult
    {
        Cancel,
        Update,
        Download,
    }

    private readonly GitHubRelease _release;
    private UpdateResult _result = UpdateResult.Cancel;
    private TaskCompletionSource<UpdateResult>? _completion;
    private Task? _initializeWebViewTask;
    private bool _isClosed;

    public UpdateWindow(GitHubRelease release)
    {
        _release = release;
        InitializeComponent();

        RootHost.RequestedTheme = App.GetService<IThemeSelectorService>().Theme;
        AppAccentPaletteManager.RegisterWindow(this);

        Title = "发现新版本";
        AppWindow.Title = Title;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico"));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarRoot);

        VersionTitleText.Text = $"发现新版本 {_release.TagName}";
        PublishDateText.Text = $"发布时间：{_release.PublishedAt:yyyy年MM月dd日}";

        ReleaseNotesWebView.CoreWebView2Initialized += OnReleaseNotesWebViewCoreWebView2Initialized;
        ReleaseNotesWebView.CoreProcessFailed += OnReleaseNotesWebViewCoreProcessFailed;
        RootHost.ActualThemeChanged += OnRootHostActualThemeChanged;
        RootHost.Loaded += OnRootHostLoaded;
    }

    public Task<UpdateResult> ShowAsync()
    {
        _completion = new TaskCompletionSource<UpdateResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Closed += OnWindowClosed;

        WindowPlacementHelper.SetOwner(this, App.MainWindow);
        WindowPlacementHelper.ResizeToContent(
            this, App.MainWindow, new global::Windows.Foundation.Size(680, 600), MinWidth, MinHeight);
        WindowPlacementHelper.CenterOnParent(this, App.MainWindow);
        Activate();
        return _completion.Task;
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        Closed -= OnWindowClosed;
        RootHost.ActualThemeChanged -= OnRootHostActualThemeChanged;
        RootHost.Loaded -= OnRootHostLoaded;
        ReleaseNotesWebView.CoreWebView2Initialized -= OnReleaseNotesWebViewCoreWebView2Initialized;
        ReleaseNotesWebView.CoreProcessFailed -= OnReleaseNotesWebViewCoreProcessFailed;
        CloseReleaseNotesWebView();
        _completion?.TrySetResult(_result);
        _completion = null;
    }

    private async void OnRootHostLoaded(object sender, RoutedEventArgs e)
    {
        RootHost.Loaded -= OnRootHostLoaded;
        TitleBarHelper.UpdateTitleBar(this, RootHost.ActualTheme);
        await RenderReleaseNotesAsync();
    }

    private async void OnRootHostActualThemeChanged(FrameworkElement sender, object args)
    {
        TitleBarHelper.UpdateTitleBar(this, RootHost.ActualTheme);
        await RenderReleaseNotesAsync();
    }

    private async Task RenderReleaseNotesAsync()
    {
        var isDarkTheme = ReleaseNotesHtmlHelper.ResolveIsDarkTheme(RootHost);
        var html = ReleaseNotesHtmlHelper.GenerateReleaseNotesHtml(_release.Body, isDarkTheme);

        try
        {
            await EnsureReleaseNotesWebViewAsync();
            if (_isClosed)
            {
                return;
            }

            ReleaseNotesFallbackHost.Visibility = Visibility.Collapsed;
            ReleaseNotesWebView.Visibility = Visibility.Visible;
            ReleaseNotesWebView.NavigateToString(html);
        }
        catch (Exception ex)
        {
            Log.ForContext(typeof(UpdateWindow)).Warning(ex, "更新说明页面加载失败，改用纯文本显示");
            ShowReleaseNotesFallback();
        }
    }

    private Task EnsureReleaseNotesWebViewAsync()
    {
        _initializeWebViewTask ??= InitializeReleaseNotesWebViewAsync();
        return _initializeWebViewTask;
    }

    private async Task InitializeReleaseNotesWebViewAsync()
    {
        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RocoPilot",
            "WebView2");

        Directory.CreateDirectory(userDataFolder);
        Environment.SetEnvironmentVariable(
            WebView2UserDataFolderEnvironmentVariable,
            userDataFolder,
            EnvironmentVariableTarget.Process);

        await ReleaseNotesWebView.EnsureCoreWebView2Async();

        if (ReleaseNotesWebView.CoreWebView2 != null)
        {
            ReleaseNotesWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            ReleaseNotesWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        }
    }

    private void ShowReleaseNotesFallback()
    {
        if (_isClosed)
        {
            return;
        }

        ReleaseNotesWebView.Visibility = Visibility.Collapsed;
        ReleaseNotesFallbackHost.Visibility = Visibility.Visible;
        ReleaseNotesFallbackText.Text = string.IsNullOrWhiteSpace(_release.Body)
            ? "此版本没有提供更新日志。"
            : _release.Body.Trim();
    }

    private void OnReleaseNotesWebViewCoreWebView2Initialized(WebView2 sender, CoreWebView2InitializedEventArgs args)
    {
        if (args.Exception != null)
        {
            Log.ForContext(typeof(UpdateWindow)).Warning(args.Exception, "更新说明页面的 WebView2 初始化失败");
        }
    }

    private void OnReleaseNotesWebViewCoreProcessFailed(WebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        Log.ForContext(typeof(UpdateWindow)).Warning("更新说明页面的 WebView2 进程异常退出（{Kind}，{Reason}，退出码 {ExitCode}）",
            args.ProcessFailedKind,
            args.Reason,
            args.ExitCode);

        ShowReleaseNotesFallback();
    }

    private void CloseReleaseNotesWebView()
    {
        try
        {
            ReleaseNotesWebView.Close();
        }
        catch (Exception ex)
        {
            Log.ForContext(typeof(UpdateWindow)).Debug(ex, "关闭更新说明页面的 WebView2 时出现异常");
        }
    }

    private void Complete(UpdateResult result)
    {
        if (_isClosed)
        {
            return;
        }

        _result = result;
        Close();
    }

    private void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        Complete(UpdateResult.Update);
    }

    private void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        Complete(UpdateResult.Download);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Complete(UpdateResult.Cancel);
    }
}
