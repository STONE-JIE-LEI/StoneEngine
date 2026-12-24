using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Video;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <see cref="VideoPlayer.ClipName"/> 做场景视频绑定：从 <see cref="IResourceManager"/>
    /// 装载 <see cref="VideoClip"/> 并交给播放器（含首帧呈现与 PlayOnStart 处理）。
    /// 未启用资源管理器/资产缺失时只记告警或 DebugLog，不抛异常。
    /// <para>
    /// 本类位于 <c>StoneEngine.Video</c> 程序集但保留 <c>StoneEngine.SceneAssets</c> 命名空间，
    /// 与 Animation/Tilemap/AI 模块的绑定器一致：<c>SceneAssetScene</c> 不静态引用可选模块，
    /// 由 <see cref="VideoEngineModule.OnSceneInitialized"/>（Player/运行时场景）或编辑器
    /// <c>EditorScene</c> 显式调用。
    /// </para>
    /// </summary>
    public static class SceneVideoBinder
    {
        /// <summary>绑定场景中全部 <see cref="VideoPlayer"/> 的 ClipName 资产。重复调用幂等。</summary>
        /// <param name="game">引擎实例（使用其 IResourceManager 服务）。</param>
        /// <param name="scene">目标场景。</param>
        /// <param name="warnings">可选告警收集。</param>
        public static void Bind(EngineGame? game, Scene? scene, List<string>? warnings = null)
        {
            if (game == null || scene == null) return;
            var rm = game.GetService<IResourceManager>();
            if (rm == null) return;

            // 快照：装载/初始化过程中可能涉及组件树变化，避免修改集合时遍历。
            var nodes = Scene.EnumerateAllNodesRecursive(scene).ToList();
            foreach (var node in nodes)
            {
                foreach (var player in node.Components.GetAll<VideoPlayer>().ToList())
                    BindOne(rm, player, warnings);
            }
        }

        /// <summary>为单个播放器按 ClipName 装载视频（资产名空返回 false；重复绑定同一资产幂等）。</summary>
        /// <param name="rm">资源管理器。</param>
        /// <param name="player">目标播放器。</param>
        /// <param name="warnings">可选告警收集。</param>
        /// <returns>播放器当前已绑定到该资产返回 true。</returns>
        public static bool BindOne(IResourceManager? rm, VideoPlayer? player, List<string>? warnings = null)
        {
            if (rm == null || player == null) return false;
            string? name = player.ClipName;
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (player.IsBoundTo(rm, name!)) return true;

            try
            {
                var clip = rm.Load<VideoClip>(name!);
                if (clip == null)
                {
                    warnings?.Add($"[Video] 视频资产《{name}》装载结果为空。");
                    return false;
                }
                player.BindClipFromResource(rm, name!, clip);
                return true;
            }
            catch (Exception ex)
            {
                string message = $"[Video] 视频资产《{name}》装载/打开失败（{ex.GetType().Name}: {ex.Message}）";
                warnings?.Add(message);
                DebugLog.Warn(message);
                return false;
            }
        }
    }
}
