using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 渲染管理器「一帧渲染完成」事件参数，携带本帧使用的 <see cref="SpriteBatch"/>。
    /// 供后期处理、截图、调试叠层等在绘制结束后挂接逻辑。
    /// </summary>
    public class RenderManagerEventArgs : EventArgs
    {
        /// <summary>本帧渲染使用的 <see cref="SpriteBatch"/>（已 End，仅作只读引用）。</summary>
        public SpriteBatch SpriteBatch { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="spriteBatch">本帧的 SpriteBatch。</param>
        public RenderManagerEventArgs(SpriteBatch spriteBatch)
        {
            SpriteBatch = spriteBatch;
        }
    }

    /// <summary>
    /// 渲染管理器契约。引擎渲染总管，实现 XNA 的 <see cref="IGameComponent"/> 与 <see cref="IDrawable"/>，
    /// 负责每帧组织场景绘制、相机与图层，并在绘制结束后引发 <see cref="Rendered"/> 事件。
    /// 由具体实现（<c>StoneEngine.Rendering.RenderManager</c>）提供，经 <see cref="IRenderManagerInitializer"/> 接入。
    /// </summary>
    public interface IRenderManager : IGameComponent, IDrawable
    {
        /// <summary>每帧绘制完成后引发，携带本帧 <see cref="SpriteBatch"/>。</summary>
        event EventHandler<RenderManagerEventArgs> Rendered;
    }

    /// <summary>
    /// 渲染管理器桥接初始化器接口。实现放在 <c>StoneEngine.Rendering</c>，由用户游戏在
    /// <c>Demo</c> 构造函数中注册到 <c>Services</c>，<c>EngineGame.InitializeComponents()</c> 在启动期消费。
    /// 参数为 <see cref="object"/> 以保持 Core 层不反向依赖宿主；<paramref name="spriteBatch"/> 由引擎在拥有 GraphicsDevice 后注入。
    /// </summary>
    public interface IRenderManagerInitializer
    {
        /// <summary>创建并接入渲染管理器。</summary>
        /// <param name="game">宿主游戏实例（实际为 <c>EngineGame</c>）。</param>
        /// <param name="spriteBatch">引擎已构建的共享 SpriteBatch。</param>
        void Initialize(object game, SpriteBatch spriteBatch);
    }
}
