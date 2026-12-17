using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Compositing
{
    /// <summary>
    /// 阶段 4：可渲染项的模板语义。默认 <see cref="Disabled"/> 不参与任何模板分段，
    /// 只有显式声明非 Disabled 的项才会被 RenderManager 拆到独立批次。
    /// </summary>
    public enum StencilMode
    {
        /// <summary>不参与模板（默认；走原渲染桶，行为零变更）。</summary>
        Disabled = 0,

        /// <summary>写入遮罩：始终通过并把 ReferenceStencil 写进模板缓冲。</summary>
        Write = 1,

        /// <summary>测试遮罩：只在模板值等于 ReferenceStencil 的像素绘制，且不改写模板。</summary>
        Test = 2,

        /// <summary>擦除遮罩：始终通过并把模板清 0（用于嵌套遮罩退出）。</summary>
        Erase = 3,
    }

    /// <summary>
    /// 2D 模板状态工厂。统一关闭深度测试（否则 2D 精灵会被深度缓冲误剔除），
    /// 只操作模板位；所有状态按模式缓存，避免每个渲染项都 new 一个。
    /// </summary>
    public static class StencilStates
    {
        private const int Reference = 1;
        private const int Mask = 0xFF;

        private static readonly DepthStencilState _write = new DepthStencilState
        {
            DepthBufferEnable = false,
            StencilEnable = true,
            StencilFunction = CompareFunction.Always,
            StencilPass = StencilOperation.Replace,
            StencilFail = StencilOperation.Keep,
            ReferenceStencil = Reference,
            StencilMask = Mask,
            StencilWriteMask = Mask,
        };

        private static readonly DepthStencilState _test = new DepthStencilState
        {
            DepthBufferEnable = false,
            StencilEnable = true,
            StencilFunction = CompareFunction.Equal,
            StencilPass = StencilOperation.Keep,
            StencilFail = StencilOperation.Keep,
            ReferenceStencil = Reference,
            StencilMask = Mask,
            StencilWriteMask = 0,
        };

        private static readonly DepthStencilState _erase = new DepthStencilState
        {
            DepthBufferEnable = false,
            StencilEnable = true,
            StencilFunction = CompareFunction.Always,
            StencilPass = StencilOperation.Zero,
            StencilFail = StencilOperation.Keep,
            ReferenceStencil = Reference,
            StencilMask = Mask,
            StencilWriteMask = Mask,
        };

        /// <summary>取指定模式的共享状态；Disabled 返回 null（调用方按"不启用模板"处理）。</summary>
        public static DepthStencilState? For(StencilMode mode) => mode switch
        {
            StencilMode.Write => _write,
            StencilMode.Test => _test,
            StencilMode.Erase => _erase,
            _ => null,
        };
    }
}
