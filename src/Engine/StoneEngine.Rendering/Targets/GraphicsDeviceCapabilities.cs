using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Targets
{
    /// <summary>
    /// 设备能力探测与降级链（每个 <see cref="GraphicsDevice"/> 一份，进程内缓存）。
    /// <para>
    /// 背景：MonoGame 在"格式 + 深度 + 采样数"组合不被设备支持时<b>创建时抛异常</b>，
    /// 而历史代码只在 RenderManager 里对 MSAA 做了 try/catch 回退，格式/深度组合没有兜底。
    /// 一旦后续引入 HDR（HalfVector4）或模板（Depth24Stencil8），漏掉回退就会变成"改个画质选项就崩"。
    /// </para>
    /// <para>
    /// 本类只记录"哪些组合已被证实不可用"（失败即标记，避免每帧重复试错），
    /// 由 <see cref="RenderTargetFactory"/> 按降级链逐级尝试；降级只降不升，且每级只告警一次。
    /// </para>
    /// </summary>
    public sealed class GraphicsDeviceCapabilities
    {
        private static readonly Dictionary<GraphicsDevice, GraphicsDeviceCapabilities> _byDevice =
            new Dictionary<GraphicsDevice, GraphicsDeviceCapabilities>(ReferenceEqualityComparer.Instance);

        // 缓存键必须含 Usage：Preserve / Discard 是两种不同的资源行为，混用会导致"切回 RT 内容丢失"。
        private readonly struct SupportKey : IEquatable<SupportKey>
        {
            public readonly SurfaceFormat Format;
            public readonly DepthFormat Depth;
            public readonly int MultiSampleCount;
            public readonly RenderTargetUsage Usage;

            public SupportKey(in RenderTargetDesc d)
            {
                Format = d.Format;
                Depth = d.Depth;
                MultiSampleCount = d.MultiSampleCount;
                Usage = d.Usage;
            }

            public bool Equals(SupportKey other)
                => Format == other.Format && Depth == other.Depth
                   && MultiSampleCount == other.MultiSampleCount && Usage == other.Usage;

            public override bool Equals(object? obj) => obj is SupportKey other && Equals(other);

            public override int GetHashCode()
                => HashCode.Combine((int)Format, (int)Depth, MultiSampleCount, (int)Usage);
        }

        private readonly HashSet<SupportKey> _unsupported = new HashSet<SupportKey>();
        private readonly HashSet<SupportKey> _warned = new HashSet<SupportKey>();
        // 正向缓存：请求组合 → 实际可用的组合。命中即可跳过降级链分配（RT 随窗口频繁重建时省每帧 List）。
        private readonly Dictionary<SupportKey, RenderTargetDesc> _resolved =
            new Dictionary<SupportKey, RenderTargetDesc>();

        /// <summary>获取指定设备的探测记录（首次访问时创建）。</summary>
        public static GraphicsDeviceCapabilities For(GraphicsDevice device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (!_byDevice.TryGetValue(device, out GraphicsDeviceCapabilities? caps))
            {
                caps = new GraphicsDeviceCapabilities();
                _byDevice[device] = caps;
            }
            return caps;
        }

        /// <summary>该组合是否已被证实不可用（用于跳过重复试错）。</summary>
        public bool IsKnownUnsupported(in RenderTargetDesc desc)
            => _unsupported.Contains(new SupportKey(desc));

        /// <summary>标记某组合不可用（创建失败时调用）。</summary>
        public void MarkUnsupported(in RenderTargetDesc desc)
            => _unsupported.Add(new SupportKey(desc));

        /// <summary>查询已解析过的可用组合（命中则无需再走降级链）。</summary>
        public bool TryGetResolved(in RenderTargetDesc desc, out RenderTargetDesc resolved)
            => _resolved.TryGetValue(new SupportKey(desc), out resolved);

        /// <summary>记录"该请求组合最终解析为某个可用组合"，供后续直接复用。</summary>
        public void MarkResolved(in RenderTargetDesc desc, in RenderTargetDesc resolved)
            => _resolved[new SupportKey(desc)] = resolved;

        /// <summary>
        /// 降级链：从"请求值"到"最保守值"逐级下降，损失由小到大。
        /// <para>
        /// 顺序固定：① 原样 → ② 关 MSAA → ③ 模板降普通深度 → ④ 去深度 → ⑤ 格式降 Color。
        /// 这样在 HDR + Stencil + MSAA 三重组合失败时，优先牺牲采样质量而不是丢掉模板或格式。
        /// </para>
        /// </summary>
        public RenderTargetDesc[] GetDegradationChain(in RenderTargetDesc requested)
        {
            var chain = new List<RenderTargetDesc>(6);

            void Add(in RenderTargetDesc candidate)
            {
                for (int i = 0; i < chain.Count; i++)
                {
                    if (chain[i].SameAs(candidate)) return;
                }
                chain.Add(candidate);
            }

            Add(requested);

            if (requested.MultiSampleCount > 0)
                Add(requested.With(multiSampleCount: 0));

            if (requested.Depth == DepthFormat.Depth24Stencil8)
            {
                RenderTargetDesc d24 = requested.With(depth: DepthFormat.Depth24);
                Add(d24);
                if (d24.MultiSampleCount > 0) Add(d24.With(multiSampleCount: 0));
            }

            if (requested.Depth != DepthFormat.None)
                Add(requested.With(depth: DepthFormat.None, multiSampleCount: 0));

            if (requested.Format != SurfaceFormat.Color)
                Add(requested.With(format: SurfaceFormat.Color, depth: DepthFormat.None, multiSampleCount: 0));

            return chain.ToArray();
        }

        /// <summary>降级告警去重：同一组合只应刷一次日志（返回 true = 首次）。</summary>
        public bool TryMarkWarned(in RenderTargetDesc desc)
            => _warned.Add(new SupportKey(desc));
    }
}
