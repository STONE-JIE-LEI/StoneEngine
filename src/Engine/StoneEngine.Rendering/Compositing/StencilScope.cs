using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Compositing
{
    /// <summary>
    /// 阶段 4：模板作用域。进入时切换到指定模板状态，退出时严格恢复（支持嵌套）。
    /// <para>
    /// ★ 只设置设备状态不够：<c>SpriteBatch.Begin(..., DepthStencilState.None, ...)</c> 会覆盖它，
    ///   所以 2D 绘制必须统一使用 <see cref="SpriteRenderConfiguration.EffectiveDepthStencilState"/>。
    /// </para>
    /// </summary>
    public sealed class StencilScope : IDisposable
    {
        private static readonly Stack<DepthStencilState> _states = new Stack<DepthStencilState>();

        private readonly GraphicsDevice _device;
        private readonly DepthStencilState _oldState;
        private readonly bool _active;

        /// <summary>进入模板作用域。<paramref name="mode"/> 为 Disabled 时是空操作（便于无条件 using）。</summary>
        public StencilScope(GraphicsDevice device, StencilMode mode)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _oldState = device.DepthStencilState;

            DepthStencilState? wanted = StencilStates.For(mode);
            if (wanted == null)
            {
                _active = false;
                return;
            }

            _states.Push(wanted);
            SpriteRenderConfiguration.CurrentStencilState = wanted;
            SpriteRenderConfiguration.StencilDepth++;
            device.DepthStencilState = wanted;
            _active = true;
        }

        /// <summary>恢复进入前的深度模板状态。</summary>
        public void Dispose()
        {
            if (!_active) return;
            _states.Pop();
            SpriteRenderConfiguration.StencilDepth--;
            SpriteRenderConfiguration.CurrentStencilState =
                _states.Count > 0 ? _states.Peek() : DepthStencilState.None;
            _device.DepthStencilState = _oldState;
        }
    }
}
