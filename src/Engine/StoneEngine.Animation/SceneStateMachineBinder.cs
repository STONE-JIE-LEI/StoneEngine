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
                            warnings?.Add($"[SceneAssets] 节点「{node.Name}」挂有状态机但缺少 Animator（状态机不会播放）");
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
