using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Skeletal;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <see cref="SkeletonRenderer.SkeletonAsset"/> 做场景骨骼绑定：遍历场景节点，把带
    /// <c>SkeletonAsset</c> 的 <see cref="SkeletonRenderer"/> 经 <see cref="IResourceManager"/> 装载
    /// <see cref="SkeletonData"/>/<see cref="SkeletonAtlas"/> 并写入组件。
    /// <para>
    /// 本类位于 <c>StoneEngine.Skeletal</c> 程序集，但**保留 <c>StoneEngine.SceneAssets</c> 命名空间**
    /// （与 Animation/Video 模块的 binder 一致）：<c>SceneAssetScene</c> 不静态引用可选模块，
    /// 由 <see cref="SkeletalEngineModule.OnSceneInitialized"/>（Player/运行时）或编辑器 <c>EditorScene</c>
    /// 显式调用。P0 仅做资产装载与占位数据绑定；P1 起再装载纹理页并建立 Skeleton 实例。
    /// </para>
    /// </summary>
    public static class SceneSkeletonBinder
    {
        /// <summary>绑定场景中全部 <see cref="SkeletonRenderer"/> 的 SkeletonAsset（重复调用幂等）。</summary>
        /// <param name="game">引擎实例（用其 IResourceManager 服务）。</param>
        /// <param name="scene">目标场景。</param>
        /// <param name="warnings">可选告警收集。</param>
        public static void Bind(EngineGame? game, Scene? scene, List<string>? warnings = null)
        {
            if (game == null || scene == null) return;
            var rm = game.GetService<IResourceManager>();
            if (rm == null) return;

            // 快照节点与组件：装载/初始化可能触发组件树变化，避免遍历时修改集合。
            var nodes = Scene.EnumerateAllNodesRecursive(scene).ToList();
            foreach (var node in nodes)
            {
                foreach (var renderer in node.Components.GetAll<SkeletonRenderer>().ToList())
                    BindOne(rm, renderer, warnings);
            }
        }

        /// <summary>为单个 <see cref="SkeletonRenderer"/> 按 SkeletonAsset 装载并绑定（资产名为空返回 false）。</summary>
        /// <param name="rm">资源管理器。</param>
        /// <param name="renderer">目标组件。</param>
        /// <param name="warnings">可选告警收集。</param>
        /// <returns>已成功绑定返回 true。</returns>
        public static bool BindOne(IResourceManager? rm, SkeletonRenderer? renderer, List<string>? warnings = null)
        {
            if (rm == null || renderer == null) return false;
            if (string.IsNullOrWhiteSpace(renderer.SkeletonAsset)) return false;
            return renderer.BindFromResource(rm, warnings);
        }
    }
}
