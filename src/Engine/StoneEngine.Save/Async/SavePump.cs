using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Save.Async
{
    /// <summary>
    /// 存档主线程泵：注册为 <see cref="GameComponent"/>，每帧推进保存作业状态机
    /// （分帧采集快照 / 触发后台写出 / 主线程收尾）。
    /// </summary>
    internal sealed class SavePump : GameComponent
    {
        private readonly Action _tick;

        /// <summary>构造泵。</summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="tick">每帧回调（推进状态机）。</param>
        public SavePump(Game game, Action tick) : base(game) => _tick = tick;

        /// <summary>每帧推进。</summary>
        public override void Update(GameTime gameTime) => _tick();
    }
}
