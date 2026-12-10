namespace StoneEngine.Core
{
    /// <summary>
    /// AI 系统桥接初始化器接口。与 ITriggerSystemInitializer / IPhysicsControllerInitializer 同模式，
    /// 放在 Core 中避免 Core → AI 模块的循环引用。
    /// 实现放在 StoneEngine.AI 项目中，由用户游戏注册到 Services。
    /// 不注册则 AI 组件仍可挂载，但寻路请求队列与感知扫描等系统级调度不运行
    /// （A* 同步寻路等纯算法能力不受影响）。
    /// </summary>
    public interface IAISystemInitializer
    {
        /// <summary>创建 AI 系统调度器（寻路服务 / 感知系统）并接入引擎生命周期。</summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="StoneEngine.EngineGame"/>）。</param>
        void Initialize(object game);
    }
}
