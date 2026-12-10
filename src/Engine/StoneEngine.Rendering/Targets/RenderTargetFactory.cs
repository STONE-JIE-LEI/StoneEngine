using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using System;

namespace StoneEngine.Rendering.Targets
{
    /// <summary>
    /// 渲染目标工厂：全引擎创建 <see cref="RenderTarget2D"/> 的<b>唯一入口</b>。
    /// <para>
    /// 职责只有两件：① 按 <see cref="RenderTargetDesc"/> 创建；② 创建失败时沿
    /// <see cref="GraphicsDeviceCapabilities.GetDegradationChain"/> 逐级降级，绝不把异常抛给渲染循环。
    /// </para>
    /// <para>
    /// 为什么必须收敛：历史上 28 处裸 <c>new RenderTarget2D</c> 各自硬编码格式，
    /// 只有 RenderManager 对 MSAA 做了回退。后续引入 HDR / Stencil 时，任何一处漏掉回退
    /// 都会在低端设备上变成"改个画质选项就崩"。统一入口后，降级策略只维护一份。
    /// </para>
    /// </summary>
    public static class RenderTargetFactory
    {
        /// <summary>
        /// 创建渲染目标（带设备能力降级）。失败时抛出 <see cref="InvalidOperationException"/>（理论上不可达）。
        /// </summary>
        public static RenderTarget2D Create(GraphicsDevice graphicsDevice, in RenderTargetDesc desc)
        {
            if (graphicsDevice == null) throw new ArgumentNullException(nameof(graphicsDevice));

            GraphicsDeviceCapabilities caps = GraphicsDeviceCapabilities.For(graphicsDevice);

            // 快路径：该请求组合此前已解析成功 → 直接按解析结果创建，不再分配降级链。
            // ★ 只复用"格式/深度/采样数"；尺寸、mip、Usage 必须取自本次请求（缓存键不含尺寸，
            //   不同尺寸的调用点共享同一条能力记录，用缓存里的尺寸会创建出错误大小的 RT）。
            if (caps.TryGetResolved(desc, out RenderTargetDesc known))
            {
                try
                {
                    return new RenderTarget2D(graphicsDevice,
                        desc.Width, desc.Height, desc.MipMap,
                        known.Format, known.Depth, known.MultiSampleCount, desc.Usage);
                }
                catch (Exception)
                {
                    // 解析结果失效（极少见：驱动/设备状态变化）→ 标记并走完整降级链重新解析。
                    caps.MarkUnsupported(known);
                }
            }

            RenderTargetDesc[] chain = caps.GetDegradationChain(desc);
            Exception? lastError = null;

            for (int i = 0; i < chain.Length; i++)
            {
                RenderTargetDesc candidate = chain[i];
                if (caps.IsKnownUnsupported(candidate)) continue;

                try
                {
                    var target = new RenderTarget2D(graphicsDevice,
                        candidate.Width, candidate.Height, candidate.MipMap,
                        candidate.Format, candidate.Depth, candidate.MultiSampleCount, candidate.Usage);

                    caps.MarkResolved(desc, candidate);

                    // 只有"确实发生了降级"才告警，且同一请求组合只提示一次（避免每帧刷屏）。
                    if (!candidate.SameAs(desc) && caps.TryMarkWarned(desc))
                    {
                        DebugLog.Warn($"[RTTarget] 请求 {desc} 不被设备支持，已降级为 {candidate}（同组合后续静默）");
                    }
                    return target;
                }
                catch (Exception ex)
                {
                    caps.MarkUnsupported(candidate);
                    lastError = ex;
                }
            }

            throw new InvalidOperationException($"[RTTarget] 无法创建渲染目标（降级链已耗尽）：{desc}", lastError);
        }

        /// <summary>便捷重载：直接给裸参数（迁移期用，等价于构造 <see cref="RenderTargetDesc"/>）。</summary>
        public static RenderTarget2D Create(GraphicsDevice graphicsDevice, int width, int height,
            SurfaceFormat format, DepthFormat depthFormat, int multiSampleCount, RenderTargetUsage usage,
            bool mipMap = false)
            => Create(graphicsDevice, new RenderTargetDesc(width, height, format, depthFormat, multiSampleCount, usage, mipMap));
    }
}
