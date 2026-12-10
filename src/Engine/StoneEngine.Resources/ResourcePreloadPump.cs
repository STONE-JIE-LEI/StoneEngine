using Microsoft.Xna.Framework;

namespace StoneEngine.Resources
{
    /// <summary>
    /// 主线程构造泵。注册为 GameComponent，每帧在游戏循环的主线程上
    /// 把后台 IO 完成的预载字节构造成 GPU / 托管对象，避免跨线程创建 Texture2D/Effect。
    /// </summary>
    internal sealed class ResourcePreloadPump : GameComponent
    {
        private readonly ResourceManager _manager;

        /// <summary>构造泵。</summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="manager">资源管理器（负责 PumpConstruct）。</param>
        public ResourcePreloadPump(Game game, ResourceManager manager) : base(game) => _manager = manager;

        /// <summary>每帧冲刷待构造队列（主线程）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public override void Update(GameTime gameTime) => _manager.PumpConstruct();
    }
}
