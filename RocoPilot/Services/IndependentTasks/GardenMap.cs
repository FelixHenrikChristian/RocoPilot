using OpenCvSharp;
using OpenCvSharp.Features2D;

namespace RocoPilot.Services.IndependentTasks;

// 每次种植任务只提取一次底图特征。每帧小地图独立定位，坐标以田地左上角为原点。
internal sealed class GardenMap : IDisposable
{
    public const int MinimapSize = 288;
    private static readonly Point Player = new(MinimapSize - 121, 137);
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
        using var descriptors = new Mat();
        _sift.DetectAndCompute(gray, _mask, out var points, descriptors);
        if (points.Length < MinInliers) return null;

        // 保留能明确区分第一、第二近邻的点，同一位置的多个特征方向只计一次。
        var pairs = _matcher.KnnMatch(descriptors, _descriptors, 2)
            .Where(pair => pair[0].Distance < .78 * pair[1].Distance)
            .OrderBy(pair => pair[0].Distance / pair[1].Distance)
            .Select(pair => (Mini: points[pair[0].QueryIdx].Pt, Map: _points[pair[0].TrainIdx].Pt))
            .DistinctBy(p => (Math.Round(p.Mini.X), Math.Round(p.Mini.Y)))
            .DistinctBy(p => (Math.Round(p.Map.X), Math.Round(p.Map.Y)))
            .ToArray();
        if (pairs.Length < MinInliers) return null;

        using var from = InputArray.Create(pairs.Select(p => p.Mini).ToArray());
        using var to = InputArray.Create(pairs.Select(p => p.Map).ToArray());
        using var inliers = new Mat();
        using var fit = Cv2.EstimateAffinePartial2D(from, to, inliers, ransacReprojThreshold: 2);
        if (fit is null || fit.Empty() || Cv2.CountNonZero(inliers) < MinInliers) return null;

        // 两张图都朝北。只匹配到相同图标时，比例或方向往往与地形不符。
        var a = fit.At<double>(0, 0);
        var b = fit.At<double>(1, 0);
        if (Math.Abs(Math.Sqrt(a * a + b * b) - MapScale) > .09 || Math.Abs(Math.Atan2(b, a)) > Math.PI / 36)
            return null;

        // 底图中田地中心为 (176.5, 168)，标准小地图上 5×3 块地共占 74×44 像素。
        var x = a * Player.X - b * Player.Y + fit.At<double>(0, 2);
        var y = b * Player.X + a * Player.Y + fit.At<double>(1, 2);
        return new GardenPosition(2.5 + (x - 176.5) / MapScale * 5 / 74,
                                  1.5 + (y - 168) / MapScale * 3 / 44);
    }

    public void Dispose()
    {
        _descriptors.Dispose();
        _mask.Dispose();
        _matcher.Dispose();
        _sift.Dispose();
    }
}
