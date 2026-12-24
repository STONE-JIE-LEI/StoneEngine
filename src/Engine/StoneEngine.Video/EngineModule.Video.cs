using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Resources;
using StoneEngine.SceneAssets;

namespace StoneEngine.Video
{
    /// <summary>
    /// Video 可选模块的运行时生命周期实现（Player 动态宿主 / Editor 全量宿主）。
    /// <list type="bullet">
    /// <item><see cref="OnResourceManagerInitializing"/>：向资源管理器登记 <see cref="VideoClip"/> 加载器；</item>
    /// <item><see cref="OnSceneInitialized"/>：场景装配完后按 ClipName 绑定视频；</item>
    /// <item>播放器自身经节点更新链推进，无需模块逐帧轮询。</item>
    /// </list>
    /// </summary>
    public sealed class VideoEngineModule : IEngineModule
    {
        /// <inheritdoc/>
        public string Id => EngineModuleIds.Video;

        /// <inheritdoc/>
        public int Order => 15;

        /// <inheritdoc/>
        public void OnResourceManagerInitializing(IResourceManager resources)
        {
            // 先登记清单别名，再登记加载器；ResourceManager.Initialize 在加载默认 assets.json 之前调用本钩子。
            ManifestParser.RegisterAlias("VideoClip", typeof(VideoClip));
            resources.RegisterLoader<VideoClip>(new VideoClipLoader());
        }

        /// <inheritdoc/>
        public void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)
        {
            SceneVideoBinder.Bind(game, scene, warnings);
        }
    }

    /// <summary>Video 模块自注册（程序集加载时执行）。</summary>
    internal static class VideoEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register()
        {
            EngineModuleRegistry.Register(new VideoEngineModule());
            ManifestParser.RegisterAlias("VideoClip", typeof(VideoClip));
        }
    }

    /// <summary>
    /// 显式保证 Video 模块初始化器已运行。编辑器等全量宿主在资源管理器初始化之前调用，
    /// 可确保 <c>assets.json</c> 的 VideoClip 别名与 VideoClip 加载器在首次清单解析前就位。
    /// </summary>
    public static class VideoModuleBootstrap
    {
        /// <summary>触发本程序集的模块初始化器（幂等；运行时由 CLR 保证只执行一次）。</summary>
        public static void EnsureRegistered()
        {
            RuntimeHelpers.RunModuleConstructor(typeof(VideoModuleBootstrap).Module.ModuleHandle);
        }
    }
}
