using System;
using System.Collections.Generic;
using System.Text;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <c>StateMachineAsset</c> 做场景状态机绑定：遍历场景节点，为带
    /// <see cref="AnimationStateMachineComponent.StateMachineAsset"/> 的组件装载 .asm 并写入其
    /// <see cref="AnimationStateMachineComponent.Machine"/>（装配期执行；幂等；单节点失败不影响其它节点）。
    /// <para>
    /// 约定与 <see cref="SceneAnimationBinder"/> 一致：.asm 经 <c>AssetCatalog</c> 以 <c>byte[]</c> 原始字节建档，
    /// 装载统一走 <see cref="StateMachineAssetIO"/>（宽容解析，失败仅告警不抛出，避免坏档中断整场装配）。
    /// </para>
    /// <para>
    /// ★ P3b 宿主选择：节点有 <see cref="Animator"/> → 旧路径（把状态引用的全部 .anim 预装入 Animator）；
    /// 否则取同节点实现 <see cref="IAnimationClipHost"/> 的组件（典型为 SkeletonRenderer）：.skel 的动画已在
    /// <c>SkeletonData.Animations</c> 中，<b>绝不</b>把状态 ClipName 当 .anim 字节载入；仅当宿主已就绪
    /// （<see cref="IAnimationClipHost.IsReady"/>）时校验状态剪辑存在，未就绪则在 ApplyState 绑定时再告警。
    /// </para>
    /// <para>
    /// ★ task-7 模块解耦：本文件从 <c>StoneEngine.SceneAssets</c> 迁入 <c>StoneEngine.Animation</c>
    /// （保留原 namespace）；由 Animation 模块的 <c>IEngineModule.OnSceneInitialized</c> 调用。
    /// </para>
    /// </summary>
    public static class SceneStateMachineBinder
    {
        /// <summary>绑定场景内全部状态机组件到对应 .asm 资产。</summary>
        /// <param name="game">宿主（提供资源管理器）。</param>
        /// <param name="scene">场景。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static void Bind(EngineGame game, Scene scene, List<string>? warnings = null)
        {
            var rm = game.GetService<IResourceManager>();
            if (rm == null || scene == null) return;   // 未启用资源管理器时静默跳过

            // ★ 先快照节点与组件列表：装载会触发组件初始化（LoadAsset → Play → Animator 切剪辑）。
            //   若保持惰性枚举，期间一旦有组件集合改动就会抛 Collection was modified（见 2026-10-08 教训）。
            foreach (var node in Scene.EnumerateAllNodesRecursive(scene).ToList())
            {
                foreach (var component in node.Components.GetAll<AnimationStateMachineComponent>().ToList())
                {
                    string name = component.StateMachineAsset;
                    if (string.IsNullOrEmpty(name)) continue;

                    try
                    {
                        byte[] bytes = rm.Load<byte[]>(name);
                        var machine = StateMachineAssetIO.LoadFromJson(
                            Encoding.UTF8.GetString(bytes), name, warnings);
                        if (string.IsNullOrEmpty(machine.Name)) machine.Name = name;

                        // ★★ 先把状态机引用的**全部剪辑**装入同一节点的 Animator，再 LoadAsset（后者会自动 Play）。
                        //    原因：状态机可引用多个 .anim，而 Animator 自身只有 ClipName 那一个（由 SceneAnimationBinder 装载）；
                        //    若状态切换时目标剪辑未装载，Animator.Play/CrossFade 会抛 KeyNotFoundException（曾报"打开工程直接崩溃"）。
                        var animator = node.GetComponent<Animator>();
                        if (animator != null)
                        {
                            foreach (var state in machine.States)
                            {
                                string clipName = state.ClipName;
                                if (string.IsNullOrEmpty(clipName) || animator.HasClip(clipName)) continue;
                                try
                                {
                                    byte[] clipBytes = rm.Load<byte[]>(clipName);
                                    var clip = AnimatorClipAssets.LoadClipAsset(clipName, clipBytes, rm, warnings);
                                    if (clip != null) animator.AddClip(clip);
                                    else warnings?.Add($"[SceneAssets] 状态机《{name}》引用的剪辑《{clipName}》装载失败");
                                }
                                catch (Exception exClip)
                                {
                                    warnings?.Add($"[SceneAssets] 状态机《{name}》引用的剪辑《{clipName}》装载异常" +
                                                  $"（{exClip.GetType().Name}: {exClip.Message}）");
                                }
                            }
                        }
                        else
                        {
                            // P3b：非 Animator 宿主（如仅挂 SkeletonRenderer 的节点）。.skel 动画已随 SkeletonData 装载，
                            // 不能把状态 ClipName 当 .anim 字节读取；只在宿主就绪时校验引用存在性，未就绪时留给
                            // ApplyState 在 SkeletonRenderer 绑定 SkeletonData 后再告警（运行时 binder 顺序：Animation 30 先于 Skeletal 35）。
                            IAnimationClipHost? host = null;
                            foreach (var candidate in node.Components)
                            {
                                if (candidate is IAnimationClipHost hostCandidate) { host = hostCandidate; break; }
                            }
                            if (host == null)
                            {
                                warnings?.Add($"[SceneAssets] 节点「{node.Name}」挂有状态机但缺少 Animator / 动画剪辑宿主（IAnimationClipHost，如 SkeletonRenderer），状态机不会播放");
                            }
                            else if (host.IsReady)
                            {
                                foreach (var state in machine.States)
                                {
                                    string clipName = state.ClipName;
                                    if (string.IsNullOrEmpty(clipName)) continue;
                                    if (!host.HasClip(clipName))
                                        warnings?.Add($"[SceneAssets] 状态机《{name}》引用的剪辑《{clipName}》在宿主剪辑库 / 骨骼动画中不存在（状态「{state.Name}」不会播放）");
                                }
                            }
                        }

                        component.LoadAsset(machine, name);
                    }
                    catch (Exception ex)
                    {
                        warnings?.Add($"[SceneAssets] 状态机资产《{name}》装载失败（{ex.GetType().Name}: {ex.Message}）");
                    }
                }
            }
        }
    }
}
