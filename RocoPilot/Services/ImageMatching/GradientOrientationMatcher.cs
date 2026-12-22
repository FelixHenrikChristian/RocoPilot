using System.Runtime.InteropServices;

using OpenCvSharp;

namespace RocoPilot.Services.ImageMatching;

/// <summary>
/// 梯度方向模板匹配（零训练、跨背景/半透明/亮度变化）：
/// 1. Signed（有符号灰度梯度）：保留明暗极性，能区分亮/暗反相按钮，免疫半透明背景与纯色误命中；
/// 2. Unsigned（无符号主色通道倍角梯度）：取 BGR 三通道最大梯度并用 (cos 2θ, sin 2θ) 表示，
///    同时免疫背景明暗反相（如亮雪地 vs 极暗场景下的纯色图标）与纯色块误命中。
/// </summary>
internal static class GradientOrientationMatcher
{
    // 3x3 Sobel 对阶跃高度 ΔI 的响应为 4*ΔI，τ=32 对应约 8 灰阶的软噪声门限。
    private const float SoftNoiseThreshold = 32f;
    private const float SoftNoiseThresholdSquared = SoftNoiseThreshold * SoftNoiseThreshold;
    private const double BlurSigma = 0.85;
    private const float MinStrongEdgeMagnitude = 32f;
    private const float RelativeStrongEdgeRatio = 0.20f;
    private const float FallbackMinEdgeMagnitude = 16f;
    private const float FallbackRelativeEdgeRatio = 0.10f;
    private const int MinimumEdgePixelCount = 8;

    internal sealed class TemplateGradientFeatures(int width, int height, float[] channel1, float[] channel2, int edgeCount)
    {
        public int Width { get; } = width;
        public int Height { get; } = height;
        public float[] Channel1 { get; } = channel1;
        public float[] Channel2 { get; } = channel2;
        public int EdgeCount { get; } = edgeCount;
    }

    internal sealed class SearchGradientFeatures(Mat channel1, Mat channel2) : IDisposable
    {
        public Mat Channel1 { get; } = channel1;
        public Mat Channel2 { get; } = channel2;

        public void Dispose()
        {
            Channel1.Dispose();
            Channel2.Dispose();
        }
    }

    public static SearchGradientFeatures BuildSearchFeatures(Mat searchBgr, bool unsignedDoubleAngle)
    {
        return unsignedDoubleAngle
            ? BuildUnsignedSearchFeatures(searchBgr)
            : BuildSignedSearchFeatures(searchBgr);
    }

    public static TemplateGradientFeatures BuildTemplateFeatures(
        int width,
        int height,
        byte[] bgrPixels,
        byte[]? maskPixels,
        bool unsignedDoubleAngle)
    {
        var pixelHandle = GCHandle.Alloc(bgrPixels, GCHandleType.Pinned);
        GCHandle maskHandle = default;
        var hasMask = false;
        try
        {
            using var templateBgr = Mat.FromPixelData(height, width, MatType.CV_8UC3, pixelHandle.AddrOfPinnedObject());
            Mat? maskMat = null;
            if (maskPixels is not null)
            {
                maskHandle = GCHandle.Alloc(maskPixels, GCHandleType.Pinned);
                hasMask = true;
                maskMat = Mat.FromPixelData(height, width, MatType.CV_8UC1, maskHandle.AddrOfPinnedObject());
            }

            try
            {
                return BuildTemplateFeaturesCore(templateBgr, maskMat, unsignedDoubleAngle);
            }
            finally
            {
                maskMat?.Dispose();
            }
        }
        finally
        {
            if (hasMask) maskHandle.Free();
            pixelHandle.Free();
        }
    }

    public static void Match(
        SearchGradientFeatures search,
        TemplateGradientFeatures template,
        Mat destinationScoreMap)
    {
        if (template.EdgeCount <= 0)
        {
            var rows = search.Channel1.Rows - template.Height + 1;
            var cols = search.Channel1.Cols - template.Width + 1;
            destinationScoreMap.Create(Math.Max(1, rows), Math.Max(1, cols), MatType.CV_32FC1);
            destinationScoreMap.SetTo(Scalar.All(0));
            return;
        }

        var h1 = GCHandle.Alloc(template.Channel1, GCHandleType.Pinned);
        var h2 = GCHandle.Alloc(template.Channel2, GCHandleType.Pinned);
        try
        {
            using var t1 = Mat.FromPixelData(template.Height, template.Width, MatType.CV_32FC1, h1.AddrOfPinnedObject());
            using var t2 = Mat.FromPixelData(template.Height, template.Width, MatType.CV_32FC1, h2.AddrOfPinnedObject());
            using var corr1 = new Mat();
            using var corr2 = new Mat();
            Cv2.MatchTemplate(search.Channel1, t1, corr1, TemplateMatchModes.CCorr);
            Cv2.MatchTemplate(search.Channel2, t2, corr2, TemplateMatchModes.CCorr);
            Cv2.Add(corr1, corr2, destinationScoreMap);
            Cv2.PatchNaNs(destinationScoreMap, 0.0);
        }
        finally
        {
            h2.Free();
            h1.Free();
        }
    }

