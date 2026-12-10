using RocoPilot.Contracts.Services.Capture;
using RocoPilot.Models.Capture;

namespace RocoPilot.Services.RedeemCodes;

public interface IRedeemWindowFinder
{
    CaptureTargetWindow? FindRedeemWindow();
}

/// <summary>
/// 查找游戏点击「兑换码 → 前往」后弹出的独立「CDKey兑换页」窗口。
/// </summary>
public sealed class RedeemWindowFinder(IWindowEnumerationService windowEnumeration) : IRedeemWindowFinder
{
    public CaptureTargetWindow? FindRedeemWindow()
    {
        return windowEnumeration
            .GetVisibleWindows()
            .Where(IsRedeemPageWindow)
            .OrderByDescending(window => window.Width * window.Height)
            .FirstOrDefault();
    }

    internal static bool IsRedeemPageWindow(CaptureTargetWindow window)
    {
        var title = window.Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        return title.Contains("CDKey兑换页", StringComparison.OrdinalIgnoreCase)
            || (title.Contains("CDKey", StringComparison.OrdinalIgnoreCase)
                && title.Contains("兑换", StringComparison.OrdinalIgnoreCase));
    }
}
