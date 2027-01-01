using OpenCvSharp;
using RocoPilot.Models.Capture;
using RocoPilot.Services.Recognition;

namespace RocoPilot.Services.IndependentTasks;

// Positions are expressed in plot widths/heights from the north-west corner of the soil.
internal readonly record struct GardenPosition(double Column, double Row)
{
    public string? DirectionTo(double column, double row)
    {
        if (Math.Abs(Column - column) > .32) return Column < column ? "D" : "A";
        if (Math.Abs(Row - row) > .32) return Row < row ? "S" : "W";
        return null;
    }
}

internal sealed class GardenVision
{
    private readonly CapturedFrame _frame;
    private readonly int _x, _y, _width, _height;
    private readonly double _scale;

    public GardenVision(CapturedFrame frame, CaptureTargetWindow window)
    {
        _frame = frame;
        RecognitionRegionImageHelper.TryGetClientAreaInCapturedFrame(frame, window, out _x, out _y, out _width, out _height);
        _scale = Math.Min(_width / 2048d, _height / 1152d);
    }

    private (int R, int G, int B) Pixel(int x, int y)
    {
        var i = (y * _frame.Width + x) * 4;
        return (_frame.Pixels[i + 2], _frame.Pixels[i + 1], _frame.Pixels[i]);
    }

    public GardenPosition? Locate(GardenMap garden)
    {
        var side = (int)Math.Round(GardenMap.MinimapSize * _scale);
        using var frame = Mat.FromPixelData(_frame.Height, _frame.Width, MatType.CV_8UC4, _frame.Pixels);
        using var corner = new Mat(frame, new Rect(_x + _width - side, _y, side, side));
        return garden.Match(corner);
    }

    public async Task<(int X, int Y, bool IsTeleport)?> EntranceClick(
        DailyTaskScreen screen, GardenMap garden, CancellationToken token)
    {
        if (await screen.Garden(token) is null) return null;

        // 列表和详情背后仍能匹配到地图，先处理前景，避免再次点击入口。
        var detail = await screen.Find("gardening/entrance-detail", 1300, 0, 1450, 110, token);
        var button = detail != null
            ? await screen.Teleport(token)
            : await screen.Find("gardening/entrance-option", 1450, 270, 1930, 895, token, .90);
        if (button != null)
            return (screen.ClientX(button.X + button.Width / 2d), screen.ClientY(button.Y + button.Height / 2d), detail != null);
        if (detail != null) return null;

        using var frame = Mat.FromPixelData(_frame.Height, _frame.Width, MatType.CV_8UC4, _frame.Pixels);
        using var client = new Mat(frame, new Rect(_x, _y, _width, _height));
        if (garden.LocateEntrance(client) is not { } entrance) return null;
        return (screen.ClientX(_x + entrance.X), screen.ClientY(_y + entrance.Y), false);
    }

    // The white rim encloses a blue drop or orange bag. Probe at
    // multiple radii so that a distant bubble counts just as much as a nearby one.
    public bool HasCareBubble()
    {
        var area = RecognitionRegionImageHelper.MapReferenceArea(_x, _y, _width, _height, 2048, 1152,
            110, 115, 1740, 660);
        var stride = Math.Max(1, (int)(3 * _scale));
        bool Cream(int x, int y)
        {
            var (r, g, b) = Pixel(x, y);
            return r >= 218 && g >= 216 && b >= 204 && r - b is >= 0 and < 30 && Math.Abs(r - g) < 12;
        }
        for (var y = area.Y; y < area.Y + area.Height; y += stride)
        for (var x = area.X; x < area.X + area.Width; x += stride)
        {
            var (r, g, b) = Pixel(x, y);
            var ink = (r is > 45 and < 115 && g is > 127 and < 191 && b - g is > 22 and < 64 && g - r > 52)
                  || (r > 189 && g is > 98 and < 166 && b is > 41 and < 115 && r - g > 55);
            if (!ink) continue;
            for (var radius = 10; radius <= 44; radius += 3)
            {
                var d = (int)Math.Round(radius * _scale);
                if (Cream(x - d, y) && Cream(x + d, y) && Cream(x, y - d) && Cream(x, y + d)
                    && Cream(x - d * 3 / 4, y - d * 3 / 4) && Cream(x + d * 3 / 4, y + d * 3 / 4))
                    return true;
            }
        }
        return false;
    }
}


internal static class GardenPrompts
{
    public static async Task<bool> CanPlant(this DailyTaskScreen screen, CancellationToken token)
    {
        var label = await screen.Find("gardening/plant", 1240, 578, 1350, 635, token);
        if (label == null) return false;
        var key = await screen.Find("gardening/f-key", 1140, 578, 1230, 635, token, .90);
        return key != null && Math.Abs((key.Y + key.Height / 2d) - (label.Y + label.Height / 2d)) < 8 * screen.Scale;
    }

    public static async Task<bool> HasHarvestPrompt(this DailyTaskScreen screen, CancellationToken token)
    {
        // 已按近中远多档透视尺度枚举，不再对每档重复 5 组微缩放搜索，将空田耗时压到原来的 1/4 左右。
        foreach (var size in new[] { 1d, .77, .88, 1.13, 1.27, 1.58 })
            if (await screen.Find("gardening/harvest", 260, 150, 1650, 660, token, .92, size, scaleTolerance: 0) != null) return true;
        return false;
    }

}
