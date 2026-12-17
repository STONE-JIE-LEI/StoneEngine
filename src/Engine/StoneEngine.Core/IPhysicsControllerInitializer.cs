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

        /// <summary>
        /// 应用「场景文档的物理开关」（<c>SceneDocument.UsePhysics</c>）到全局物理控制器。
        /// <para>
        /// ★ task-7：SceneAssets 不再编译期引用 Physics 模块，SceneAssetScene 仅通过本接口
        /// （由宿主注册的 <see cref="IPhysicsControllerInitializer"/> 实现）切换物理；
        /// 未启用/未注册物理模块时是 no-op（默认实现），不会抛异常。
        /// 只有根场景应在 <c>SceneAssetScene</c> 初始化时调用一次。
        /// </para>
        /// </summary>
        /// <param name="enabled">是否启用物理模拟。</param>
        void SetScenePhysicsEnabled(bool enabled) { }
    }
}
