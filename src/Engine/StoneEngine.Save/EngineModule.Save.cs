using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.Save
{
    /// <summary>
    /// Save 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-8 迁移：原 <c>SceneProjectGame.RegisterServices</c> 的 <see cref="ISaveSystemInitializer"/>
    /// 注册迁入本模块；Save 在模块目录中依赖 Audio/Animation/Particles/Physics/Tilemap/Triggers，
    /// 由 Player 的启用闭包加载顺序保证这些模块先于 Save 就绪（<c>SaveSystemInitializer</c> 收拢各模块参与者）。
    /// </para>
    /// </summary>
    public sealed class SaveEngineModule : IEngineModule
    {
        /// <inheritdoc/>
        public string Id => EngineModuleIds.Save;

        /// <inheritdoc/>
        public int Order => 90;

        /// <inheritdoc/>
        public void RegisterServices(EngineGame game)
        {
            game.Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());
        }
    }

    /// <summary>Save 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class SaveEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register() => EngineModuleRegistry.Register(new SaveEngineModule());
    }
}
