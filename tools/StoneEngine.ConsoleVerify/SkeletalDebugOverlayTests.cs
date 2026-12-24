using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Editor.UI;
using StoneEngine.Nodes;
using StoneEngine.Skeletal;

namespace StoneEngine.ConsoleVerify;

/// <summary>
/// P4 收尾：Editor 骨骼调试叠加（SkeletalDebugOverlay）的纯逻辑无头断言 ——
/// 开关/选择器（仅选中 vs 全部）/图层位掩码 → SkeletalDebugOptions → SkeletalDebugDraw 线段。
/// GPU 真帧绘制（DebugDraw.World）不在无头断言范围：由 Editor 视口手工验证（见报告）。
/// </summary>
public static class SkeletalDebugOverlayVerification
{
    private const string SkelJson = """
    {
      "format": "stone-skeleton", "version": 1,
      "skeleton": { "atlas": "dbg.atlas", "width": 32, "height": 32 },
      "bones": [ { "name": "root" }, { "name": "arm", "parent": "root", "x": 10, "y": 10, "length": 20 } ],
      "slots": [ { "name": "body", "bone": "root", "attachment": "body" } ],
      "skins": [ { "name": "default", "attachments": { "body": { "body": { "type": "region", "path": "body", "x": 0, "y": 0, "width": 16, "height": 16 } } } } ],
      "animations": {}
    }
    """;

