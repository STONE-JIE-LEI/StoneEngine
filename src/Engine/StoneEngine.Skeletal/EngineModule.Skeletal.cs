using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Resources;
using StoneEngine.SceneAssets;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨骼动画可选模块（<c>skeletal</c>，L2，依赖 <c>animation</c>）的运行时生命周期实现。
    /// <list type="bullet">
    /// <item><see cref="OnResourceManagerInitializing"/>：登记 <c>SkeletonData</c>/<c>SkeletonAtlas</c> 清单别名与加载器；</item>
    /// <item><see cref="OnSceneInitialized"/>：场景装配后由 <see cref="SceneSkeletonBinder"/> 绑定带 <c>SkeletonAsset</c> 的组件；</item>
    /// <item>逐帧推进由 <see cref="SkeletonRenderer"/> 经节点更新链完成（P1 起有实际姿态计算，P0 为空）。</item>
    /// </list>
    /// </summary>
    public sealed class SkeletalEngineModule : IEngineModule
    {
        /// <inheritdoc />
        public string Id => EngineModuleIds.Skeletal;

        /// <inheritdoc />
        public int Order => 35;

        /// <inheritdoc />
        public void OnResourceManagerInitializing(IResourceManager resources)
        {
            // 先登记别名，再登记加载器；ManifestParser 的别名表在首次清单元数据解析前就位。
            ManifestParser.RegisterAlias("SkeletonData", typeof(SkeletonData));
            ManifestParser.RegisterAlias("SkeletonAtlas", typeof(SkeletonAtlas));
            resources.RegisterLoader<SkeletonData>(new SkeletonDataLoader());
            resources.RegisterLoader<SkeletonAtlas>(new SkeletonAtlasLoader());
        }

        /// <inheritdoc />
        public void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)
        {
            SceneSkeletonBinder.Bind(game, scene, warnings);
        }
    }

    /// <summary>骨骼模块自注册（程序集加载时执行；<c>[ModuleInitializer]</c>）。</summary>
    internal static class SkeletalEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register()
        {
            EngineModuleRegistry.Register(new SkeletalEngineModule());
            ManifestParser.RegisterAlias("SkeletonData", typeof(SkeletonData));
            ManifestParser.RegisterAlias("SkeletonAtlas", typeof(SkeletonAtlas));
        }
    }

    /// <summary>
    /// 显式保证骨骼模块初始化器已运行。编辑器/全量宿主在资源管理器初始化之前调用，
    /// 可确保 assets.json 的 SkeletonData / SkeletonAtlas 别名在首次清单解析前就位。
    /// </summary>
    public static class SkeletalModuleBootstrap
    {
        /// <summary>触发本程序集的模块初始化器（幂等；运行时由 CLR 保证只执行一次）。</summary>
        public static void EnsureRegistered()
        {
            RuntimeHelpers.RunModuleConstructor(typeof(SkeletalModuleBootstrap).Module.ModuleHandle);
        }
    }
}
