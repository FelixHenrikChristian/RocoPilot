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
    /// 基于圆角矩形 SDF 与 Glisse / nuxt-vue-liquid-glass 默认光学模型实现真实边缘弯曲折射、
    /// 柔和 RGB 棱镜色散、纯黑玻璃着色、内壁光学阴影、事件内透光脉冲、暖色底部焦散与随光标流转的 iOS 亚像素细高光边缘。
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
            float tintOpacity;
            float bezelShine;
            float rimWidthPx;
            float causticStrength;
            float glowAmount;
            float glowRadiusPx;
            float2 lightAxis;
            float3 tintRgb;
            float3 glowTintRgb;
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
            float2 local = pos - halfSize;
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

            // 3. 四分之一圆凸透镜曲率（Glisse bezel 模型）：靠近边缘自然向内弯曲折射，中心保持平直可读
            float x = clamp(-dist / bevel, 0.0, 1.0);
            float curve = 1.0 - sqrt(max(0.0, (2.0 - x) * x));
            float pull = refractStrengthPx * curve;

            float2 sampleUv = uv0.xy - (way * pull) * uv0.zw;
            float2 spreadUv = (way * (pull * dispersion)) * uv0.zw;

            // 4. 沿折射方向的 RGB 棱镜色散采样（仅在弯曲边缘自然显现，中心零色散）
            float r = InputTexture.Sample(InputSampler, sampleUv + spreadUv).r;
            float g = InputTexture.Sample(InputSampler, sampleUv).g;
            float b = InputTexture.Sample(InputSampler, sampleUv - spreadUv).b;
            float3 glass = float3(r, g, b);

            // 5. 均匀玻璃着色
            glass = lerp(glass, tintRgb, clamp(tintOpacity, 0.0, 0.88));

            // 6. 内壁光学厚度阴影
            float innerBand = smoothstep(-bevel * 0.28, -bevel * 0.03, dist);
            float up = clamp(-dir.y, 0.0, 1.0);
            float left = clamp(-dir.x, 0.0, 1.0);
            float down = clamp(dir.y, 0.0, 1.0);
            glass *= 1.0 - innerBand * (up * 0.11 + left * 0.07 + down * 0.04);

            // 7. 事件触发的内透微光脉冲（参考 engine.ts GLOW：按亮度幂次 L^(1/(1+g)) 从玻璃内部柔和照亮）
            if (glowAmount > 0.001)
            {
                float2 gd = local / max(glowRadiusPx, 1.0);
                float glowHere = glowAmount * exp(-dot(gd, gd));
                float glassL = max(dot(glass, float3(0.2126, 0.7152, 0.0722)), 1e-4);
                float liftedL = pow(glassL, 1.0 / (1.0 + glowHere));
                glass *= liftedL / glassL;
                glass = lerp(glass, saturate(glass + glowTintRgb * 0.24), clamp(glowHere * 0.14, 0.0, 0.22));
            }

            // 8. 底部暖色焦散折光
            float edgeFactor = 1.0 - x;
            float bottomCaustic = smoothstep(0.55, 0.96, edgeFactor) * down * causticStrength;
            glass += float3(1.0, 0.92, 0.86) * bottomCaustic;

            // 9. iOS / Glisse 亚像素对角受光边缘（默认 45° 对角受光，光标靠近时沿 lightAxis 轻柔偏转）
            float axisLen = length(lightAxis);
            float2 normAxis = axisLen > 1e-4 ? (lightAxis / axisLen) : float2(0.70710678, 0.70710678);
            float toLight = abs(dot(dir, normAxis)) * 1.41421356;
            float rimReach = max(0.8, rimWidthPx) * sqrt(max(1.0, toLight));
            float along = max(-dist, 0.0) / rimReach;
            if (along < 1.0)
            {
                float rimWeight = bezelShine
                    * pow(min(1.0, toLight), 1.55)
                    * (1.0 - pow(along, 1.5));
                glass = lerp(glass, float3(1.0, 1.0, 1.0), clamp(rimWeight, 0.0, 0.50));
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
