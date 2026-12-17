using System;
using System.Collections.Generic;
using StoneEngine;
using StoneEngine.AI;
using StoneEngine.AI.Components;
using StoneEngine.AI.Navigation;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// AI 资产场景绑定：遍历场景节点，为 <see cref="ChaseAgentComponent"/> / <see cref="AIPerceptionComponent"/>
    /// 绑定 <c>.ainav</c> 导航网格，为 <see cref="AIStateMachineComponent"/> 绑定并装载 <c>.aifsm</c> 状态机。
    /// <para>
    /// ★ task-7 模块解耦：本文件从 <c>StoneEngine.SceneAssets</c> 迁入 <c>StoneEngine.AI</c>（保留原 namespace
    /// 以减小 Editor/调用点改动）；由 AI 模块的 <c>IEngineModule.OnSceneInitialized</c> 调用
    /// （SceneAssetScene/EditorScene 不再在编译期引用本类型）。
    /// </para>
    /// <para>
    /// 约定与 <c>SceneStateMachineBinder</c> / <c>SceneTextureBinder</c> 一致：资产经
    /// <see cref="IResourceManager"/> 以 <c>byte[]</c> 原始字节读取（与 .asm/.setmx 同款），
    /// 装载走 <see cref="NavGridAssetIO"/> / <see cref="AIStateMachineAssetIO"/> 的宽容入口；
    /// 单节点/单资产失败只记告警、不抛出，避免坏档中断整场装配。
    /// </para>
    /// <para>
    /// 调用点：<see cref="SceneAssetScene.InitializeCore"/>（Player 运行时）与编辑器
    /// <c>EditorScene.InitializeCore</c>（编辑/Play 共用）；幂等，可重复调用。
    /// </para>
    /// </summary>
    public static class SceneAIBinder
    {
        /// <summary>
        /// 绑定场景内全部 AI 组件到对应资产。
        /// </summary>
        /// <param name="game">宿主（提供资源管理器）。为 null 时静默跳过。</param>
        /// <param name="scene">场景。为 null 时静默跳过。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static void Bind(EngineGame game, Scene scene, List<string>? warnings = null)
        {
            if (game == null || scene == null) return;
            IResourceManager? rm = game.GetService<IResourceManager>();
            if (rm == null) return; // 未启用资源管理器时静默跳过（与其它 Binder 同口径）

            // ★ 先快照节点列表：绑定/装载期间组件可能触发额外初始化，避免遍历时集合被修改。
            foreach (var node in Scene.EnumerateAllNodesRecursive(scene).ToList())
            {
                // —— 追击组件：NavGridAsset → .ainav → Grid ——
                foreach (var component in node.Components.GetAll<ChaseAgentComponent>().ToList())
                {
                    string name = component.NavGridAsset ?? string.Empty;
                    if (string.IsNullOrEmpty(name))
                    {
                        component.Grid = null; // 资产名清空 ⇒ 解绑旧网格
                        continue;
                    }
                    NavGrid? grid = LoadNavGrid(rm, name, node.Name, "追击组件", warnings);
                    // 失败保留旧网格（与状态机"失败保持旧状态"同口径）；成功则替换。
                    if (grid != null) component.Grid = grid;
                }

                // —— 感知组件：NavGridAsset → .ainav → Grid（视线遮挡用） ——
                foreach (var component in node.Components.GetAll<AIPerceptionComponent>().ToList())
                {
                    string name = component.NavGridAsset ?? string.Empty;
                    if (string.IsNullOrEmpty(name))
                    {
                        component.Grid = null;
                        continue;
                    }
                    NavGrid? grid = LoadNavGrid(rm, name, node.Name, "感知组件", warnings);
                    if (grid != null) component.Grid = grid;
                }

                // —— 状态机组件：StateMachineAsset → .aifsm → LoadAsset ——
                foreach (var component in node.Components.GetAll<AIStateMachineComponent>().ToList())
                {
                    string name = component.StateMachineAsset ?? string.Empty;
                    if (string.IsNullOrEmpty(name)) continue;
                    try
                    {
                        byte[]? bytes = rm.Load<byte[]>(name);
                        if (bytes == null || bytes.Length == 0)
                        {
                            warnings?.Add($"[SceneAssets] 节点「{node.Name}」的 AI 状态机资产《{name}》为空或读取失败（保持原状态）");
                            continue;
                        }
                        var machine = AIStateMachineAssetIO.TryLoadFromBytes(bytes, name, warnings);
                        if (machine == null)
                        {
                            warnings?.Add($"[SceneAssets] 节点「{node.Name}」的 AI 状态机资产《{name}》装载失败（保持原状态）");
                            continue;
                        }
                        component.LoadAsset(machine, name);
                    }
                    catch (Exception ex)
                    {
                        warnings?.Add($"[SceneAssets] 节点「{node.Name}」的 AI 状态机资产《{name}》装载异常" +
                                      $"（{ex.GetType().Name}: {ex.Message}）");
                    }
                }
            }
        }

        /// <summary>
        /// 读取并解析一个 <c>.ainav</c> 资产；失败返回 null 并把原因写入 <paramref name="warnings"/>（不抛出）。
        /// </summary>
        private static NavGrid? LoadNavGrid(IResourceManager rm, string assetName, string nodeName,
            string componentLabel, List<string>? warnings)
        {
            try
            {
                byte[]? bytes = rm.Load<byte[]>(assetName);
                if (bytes == null || bytes.Length == 0)
                {
                    warnings?.Add($"[SceneAssets] 节点「{nodeName}」的{componentLabel}导航网格资产《{assetName}》为空或读取失败（保持原网格）");
                    return null;
                }
                NavGrid? grid = NavGridAssetIO.TryLoadFromBytes(bytes, assetName, warnings);
                if (grid == null)
                {
                    warnings?.Add($"[SceneAssets] 节点「{nodeName}」的{componentLabel}导航网格资产《{assetName}》装载失败（保持原网格）");
                }
                return grid;
            }
            catch (Exception ex)
            {
                warnings?.Add($"[SceneAssets] 节点「{nodeName}」的{componentLabel}导航网格资产《{assetName}》装载异常" +
                              $"（{ex.GetType().Name}: {ex.Message}）");
                return null;
            }
        }
    }
}
