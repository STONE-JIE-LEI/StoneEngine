using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.AI
{
    /// <summary>
    /// AI 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-7/task-8 解耦：原 <c>SceneAssetScene</c> 直接调用的 <c>SceneAIBinder.Bind</c>
    /// 现由本模块在 <see cref="IEngineModule.OnSceneInitialized"/> 中挂接
    /// （binder 迁入 AI 程序集但保留 <c>StoneEngine.SceneAssets</c> namespace）；
    /// 同时承接原 <c>SceneProjectGame.RegisterServices</c> 的 <see cref="IAISystemInitializer"/> 注册。
    /// </para>
    /// </summary>
    public sealed class AIEngineModule : IEngineModule
    {
        /// <inheritdoc/>
        public string Id => EngineModuleIds.Ai;

        /// <inheritdoc/>
        public int Order => 80;

        /// <inheritdoc/>
        public void RegisterServices(EngineGame game)
        {
            game.Services.AddService(typeof(IAISystemInitializer), new AISystemInitializer());
        }

        /// <inheritdoc/>
        public void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)
        {
            if (scene == null) return;
            StoneEngine.SceneAssets.SceneAIBinder.Bind(game, scene, warnings);
        }
    }

    /// <summary>AI 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class AIEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register() => EngineModuleRegistry.Register(new AIEngineModule());
    }
}
