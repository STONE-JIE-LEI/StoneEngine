using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染管理器桥接初始化器（与 Audio/Input/Resources 的 Initializer 同模式）。
    /// 用户游戏在构造函数中注册：<c>Services.AddService(typeof(IRenderManagerInitializer), new RenderManagerInitializer())</c>，
    /// <c>EngineGame.InitializeComponents()</c> 取出并调用 <see cref="Initialize"/>。
    /// </summary>
    public class RenderManagerInitializer : IRenderManagerInitializer
    {
        /// <summary>创建 <see cref="RenderManager"/> 并接入引擎（绑定属性、加入 Components）。</summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        /// <param name="spriteBatch">引擎共享 SpriteBatch。</param>
        public void Initialize(object game, SpriteBatch spriteBatch)
        {
            if (game is not EngineGame engineGame)
                throw new System.ArgumentException("game must be an EngineGame instance", nameof(game));

            var renderManager = new RenderManager(engineGame, spriteBatch);
            engineGame.RenderManager = renderManager;
            engineGame.Components.Add(renderManager);
        }
    }
}
