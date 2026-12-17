using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.Physics
{
    /// <summary>
    /// Physics 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-8 迁移：原 <c>SceneProjectGame.RegisterServices</c> 的 <see cref="IPhysicsControllerInitializer"/>
    /// 注册迁入本模块；Player 不再直接引用 <c>StoneEngine.Physics</c> 类型。
    /// </para>
    /// </summary>
    public sealed class PhysicsEngineModule : IEngineModule
    {
        private bool _diagnosticsLogged;

        /// <inheritdoc/>
        public string Id => EngineModuleIds.Physics;

        /// <inheritdoc/>
        public int Order => 20;

        /// <inheritdoc/>
        public void RegisterServices(EngineGame game)
        {
            game.Services.AddService(typeof(IPhysicsControllerInitializer), new PhysicsControllerInitializer());
        }

        /// <inheritdoc/>
        public void OnTick(EngineGame game, GameTime gameTime)
        {
            if (_diagnosticsLogged) return;
            _diagnosticsLogged = true;
            // 原 SceneProjectGame.OnInitialize 的引擎配置诊断（物理部分）：首帧时控制器与 EngineSettings 均已就绪。
            DebugLog.Info($"引擎配置应用：Gravity={PhysicsController.Instance?.Gravity}");
        }
    }

    /// <summary>Physics 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class PhysicsEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register() => EngineModuleRegistry.Register(new PhysicsEngineModule());
    }
}