    private static SearchGradientFeatures BuildSignedSearchFeatures(Mat searchBgr)
    {
        ComputeGraySobel(searchBgr, out var gx, out var gy);
        try
        {
            using var gx2 = new Mat();
            using var gy2 = new Mat();
            using var denom = new Mat();
            Cv2.Multiply(gx, gx, gx2);
            Cv2.Multiply(gy, gy, gy2);
            Cv2.Add(gx2, gy2, denom);
            Cv2.Add(denom, Scalar.All(SoftNoiseThresholdSquared), denom);
            Cv2.Sqrt(denom, denom);

            var nx = new Mat();
            var ny = new Mat();
            Cv2.Divide(gx, denom, nx);
            Cv2.Divide(gy, denom, ny);
            return new SearchGradientFeatures(nx, ny);
        }
        finally
        {
            gx.Dispose();
            gy.Dispose();
        }
    }

    private static SearchGradientFeatures BuildUnsignedSearchFeatures(Mat searchBgr)
    {
        ComputeDominantChannelSobel(searchBgr, out var gx, out var gy, out var mag2);
        try
        {
            using var gx2 = new Mat();
            using var gy2 = new Mat();
            using var numerU = new Mat();
            using var numerV = new Mat();
            using var denom = new Mat();
            Cv2.Multiply(gx, gx, gx2);
            Cv2.Multiply(gy, gy, gy2);
            Cv2.Subtract(gx2, gy2, numerU);
            Cv2.Multiply(gx, gy, numerV, 2.0);
            Cv2.Add(mag2, Scalar.All(SoftNoiseThresholdSquared), denom);

            var u = new Mat();
            var v = new Mat();
            Cv2.Divide(numerU, denom, u);
            Cv2.Divide(numerV, denom, v);
            return new SearchGradientFeatures(u, v);
        }
        finally
        {
            gx.Dispose();
            gy.Dispose();
            mag2.Dispose();
        }
    }

    private static TemplateGradientFeatures BuildTemplateFeaturesCore(
        Mat templateBgr,
        Mat? maskMat,
        bool unsignedDoubleAngle)
    {
        var width = templateBgr.Width;
        var height = templateBgr.Height;
        using var validMask = BuildValidGradientMask(width, height, maskMat);
        // 用掩膜内邻近不透明像素向外延拓 2 像素，消除透明区 (0,0,0) 在高斯模糊与 3x3 Sobel 时向内渗漏的伪边缘。
        using var extrapolatedBgr = maskMat is not null
            ? ExtrapolateMaskedExterior(templateBgr, maskMat, iterations: 2)
            : null;
        var sourceBgr = extrapolatedBgr ?? templateBgr;

        Mat gx;
        Mat gy;
        Mat mag;
        if (unsignedDoubleAngle)
        {
            ComputeDominantChannelSobel(sourceBgr, out gx, out gy, out var mag2);
            mag = new Mat();
            Cv2.Sqrt(mag2, mag);
            mag2.Dispose();
        }
        else
        {
            ComputeGraySobel(sourceBgr, out gx, out gy);
            mag = new Mat();
            Cv2.Magnitude(gx, gy, mag);
        }

        try
        {
            if (TryPackTemplateFeatures(width, height, gx, gy, mag, validMask, unsignedDoubleAngle, out var features))
            {
                return features;
            }

            // 纯色轮廓模板（内部无纹理，仅透明外轮廓携带形状）回退到掩膜边界梯度。
            if (maskMat is not null)
            {
                using var maskFloat = new Mat();
                maskMat.ConvertTo(maskFloat, MatType.CV_32FC1);
                using var maskBlurred = new Mat();
                Cv2.GaussianBlur(maskFloat, maskBlurred, new Size(3, 3), BlurSigma, BlurSigma);
                using var mgx = new Mat();
                using var mgy = new Mat();
                using var mmag = new Mat();
                Cv2.Sobel(maskBlurred, mgx, MatType.CV_32FC1, 1, 0, ksize: 3);
                Cv2.Sobel(maskBlurred, mgy, MatType.CV_32FC1, 0, 1, ksize: 3);
                Cv2.Magnitude(mgx, mgy, mmag);
                using var fullValid = BuildInteriorBorderMask(width, height);
                if (TryPackTemplateFeatures(width, height, mgx, mgy, mmag, fullValid, unsignedDoubleAngle, out var silhouette))
                {
                    return silhouette;
                }
            }

            return new TemplateGradientFeatures(width, height, new float[width * height], new float[width * height], 0);
        }
        finally
        {
            gx.Dispose();
            gy.Dispose();
            mag.Dispose();
        }
    }

