using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Models.Capture;
using RocoPilot.Services;

namespace RocoPilot.Tests;

[TestClass]
public sealed class GameWindowServiceTests
{
    [TestMethod]
    public async Task WaitForGameExitAsyncCompletesPromptlyWhenProcessTerminates()
    {
        var service = new GameWindowService(new EmptyWindowEnumerationStub());
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", "/c more")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        });
        Assert.IsNotNull(process);

        try
        {
            var target = new CaptureTargetWindow
            {
                ProcessId = process.Id,
                ProcessName = process.ProcessName
            };

            Assert.IsTrue(service.IsGameWindowAlive(target));

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var waitTask = service.WaitForGameExitAsync(target, cts.Token);
            Assert.IsFalse(waitTask.IsCompleted);

            process.Kill(entireProcessTree: true);
            await waitTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsFalse(service.IsGameWindowAlive(target));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    [TestMethod]
    public async Task IsGameWindowAliveValidatesWindowHandleAndProcessIdentity()
    {
        var service = new GameWindowService(new EmptyWindowEnumerationStub());
        using var current = Process.GetCurrentProcess();

        Assert.IsTrue(service.IsGameWindowAlive(new CaptureTargetWindow
        {
            ProcessId = current.Id,
            ProcessName = current.ProcessName
        }));

        Assert.IsFalse(service.IsGameWindowAlive(new CaptureTargetWindow
        {
            ProcessId = current.Id,
            ProcessName = "OtherGameProcess"
        }));

        var invalidWindow = new CaptureTargetWindow { Hwnd = new IntPtr(0x7FFF_1234) };
        Assert.IsFalse(service.IsGameWindowAlive(invalidWindow));
        await service.WaitForGameExitAsync(invalidWindow).WaitAsync(TimeSpan.FromSeconds(2));
    }

    private sealed class EmptyWindowEnumerationStub : IWindowEnumerationService
    {
        public IReadOnlyList<CaptureTargetWindow> GetVisibleWindows() => [];
    }
}
