using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Compositing
{
    /// <summary>
    /// 阶段 4：场景侧 Scissor 作用域。进入时把绘制裁剪到给定矩形，退出时严格恢复。
    /// <para>
    /// 两个 MonoGame 陷阱必须同时处理：
    /// ① <see cref="GraphicsDevice.SetRenderTarget(RenderTarget2D)"/> 会把 ScissorRectangle 重置为整个目标，
    ///    所以每次切换 RT 后都要在新的 scope 里重设（见 RenderManager 的 SetTargetScissor）；
    /// ② <c>SpriteBatch.Begin(..., RasterizerState.CullNone, ...)</c> 会覆盖设备级 ScissorTestEnable，
    ///    因此 2D 绘制统一走 <see cref="SpriteRenderConfiguration.EffectiveRasterizerState"/>。
    /// </para>
    /// <para>支持嵌套：内层退出后恢复外层的矩形与光栅化状态，深度计数保证 EffectiveRasterizerState 仍为裁剪态。</para>
    /// </summary>
    public sealed class RenderScissorScope : IDisposable
    {
        // ★ SetRenderTarget 会重置 ScissorRectangle，渲染链需要知道"当前应该重设成什么"。
        //   用栈支持嵌套：内层退出后栈顶回到外层矩形。
        private static readonly Stack<Rectangle> _activeRects = new Stack<Rectangle>();

        /// <summary>当前最内层裁剪矩形（无作用域时为 null）。供 RenderManager 切换 RT 后重设。</summary>
        public static Rectangle? ActiveRectangle => _activeRects.Count > 0 ? _activeRects.Peek() : (Rectangle?)null;

        private readonly GraphicsDevice _device;
        private readonly Rectangle _oldScissor;
        private readonly RasterizerState _oldRasterizer;
        private readonly bool _active;

        /// <summary>进入裁剪作用域。<paramref name="rectangle"/> 为 null 时是空操作（便于无条件 using）。</summary>
        public RenderScissorScope(GraphicsDevice device, Rectangle? rectangle)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _oldScissor = device.ScissorRectangle;
            _oldRasterizer = device.RasterizerState;

            if (!rectangle.HasValue)
            {
                _active = false;
                return;
            }

            // 裁剪矩形必须落在当前视口内；越界部分直接截掉，不要让 MonoGame 抛参数异常。
            Rectangle r = rectangle.Value;
            Viewport vp = device.Viewport;
            int x = Math.Clamp(r.X, 0, vp.Width);
            int y = Math.Clamp(r.Y, 0, vp.Height);
            int w = Math.Clamp(r.Width, 0, vp.Width - x);
            int h = Math.Clamp(r.Height, 0, vp.Height - y);

            device.ScissorRectangle = new Rectangle(x, y, w, h);
            device.RasterizerState = SpriteRenderConfiguration.ScissorRasterizerState;
            _activeRects.Push(device.ScissorRectangle);
            SpriteRenderConfiguration.ScissorDepth++;
            _active = true;
        }

        /// <summary>恢复进入前的裁剪矩形与光栅化状态。</summary>
        public void Dispose()
        {
            if (!_active) return;
            _activeRects.Pop();
            SpriteRenderConfiguration.ScissorDepth--;
            _device.RasterizerState = _oldRasterizer;
            _device.ScissorRectangle = _oldScissor;
        }
    }
}
