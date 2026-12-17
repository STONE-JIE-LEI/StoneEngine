using System;
using StoneEngine.Core;

namespace StoneEngine.AI
{
    /// <summary>
    /// AI 系统桥接初始化器（与 <c>TriggerSystemInitializer</c> / <c>PhysicsControllerInitializer</c> 同模式）。
    /// 用户游戏在构造函数中注册：
    /// <code>Services.AddService(typeof(IAISystemInitializer), new AISystemInitializer());</code>
    /// <c>EngineGame.InitializeComponents()</c> 取出并调用 <see cref="Initialize"/>。
    /// 不注册则 AI 组件仍可挂载、寻路纯算法可用，但寻路请求队列不会随帧自动推进。
    /// </summary>
    public sealed class AISystemInitializer : IAISystemInitializer
    {
        /// <summary>
        /// 创建 <see cref="AISystem"/> 并接入引擎：加入 <c>Components</c>（由游戏循环每帧驱动），
        /// 同时注册到 <c>Services</c> 供 <c>game.GetService&lt;AISystem&gt;()</c> 定位。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        /// <exception cref="ArgumentException">当 <paramref name="game"/> 不是 <see cref="EngineGame"/> 时抛出。</exception>
        public void Initialize(object game)
        {
            if (game is not EngineGame engineGame)
                throw new ArgumentException("game must be an EngineGame instance", nameof(game));

            var system = new AISystem(engineGame);
            engineGame.Components.Add(system);
            engineGame.Services.AddService(typeof(AISystem), system);
        }
    }
}
