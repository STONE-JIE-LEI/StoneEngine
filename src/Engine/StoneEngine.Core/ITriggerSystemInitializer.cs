namespace StoneEngine.Core
{
    /// <summary>
    /// 触发器系统桥接初始化器接口。与 IRenderManagerInitializer / IPhysicsControllerInitializer 同模式，
    /// 放在 Core 中避免 Core → Triggers 模块的循环引用。
    /// 实现放在 StoneEngine.Triggers 项目中，由用户游戏注册到 Services。
    /// 不注册则 Trigger/TriggerTarget 组件仍可挂载但不执行 Enter/Stay/Exit 状态机检测。
    /// </summary>
    public interface ITriggerSystemInitializer
    {
        /// <summary>创建触发器调度器并接入引擎生命周期。</summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="StoneEngine.EngineGame"/>）。</param>
        void Initialize(object game);
    }
}
