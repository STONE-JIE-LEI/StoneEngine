using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Targets
{
    /// <summary>
    /// 渲染目标描述（值类型）：把散落在各渲染器里的 <c>new RenderTarget2D(...)</c> 参数收敛成一份可比较、可降级的声明。
    /// <para>
    /// 所有字段只读；需要变体时用 <see cref="With"/> / <see cref="WithSize"/> 派生新实例（不修改原值）。
    /// 这是"RT 格式策略"的唯一事实来源 —— 后续线性/HDR、Stencil、相机栈都通过它表达格式诉求，
    /// 由 <see cref="RenderTargetFactory"/> 统一走设备能力降级链。
    /// </para>
    /// </summary>
    public readonly struct RenderTargetDesc
    {
        /// <summary>目标宽度（像素）。</summary>
        public readonly int Width;

        /// <summary>目标高度（像素）。</summary>
        public readonly int Height;

        /// <summary>颜色缓冲格式。</summary>
        public readonly SurfaceFormat Format;

        /// <summary>深度/模板缓冲格式（None = 不需要）。</summary>
        public readonly DepthFormat Depth;

        /// <summary>多重采样数（0 = 关闭）。</summary>
        public readonly int MultiSampleCount;

        /// <summary>内容保留策略。</summary>
        public readonly RenderTargetUsage Usage;

        /// <summary>是否生成 mipmap（默认 false；RT 目前均不需要）。</summary>
        public readonly bool MipMap;

        /// <summary>构造渲染目标描述。</summary>
        public RenderTargetDesc(int width, int height, SurfaceFormat format, DepthFormat depth,
            int multiSampleCount, RenderTargetUsage usage, bool mipMap = false)
        {
            Width = width;
            Height = height;
            Format = format;
            Depth = depth;
            MultiSampleCount = multiSampleCount < 0 ? 0 : multiSampleCount;
            Usage = usage;
            MipMap = mipMap;
        }

        /// <summary>派生：替换尺寸。</summary>
        public RenderTargetDesc WithSize(int width, int height)
            => new RenderTargetDesc(width, height, Format, Depth, MultiSampleCount, Usage, MipMap);

        /// <summary>派生：替换格式 / 深度 / 采样数（传 null 表示保持原值）。</summary>
        public RenderTargetDesc With(SurfaceFormat? format = null, DepthFormat? depth = null, int? multiSampleCount = null)
            => new RenderTargetDesc(Width, Height,
                format ?? Format,
                depth ?? Depth,
                multiSampleCount ?? MultiSampleCount,
                Usage, MipMap);

        /// <summary>与另一描述是否完全一致（含尺寸 / 格式 / 深度 / 采样 / 策略 / mip）。</summary>
        public bool SameAs(in RenderTargetDesc other)
            => Width == other.Width && Height == other.Height
               && Format == other.Format && Depth == other.Depth
               && MultiSampleCount == other.MultiSampleCount
               && Usage == other.Usage && MipMap == other.MipMap;

        /// <summary>用于日志的简短标识。</summary>
        public override string ToString()
            => $"{Width}x{Height} {Format}/{Depth}/msaa{MultiSampleCount}/{Usage}";

        // ==================== 常用档位工厂 ====================

        /// <summary>
        /// LDR 离屏目标（当前默认档）：Color + 指定深度 + 指定采样 + PreserveContents。
        /// 与历史裸构造逐项一致，是"行为零变更"的基准。
        /// </summary>
        public static RenderTargetDesc Ldr(int width, int height, int multiSampleCount = 0,
            DepthFormat depth = DepthFormat.None, RenderTargetUsage usage = RenderTargetUsage.PreserveContents)
            => new RenderTargetDesc(width, height, SurfaceFormat.Color, depth, multiSampleCount, usage);

        /// <summary>图层链主缓冲档：Color + Depth24 + 4xMSAA + Preserve（等价于改造前的 RenderManager A/B）。</summary>
        public static RenderTargetDesc LdrChain(int width, int height, int multiSampleCount)
            => Ldr(width, height, multiSampleCount, DepthFormat.Depth24, RenderTargetUsage.PreserveContents);

        /// <summary>LDR 呈现/合成缓冲档（无深度、无 MSAA、Preserve）。</summary>
        public static RenderTargetDesc LdrPresent(int width, int height)
            => Ldr(width, height, 0, DepthFormat.None, RenderTargetUsage.PreserveContents);

        /// <summary>
        /// HDR 场景链档（阶段 2 使用）：HalfVector4 + Depth24 + 指定采样。
        /// 当前未启用，仅作为描述占位；设备不支持时由工厂降级到 <see cref="LdrChain"/>。
        /// </summary>
        public static RenderTargetDesc HdrScene(int width, int height, int multiSampleCount)
            => new RenderTargetDesc(width, height, SurfaceFormat.HalfVector4, DepthFormat.Depth24,
                multiSampleCount, RenderTargetUsage.PreserveContents);

        /// <summary>
        /// 带模板位的 LDR 场景链档（阶段 4）：Color + Depth24Stencil8 + 指定采样。
        /// 设备不支持时由 <see cref="RenderTargetFactory"/> 沿降级链回退到 <see cref="LdrChain"/>。
        /// </summary>
        public static RenderTargetDesc LdrChainStencil(int width, int height, int multiSampleCount)
            => Ldr(width, height, multiSampleCount, DepthFormat.Depth24Stencil8, RenderTargetUsage.PreserveContents);

        /// <summary>
        /// 带模板位的 HDR 场景链档（阶段 4）：HalfVector4 + Depth24Stencil8 + 指定采样。
        /// </summary>
        public static RenderTargetDesc HdrSceneStencil(int width, int height, int multiSampleCount)
            => new RenderTargetDesc(width, height, SurfaceFormat.HalfVector4, DepthFormat.Depth24Stencil8,
                multiSampleCount, RenderTargetUsage.PreserveContents);
    }
}