    public static void Run(Action<bool, string, string> check)
    {
        try
        {
            SkeletonData data = SkeletonJsonReader.Parse(SkelJson, "dbg.skel", "dbg");
            var nodeA = new Node("SkA") { Enabled = true };
            var nodeB = new Node("SkB") { Enabled = true };
            var nodePlain = new Node("Plain") { Enabled = true };
            var nodeUnbound = new Node("SkUnbound") { Enabled = true };
            var rA = nodeA.AddComponent<SkeletonRenderer>();
            rA.Enabled = true; rA.AutoPlay = false; rA.InitialAnimation = string.Empty; rA.BindData(data);
            var rB = nodeB.AddComponent<SkeletonRenderer>();
            rB.Enabled = true; rB.AutoPlay = false; rB.InitialAnimation = string.Empty; rB.BindData(data);
            var rU = nodeUnbound.AddComponent<SkeletonRenderer>();
            rU.Enabled = true; rU.AutoPlay = false; rU.InitialAnimation = string.Empty; // 未绑定：Skeleton=null
            Node[] nodes = { nodeA, nodeB, nodePlain, nodeUnbound };

            // ---- 默认关闭 + 空输入安全 ----
            var flags = new UiFlags();
            bool defaults = !flags.ShowSkeletonDebug && !flags.ShowSkeletonDebugAll
                && flags.SkeletonDebugLayers == SkeletalDebugLayer.All;
            SkeletalDebugOverlayPlan off = SkeletalDebugOverlay.BuildPlan(flags, nodes, nodeA);
            SkeletalDebugOverlayPlan nullFlags = SkeletalDebugOverlay.BuildPlan(null, nodes, nodeA);
            bool offOk = !off.Enabled && off.Targets.Count == 0 && !nullFlags.Enabled
                && SkeletalDebugOverlay.DrawForEditor(null!, null, null, null) == 0
                && SkeletalDebugOverlay.DrawTargets(null, null, null) == 0;
            check(defaults && offOk,
                "P4D01 默认关闭：ShowSkeletonDebug=false / 范围=仅选中 / 图层=All；BuildPlan 关→Enabled=false、空目标；null flags/无 GPU 参数→安全返回 0 不抛",
                $"defaults={defaults} off={off.Enabled}/{off.Targets.Count} nullFlags={nullFlags.Enabled}");

            // ---- 仅选中节点（默认范围） ----
            flags.ShowSkeletonDebug = true;
            SkeletalDebugOverlayPlan selA = SkeletalDebugOverlay.BuildPlan(flags, nodes, nodeA);
            bool selOk = selA.Enabled && !selA.AllSkeletons && selA.Targets.Count == 1 && ReferenceEquals(selA.Targets[0], rA)
                && selA.Layers == SkeletalDebugLayer.All;
            SkeletalDebugOverlayPlan selPlain = SkeletalDebugOverlay.BuildPlan(flags, nodes, nodePlain);
            SkeletalDebugOverlayPlan selNone = SkeletalDebugOverlay.BuildPlan(flags, nodes, null);
            SkeletalDebugOverlayPlan selUnbound = SkeletalDebugOverlay.BuildPlan(flags, nodes, nodeUnbound);
            bool selEmptyOk = !selPlain.Enabled && selPlain.Targets.Count == 0 && !selNone.Enabled && !selUnbound.Enabled;
            check(selOk && selEmptyOk,
                "P4D02 选中模式：选中 SkeletonRenderer 节点 → 目标仅该骨架(rA)，AllSkeletons=false；选中普通节点 / 无选中 / 选中未绑定骨架 → 无目标、不抛",
                $"selA={selA.Enabled}/{selA.Targets.Count} plain={selPlain.Enabled} none={selNone.Enabled} unbound={selUnbound.Enabled}");

            // ---- 全部骨架（过滤未绑定） ----
            flags.ShowSkeletonDebugAll = true;
            SkeletalDebugOverlayPlan allPlan = SkeletalDebugOverlay.BuildPlan(flags, nodes, nodeA);
            bool allOk = allPlan.Enabled && allPlan.AllSkeletons && allPlan.Targets.Count == 2
                && allPlan.Targets.Contains(rA) && allPlan.Targets.Contains(rB) && !allPlan.Targets.Contains(rU);
            SkeletalDebugOverlayPlan allNoSel = SkeletalDebugOverlay.BuildPlan(flags, nodes, null);
            bool allNoSelOk = allNoSel.Enabled && allNoSel.Targets.Count == 2;
            var sceneTargets = SkeletalDebugOverlay.CollectTargets((StoneEngine.Editor.Scenes.EditorScene?)null, nodeA, true);
            bool nullSceneOk = sceneTargets.Count == 0;
            check(allOk && allNoSelOk && nullSceneOk,
                "P4D03 全部骨架模式：遍历 nodes 收集全部已绑定 SkeletonRenderer（rA,rB；跳过未绑定 rU），无选中也画；scene=null → 空不抛",
                $"all={allPlan.Targets.Count} noSel={allNoSel.Targets.Count} sceneNull={sceneTargets.Count}");

            // ---- 图层位掩码 → SkeletalDebugOptions；None 时整体禁用 ----
            flags.ShowSkeletonDebugAll = false;
            flags.SkeletonDebugLayers = SkeletalDebugLayer.None;
            SkeletalDebugOverlayPlan none = SkeletalDebugOverlay.BuildPlan(flags, nodes, nodeA);
            bool noneOk = !none.Enabled && none.Targets.Count == 0 && none.Layers == SkeletalDebugLayer.None;
            flags.SkeletonDebugLayers = SkeletalDebugLayer.Bones;
            SkeletalDebugOverlayPlan bonesPlan = SkeletalDebugOverlay.BuildPlan(flags, nodes, nodeA);
            SkeletalDebugOptions bonesOpt = SkeletalDebugOverlay.BuildOptions(bonesPlan.Layers);
            bool optOk = bonesPlan.Enabled && bonesPlan.Layers == SkeletalDebugLayer.Bones
                && bonesOpt.Layers == SkeletalDebugLayer.Bones;
            bool norm = SkeletalDebugOverlay.NormalizeLayers((SkeletalDebugLayer)0xFF) == SkeletalDebugLayer.All;
            check(noneOk && optOk && norm,
                "P4D04 图层：SkeletonDebugLayers=None → 即使总开关开也 Enabled=false；Bones → BuildOptions.Layers=Bones；NormalizeLayers(0xFF)=All",
                $"none={none.Enabled}/{none.Targets.Count} bones={bonesPlan.Layers} opt={bonesOpt.Layers} norm={norm}");

            // ---- 图层 → SkeletalDebugDraw 线段（复用运行时 API；不改 SkeletonRenderer/Reader） ----
            int Count(SkeletalDebugLayer mask) => SkeletalDebugDraw.Build(rA, SkeletalDebugOverlay.BuildOptions(mask)).Length;
            int cBones = Count(SkeletalDebugLayer.Bones);
            int cJoints = Count(SkeletalDebugLayer.Joints);
            int cAxes = Count(SkeletalDebugLayer.BoneAxes);
            int cBoth = Count(SkeletalDebugLayer.Bones | SkeletalDebugLayer.Joints);
            int cNone = Count(SkeletalDebugLayer.None);
            int cAll = Count(SkeletalDebugLayer.All);
            SkeletalDebugSegment[] bonesSegs = SkeletalDebugDraw.Build(rA, SkeletalDebugOverlay.BuildOptions(SkeletalDebugLayer.Bones));
            bool layerPure = bonesSegs.Length > 0 && bonesSegs.All(s => s.Layer == SkeletalDebugLayer.Bones);
            bool counts = cBones == 1 && cJoints == 4 && cAxes == 2 && cBoth == 5 && cNone == 0 && cAll >= cBoth;
            check(layerPure && counts,
                "P4D05 图层→线段（2 骨夹具）：Bones=1（root→arm）、Joints=4（2 骨×2）、BoneAxes=2、Bones|Joints=5、None=0、All≥5；Bones 线段 Layer 全为 Bones（Root=Flip×NodeWorld 由 SkeletalDebugDraw 处理）",
                $"bones={cBones} joints={cJoints} axes={cAxes} both={cBoth} none={cNone} all={cAll} pure={layerPure}");

            // ---- EditorProject 持久化字段默认值（旧档缺字段也回落到 All） ----
            var proj = new StoneEngine.Editor.Data.EditorProject();
            bool projDefaults = !proj.ShowSkeletonDebug && !proj.ShowSkeletonDebugAll
                && proj.SkeletonDebugLayers == (int)SkeletalDebugLayer.All;
            check(projDefaults, "P4D06 EditorProject 新字段默认：ShowSkeletonDebug=false / ShowSkeletonDebugAll=false / SkeletonDebugLayers=All(127)（旧工程缺字段时同样回落到 All）",
                $"layers={proj.SkeletonDebugLayers}");
        }
        catch (Exception ex) { check(false, "P4D 异常", ex.GetType().Name + ": " + ex.Message); }
    }
}
