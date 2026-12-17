using StoneEngine.Core;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 物理系统桥接初始化器（与 RenderManagerInitializer / AudioSystemInitializer 同模式）。
    /// 用户游戏在构造函数中注册：
    /// <code>Services.AddService(typeof(IPhysicsControllerInitializer), new PhysicsControllerInitializer());</code>
    /// EngineGame.InitializeComponents() 取出并调用 Initialize(this)。
    /// 不注册则 RigidBody2D 组件仍可挂载，但不会执行物理模拟（等价于纯运动学）。
    /// </summary>
    public class PhysicsControllerInitializer : IPhysicsControllerInitializer
    {
        /// <summary>
        /// 创建 <see cref="PhysicsController"/> 并接入引擎：
        /// 加入 Components（由引擎 FixedTick 自动驱动每帧 Step）。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            if (game is not EngineGame engineGame)
                throw new System.ArgumentException("game must be an EngineGame instance", nameof(game));

            var controller = new PhysicsController(engineGame);
            engineGame.Components.Add(controller);
        }

        /// <summary>
        /// 把场景文档的物理开关应用到当前全局物理控制器（由 SceneAssetScene 在根场景初始化时调用）。
        /// 控制器尚未创建（未注册/未初始化）时静默忽略。
        /// </summary>
        public void SetScenePhysicsEnabled(bool enabled)
        {
            PhysicsController? controller = PhysicsController.Instance;
            if (controller != null) controller.Enabled = enabled;
        }
    }
}
