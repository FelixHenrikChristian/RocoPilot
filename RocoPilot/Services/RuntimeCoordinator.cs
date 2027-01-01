using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RocoPilot.Contracts.Services;
using RocoPilot.Models.Overlay;
using RocoPilot.Models.Runtime;

namespace RocoPilot.Services;

/// <summary>应用运行入口：统一编排 UID 准备、实时任务与依赖会话的独立任务。</summary>
public sealed class RuntimeCoordinator(
    IRuntimeTaskService runtime,
    IIndependentTaskService independentTasks,
    StatisticsUidCoordinatorService uidCoordinator,
    IGameWindowService? gameWindow = null,
    ILogger<RuntimeCoordinator>? logger = null) : IRuntimeTaskService
{
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly ILogger _logger = logger ?? NullLogger<RuntimeCoordinator>.Instance;
    private CancellationTokenSource? _gameExitWatchCts;

    public event EventHandler? SettingsChanged
    {
        add => runtime.SettingsChanged += value;
        remove => runtime.SettingsChanged -= value;
    }

    public event EventHandler<RuntimeTaskStateChangedEventArgs>? StateChanged;

    public bool IsRunning => runtime.IsRunning;
    public RuntimeTaskState? CurrentState => runtime.CurrentState;
    public bool EncounterStatisticsEnabled => runtime.EncounterStatisticsEnabled;
    public bool AutoSkipEnabled => runtime.AutoSkipEnabled;
    public bool InfoOverlayEncounterPanelEnabled => runtime.InfoOverlayEncounterPanelEnabled;
    public int InfoOverlayOpacityPercent => runtime.InfoOverlayOpacityPercent;
    public InfoOverlayMaterial InfoOverlayMaterial => runtime.InfoOverlayMaterial;
    public int InfoOverlayLiquidGlassTintPercent => runtime.InfoOverlayLiquidGlassTintPercent;
    public double InfoOverlayLiquidGlassBlurPx => runtime.InfoOverlayLiquidGlassBlurPx;
    public AutoBattleSettings AutoBattleSettings => runtime.AutoBattleSettings;

    public async Task<RuntimeTaskStartResult> StartAsync(RuntimeTaskStartOptions options, CancellationToken cancellationToken = default)
    {
        RuntimeTaskState? startedState = null;
        CancellationTokenSource? watchCts = null;
        RuntimeTaskStartResult result;
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (runtime.IsRunning) return await runtime.StartAsync(options, cancellationToken);
            var preparation = await uidCoordinator.PrepareStartAsync(options, cancellationToken);
            result = await runtime.StartAsync(options, cancellationToken);
            if (!result.Success || result.State is null)
            {
                uidCoordinator.Clear();
                return result;
            }
            var message = uidCoordinator.CompleteStart(preparation);
            startedState = result.State;
            watchCts = CreateGameExitWatch();
            result = RuntimeTaskStartResult.Started(result.State,
                string.IsNullOrWhiteSpace(message) ? result.Message : $"{result.Message} {message}");
        }
        catch (OperationCanceledException)
        {
            uidCoordinator.Clear();
            return RuntimeTaskStartResult.Failed("启动任务已取消。");
        }
        finally { _lifecycle.Release(); }

        if (startedState is not null)
        {
            NotifyStateChanged(isRunning: true);
            if (watchCts is not null)
            {
                _ = Task.Run(() => MonitorGameExitAsync(startedState, watchCts), CancellationToken.None);
            }
        }

        return result;
    }

    public async Task StopAsync()
    {
        var stopped = false;
        try
        {
            await _lifecycle.WaitAsync();
            try
            {
                var wasRunning = runtime.IsRunning;
                CancelGameExitMonitor();
                try { await StopAllTasksCoreAsync(); }
                finally { stopped = wasRunning && !runtime.IsRunning; }
            }
            finally { _lifecycle.Release(); }
        }
        finally
        {
            if (stopped)
            {
                NotifyStateChanged(isRunning: false, RuntimeStopReason.Manual);
            }
        }
    }

    public Task LoadSettingsAsync(CancellationToken cancellationToken = default) => runtime.LoadSettingsAsync(cancellationToken);
    public void SetEncounterStatisticsEnabled(bool isEnabled)
    {
        runtime.SetEncounterStatisticsEnabled(isEnabled);
    }
    public void SetRecognitionOverlayEnabled(bool isEnabled) => runtime.SetRecognitionOverlayEnabled(isEnabled);
    public void SetInfoOverlayEnabled(bool isEnabled) => runtime.SetInfoOverlayEnabled(isEnabled);
    public void SetInfoOverlayLocked(bool isLocked) => runtime.SetInfoOverlayLocked(isLocked);
    public void SetInfoOverlayEncounterPanelEnabled(bool isEnabled) => runtime.SetInfoOverlayEncounterPanelEnabled(isEnabled);
    public void SetInfoOverlayOpacityPercent(int opacityPercent) => runtime.SetInfoOverlayOpacityPercent(opacityPercent);
    public void SetInfoOverlayMaterial(InfoOverlayMaterial material) => runtime.SetInfoOverlayMaterial(material);
    public void SetInfoOverlayLiquidGlassTintPercent(int tintPercent) => runtime.SetInfoOverlayLiquidGlassTintPercent(tintPercent);
    public void SetInfoOverlayLiquidGlassBlurPx(double blurPx) => runtime.SetInfoOverlayLiquidGlassBlurPx(blurPx);
    public void SetAutoBattleSettings(AutoBattleSettings settings) => runtime.SetAutoBattleSettings(settings);
    public void SetAutoSkipEnabled(bool isEnabled) => runtime.SetAutoSkipEnabled(isEnabled);

    private CancellationTokenSource? CreateGameExitWatch()
    {
        CancelGameExitMonitor();
        if (gameWindow is null)
        {
            return null;
        }

        var watchCts = new CancellationTokenSource();
        _gameExitWatchCts = watchCts;
        return watchCts;
    }

    private void CancelGameExitMonitor()
    {
        var watchCts = Interlocked.Exchange(ref _gameExitWatchCts, null);
        if (watchCts is null)
        {
            return;
        }

        try
        {
            watchCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task MonitorGameExitAsync(RuntimeTaskState state, CancellationTokenSource watchCts)
    {
        try
        {
            if (watchCts.IsCancellationRequested)
            {
                return;
            }

            await gameWindow!.WaitForGameExitAsync(state.TargetWindow, watchCts.Token).ConfigureAwait(false);
            if (watchCts.IsCancellationRequested)
            {
                return;
            }

            await StopDueToGameExitAsync(state, watchCts).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (watchCts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "监听游戏终止状态时发生异常");
        }
        finally
        {
            _ = Interlocked.CompareExchange(ref _gameExitWatchCts, null, watchCts);
            watchCts.Dispose();
        }
    }

    private async Task StopDueToGameExitAsync(RuntimeTaskState state, CancellationTokenSource watchCts)
    {
        var stopped = false;
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(runtime.CurrentState, state))
            {
                return;
            }

            _ = Interlocked.CompareExchange(ref _gameExitWatchCts, null, watchCts);
            _logger.LogInformation("检测到目标游戏已终止（{Window}），正在自动停止所有任务", state.TargetWindow.DisplayName);
            try
            {
                await StopAllTasksCoreAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "游戏终止后自动停止任务时发生异常");
            }

            stopped = true;
        }
        finally { _lifecycle.Release(); }

        if (stopped)
        {
            NotifyStateChanged(isRunning: false, RuntimeStopReason.GameExited);
        }
    }

    private async Task StopAllTasksCoreAsync()
    {
        try { await independentTasks.StopAsync().ConfigureAwait(false); }
        finally
        {
            uidCoordinator.Clear();
            await runtime.StopAsync().ConfigureAwait(false);
        }
    }

    private void NotifyStateChanged(bool isRunning, RuntimeStopReason stopReason = RuntimeStopReason.None)
    {
        StateChanged?.Invoke(this, new RuntimeTaskStateChangedEventArgs(isRunning, stopReason));
    }
}
