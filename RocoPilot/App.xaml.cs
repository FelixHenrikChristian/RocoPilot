using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

using RocoPilot.Activation;
using RocoPilot.Contracts.Services;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Contracts.Services.Encounters;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Contracts.Services.Recognition;
using RocoPilot.Contracts.Services.Spirits;
using RocoPilot.Contracts.Services.Statistics;
using RocoPilot.Contracts.Services.TextRecognition;
using RocoPilot.Core.Contracts.Services;
using RocoPilot.Core.Services;
using RocoPilot.Helpers;
using RocoPilot.Models;
using RocoPilot.Models.Announcements;
using RocoPilot.Models.RedeemCodes;
using RocoPilot.Notifications;
using RocoPilot.Services;
using RocoPilot.Services.Announcements;
using RocoPilot.Services.Capture;
using RocoPilot.Services.Capture.Backends;
using RocoPilot.Services.Encounters;
using RocoPilot.Services.ImageMatching;
using RocoPilot.Services.IndependentTasks;
using RocoPilot.Services.IndependentTasks.Engine;
using RocoPilot.Services.Logging;
using RocoPilot.Services.Overlay;
using RocoPilot.Services.Recognition;
using RocoPilot.Services.RedeemCodes;
using RocoPilot.Services.RuntimeTasks;
using RocoPilot.Services.Spirits;
using RocoPilot.Services.Statistics;
using RocoPilot.Services.Statistics.Sync;
using RocoPilot.Services.TextRecognition;
using RocoPilot.Services.TextRecognition.Backends;
using RocoPilot.ViewModels;
using RocoPilot.Views;

using Serilog;

namespace RocoPilot;

// To learn more about WinUI 3, see https://docs.microsoft.com/windows/apps/winui/winui3/.
public partial class App : Application
{
    // The .NET Generic Host provides dependency injection, configuration, logging, and other services.
    // https://docs.microsoft.com/dotnet/core/extensions/generic-host
    // https://docs.microsoft.com/dotnet/core/extensions/dependency-injection
    // https://docs.microsoft.com/dotnet/core/extensions/configuration
    // https://docs.microsoft.com/dotnet/core/extensions/logging
    public IHost Host
    {
        get;
    }

    public static T GetService<T>()
        where T : class
    {
        if ((App.Current as App)!.Host.Services.GetService(typeof(T)) is not T service)
        {
            throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
        }

        return service;
    }

    public static WindowEx MainWindow { get; } = new MainWindow();

    public static UIElement? AppTitlebar { get; set; }

    public App()
    {
        // 在 InitializeComponent 之前创建日志，确保任何启动期 XAML 解析异常也能落盘排查。
        var logEntries = new LogEntryStore();
        Log.Logger = LoggingHelper.CreateLogger(LoggingHelper.LogDirectory, logEntries);

        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            Log.ForContext(typeof(App)).Fatal(ex, "初始化应用 XAML 资源失败");
            LoggingHelper.CloseAndFlush();
            throw;
        }

        LoggingHelper.LogStartup();

