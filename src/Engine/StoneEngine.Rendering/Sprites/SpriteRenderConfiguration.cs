using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering.Sprites
{
    public struct SpriteRenderConfiguration : IRenderConfiguration
    {
        /// <summary>
        /// 引擎全局默认采样器状态。默认 PointClamp（最近邻过滤），
        /// 适合像素风游戏。如需平滑缩放，设为 LinearClamp。
        /// </summary>
        public static SamplerState DefaultSamplerState { get; set; } = SamplerState.PointClamp;

        // ======== 阶段 4：场景侧 Scissor ========
        // ★ SpriteBatch.Begin 传入的 RasterizerState 会覆盖设备级状态。若只在 GraphicsDevice 上
        //   打开 ScissorTestEnable，下一次 Begin(..., RasterizerState.CullNone, ...) 就会把它关掉。
        //   因此所有 2D Begin 统一走 EffectiveRasterizerState：无裁剪时仍是 CullNone（行为零变更），
        //   有 RenderScissorScope 存活时切到带 ScissorTestEnable 的副本。
        private static readonly RasterizerState _scissorRasterizer = new RasterizerState
        {
            CullMode = CullMode.None,
            ScissorTestEnable = true,
        };

        /// <summary>带裁剪测试的光栅化状态（供 RenderScissorScope 直接设置到设备上）。</summary>
        public static RasterizerState ScissorRasterizerState => _scissorRasterizer;

        /// <summary>当前生效的 2D 光栅化状态（仅当有 ScissorScope 存活时才打开裁剪测试）。</summary>
        public static RasterizerState EffectiveRasterizerState
            => ScissorDepth > 0 ? _scissorRasterizer : RasterizerState.CullNone;

        /// <summary>嵌套的裁剪作用域层数（由 RenderScissorScope 维护；用计数而非 bool 以支持嵌套）。</summary>
        public static int ScissorDepth { get; set; }

        // ======== 阶段 4：模板测试 ========
        // 与 Scissor 同理：SpriteBatch.Begin(..., DepthStencilState.None, ...) 会覆盖设备级模板状态。
        // 2D 绘制统一走 EffectiveDepthStencilState；无 StencilScope 时仍是 None（行为零变更）。
        private static DepthStencilState _currentStencilState = DepthStencilState.None;

        /// <summary>当前模板状态（由 StencilScope 维护）。</summary>
        public static DepthStencilState CurrentStencilState
        {
            get => _currentStencilState;
            set => _currentStencilState = value ?? DepthStencilState.None;
        }

        /// <summary>嵌套模板作用域层数。</summary>
        public static int StencilDepth { get; set; }

        /// <summary>当前生效的 2D 深度模板状态（仅有 StencilScope 存活时不是 None）。</summary>
        public static DepthStencilState EffectiveDepthStencilState
            => StencilDepth > 0 ? _currentStencilState : DepthStencilState.None;

        public SpriteSortMode SortMode;

        public BlendState BlendState;

        public SamplerState SamplerState;

        public DepthStencilState DepthStencilState;

        public RasterizerState RasterizerState;

        public SpriteRenderConfiguration()
        {
            SortMode = SpriteSortMode.Deferred;
        }
    }
}
