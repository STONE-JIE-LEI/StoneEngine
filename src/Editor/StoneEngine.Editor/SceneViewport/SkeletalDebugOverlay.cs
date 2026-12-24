using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Editor.Scenes;
using StoneEngine.Editor.UI;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Skeletal;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>一次骨骼调试叠加的解析结果（纯数据；Editor 侧开关/范围/图层 → 目标与选项；可无头断言）。</summary>
    public readonly struct SkeletalDebugOverlayPlan
    {
        /// <summary>本帧是否真的会画（总开关开 ∧ 图层非空 ∧ 有可画骨架）。</summary>
        public bool Enabled { get; init; }
        /// <summary>true = 全部骨架；false = 仅选中节点。</summary>
        public bool AllSkeletons { get; init; }
        /// <summary>规范化后的图层掩码（= flags.SkeletonDebugLayers &amp; All）。</summary>
        public SkeletalDebugLayer Layers { get; init; }
        /// <summary>将传给 <see cref="SkeletalDebugDraw"/> 的已绑定骨架（未绑定/无骨架被排除）。</summary>
        public IReadOnlyList<SkeletonRenderer> Targets { get; init; }
    }

    /// <summary>
    /// <b>Editor 视口骨骼调试叠加（P4 收尾）</b>：把运行时 <see cref="SkeletalDebugDraw"/> 接到编辑器
    /// <c>RenderManager.Rendered</c> 叠加链（<see cref="EditorOverlay.Draw"/> 内、选中框之前），复用现有
    /// <c>DebugDraw.World</c> + 编辑器相机路径与 <see cref="SkeletalDebugOptions"/> 图层/颜色。
    /// <para>
    /// 开关（UiFlags，视图 → 视口叠加 → 骨骼调试）：<c>ShowSkeletonDebug</c> 总开关（默认关）；
    /// <c>ShowSkeletonDebugAll</c>（false=仅选中节点上的 SkeletonRenderer（默认）；true=场景内全部已绑定骨架）；
    /// <c>SkeletonDebugLayers</c> 图层位掩码（默认 <see cref="SkeletalDebugLayer.All"/>）。均随工程保存。
    /// </para>
    /// <para>
    /// 只读当前 <see cref="SkeletonRenderer.Skeleton"/> 姿态；不调用 Apply/UpdateWorldTransform、不改骨架、不参与正常渲染/输入。
    /// 无选中/无骨架/未绑定/开关关 → 零绘制、不抛。仅编辑态视口（EditorOverlay 只在 <c>!IsPlaying</c> 时调用）；
    /// F6 运行态不叠加（不改变引擎运行语义）。
    /// </para>
    /// </summary>
    public static class SkeletalDebugOverlay
    {
        /// <summary>调试线宽（世界空间；与渲染纹理叠加，略粗于 1px 便于辨认）。</summary>
        public const float DefaultThickness = 1.5f;

        private static readonly HashSet<Guid> WarnedNodes = new();

        /// <summary>只保留合法图层位（去掉未知高位）。</summary>
        public static SkeletalDebugLayer NormalizeLayers(SkeletalDebugLayer layers) => layers & SkeletalDebugLayer.All;

        /// <summary>把 Editor 图层掩码映射为 <see cref="SkeletalDebugOptions"/>（颜色用 SkeletalDebugDraw 固定图层色；Root 由 SkeletalDebugDraw.Build(renderer) 自动套 Flip×NodeWorld）。</summary>
        public static SkeletalDebugOptions BuildOptions(SkeletalDebugLayer layers)
            => new() { Layers = NormalizeLayers(layers) };

        /// <summary>
        /// 解析「开关 + 范围 + 图层」→ 本次要画的骨架列表与选项。纯函数（不碰 GPU/ImGui/场景状态）；
        /// <paramref name="nodes"/> 在「全部骨架」模式用于遍历；「仅选中」模式只看 <paramref name="selected"/> 自身。
        /// </summary>
        public static SkeletalDebugOverlayPlan BuildPlan(UiFlags? flags, IEnumerable<Node>? nodes, Node? selected)
        {
            bool all = flags?.ShowSkeletonDebugAll ?? false;
            if (flags == null || !flags.ShowSkeletonDebug)
                return new SkeletalDebugOverlayPlan { Enabled = false, AllSkeletons = all, Layers = SkeletalDebugLayer.None, Targets = Array.Empty<SkeletonRenderer>() };
            SkeletalDebugLayer layers = NormalizeLayers(flags.SkeletonDebugLayers);
            if (layers == SkeletalDebugLayer.None)
                return new SkeletalDebugOverlayPlan { Enabled = false, AllSkeletons = all, Layers = layers, Targets = Array.Empty<SkeletonRenderer>() };
            IReadOnlyList<SkeletonRenderer> targets = CollectTargets(nodes, selected, all);
            return new SkeletalDebugOverlayPlan { Enabled = targets.Count > 0, AllSkeletons = all, Layers = layers, Targets = targets };
        }

        /// <summary>
        /// 目标选择器（纯函数）：<paramref name="allSkeletons"/>=true → 遍历 <paramref name="nodes"/> 取每个节点上的 SkeletonRenderer；
        /// false → 仅 <paramref name="selected"/> 节点自身上的 SkeletonRenderer。只收集已绑定（<c>Skeleton != null</c>）的；无选中/无骨架 → 空列表。
        /// </summary>
        public static IReadOnlyList<SkeletonRenderer> CollectTargets(IEnumerable<Node>? nodes, Node? selected, bool allSkeletons)
        {
            var list = new List<SkeletonRenderer>();
            if (allSkeletons)
            {
                if (nodes == null) return list;
                foreach (Node? node in nodes)
                {
                    if (node == null) continue;
                    SkeletonRenderer? sr = node.GetComponent<SkeletonRenderer>();
                    if (sr != null && sr.Skeleton != null) list.Add(sr);
                }
                return list;
            }
            if (selected != null)
            {
                SkeletonRenderer? sr = selected.GetComponent<SkeletonRenderer>();
                if (sr != null && sr.Skeleton != null) list.Add(sr);
            }
            return list;
        }

        /// <summary>场景版目标选择器（全部骨架模式走 Scene.EnumerateAllNodesRecursive；无场景/无相机 → 空）。</summary>
        public static IReadOnlyList<SkeletonRenderer> CollectTargets(EditorScene? scene, Node? selected, bool allSkeletons)
        {
            if (allSkeletons)
            {
                if (scene == null) return Array.Empty<SkeletonRenderer>();
                return CollectTargets(Scene.EnumerateAllNodesRecursive(scene), selected, true);
            }
            return CollectTargets((IEnumerable<Node>?)null, selected, false);
        }

        /// <summary>
        /// 编辑器入口（由 <see cref="EditorOverlay.Draw"/> 在 Rendered 叠加链调用）：开关关/相机无/无目标 → 立即 0；
        /// 否则用 <c>DebugDraw.World(spriteBatch, editorCamera)</c> 开一个作用域画全部目标的 SkeletalDebugDraw 线段。
        /// 返回实际绘制线段数（0=未画）。单个骨架绘制异常只警告一次并跳过，不影响其它叠加/选中框。
        /// </summary>
        public static int DrawForEditor(EditorApp app, SpriteBatch? spriteBatch, EditorScene? scene, Node? selected)
        {
            if (app == null || spriteBatch == null || scene == null || scene.EditorCamera == null) return 0;
            UiFlags flags = app.Flags;
            if (!flags.ShowSkeletonDebug) return 0; // 快路径：关时不去枚举场景
            SkeletalDebugLayer layers = NormalizeLayers(flags.SkeletonDebugLayers);
            if (layers == SkeletalDebugLayer.None) return 0;
            IReadOnlyList<SkeletonRenderer> targets = flags.ShowSkeletonDebugAll
                ? CollectTargets(scene, selected, true)
                : CollectTargets(scene, selected, false);
            if (targets.Count == 0) return 0;
            return DrawTargets(spriteBatch, scene.EditorCamera, targets, BuildOptions(layers), DefaultThickness);
        }

        /// <summary>用现有 DebugDraw.World + 编辑器相机绘制一组骨架的调试段（GPU；返回线段数）。</summary>
        public static int DrawTargets(SpriteBatch? spriteBatch, ICamera2D? camera, IReadOnlyList<SkeletonRenderer>? targets,
            SkeletalDebugOptions? options = null, float thickness = DefaultThickness)
        {
            if (spriteBatch == null || camera == null || targets == null || targets.Count == 0) return 0;
            int total = 0;
            using DebugDraw g = DebugDraw.World(spriteBatch, camera);
            for (int i = 0; i < targets.Count; i++)
            {
                SkeletonRenderer? sr = targets[i];
                if (sr == null || sr.Skeleton == null) continue;
                try
                {
                    total += SkeletalDebugDraw.Draw(g, sr, options, thickness);
                }
                catch (Exception ex)
                {
                    Guid id = sr.MountNode?.Guid ?? Guid.Empty;
                    if (WarnedNodes.Add(id))
                        DebugLog.Warn("[SkeletalDebugOverlay] 跳过单个骨架调试绘制：" + ex.GetType().Name + ": " + ex.Message);
                }
            }
            return total;
        }

        /// <summary>测试/诊断用：清空异常去重表。</summary>
        public static void ResetWarnings() => WarnedNodes.Clear();
    }
}
