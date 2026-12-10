namespace StoneEngine.Core
{
    /// <summary>
    /// 物理系统桥接初始化器接口。与 IRenderManagerInitializer 同层，
    /// 放在 Core 中避免 Core → Physics 模块的循环引用。
    /// 实现放在 StoneEngine.Physics 项目中，由用户游戏注册到 Services。
    /// 不注册则整个物理模块不生效（RigidBody2D 组件仍可挂载但不执行模拟）。
    /// </summary>
    public interface IPhysicsControllerInitializer
    {
        /// <summary>创建物理控制器并接入引擎生命周期。</summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="StoneEngine.EngineGame"/>）。</param>
        void Initialize(object game);
    }
}