        Host = Microsoft.Extensions.Hosting.Host.
        CreateDefaultBuilder().
        UseContentRoot(AppContext.BaseDirectory).
        ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            // 逐次识别记录是 Trace，日志管线要把它留在内存里供出问题时回放，这里不能先滤掉。
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddSerilog(dispose: true);
        }).
        ConfigureServices((context, services) =>
        {
            // Default Activation Handler
            services.AddTransient<ActivationHandler<LaunchActivatedEventArgs>, DefaultActivationHandler>();

            // Services
            services.AddSingleton(logEntries);
            services.AddSingleton<IAppNotificationService, AppNotificationService>();
            services.AddSingleton<IInAppToastService, InAppToastService>();
            services.AddSingleton<NotificationScreenshotStore>();
            services.AddSingleton<ShinyEncounterNotification>();
            services.AddSingleton<ILocalSettingsService, LocalSettingsService>();
            services.AddSingleton<IThemeSelectorService, ThemeSelectorService>();
            services.AddTransient<INavigationViewService, NavigationViewService>();

            services.AddSingleton<IActivationService, ActivationService>();
            services.AddSingleton<IPageService, PageService>();
            services.AddSingleton<INavigationService, NavigationService>();
            services.AddSingleton<IGameWindowService, GameWindowService>();
            services.AddSingleton<IKeyboardInputService, KeyboardInputService>();
            services.AddSingleton<IMouseInputService, MouseInputService>();
            services.AddSingleton<ManualChallengeScreenRecognizer>();
            services.AddSingleton<WorldRecovery>();
            services.AddSingleton<StaminaCraftingRunner>();
            services.AddSingleton<EveningRestRunner>();
            services.AddSingleton<MailRunner>();
            services.AddSingleton<BattlePassRunner>();
            services.AddSingleton<GiftBallRunner>();
            services.AddSingleton<OnnxTextLocator>();
            services.AddSingleton<GardeningRunner>();
            services.AddSingleton<CropSaleRunner>();
            services.AddSingleton<IClipboardTextService, Win32ClipboardTextService>();
            services.AddSingleton<IRedeemWindowFinder, RedeemWindowFinder>();
            services.AddSingleton<IRedeemCodeService, RedeemCodeService>();
            services.AddSingleton<IAnnouncementService, AnnouncementService>();
            services.AddSingleton<RedeemCodeRunner>();
            services.AddSingleton<IManualChallengeRunner, ManualChallengeRunner>();
            services.AddSingleton<IInterceptionDriverService, InterceptionDriverService>();
            services.AddSingleton<RuntimeTaskService>();
            services.AddSingleton<RuntimeFrameRecognizer>();
            services.AddSingleton<GameSceneRecognizer>();
            services.AddSingleton<BattleScreenRecognizer>();
            services.AddSingleton<AutoBattleInputExecutor>();
            services.AddSingleton<StatisticsUidCoordinatorService>();
            services.AddSingleton<IRuntimeSessionControl>(provider => provider.GetRequiredService<RuntimeTaskService>());
            services.AddSingleton<IRuntimeTaskService>(provider => new RuntimeCoordinator(
                provider.GetRequiredService<RuntimeTaskService>(),
                provider.GetRequiredService<IIndependentTaskService>(),
                provider.GetRequiredService<StatisticsUidCoordinatorService>(),
                provider.GetRequiredService<IGameWindowService>(),
                provider.GetRequiredService<ILogger<RuntimeCoordinator>>()));
            services.AddSingleton<IStatisticsUidCoordinatorService>(
                provider => provider.GetRequiredService<StatisticsUidCoordinatorService>());
            services.AddSingleton<IIndependentTaskService, IndependentTaskService>();
            services.AddSingleton<IHotkeyService, HotkeyService>();
            services.AddSingleton<IRecognitionOverlayService, RecognitionOverlayService>();
            services.AddSingleton<OverlayBackdropGpuStore>();
            services.AddSingleton<InfoOverlayService>();
            services.AddSingleton<IInfoOverlayService>(provider => provider.GetRequiredService<InfoOverlayService>());
            services.AddSingleton<IInfoOverlayNotificationService>(provider => provider.GetRequiredService<InfoOverlayService>());
            services.AddSingleton<IRecognitionRegionConfigService, RecognitionRegionConfigService>();
            services.AddSingleton<IEncounterSeasonConfigService, EncounterSeasonConfigService>();
            services.AddSingleton<EncounterSeasonReminderService>();
            services.AddSingleton<ISpiritCatalogService, SpiritCatalogService>();
            services.AddSingleton<IStatisticsService, StatisticsService>();
            services.AddSingleton<IStatisticsRemoteStore>(_ => new S3StatisticsRemoteStore(
                new HttpClient { Timeout = TimeSpan.FromSeconds(30) }));
            services.AddSingleton<IStatisticsSyncCredentialStore, WindowsStatisticsSyncCredentialStore>();
            services.AddSingleton<IStatisticsSyncService, StatisticsSyncService>();
            services.AddSingleton<IStatisticsUidDetectionService, StatisticsUidDetectionService>();
            services.AddSingleton<IUpdateService, UpdateService>();
            services.AddSingleton<IWindowEnumerationService, WindowEnumerationService>();
            services.AddSingleton<ICaptureBackend, BitBltCaptureBackend>();
            services.AddSingleton<ICaptureBackend, PrintWindowCaptureBackend>();
            services.AddSingleton<ICaptureBackend, WindowsGraphicsCaptureBackend>();
            services.AddSingleton<IScreenCaptureService, ScreenCaptureService>();
            services.AddSingleton<RecognitionDiagnostics>();
            services.AddSingleton<IImageMatchingService, ImageMatchingService>();
#if DEBUG
            services.AddSingleton<ITextRecognitionBackend, PaddleOcrV5TextRecognitionBackend>();
            services.AddSingleton<ITextRecognitionBackend, WindowsOcrTextRecognitionBackend>();
            services.AddSingleton<ITextRecognitionBackend, TesseractTextRecognitionBackend>();
#endif
            services.AddSingleton<OnnxOcrSingleLineTextRecognitionBackend>();
            services.AddSingleton<ITextRecognitionBackend, OnnxOcrTextRecognitionBackend>();
            services.AddSingleton<ITextRecognitionService, TextRecognitionService>();

            // Core Services
            services.AddSingleton<IFileService, FileService>();

            // Views and ViewModels
            services.AddTransient<SettingsViewModel>();
            services.AddTransient<SettingsPage>();
            services.AddTransient<NotificationSettingsViewModel>();
            services.AddTransient<NotificationSettingsPage>();
            services.AddSingleton<MainViewModel>();
            services.AddTransient<MainPage>();
            services.AddSingleton<RealtimeViewModel>();
            services.AddTransient<RealtimePage>();
            services.AddSingleton<TasksViewModel>();
            services.AddTransient<TasksPage>();
            services.AddSingleton<DailyViewModel>();
            services.AddTransient<DailyPage>();
            services.AddSingleton<StatisticsViewModel>();
            services.AddTransient<StatisticsPage>();
            services.AddSingleton<HotkeyViewModel>();
            services.AddTransient<HotkeyPage>();
            services.AddSingleton<LogViewModel>();
            services.AddTransient<LogPage>();
#if DEBUG
            services.AddTransient<TestViewModel>();
            services.AddTransient<TestPage>();
#endif
            services.AddTransient<ShellPage>();
            services.AddTransient<ShellViewModel>();

            // Configuration
            services.Configure<LocalSettingsOptions>(context.Configuration.GetSection(nameof(LocalSettingsOptions)));
            services.Configure<UpdateSourceOptions>(context.Configuration.GetSection(nameof(UpdateSourceOptions)));
            services.Configure<RedeemCodeSourceOptions>(context.Configuration.GetSection(nameof(RedeemCodeSourceOptions)));
            services.Configure<AnnouncementSourceOptions>(context.Configuration.GetSection(nameof(AnnouncementSourceOptions)));
        }).
        Build();

        _ = App.GetService<OnnxOcrSingleLineTextRecognitionBackend>().PrewarmAsync();

        UnhandledException += App_UnhandledException;
        // 界面线程之外的异常不经过上面的事件，另行记录，否则崩溃时日志里什么都没有。
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.ForContext(typeof(App)).Fatal(e.ExceptionObject as Exception, "后台线程出现未处理异常，应用即将退出");
            LoggingHelper.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Log.ForContext(typeof(App)).Error(e.Exception, "后台任务的异常没有被处理");
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log.ForContext(typeof(App)).Fatal(e.Exception, "未处理异常：{Message}", e.Message);
        LoggingHelper.CloseAndFlush();
    }

    protected async override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);

        try
        {
            await App.GetService<IActivationService>().ActivateAsync(args);
        }
        catch (Exception ex)
        {
            Log.ForContext(typeof(App)).Fatal(ex, "启动激活阶段发生未处理异常");
            LoggingHelper.CloseAndFlush();
            throw;
        }
    }
}