    private static bool TryPackTemplateFeatures(
        int width,
        int height,
        Mat gx,
        Mat gy,
        Mat mag,
        Mat validMask,
        bool unsignedDoubleAngle,
        out TemplateGradientFeatures features)
    {
        var count = width * height;
        var gxData = new float[count];
        var gyData = new float[count];
        var magData = new float[count];
        var maskData = new byte[count];
        Marshal.Copy(gx.Data, gxData, 0, count);
        Marshal.Copy(gy.Data, gyData, 0, count);
        Marshal.Copy(mag.Data, magData, 0, count);
        Marshal.Copy(validMask.Data, maskData, 0, count);

        var maxMag = 0f;
        for (var i = 0; i < count; i++)
        {
            if (maskData[i] != 0 && magData[i] > maxMag)
            {
                maxMag = magData[i];
            }
        }

        if (maxMag < FallbackMinEdgeMagnitude)
        {
            features = new TemplateGradientFeatures(width, height, new float[count], new float[count], 0);
            return false;
        }

        var threshold = Math.Max(MinStrongEdgeMagnitude, maxMag * RelativeStrongEdgeRatio);
        var edgeCount = CountEdges(magData, maskData, threshold);
        if (edgeCount < MinimumEdgePixelCount)
        {
            threshold = Math.Max(FallbackMinEdgeMagnitude, maxMag * FallbackRelativeEdgeRatio);
            edgeCount = CountEdges(magData, maskData, threshold);
        }

        if (edgeCount <= 0)
        {
            features = new TemplateGradientFeatures(width, height, new float[count], new float[count], 0);
            return false;
        }

        var c1 = new float[count];
        var c2 = new float[count];
        var invEdgeCount = 1f / edgeCount;
        for (var i = 0; i < count; i++)
        {
            if (maskData[i] == 0 || magData[i] < threshold)
            {
                continue;
            }

            var x = gxData[i];
            var y = gyData[i];
            if (unsignedDoubleAngle)
            {
                var mag2 = (x * x) + (y * y);
                if (mag2 <= 1e-6f) continue;
                var invMag2 = invEdgeCount / mag2;
                c1[i] = ((x * x) - (y * y)) * invMag2;
                c2[i] = (2f * x * y) * invMag2;
            }
            else
            {
                var invMag = invEdgeCount / magData[i];
                c1[i] = x * invMag;
                c2[i] = y * invMag;
            }
        }

        features = new TemplateGradientFeatures(width, height, c1, c2, edgeCount);
        return true;
    }

    private static int CountEdges(float[] magData, byte[] maskData, float threshold)
    {
        var count = 0;
        for (var i = 0; i < magData.Length; i++)
        {
            if (maskData[i] != 0 && magData[i] >= threshold)
            {
                count++;
            }
        }

        return count;
    }

    private static Mat ExtrapolateMaskedExterior(Mat bgr, Mat mask, int iterations)
    {
        var channels = Cv2.Split(bgr);
        using var valid = new Mat();
        mask.ConvertTo(valid, MatType.CV_32FC1, 1.0 / 255.0);
        var floatChannels = new Mat[channels.Length];
        try
        {
            for (var c = 0; c < channels.Length; c++)
            {
                floatChannels[c] = new Mat();
                channels[c].ConvertTo(floatChannels[c], MatType.CV_32FC1);
                Cv2.Multiply(floatChannels[c], valid, floatChannels[c]);
            }

            using var kernel = new Mat(3, 3, MatType.CV_32FC1, Scalar.All(1.0));
            for (var step = 0; step < iterations; step++)
            {
                using var neighborCount = new Mat();
                Cv2.Filter2D(valid, neighborCount, MatType.CV_32FC1, kernel, borderType: BorderTypes.Constant);
                using var missing = new Mat();
                using var hasNeighbor = new Mat();
                using var fillMask = new Mat();
                Cv2.Compare(valid, Scalar.All(0.5), missing, CmpTypes.LT);
                Cv2.Compare(neighborCount, Scalar.All(0.5), hasNeighbor, CmpTypes.GT);
                Cv2.BitwiseAnd(missing, hasNeighbor, fillMask);

                using var safeDenom = new Mat();
                Cv2.Max(neighborCount, Scalar.All(1.0), safeDenom);
                for (var c = 0; c < floatChannels.Length; c++)
                {
                    using var neighborSum = new Mat();
                    using var avg = new Mat();
                    Cv2.Filter2D(floatChannels[c], neighborSum, MatType.CV_32FC1, kernel, borderType: BorderTypes.Constant);
                    Cv2.Divide(neighborSum, safeDenom, avg);
                    avg.CopyTo(floatChannels[c], fillMask);
                }

                valid.SetTo(Scalar.All(1.0), fillMask);
            }

            for (var c = 0; c < channels.Length; c++)
            {
                floatChannels[c].ConvertTo(channels[c], MatType.CV_8UC1);
            }

            var merged = new Mat();
            Cv2.Merge(channels, merged);
            return merged;
        }
        finally
        {
            foreach (var ch in channels) ch.Dispose();
            foreach (var fch in floatChannels) fch?.Dispose();
        }
    }

