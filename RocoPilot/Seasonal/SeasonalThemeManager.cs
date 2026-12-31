namespace RocoPilot.Seasonal;

/// <summary>
/// 按系统日期自动触发的节日氛围彩蛋（与用户选择的主题色完全解耦，不修改任何原有皮肤资源）。
/// </summary>
public enum SeasonalEvent
{
    None = 0,

    /// <summary>
    /// 圣诞至元旦双旦期（12 月 22 日 – 次年 1 月 3 日）：壁炉雪村封面、封面顶边闪烁小彩灯、轻柔飘雪、卡片顶边粉雪堆积与磨砂角霜。
    /// </summary>
    Christmas = 1,
}

/// <summary>
/// 当前生效的节日彩蛋运行时状态快照（纯值对象，便于单元测试）。
/// </summary>
public sealed record SeasonalThemeState(
    SeasonalEvent ActiveEvent,
    int EventYear)
{
    public static SeasonalThemeState Inactive { get; } = new(
        ActiveEvent: SeasonalEvent.None,
        EventYear: 0);

    public bool IsEffectActive => ActiveEvent != SeasonalEvent.None;
}

/// <summary>
/// 节日氛围彩蛋的日期判定与运行时状态中心（独立于常规主题服务，不读取环境变量、不写入持久化设置）。
/// </summary>
public static class SeasonalThemeManager
{
    public const string DefaultLightCoverAssetUri = "ms-appx:///Assets/LaunchPageCover.png";
    public const string DefaultDarkCoverAssetUri = "ms-appx:///Assets/LaunchPageCoverDark.png";
    public const string ChristmasLightCoverAssetUri = "ms-appx:///Assets/LaunchPageCoverChristmas.jpg";
    public const string ChristmasDarkCoverAssetUri = "ms-appx:///Assets/LaunchPageCoverChristmasDark.jpg";

    private static SeasonalThemeState _currentState = SeasonalThemeState.Inactive;

    public static SeasonalThemeState CurrentState => _currentState;

    public static event EventHandler<SeasonalThemeState>? StateChanged;

#if DEBUG
    /// <summary>
    /// 仅 Debug 调试页使用的内存态初始积雪比例覆盖（null 表示默认从 0 开始逐块堆积），Release 构建完全裁剪。
    /// </summary>
    internal static float? DebugInitialSnowCapFillOverride
    {
        get;
        set;
    }
#endif

    /// <summary>
    /// 应用启动时在创建主界面之前调用一次，按系统当前公历日期初始化节日彩蛋状态。
    /// </summary>
    public static SeasonalThemeState Initialize(Func<DateOnly>? clock = null)
    {
        var today = (clock ?? (() => DateOnly.FromDateTime(DateTime.Now)))();
        var activeEvent = ResolveEvent(today);
        var state = activeEvent == SeasonalEvent.None
            ? SeasonalThemeState.Inactive
            : new SeasonalThemeState(activeEvent, today.Year);

        UpdateState(state);
        return state;
    }

    /// <summary>
    /// 按公历日期解析对应节日彩蛋；圣诞至元旦双旦期生效窗口为每年 12 月 22 日至次年 1 月 3 日。
    /// </summary>
    public static SeasonalEvent ResolveEvent(DateOnly date)
    {
        if ((date.Month == 12 && date.Day >= 22) || (date.Month == 1 && date.Day <= 3))
        {
            return SeasonalEvent.Christmas;
        }

        return SeasonalEvent.None;
    }

    public static string GetLaunchCoverAssetUri(SeasonalEvent activeEvent, bool isDark)
    {
        return activeEvent switch
        {
            SeasonalEvent.Christmas => isDark ? ChristmasDarkCoverAssetUri : ChristmasLightCoverAssetUri,
            _ => isDark ? DefaultDarkCoverAssetUri : DefaultLightCoverAssetUri,
        };
    }

    internal static float? GetInitialSnowCapFillOverride()
    {
#if DEBUG
        return DebugInitialSnowCapFillOverride is { } value
            ? Math.Clamp(value, 0f, 1f)
            : null;
#else
        return null;
#endif
    }

    public static void UpdateState(SeasonalThemeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_currentState == state)
        {
            return;
        }

        _currentState = state;
        StateChanged?.Invoke(null, state);
    }

#if DEBUG
    /// <summary>
    /// 仅 Debug 调试页调用：传入 null 恢复真实系统日期判定，否则临时切换至指定节日效果。
    /// </summary>
    internal static SeasonalThemeState SetDebugOverride(SeasonalEvent? overrideEvent)
    {
        if (overrideEvent is null)
        {
            return Initialize();
        }

        var state = overrideEvent.Value == SeasonalEvent.None
            ? SeasonalThemeState.Inactive
            : new SeasonalThemeState(overrideEvent.Value, DateTime.Now.Year);
        UpdateState(state);
        return state;
    }
#endif
}
