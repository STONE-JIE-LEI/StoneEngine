using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// Tilemap 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-7/task-8 解耦：原 <c>SceneAssetScene</c> 直接调用的 <c>SceneTileMapBinder.Bind</c>
    /// 现由本模块在 <see cref="IEngineModule.OnSceneInitialized"/> 中挂接
    /// （binder 迁入 Tilemap 程序集但保留 <c>StoneEngine.SceneAssets</c> namespace）。
    /// </para>
    /// </summary>
    public sealed class TilemapEngineModule : IEngineModule
    {
        /// <inheritdoc/>
        public string Id => EngineModuleIds.Tilemap;

        /// <inheritdoc/>
        public int Order => 60;

        /// <inheritdoc/>
        public void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)
        {
            if (scene == null) return;
            StoneEngine.SceneAssets.SceneTileMapBinder.Bind(game, scene, warnings);
        }
    }

    /// <summary>Tilemap 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class TilemapEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register() => EngineModuleRegistry.Register(new TilemapEngineModule());
    }
}
