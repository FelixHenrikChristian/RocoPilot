using System.Runtime.InteropServices;
using System.Text;

namespace RocoPilot.Rendering;

/// <summary>
/// 液态玻璃 Direct2D 1 HLSL 像素着色器源码与运行期字节码编译缓存（使用系统内置 d3dcompiler_47.dll，
/// 无需外部 fxc.exe 或修改 TargetFramework）。
/// </summary>
internal static class LiquidGlassShaderBytecode
{
    private const uint D3DCompileOptimizationLevel3 = 1u << 15;
    private static readonly Lazy<byte[]> CachedBytecode = new(CompileCore, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// 基于圆角矩形 SDF 凸透镜曲率（Glisse / iOS 光学模型）实现真实边缘弯曲折射、RGB 棱镜色散、
    /// 色彩微提亮、暗冰玻璃着色、底部焦散与亚像素对角受光边缘。
    /// </summary>
    private const string HlslSource = """
        Texture2D InputTexture : register(t0);
        SamplerState InputSampler : register(s0);

        cbuffer constants : register(b0)
        {
            float widthPx;
            float heightPx;
            float cornerRadiusPx;
            float bevelWidthPx;
            float refractStrengthPx;
            float dispersion;
            float zoom;
            float tintOpacity;
            float bezelShine;
            float causticStrength;
            float3 tintRgb;
            float3 accentRgb;
        };

        float RoundedRectSdf(float2 p, float2 halfSize, float radius)
        {
            float2 q = abs(p) - halfSize + float2(radius, radius);
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
        }

        float4 main(
            float4 clipSpace : SV_POSITION,
            float4 scenePos  : SCENE_POSITION,
            float4 uv0       : TEXCOORD0) : SV_TARGET
        {
            float2 pos = scenePos.xy;
            float2 halfSize = float2(widthPx * 0.5, heightPx * 0.5);
            float2 center = halfSize;
            float2 local = pos - center;
            float maxRadius = max(1.0, min(halfSize.x, halfSize.y) - 0.5);
            float radius = clamp(cornerRadiusPx, 1.0, maxRadius);

            // 1. 圆角矩形 SDF 与抗锯齿边界遮罩
            float dist = RoundedRectSdf(local, halfSize, radius);
            float mask = 1.0 - smoothstep(-0.75, 0.75, dist);
            if (mask <= 0.0005)
            {
                return float4(0.0, 0.0, 0.0, 0.0);
            }

            // 2. 平滑折射场法线（转角圆滑，无对角折痕）
            float bevel = clamp(bevelWidthPx, 4.0, max(4.0, maxRadius));
            float fieldRadius = clamp(max(radius, bevel), 1.0, maxRadius);
            float eps = 1.25;
            float fd = RoundedRectSdf(local, halfSize, fieldRadius);
            float2 gradField = float2(
                RoundedRectSdf(local + float2(eps, 0.0), halfSize, fieldRadius) - fd,
                RoundedRectSdf(local + float2(0.0, eps), halfSize, fieldRadius) - fd);
            float gradLen = length(gradField);
            float2 way = gradLen > 1e-4 ? (gradField / gradLen) : float2(0.0, 1.0);

            float2 gradShape = float2(
                RoundedRectSdf(local + float2(eps, 0.0), halfSize, radius) - dist,
                RoundedRectSdf(local + float2(0.0, eps), halfSize, radius) - dist);
            float shapeLen = length(gradShape);
            float2 dir = shapeLen > 1e-4 ? (gradShape / shapeLen) : way;

            // 3. 四分之一圆凸透镜曲率：靠近边缘强烈向内弯曲折射，中心保持平直可读
            float x = clamp(-dist / bevel, 0.0, 1.0);
            float curve = 1.0 - sqrt(max(0.0, (2.0 - x) * x));
            float pull = refractStrengthPx * curve;

            float safeZoom = max(0.85, zoom);
            float2 targetPos = center + local / safeZoom - way * pull;
            float2 deltaPx = targetPos - pos;
            float2 sampleUv = uv0.xy + deltaPx * uv0.zw;
            float2 spreadUv = (way * (pull * dispersion)) * uv0.zw;

            // 4. 沿折射方向的 RGB 棱镜色散采样（仅在弯曲边缘自然显现，中心零色散）
            float r = InputTexture.Sample(InputSampler, sampleUv + spreadUv).r;
            float g = InputTexture.Sample(InputSampler, sampleUv).g;
            float b = InputTexture.Sample(InputSampler, sampleUv - spreadUv).b;
            float3 glass = float3(r, g, b);

            // 5. 晶莹色彩微提亮
            float luma = dot(glass, float3(0.2126, 0.7152, 0.0722));
            glass = saturate(lerp(float3(luma, luma, luma), glass, 1.18));

            // 6. 柔和暗冰玻璃着色（中段比边缘略透，既保留折射画面又确保浅色文字可读）
            float edgeFactor = 1.0 - x;
            float effectiveTint = clamp(tintOpacity * (0.86 + 0.24 * edgeFactor), 0.0, 0.88);
            glass = lerp(glass, tintRgb, effectiveTint);

            // 7. 内壁微弱光学厚度阴影
            float innerBand = smoothstep(-bevel * 0.28, -bevel * 0.03, dist);
            float up = clamp(-dir.y, 0.0, 1.0);
            float left = clamp(-dir.x, 0.0, 1.0);
            float down = clamp(dir.y, 0.0, 1.0);
            glass *= 1.0 - innerBand * (up * 0.08 + left * 0.05 + down * 0.04);

            // 8. 极柔和的上方曲面环境漫射（克制不发白）
            float ny = local.y / max(1.0, halfSize.y);
            float topSoft = (1.0 - smoothstep(-0.95, 0.25, ny)) * 0.065;
            glass += float3(topSoft, topSoft * 1.02, topSoft * 1.06);

            // 9. 底部极微妙的焦散折光
            float bottomCaustic = smoothstep(0.55, 0.96, edgeFactor) * down * causticStrength;
            glass += accentRgb * bottomCaustic;

            // 10. iOS / Glisse 亚像素对角受光边缘（约 1.3px 宽，左上与右下自然亮起，拐角淡出）
            float toLight = abs(dir.x + dir.y);
            float rimReach = 1.30 * sqrt(max(1.0, toLight));
            float along = max(-dist, 0.0) / rimReach;
            if (along < 1.0)
            {
                float rimWeight = bezelShine
                    * pow(min(1.0, toLight), 1.55)
                    * (1.0 - pow(along, 1.5));
                float3 rimTint = lerp(float3(0.95, 0.98, 1.0), accentRgb, 0.14);
                glass = lerp(glass, rimTint, clamp(rimWeight, 0.0, 0.50));
            }

            glass = saturate(glass);
            return float4(glass * mask, mask);
        }
        """;

    public static byte[] GetBytecode() => CachedBytecode.Value;

    private static byte[] CompileCore()
    {
        var sourceBytes = Encoding.UTF8.GetBytes(HlslSource);
        var hr = D3DCompile(
            sourceBytes,
            (nuint)sourceBytes.Length,
            "LiquidGlass.hlsl",
            IntPtr.Zero,
            IntPtr.Zero,
            "main",
            "ps_4_0",
            D3DCompileOptimizationLevel3,
            0,
            out var codeBlob,
            out var errorBlob);

        try
        {
            if (hr < 0 || codeBlob == IntPtr.Zero)
            {
                var errorMessage = ReadBlobAnsiString(errorBlob);
                throw new InvalidOperationException(
                    $"编译液态玻璃 HLSL 着色器失败 (HRESULT=0x{hr:X8}): {errorMessage}");
            }

            return ReadBlobBytes(codeBlob);
        }
        finally
        {
            if (errorBlob != IntPtr.Zero)
            {
                _ = Marshal.Release(errorBlob);
            }

            if (codeBlob != IntPtr.Zero)
            {
                _ = Marshal.Release(codeBlob);
            }
        }
    }

    private static byte[] ReadBlobBytes(IntPtr blob)
    {
        var vtable = Marshal.ReadIntPtr(blob);
        var getBufferPointer = Marshal.GetDelegateForFunctionPointer<GetBufferPointerDelegate>(
            Marshal.ReadIntPtr(vtable, IntPtr.Size * 3));
        var getBufferSize = Marshal.GetDelegateForFunctionPointer<GetBufferSizeDelegate>(
            Marshal.ReadIntPtr(vtable, IntPtr.Size * 4));

        var ptr = getBufferPointer(blob);
        var size = checked((int)getBufferSize(blob));
        var bytes = new byte[size];
        Marshal.Copy(ptr, bytes, 0, size);
        return bytes;
    }

    private static string ReadBlobAnsiString(IntPtr blob)
    {
        if (blob == IntPtr.Zero)
        {
            return string.Empty;
        }

        var bytes = ReadBlobBytes(blob);
        return Encoding.UTF8.GetString(bytes).TrimEnd('\0', '\r', '\n');
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr GetBufferPointerDelegate(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nuint GetBufferSizeDelegate(IntPtr self);

    [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern int D3DCompile(
        [In] byte[] srcData,
        nuint srcDataSize,
        [MarshalAs(UnmanagedType.LPStr)] string sourceName,
        IntPtr defines,
        IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entryPoint,
        [MarshalAs(UnmanagedType.LPStr)] string target,
        uint flags1,
        uint flags2,
        out IntPtr code,
        out IntPtr errorMsgs);
}
