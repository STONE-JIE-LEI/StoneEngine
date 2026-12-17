using System;
using Microsoft.Xna.Framework;
using StoneEngine.AI.Navigation;

namespace StoneEngine.AI
{
    /// <summary>
    /// AI 系统调度器：注册到 <c>EngineGame.Components</c> 后每帧推进
    /// <see cref="Pathfinding"/>（分帧处理寻路请求队列）。
    /// <para>
    /// 与 <c>TriggerSystem</c>/<c>AudioSystem</c> 同范式：由 <see cref="AISystemInitializer"/> 创建并加入组件集合，
    /// 同时注册到 <c>EngineGame.Services</c> 供 <c>game.GetService&lt;AISystem&gt;()</c> 定位；
    /// 未注册时寻路纯算法（<c>AStarPathfinder</c>）与 <c>PathfindingService</c> 的同步接口仍可直接使用，
    /// 只是队列不会自动随帧推进。
    /// </para>
    /// </summary>
    /// <example>
    /// <code>
    /// Services.AddService(typeof(IAISystemInitializer), new AISystemInitializer());
    /// // 之后：
    /// var ai = game.GetService&lt;AISystem&gt;();
    /// ai?.Pathfinding.Request(grid, start, goal, onCompleted: path =&gt; { ... });
    /// </code>
    /// </example>
    public sealed class AISystem : GameComponent, IDisposable
    {
        private static AISystem? _instance;
        private readonly PathfindingService _pathfinding = new();

        /// <summary>
        /// 当前进程最近创建的 <see cref="AISystem"/> 实例；尚未创建或已释放时为 <see langword="null"/>。
        /// </summary>
        public static AISystem? Instance => _instance;

        /// <summary>
        /// 寻路请求服务（队列 / 按帧预算 / 回调 / 取消）。同一实例的生命周期跟随 <see cref="AISystem"/>。
        /// </summary>
        public PathfindingService Pathfinding => _pathfinding;

        /// <summary>
        /// 创建 AI 系统调度器。构造函数只设置 <see cref="GameComponent.UpdateOrder"/>（100，置于场景/物理之后）
        /// 并登记 <see cref="Instance"/>；不会自动加入 <c>game.Components</c>，由 <see cref="AISystemInitializer"/> 负责。
        /// </summary>
        /// <param name="game">宿主游戏实例。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="game"/> 为 <see langword="null"/> 时抛出。</exception>
        public AISystem(EngineGame game) : base(game ?? throw new ArgumentNullException(nameof(game)))
        {
            // 默认值 0 会让寻路队列抢在场景/节点更新之前跑；100 与渲染前逻辑帧的常见顺序一致。
            UpdateOrder = 100;
            _instance = this;
        }

        /// <summary>
        /// 每帧推进寻路请求队列：调用 <see cref="PathfindingService.Update"/> 按预算处理排队请求。
        /// <see cref="GameComponent.Enabled"/> 为 <see langword="false"/> 时不处理（队列保留，重新启用后继续）。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间（队列按帧调度，不使用帧时长）。</param>
        public override void Update(GameTime gameTime)
        {
            if (!Enabled) return;
            _pathfinding.Update();
        }

        /// <summary>
        /// 释放时清空 <see cref="Instance"/>（仅当本实例仍是当前实例），并交还基类释放。
        /// </summary>
        /// <param name="disposing"><see langword="true"/> 表示由 <see cref="IDisposable.Dispose"/> 显式调用。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && ReferenceEquals(_instance, this))
                _instance = null;
            base.Dispose(disposing);
        }
    }
}
