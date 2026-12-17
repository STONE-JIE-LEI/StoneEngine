using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using System;

namespace StoneEngine.Rendering.Targets
{
    /// <summary>色彩管线能力探测结果（一次性事实快照，供后续阶段选择实现路径）。</summary>
    public sealed class ColorSpaceProbeResult
    {
        /// <summary>能否创建 <see cref="SurfaceFormat.ColorSRgb"/> 纹理。</summary>
        public bool SrgbTextureSupported;

        /// <summary>
        /// sRGB 纹理采样后写入普通 LDR RT 的回读值（0..255）。
        /// 解码生效时应接近 55（128/255 线性化 ≈ 0.2140）；未解码则接近 128。
        /// -1 = 未测出。
        /// </summary>
        public int SrgbSampledRed = -1;

        /// <summary>能否创建 <see cref="SurfaceFormat.ColorSRgb"/> 渲染目标。</summary>
        public bool SrgbTargetSupported;

        /// <summary>HalfVector4 + Depth24 + 4xMSAA 场景链是否可创建。</summary>
        public bool HdrSceneMsaaSupported;

        /// <summary>HalfVector4 + Depth24Stencil8 + 4xMSAA（阶段 4 目标组合）是否可创建。</summary>
        public bool HdrSceneStencilMsaaSupported;

        /// <summary>sRGB 纹理创建失败时的异常摘要。</summary>
        public string? SrgbError;

        /// <summary>
        /// 采样是否真的被硬件解码为线性（阈值：回读 ≤ 90 视为已解码，≥ 110 视为未解码）。
        /// 该值决定阶段 2 走"硬件 sRGB（纹理零 shader 改动）"还是"shader 内解码"。
        /// </summary>
        public bool SrgbDecoded => SrgbSampledRed >= 0 && SrgbSampledRed <= 90;

        /// <summary>单行摘要（日志用）。</summary>
        public string Summary =>
            $"srgbTex={SrgbTextureSupported} srgbTarget={SrgbTargetSupported} " +
            $"sampleR={SrgbSampledRed} decoded={SrgbDecoded} " +
            $"hdrSceneMsaa={HdrSceneMsaaSupported} hdrSceneStencilMsaa={HdrSceneStencilMsaaSupported}" +
            (SrgbError == null ? string.Empty : $" srgbErr={SrgbError}");
    }

    /// <summary>
    /// 色彩管线能力探针：实测"设备/后端是否真的按 sRGB 语义工作"，而不是只看枚举里有没有这个格式。
    /// <para>
    /// 为什么需要实测：<see cref="SurfaceFormat.ColorSRgb"/> 枚举存在，不代表 WindowsDX 后端
    /// 会把它映射到 <c>DXGI_FORMAT_R8G8B8A8_UNORM_SRGB</c>。若后端把它当普通 UNORM 处理，
    /// 纹理会"看起来正常"但光照/混合仍在 gamma 空间 —— 这是阶段 2 选择实现路径的唯一依据。
    /// </para>
    /// <para>
    /// 探测方式：把 sRGB 编码的灰 (128,128,128) 写进 ColorSRgb 纹理 → SpriteBatch 直通采样 →
    /// 画进<b>普通 Color RT</b> → 回读。硬件解码生效时应得到 ≈55（linear 0.214 × 255），
    /// 未解码则是 128。目标 RT 必须是非 sRGB，否则写入又会编码回去，两个路径无法区分。
    /// </para>
    /// </summary>
    public static class ColorSpaceProbe
    {
        /// <summary>执行一次完整探测。不抛异常（内部逐项 try/catch）。</summary>
        public static ColorSpaceProbeResult Run(GraphicsDevice graphicsDevice)
        {
            if (graphicsDevice == null) throw new ArgumentNullException(nameof(graphicsDevice));

            var result = new ColorSpaceProbeResult();

            ProbeSrgbSampling(graphicsDevice, result);
            result.SrgbTargetSupported = TryCreateTarget(graphicsDevice, SurfaceFormat.ColorSRgb, DepthFormat.None, 0);
            result.HdrSceneMsaaSupported = TryCreateTarget(graphicsDevice, SurfaceFormat.HalfVector4, DepthFormat.Depth24, 4);
            result.HdrSceneStencilMsaaSupported = TryCreateTarget(graphicsDevice, SurfaceFormat.HalfVector4, DepthFormat.Depth24Stencil8, 4);

            DebugLog.Info($"[Probe/ColorSpace] {result.Summary}");
            return result;
        }

        private static void ProbeSrgbSampling(GraphicsDevice graphicsDevice, ColorSpaceProbeResult result)
        {
            RenderTarget2D? target = null;
            SpriteBatch? batch = null;
            Viewport savedViewport = graphicsDevice.Viewport;

            try
            {
                using (var texture = new Texture2D(graphicsDevice, 1, 1, false, SurfaceFormat.ColorSRgb))
                {
                    // Color 的字节本身就是 sRGB 编码值；标记为 ColorSRgb 后由采样阶段决定是否解码。
                    texture.SetData(new[] { new Color(128, 128, 128, 255) });
                    result.SrgbTextureSupported = true;

                    target = RenderTargetFactory.Create(graphicsDevice, 4, 4,
                        SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);

                    graphicsDevice.SetRenderTarget(target);
                    graphicsDevice.Clear(Color.Black);

                    batch = new SpriteBatch(graphicsDevice);
                    batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp,
                        StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                    batch.Draw(texture, new Rectangle(0, 0, 4, 4), Color.White);
                    batch.End();

                    graphicsDevice.SetRenderTarget(null);

                    var probe = new Color[1];
                    target.GetData(0, new Rectangle(2, 2, 1, 1), probe, 0, 1);
                    result.SrgbSampledRed = probe[0].R;
                }
            }
            catch (Exception ex)
            {
                result.SrgbError = $"{ex.GetType().Name}: {ex.Message}";
                result.SrgbSampledRed = -1;
            }
            finally
            {
                batch?.Dispose();
                target?.Dispose();
                graphicsDevice.SetRenderTarget(null);
                graphicsDevice.Viewport = savedViewport;
            }
        }

        private static bool TryCreateTarget(GraphicsDevice graphicsDevice, SurfaceFormat format, DepthFormat depth, int multiSampleCount)
        {
            try
            {
                using (var target = new RenderTarget2D(graphicsDevice, 8, 8, false, format, depth, multiSampleCount,
                           RenderTargetUsage.PreserveContents))
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[Probe/ColorSpace] {format}/{depth}/msaa{multiSampleCount} 不可创建：{ex.Message}");
                return false;
            }
        }
    }
}
