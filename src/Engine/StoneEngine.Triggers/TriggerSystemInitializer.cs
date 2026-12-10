using StoneEngine.Core;

namespace StoneEngine.Triggers
{
    /// <summary>
    /// 触发器系统桥接初始化器（与 PhysicsControllerInitializer / AudioSystemInitializer 同模式）。
    /// 用户游戏在构造函数中注册：
    /// <code>Services.AddService(typeof(ITriggerSystemInitializer), new TriggerSystemInitializer());</code>
    /// EngineGame.InitializeComponents() 取出并调用 Initialize(this)。
    /// 不注册则 Trigger / TriggerTarget 组件仍可挂载，但不会执行 Enter / Stay / Exit 状态机检测。
    /// </summary>
    public class TriggerSystemInitializer : ITriggerSystemInitializer
    {
        /// <summary>
        /// 创建 <see cref="TriggerSystem"/> 并接入引擎：
        /// 加入 Components（由引擎 FixedTick 自动驱动每帧区域检测）。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            if (game is not EngineGame engineGame)
                throw new System.ArgumentException("game must be an EngineGame instance", nameof(game));

            var system = new TriggerSystem(engineGame);
            engineGame.Components.Add(system);
        }
    }
}
