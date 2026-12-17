using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.Triggers
{
    /// <summary>
    /// Triggers 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-7/task-8 解耦：原 <c>SceneBuilder</c> 直接对每个 Trigger 调用的 <c>TriggerCallbackBinding.Attach</c>
    /// 改为在本模块的 <see cref="IEngineModule.OnSceneInitialized"/> 中统一遍历场景挂接
    /// （<c>TriggerCallbackBinding.Bind</c> 迁入 Triggers 程序集但保留 <c>StoneEngine.SceneAssets</c> namespace）。
    /// 同时承接原 <c>SceneProjectGame.RegisterServices</c> 的 <see cref="ITriggerSystemInitializer"/> 注册。
    /// </para>
    /// </summary>
    public sealed class TriggersEngineModule : IEngineModule
    {
        /// <inheritdoc/>
        public string Id => EngineModuleIds.Triggers;

        /// <inheritdoc/>
        public int Order => 50;

        /// <inheritdoc/>
        public void RegisterServices(EngineGame game)
        {
            game.Services.AddService(typeof(ITriggerSystemInitializer), new TriggerSystemInitializer());
        }

        /// <inheritdoc/>
        public void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)
        {
            if (scene == null) return;
            StoneEngine.SceneAssets.TriggerCallbackBinding.Bind(game, scene, warnings);
        }
    }

    /// <summary>Triggers 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class TriggersEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register() => EngineModuleRegistry.Register(new TriggersEngineModule());
    }
}
