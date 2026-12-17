using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <c>ClipName</c> 做场景资产动画绑定：
    /// <list type="number">
    /// <item><see cref="Animator"/>：从 <see cref="IResourceManager"/> 按名解析 .anim 字节并装载剪辑
    /// （<see cref="Animator.LoadClipJson"/>：清库 → 注册 → AutoPlay 即播）；</item>
    /// <item>独立 <see cref="TrackPlayer"/>：没有 Animator 的节点，按 <see cref="TrackPlayer.ClipName"/> 装载
    /// <b>属性轨道</b>（帧序列不参与），支撑"只要位移/缩放/透明度"的场景创作。</item>
    /// </list>
    /// 未注册资源管理器 / 资源缺失时只记告警，不抛异常。
    /// <see cref="SceneAssetScene"/> 与编辑器 <c>EditorScene</c> 构建后均调用
    /// （与 SceneTextureBinder / SceneFontBinder 并列）。
    /// <para>
    /// ★ task-7 模块解耦：本文件从 <c>StoneEngine.SceneAssets</c> 迁入 <c>StoneEngine.Animation</c>
    /// （保留原 namespace）；由 Animation 模块的 <c>IEngineModule.OnSceneInitialized</c> 调用。
    /// </para>
    /// </summary>
    public static class SceneAnimationBinder
    {
        public static void Bind(EngineGame game, Scene scene, List<string>? warnings = null)
        {
            var rm = game.GetService<IResourceManager>();
            if (rm == null || scene == null) return; // 未启用资源管理器时静默跳过

            // ★ 先快照节点与组件列表：装载含 tracks 的剪辑会经 Animator.EnsureTracksBound →
            //   GetOrAddTrackPlayer → node.AddComponent<TrackPlayer>() 修改组件集合；
            //   若保持惰性枚举（GetAll<T>() = Items.OfType<T>()），下一次 MoveNext 会抛
            //   "Collection was modified"（装配中断 → 工作区无场景 → 视口空/选中失效/Play 失败）。
            //   与 SceneScriptBinder 同一修法与原因（该侧曾因同样问题修复）。
            var nodes = Scene.EnumerateAllNodesRecursive(scene).ToList();

            // ===== 第一遍：Animator（剪辑播放器，帧序列 + 属性轨道）=====
            foreach (var node in nodes)
            {
                foreach (var animator in node.Components.GetAll<Animator>().ToList())
                {
                    string? name = animator.ClipName;
                    if (string.IsNullOrEmpty(name)) continue;
                    try
                    {
                        // .anim/.sepa 经 AssetCatalog 以 byte[] 注册（与字体同款原始字节建档）；
                        // 装载分派统一走 AnimatorClipAssets（.sepa → 明确失败提示走动画编辑面板）
                        byte[] bytes = rm.Load<byte[]>(name);
                        animator.LoadClip(AnimatorClipAssets.LoadClipAsset(name, bytes, rm, warnings), name);
                        // 动画事件派发（Unity 式：播放到时间点触发节点脚本方法；Attach 幂等）
                        AnimationEventDispatcher.Attach(animator);
                    }
                    catch (Exception ex)
                    {
                        warnings?.Add($"[SceneAssets] 动画剪辑《{name}》解析失败（{ex.GetType().Name}: {ex.Message}）");
                    }
                }
            }

            // ===== 第二遍：独立 TrackPlayer（只有属性轨道，没有 Animator 抢占时间轴）=====
            foreach (var node in nodes)
            {
                if (node.GetComponent<Animator>() != null)
                {
                    // Animator 会 GetOrAdd/接管 TrackPlayer，避免双时间轴；显式告知作者字段被忽略
                    foreach (var ignored in node.Components.GetAll<TrackPlayer>())
                    {
                        if (!string.IsNullOrEmpty(ignored.ClipName))
                            warnings?.Add($"[SceneAssets] 节点「{node.Name}」同时有 Animator 与 TrackPlayer.ClipName" +
                                          $"（《{ignored.ClipName}》）；Animator 独占时间轴，TrackPlayer 的剪辑已忽略。");
                    }
                    continue;
                }

                foreach (var player in node.Components.GetAll<TrackPlayer>().ToList())
                {
                    string? name = player.ClipName;
                    if (string.IsNullOrEmpty(name)) continue;
                    if (string.Equals(player.LoadedClipName, name, StringComparison.Ordinal))
                        continue; // 组件已惰性装载过

                    try
                    {
                        byte[] bytes = rm.Load<byte[]>(name);
                        var definition = AnimClipDefinition.LoadFromJson(Encoding.UTF8.GetString(bytes), name, warnings);
                        if (definition == null)
                        {
                            warnings?.Add($"[SceneAssets] 轨道剪辑《{name}》解析失败，TrackPlayer 未装载。");
                            continue;
                        }
                        player.LoadClip(definition, warnings);
                    }
                    catch (Exception ex)
                    {
                        warnings?.Add($"[SceneAssets] 轨道剪辑《{name}》装载失败（{ex.GetType().Name}: {ex.Message}）");
                    }
                }
            }
        }
    }
}
