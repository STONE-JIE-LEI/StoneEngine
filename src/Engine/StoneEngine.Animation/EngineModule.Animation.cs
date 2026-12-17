using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.Animation
{
    /// <summary>
    /// Animation 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-7/task-8 解耦：原 <c>SceneAssetScene</c> 直接调用的
    /// <c>SceneAnimationBinder</c> / <c>SceneStateMachineBinder</c> 现由 Animation 模块在
    /// <see cref="IEngineModule.OnSceneInitialized"/> 中挂接；两者迁入 Animation 程序集但保留
    /// <c>StoneEngine.SceneAssets</c> namespace，调用点不变。
    /// </para>
    /// </summary>
    public sealed class AnimationEngineModule : IEngineModule
    {
        /// <inheritdoc/>
        public string Id => EngineModuleIds.Animation;

        /// <inheritdoc/>
        public int Order => 30;

        /// <inheritdoc/>
        public void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)
        {
            if (scene == null) return;
            // 与旧 SceneAssetScene.InitializeCore 一致：每个场景（根/子场景）都绑定。
            StoneEngine.SceneAssets.SceneAnimationBinder.Bind(game, scene, warnings);
            StoneEngine.SceneAssets.SceneStateMachineBinder.Bind(game, scene, warnings);
        }
    }

    /// <summary>Animation 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class AnimationEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register() => EngineModuleRegistry.Register(new AnimationEngineModule());
    }
}