    private static Mat BuildValidGradientMask(int width, int height, Mat? maskMat)
    {
        if (maskMat is null)
        {
            return BuildInteriorBorderMask(width, height);
        }

        // 腐蚀 1 像素：确保 3x3 Sobel 与模糊核不跨越透明外缘，避免透明区域脏像素污染模板梯度。
        var eroded = new Mat();
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        Cv2.Erode(maskMat, eroded, kernel, borderType: BorderTypes.Constant, borderValue: Scalar.All(0));
        return eroded;
    }

    private static Mat BuildInteriorBorderMask(int width, int height)
    {
        var mask = new Mat(height, width, MatType.CV_8UC1, Scalar.All(255));
        if (width >= 5 && height >= 5)
        {
            // 忽略最外圈 1 像素，避免边界复制带来的伪梯度。
            Cv2.Rectangle(mask, new Rect(0, 0, width, height), Scalar.All(0), thickness: 1);
        }

        return mask;
    }

    private static void ComputeGraySobel(Mat bgr, out Mat gx, out Mat gy)
    {
        using var gray = new Mat();
        using var grayFloat = new Mat();
        using var blurred = new Mat();
        Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
        gray.ConvertTo(grayFloat, MatType.CV_32FC1);
        Cv2.GaussianBlur(grayFloat, blurred, new Size(3, 3), BlurSigma, BlurSigma);
        gx = new Mat();
        gy = new Mat();
        Cv2.Sobel(blurred, gx, MatType.CV_32FC1, 1, 0, ksize: 3);
        Cv2.Sobel(blurred, gy, MatType.CV_32FC1, 0, 1, ksize: 3);
    }

    private static void ComputeDominantChannelSobel(Mat bgr, out Mat bestGx, out Mat bestGy, out Mat bestMag2)
    {
        var channels = Cv2.Split(bgr);
        bestGx = new Mat();
        bestGy = new Mat();
        bestMag2 = new Mat();
        try
        {
            for (var c = 0; c < channels.Length; c++)
            {
                using var chFloat = new Mat();
                using var blurred = new Mat();
                using var cgx = new Mat();
                using var cgy = new Mat();
                using var cgx2 = new Mat();
                using var cgy2 = new Mat();
                using var cmag2 = new Mat();
                channels[c].ConvertTo(chFloat, MatType.CV_32FC1);
                Cv2.GaussianBlur(chFloat, blurred, new Size(3, 3), BlurSigma, BlurSigma);
                Cv2.Sobel(blurred, cgx, MatType.CV_32FC1, 1, 0, ksize: 3);
                Cv2.Sobel(blurred, cgy, MatType.CV_32FC1, 0, 1, ksize: 3);
                Cv2.Multiply(cgx, cgx, cgx2);
                Cv2.Multiply(cgy, cgy, cgy2);
                Cv2.Add(cgx2, cgy2, cmag2);

                if (c == 0)
                {
                    cgx.CopyTo(bestGx);
                    cgy.CopyTo(bestGy);
                    cmag2.CopyTo(bestMag2);
                }
                else
                {
                    using var stronger = new Mat();
                    Cv2.Compare(cmag2, bestMag2, stronger, CmpTypes.GT);
                    cgx.CopyTo(bestGx, stronger);
                    cgy.CopyTo(bestGy, stronger);
                    cmag2.CopyTo(bestMag2, stronger);
                }
            }
        }
        finally
        {
            foreach (var channel in channels)
            {
                channel.Dispose();
            }
        }
    }
}
