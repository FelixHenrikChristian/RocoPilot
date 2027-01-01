using OpenCvSharp;
using OpenCvSharp.Features2D;

namespace RocoPilot.Services.IndependentTasks;

// 大地图入口和小地图角色共用一张底图，每次种植任务只提取一次底图特征。
internal sealed class GardenMap : IDisposable
{
    public const int MinimapSize = 288;
    private static readonly Point Player = new(MinimapSize - 121, 137);
    private static readonly Point2d Entrance = new(168.5, 429);
    private const int MinInliers = 8;
    private const double MapScale = 1.285;
    private readonly SIFT _sift = SIFT.Create(contrastThreshold: .02);
    private readonly BFMatcher _matcher = new(NormTypes.L2);
    private readonly Mat _mask = new(MinimapSize, MinimapSize, MatType.CV_8UC1, Scalar.Black);
    private readonly Mat _descriptors = new();
    private readonly KeyPoint[] _points;

    public GardenMap(string templateDirectory)
    {
        var path = Path.Combine(templateDirectory, "2048x1152", "gardening", "field-map.png");
        using var map = Cv2.ImDecode(File.ReadAllBytes(path), ImreadModes.Grayscale);
        _sift.DetectAndCompute(map, null, out _points, _descriptors);

        // 排除小地图外框和玩家箭头。
        Cv2.Circle(_mask, Player, 85, Scalar.White, -1);
        Cv2.Circle(_mask, Player, 19, Scalar.Black, -1);
    }

    public GardenPosition? Match(Mat corner)
    {
        using var minimap = corner.Resize(_mask.Size(), interpolation: InterpolationFlags.Linear);
        using var gray = minimap.CvtColor(ColorConversionCodes.BGRA2GRAY);
        if (Project(gray, new Point2d(Player.X, Player.Y), minimap: true) is not { } position) return null;

        // 底图中田地中心为 (176.5, 168)，标准小地图上 5×3 块地共占 74×44 像素。
        return new GardenPosition(2.5 + (position.X - 176.5) / MapScale * 5 / 74,
                                  1.5 + (position.Y - 168) / MapScale * 3 / 44);
    }

    public Point2d? LocateEntrance(Mat client)
    {
        // 大地图只需定位入口，缩小后仍有足够的道路和田地特征。
        var scale = Math.Min(1, 768d / client.Width);
        using var map = client.Resize(new Size(), scale, scale, InterpolationFlags.Area);
        using var gray = map.CvtColor(ColorConversionCodes.BGRA2GRAY);
        if (Project(gray, Entrance, minimap: false) is not { } point) return null;
        if (point.X < 0 || point.Y < 0 || point.X >= map.Width || point.Y >= map.Height) return null;
        return new Point2d(point.X / scale, point.Y / scale);
    }

    private Point2d? Project(Mat gray, Point2d point, bool minimap)
    {
        using var descriptors = new Mat();
        using var mask = minimap ? InputArray.Create(_mask) : null;
        _sift.DetectAndCompute(gray, mask, out var points, descriptors);
        if (points.Length < MinInliers) return null;

        // 保留能明确区分第一、第二近邻的点，同一位置的多个特征方向只计一次。
        var pairs = _matcher.KnnMatch(descriptors, _descriptors, 2)
            .Where(pair => pair[0].Distance < .78 * pair[1].Distance)
            .OrderBy(pair => pair[0].Distance / pair[1].Distance)
            .Select(pair => (Screen: points[pair[0].QueryIdx].Pt, Map: _points[pair[0].TrainIdx].Pt))
            .DistinctBy(p => (Math.Round(p.Screen.X), Math.Round(p.Screen.Y)))
            .DistinctBy(p => (Math.Round(p.Map.X), Math.Round(p.Map.Y)))
            .ToArray();
        if (pairs.Length < MinInliers) return null;

        // 小地图把玩家投到底图，大地图把底图上的入口投到屏幕。
        using var screenPoints = InputArray.Create(pairs.Select(p => p.Screen).ToArray());
        using var mapPoints = InputArray.Create(pairs.Select(p => p.Map).ToArray());
        var (from, to) = minimap ? (screenPoints, mapPoints) : (mapPoints, screenPoints);
        using var inliers = new Mat();
        using var fit = Cv2.EstimateAffinePartial2D(from, to, inliers, ransacReprojThreshold: 2);
        if (fit is null || fit.Empty() || Cv2.CountNonZero(inliers) < MinInliers) return null;

        // 两张图都朝北，只有小地图的比例固定。
        var a = fit.At<double>(0, 0);
        var b = fit.At<double>(1, 0);
        if (Math.Abs(Math.Atan2(b, a)) > Math.PI / 36) return null;
        if (minimap && Math.Abs(Math.Sqrt(a * a + b * b) - MapScale) > .09) return null;
        return new Point2d(a * point.X - b * point.Y + fit.At<double>(0, 2),
                           b * point.X + a * point.Y + fit.At<double>(1, 2));
    }

    public void Dispose()
    {
        _descriptors.Dispose();
        _mask.Dispose();
        _matcher.Dispose();
        _sift.Dispose();
    }
}
