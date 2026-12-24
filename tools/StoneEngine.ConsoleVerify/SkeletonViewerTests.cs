using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Animation;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.UI;
using StoneEngine.Editor.UI.Graph;
using StoneEngine.Skeletal;

namespace StoneEngine.ConsoleVerify;

/// <summary>
/// P4 编辑器只读骨骼预览 / 只读路由 / Spine JSON 导入（纯状态层 + launcher）无头验收；
/// 独立于既有 SKEL / P3B 断言，只在本文件与 Program 末尾小范围挂钩。
/// </summary>
public static class SkeletonViewerVerification
{
    private const string ViewerJson = """
    {
      "format": "stone-skeleton", "version": 1,
      "skeleton": { "atlas": "Characters/viewer.atlas", "width": 32, "height": 32, "fps": 30 },
      "bones": [ { "name": "root" }, { "name": "arm", "parent": "root", "x": 10, "y": 10, "length": 20 } ],
      "slots": [
        { "name": "body", "bone": "root", "attachment": "body", "blend": "normal", "color": "ff8040ff", "dark": "0000ffff" },
        { "name": "tip", "bone": "arm", "attachment": "tip", "blend": "normal" }
      ],
      "skins": [
        { "name": "default", "attachments": {
            "body": { "body": { "type": "region", "path": "body", "x": 0, "y": 0, "width": 16, "height": 16 } },
            "tip": { "tip": { "type": "region", "path": "tip", "x": 0, "y": 0, "width": 16, "height": 16 } } } },
        { "name": "alt", "attachments": {
            "body": { "body": { "type": "region", "path": "body_alt", "x": 0, "y": 0, "width": 16, "height": 16 } },
            "tip": { "tip": { "type": "region", "path": "tip", "x": 0, "y": 0, "width": 16, "height": 16 } } } }
      ],
      "events": { "OnStep": { "int": 0, "float": 0, "string": "" } },
      "animations": {
        "Idle": { "bones": { "arm": { "rotate": [ { "time": 0, "value": 0 }, { "time": 0.5, "value": 10 }, { "time": 1.0, "value": 0 } ] } } },
        "Run": { "bones": { "arm": { "rotate": [ { "time": 0, "value": 0 }, { "time": 0.4, "value": 30 }, { "time": 0.8, "value": 0 } ] } },
                 "events": [ { "time": 0.2, "name": "OnStep" } ] },
        "Attack": { "bones": { "arm": { "rotate": [ { "time": 0, "value": 60 }, { "time": 0.3, "value": 0 } ] } } }
      }
    }
    """;

    public static void Run(Action<bool, string, string> check)
    {
        ViewerStateChecks(check);
        DetailChecks(check);
        TexturePreviewChecks(check);
        SkeletalStateMachineChecks(check);
        ViewerTrimAtlasChecks(check);
        BinaryAndErrorChecks(check);
        ReadOnlyRoutingChecks(check);
        SpineImportChecks(check);
    }

    private static bool Near(double a, double b, double eps = 1e-5) => Math.Abs(a - b) <= eps;

    // ==================== P4-V01：纯状态层（加载/列表/时间轴/播放/循环/速度/事件/皮肤/步进） ====================
    private static void ViewerStateChecks(Action<bool, string, string> check)
    {
        string dir = NewTempDir("stone_p4viewer_");
        try
        {
            string skel = Path.Combine(dir, "viewer.skel");
            File.WriteAllText(skel, ViewerJson);

            SkeletonViewerLoadResult load = SkeletonViewerLoader.LoadFromFile(skel);
            bool loadOk = load.Ok && load.Data != null && load.Error == null
                && load.Data!.Bones.Count == 2 && load.Data.Slots.Count == 2 && load.Data.Skins.Count == 2
                && load.Data.AnimationList.Count == 3;
            check(loadOk, "P4V01 SkeletonViewerLoader.LoadFromFile(.skel JSON)：2 骨 / 2 槽 / 2 皮肤 / 3 动画；错误为空",
                $"ok={load.Ok} err={load.Error ?? "-"} anims={load.Data?.AnimationList.Count}");

            var s = new SkeletonViewerState(load.Data!, skel);
            bool init = s.IsReadOnly && s.CurrentAnimation == "Idle" && s.IsPlaying && s.Loop && Near(s.Time, 0d)
                && Near(s.Duration, 1.0d) && s.Animations.SequenceEqual(new[] { "Idle", "Run", "Attack" })
                && s.Skins.SequenceEqual(new[] { "default", "alt" }) && s.SkinName == "default"
                && s.GetSlots().Count == 2 && s.GetSlots()[0].AttachmentName == "body" && s.GetSlots()[0].ColorHex == "FF8040FF"
                && s.GetSlots()[0].DarkColorHex == "0000FFFF" && s.GetSlots()[1].AttachmentName == "tip";
            check(init, "P4V02 SkeletonViewerState 初始：只读 / 默认首个动画 Idle(1.0s) / 播放中 / 循环 / 皮肤 default / 2 插槽(附件 body,tip,颜色 FF8040FF,暗色 0000FFFF)",
                $"cur={s.CurrentAnimation} t={s.Time} dur={s.Duration} skin={s.SkinName}");

            bool sel = s.SelectAnimation("Run") && s.CurrentAnimation == "Run" && Near(s.Duration, 0.8d) && Near(s.Time, 0d)
                && s.EventMarkers.Count == 1 && s.EventMarkers[0].Name == "OnStep" && Near(s.EventMarkers[0].Time, 0.2d);
            check(sel, "P4V03 SelectAnimation(Run)：duration=.8、事件标记 OnStep@.2s（1 条）",
                $"cur={s.CurrentAnimation} dur={s.Duration} markers={s.EventMarkers.Count}");

            // 播放/暂停 + 事件日志
            s.Pause(); s.Advance(0.5);
            bool paused = !s.IsPlaying && Near(s.Time, 0d);
            s.Play(); s.Advance(0.1);
            bool t1 = Near(s.Time, 0.1d) && s.EventLog.Count == 0;
            s.Advance(0.1);
            bool t2 = Near(s.Time, 0.2d) && s.EventLog.Count == 1 && s.EventLog[0].Name == "OnStep"
                && s.EventLog[0].Animation == "Run" && Near(s.EventLog[0].Time, 0.2d);
            s.Advance(0.7); // .2 → .9 → Run(.8) 循环回到 .1
            bool looped = Near(s.Time, 0.1d);
            check(paused && t1 && t2 && looped,
                "P4V04 播放/暂停 + Advance：Pause 后不动；Play 后 .1→.2 触发 OnStep 入日志(Animation=Run)；.9 循环回到 .1 (Loop=true)",
                $"paused={paused} t1={t1} t2={t2} looped={looped} time={s.Time:F3} log={s.EventLog.Count}");

            // Seek 姿态断言（Run 0→.4 线性 0°→30°：.25s → 18.75°）
            s.Seek(0.25);
            double armDeg = s.Skeleton.FindBone("arm")!.Rotation * 180d / Math.PI;
            bool seek = Near(s.Time, 0.25d) && Near(armDeg, 18.75d, 0.01d) && s.EventLog.Count == 0;
            s.Seek(0.75);
            double armDeg2 = s.Skeleton.FindBone("arm")!.Rotation * 180d / Math.PI; // .4→.8: 30°→0°，.75 → 3.75°
            bool seek2 = Near(s.Time, 0.75d) && Near(armDeg2, 3.75d, 0.01d);
            check(seek && seek2, "P4V05 时间轴 Seek：Run@.25s → arm=18.75°；@.75s → arm=3.75°（姿态重算；Seek 清空事件日志）",
                $"t={s.Time:F3} arm={armDeg:F3} arm2={armDeg2:F3}");

            // Speed：Seek(0) 后 Speed=2 → Advance(.1) → .2s（且 .2 事件触发）
            s.Seek(0d);
            s.Speed = 2f;
            s.Advance(0.1);
            bool speed = Near(s.Time, 0.2d) && Math.Abs(s.AnimationState.GetCurrent(0)!.TimeScale - 2f) < 1e-6f
                && s.EventLog.Any(e => e.Name == "OnStep");
            s.Speed = 1f;
            check(speed, "P4V06 Speed=2：Advance(.1s) → Time=.2s（entry.TimeScale=2），跨 .2 触发 OnStep 日志",
                $"time={s.Time:F3} ts={s.AnimationState.GetCurrent(0)?.TimeScale} log={s.EventLog.Count}");

            // Loop=false → once 到结尾自动停；再 Loop=true 回到循环（时间归 0）；Play 重播
            s.Loop = false;
            s.Seek(0.7);
            s.Play();
            s.Advance(0.2); // .7 → .9 → clamp .8
            bool once = !s.Loop && Near(s.Time, 0.8d) && !s.IsPlaying && s.IsAtEnd;
            s.Loop = true;
            bool loopBack = Near(s.Time, 0d);
            s.Play();
            bool replay = s.IsPlaying && !s.IsAtEnd;
            s.Pause();
            check(once && loopBack && replay, "P4V07 Loop=false（once）：.7+.2 → 停在 .8s / IsPlaying=false / IsAtEnd；切回 Loop=true 时间归 0；Play 重播",
                $"once={once} time={s.Time:F3} playing={s.IsPlaying} loopBack={loopBack} replay={replay}");

            // 换肤：alt 皮肤的 body 附件 path=body_alt；未知皮肤 false 且保持
            bool skin = s.SelectAnimation("Idle") && s.SelectSkin("alt") && s.SkinName == "alt"
                && s.Skeleton.FindSlot("body")!.CurrentAttachment?.Path == "body_alt";
            bool badSkin = !s.SelectSkin("nope") && s.SkinName == "alt";
            bool skinBack = s.SelectSkin("default") && s.Skeleton.FindSlot("body")!.CurrentAttachment?.Path == "body";
            check(skin && badSkin && skinBack, "P4V08 换肤：SelectSkin(alt) → body 附件 path=body_alt；未知皮肤 false 且保持；切回 default → path=body",
                $"skin={s.SkinName} path={s.Skeleton.FindSlot("body")?.CurrentAttachment?.Path}");

            // 帧步进（暂停 + 30fps）与包围盒
            s.SelectAnimation("Run");
            s.Seek(0.1);
            s.StepFrames(3); // +.1 → .2
            bool step = !s.IsPlaying && Near(s.Time, 0.2d);
            SkeletonViewerBounds b = s.GetBounds();
            bool bounds = double.IsFinite(b.MinX) && double.IsFinite(b.MaxY) && b.Width > 1d && b.Height > 1d
                && b.MinX <= 10d && b.MaxX >= 10d;
            check(step && bounds, "P4V09 StepFrames(3) @30fps：.1→.2 且暂停；GetBounds 有限且覆盖骨/包围盒",
                $"time={s.Time:F3} playing={s.IsPlaying} bounds=({b.MinX:F1},{b.MinY:F1})-({b.MaxX:F1},{b.MaxY:F1})");

            // 调试叠加开关默认 + 可切换（只影响绘制）
            // 2026-12-22 简洁预览：默认只显示贴图；所有线框叠加默认关、可从「叠加层」打开。
            bool flags = s.ShowTexture && !s.ShowBones && !s.ShowSlots && !s.ShowBounds && !s.ShowBoneNames && !s.ShowEventMarkers;
            s.ShowBones = true; s.ShowBounds = true; s.ShowBoneNames = true; s.ShowSlots = true; s.ShowEventMarkers = true;
            bool flags2 = s.ShowBones && s.ShowSlots && s.ShowBounds && s.ShowBoneNames && s.ShowEventMarkers;
            s.ShowBones = false; s.ShowBounds = false; s.ShowSlots = false; s.ShowEventMarkers = false; s.ShowBoneNames = false;
            check(flags && flags2, "P4V10 简洁预览默认：只显示贴图（骨骼/插槽/骨名/包围盒/事件刻度全关）；「叠加层」可逐项打开（纯显示状态）", "-");

            // P4V25：GetBounds 改为当前姿态内容（region/mesh）的实际 AABB，不再混入名义 width/height。
            s.ShowBones = true; s.ShowBounds = false;
            s.SelectAnimation("Idle"); s.Seek(0d);
            SkeletonViewerBounds cb = s.GetBounds();
            bool tight = cb.MinX >= -8.01d && cb.MaxX <= 18.01d && cb.MinY >= -8.01d && cb.MaxY <= 18.01d
                && cb.MaxX < 30d && cb.MaxY < 30d;
            check(tight, "P4V25 GetBounds = 当前姿态 region/mesh 内容 AABB（Idle@0 → -8..18）；不再把名义 width/height=32 混入（旧值 Max=32）",
                $"bounds=({cb.MinX:F1},{cb.MinY:F1})-({cb.MaxX:F1},{cb.MaxY:F1})");
        }
        catch (Exception ex) { check(false, "P4V01-10 异常", ex.GetType().Name + ": " + ex.Message); }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }

    // ==================== P4-V18：只读骨骼详情（骨骼树/局部世界变换/动画时间轴/约束） ====================
    private static void DetailChecks(Action<bool, string, string> check)
    {
        string dir = NewTempDir("stone_p4viewer_detail_");
        try
        {
            string skel = Path.Combine(dir, "viewer.skel");
            File.WriteAllText(skel, ViewerJson);
            SkeletonViewerLoadResult load = SkeletonViewerLoader.LoadFromFile(skel);
            var s = new SkeletonViewerState(load.Data!, skel);
            var bones = s.GetBones();
            bool boneOk = bones.Count == 2 && bones[0].IsRoot && bones[0].ParentIndex < 0 && bones[0].ChildCount == 1
                && bones[1].ParentName == "root" && bones[1].ParentIndex == 0 && bones[1].Depth == 1
                && Near(bones[1].Length, 20d) && Near(bones[1].X, 10d) && Near(bones[1].Y, 10d)
                && Near(bones[1].WorldX, 10d) && Near(bones[1].WorldY, 10d) && s.SelectedBoneIndex == 0;
            check(boneOk, "P4V18 骨骼详情快照：2 骨；root 根/1 子；arm 父 root、深度1、长度20、局部 x=y=10、世界 (10,10)；默认选 root",
                $"bones={bones.Count} armParent={bones[1].ParentName} armDepth={bones[1].Depth} world=({bones[1].WorldX},{bones[1].WorldY})");

            s.SelectedBoneIndex = 1;
            bool animSel = s.SelectAnimation("Run");
            s.Seek(0.25);
            SkeletonViewerBoneInfo arm = s.GetBones()[1];
            bool poseOk = animSel && Near(arm.RotationDeg, 18.75d, 0.02d) && Near(arm.WorldRotationDeg, 18.75d, 0.02d)
                && Near(arm.TipWorldX, 10d + Math.Cos(18.75d * Math.PI / 180d) * 20d, 0.05d)
                && Near(arm.TipWorldY, 10d + Math.Sin(18.75d * Math.PI / 180d) * 20d, 0.05d);
            check(poseOk, "P4V19 骨骼详情跟随当前帧：Run@.25s → arm 局部/世界旋转 18.75°；骨尖=世界位置+旋转×长度",
                $"rot={arm.RotationDeg:F2} worldRot={arm.WorldRotationDeg:F2} tip=({arm.TipWorldX:F2},{arm.TipWorldY:F2})");

            SkeletonViewerAnimationDetail? d = s.GetAnimationDetail("Run");
            bool detailOk = d != null && d.Name == "Run" && Near(d.Duration, 0.8d) && d.BoneTimelineCount == 1
                && d.EventCount == 1 && d.Timelines.Count == 1 && d.Timelines[0].Kind == "骨骼"
                && d.Timelines[0].Target == "arm · Rotate" && d.Timelines[0].KeyframeCount == 3 && d.Events.Count == 1
                && d.Events[0].Name == "OnStep" && Near(d.Events[0].Time, 0.2d);
            check(detailOk, "P4V20 动画轨道详情：Run → 时长 .8s / 1 骨骼轴(arm · Rotate, 3 keys) / 事件1(OnStep@.2s)；分类计数正确",
                d == null ? "null" : $"tl={d.Timelines.Count} bone={d.BoneTimelineCount} ev={d.EventCount} first={(d.Timelines.Count > 0 ? d.Timelines[0].Target : "-")}");

            bool noCons = s.GetConstraints().Count == 0;
            string consJson = ViewerJson.Replace("\"animations\": {", "\"constraints\": [ { \"type\": \"ik\", \"name\": \"Aim\", \"bones\": [\"arm\"], \"target\": \"root\", \"mix\": 0.75 } ],\n      \"animations\": {");
            string consSkel = Path.Combine(dir, "viewer_ik.skel");
            File.WriteAllText(consSkel, consJson);
            SkeletonViewerLoadResult consLoad = SkeletonViewerLoader.LoadFromFile(consSkel);
            var cs = consLoad.Ok ? new SkeletonViewerState(consLoad.Data!, consSkel) : null;
            var cons = cs?.GetConstraints() ?? Array.Empty<SkeletonViewerConstraintInfo>();
            bool consOk = cons.Count == 1 && cons[0].Name == "Aim" && cons[0].Type == "Ik"
                && cons[0].Summary.Contains("arm", StringComparison.Ordinal) && cons[0].Summary.Contains("root", StringComparison.Ordinal)
                && cons[0].Summary.Contains("0.75", StringComparison.Ordinal);
            check(noCons && consOk, "P4V21 约束详情：无约束→空；含 ik「Aim」(arm→root, mix .75) → 1 行，Type=Ik、摘要含骨/目标/mix",
                $"noCons={noCons} count={cons.Count} type={(cons.Count > 0 ? cons[0].Type : "-")} summary={(cons.Count > 0 ? cons[0].Summary : "-")}");
        }
        catch (Exception ex) { check(false, "P4V18-21 异常", ex.GetType().Name + ": " + ex.Message); }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }

    // ==================== P4V24：贴图预览（纯 CPU 几何 + 图集/页路径解析） ====================
    private static void TexturePreviewChecks(Action<bool, string, string> check)
    {
        string dir = NewTempDir("stone_p4viewer_tex_");
        try
        {
            string skel = Path.Combine(dir, "viewer.skel");
            File.WriteAllText(skel, ViewerJson);
            string contentDir = Path.Combine(dir, "Content");
            string charsDir = Path.Combine(contentDir, "Characters");
            Directory.CreateDirectory(charsDir);
            const string atlasText = "viewer_tex\nsize: 64,64\nformat: RGBA8888\nfilter: Linear,Linear\nrepeat: none\nbody\n  rotate: false\n  xy: 0, 0\n  size: 16, 16\n  orig: 16, 16\n  offset: 0, 0\n  index: -1\ntip\n  rotate: false\n  xy: 16, 0\n  size: 16, 16\n  orig: 16, 16\n  offset: 0, 0\n  index: -1\nbody_alt\n  rotate: false\n  xy: 32, 0\n  size: 16, 16\n  orig: 16, 16\n  offset: 0, 0\n  index: -1\n";
            string atlasPath = Path.Combine(charsDir, "viewer.skatlas");
            File.WriteAllText(atlasPath, atlasText);
            File.WriteAllText(Path.Combine(charsDir, "viewer_tex.png"), "");
            SkeletonAtlas atlas = SkeletonAtlasParser.Parse(atlasText);
            SkeletonViewerLoadResult load = SkeletonViewerLoader.LoadFromFile(skel);
            var s = new SkeletonViewerState(load.Data!, skel);
            var items = SkeletonViewerGeometry.Build(s.Skeleton, atlas);
            bool geo = items.Count == 2 && !items[0].IsMesh && items[0].PageIndex == 0
                && items[0].Vertices.Length == 4 && items[0].Uvs.Length == 4
                && Near(items[0].Uvs[0].X, 0d) && Near(items[0].Uvs[0].Y, 0d)
                && Near(items[0].Uvs[2].X, 0.25d) && Near(items[0].Uvs[2].Y, 0.25d)
                && Near(items[1].Uvs[0].X, 0.25d) && Near(items[1].Uvs[0].Y, 0d);
            bool flags = s.ShowTexture && (s.ShowTexture = false) == false && (s.ShowTexture = true);
            check(geo && flags, "P4V24 贴图预览几何：body/tip → 2 个 region 绘制项（4 顶点/4 UV/页0；body UV 0..0.25，tip u 起 .25）；ShowTexture 默认开且可切换",
                $"items={items.Count} bodyUV2=({items[0].Uvs[2].X:F2},{items[0].Uvs[2].Y:F2}) tipU0={items[1].Uvs[0].X:F2}");

            string? foundAtlas = SkeletonViewerGeometry.FindAtlasPath(Path.Combine(charsDir, "viewer.skel"), "Characters/viewer.atlas");
            string? foundTex = SkeletonViewerGeometry.FindPageTexturePath(foundAtlas, "Characters/viewer_tex");
            bool paths = foundAtlas != null && foundTex != null && File.Exists(foundAtlas) && File.Exists(foundTex)
                && string.Equals(Path.GetFileName(foundAtlas), "viewer.skatlas", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(foundTex), "viewer_tex.png", StringComparison.OrdinalIgnoreCase);
            check(paths, "P4V24b 图集/页纹理路径回退：AtlasName=Characters/viewer.atlas → Content/Characters/viewer.skatlas；页 Characters/viewer_tex → Content/Characters/viewer_tex.png",
                $"atlas={(foundAtlas == null ? "null" : Path.GetFileName(foundAtlas))} tex={(foundTex == null ? "null" : Path.GetFileName(foundTex))}");
        }
        catch (Exception ex) { check(false, "P4V24 异常", ex.GetType().Name + ": " + ex.Message); }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }
    // ==================== P4-V22：骨骼状态机脚手架/剪辑来源（复用 .asm 图编辑与通用状态机） ====================
    private static void SkeletalStateMachineChecks(Action<bool, string, string> check)
    {
        try
        {
            var layout = new StateMachineLayout();
            AnimationStateMachine m = SkeletalStateMachineScaffold.FromAnimations("sombrero_fsm", new[] { "idle", "walk", "run", "idle", "" }, layout);
            float x0 = 0f, y0 = 0f, x1 = 0f, y1 = 0f, x2 = 0f, y2 = 0f;
            bool scaffold = m.Name == "sombrero_fsm" && m.States.Count == 3 && m.DefaultState == "idle"
                && m.States[0].Name == "idle" && m.States[0].ClipName == "idle" && m.States[1].Name == "walk" && m.States[2].Name == "run"
                && m.States.All(st => st.ClipName == st.Name && st.RestartOnEnter && Math.Abs(st.Speed - 1f) < 1e-6f)
                && layout.TryGet("idle", out x0, out y0) && layout.TryGet("walk", out x1, out y1)
                && layout.TryGet("run", out x2, out y2) && (x1 > x0 || y1 > y0) && (x2 > x1 || y2 > y1);
            check(scaffold, "P4V22 骨骼状态机脚手架：按骨骼动画名去重/保序生成状态（idle/walk/run → 3 状态、ClipName=Name、默认 idle）+ 布局坐标",
                $"states={m.States.Count} default={m.DefaultState}");

            var host = new StateMachineGraphHost(() => new[] { "idle", "walk", "run" });
            var doc = new GraphDocument();
            StateMachineGraphHost.SyncFromMachine(m, layout, doc);
            var defs = host.GetNodeParamSchema(doc, doc.Nodes[0]);
            GraphParamDef? clip = defs.FirstOrDefault(p => p.Name == "clip");
            bool clipOk = clip != null && clip.Kind == GraphParamKind.Asset && clip.EnumOptions.Any(o => o.Value == "idle")
                && clip.EnumOptions.Any(o => o.Value == "walk") && clip.EnumOptions.Any(o => o.Value == "run");
            var back = new AnimationStateMachine();
            var backLayout = new StateMachineLayout();
            StateMachineGraphHost.SyncToMachine(doc, back, null, backLayout);
            bool roundtrip = back.States.Count == 3 && back.DefaultState == "idle"
                && back.States.Select(st => st.Name).SequenceEqual(new[] { "idle", "walk", "run" })
                && backLayout.TryGet("run", out float bx, out float by) && Math.Abs(bx - x2) < 0.01f && Math.Abs(by - y2) < 0.01f;
            check(clipOk && roundtrip, "P4V23 骨骼剪辑来源进现有 .asm 图：clip 下拉含 idle/walk/run；图→状态机往返保留 3 状态/默认态/布局",
                $"clipOptions={(clip?.EnumOptions.Count ?? 0)} backStates={back.States.Count}");
        }
        catch (Exception ex) { check(false, "P4V22-23 异常", ex.GetType().Name + ": " + ex.Message); }
    }
    // ==================== P4-V11：.skelb（STSK 二进制）可读 / .skelb 缺魔数明确失败 ====================
    private static void BinaryAndErrorChecks(Action<bool, string, string> check)
    {
        string dir = NewTempDir("stone_p4viewer_bin_");
        try
        {
            SkeletonData data = SkeletonJsonReader.Parse(ViewerJson, "viewer.skel", "viewer");
            byte[] bin = SkeletalBinaryCodec.Write(data);
            string skelb = Path.Combine(dir, "viewer.skelb");
            File.WriteAllBytes(skelb, bin);
            SkeletonViewerLoadResult r1 = SkeletonViewerLoader.LoadFromFile(skelb);
            bool binOk = r1.Ok && r1.Data != null && r1.Data.AnimationList.Count == 3 && r1.Data.Name == "viewer";
            string skelBinary = Path.Combine(dir, "aliased.skel"); // 同扩展名二进制（魔数自动分派）
            File.WriteAllBytes(skelBinary, bin);
            SkeletonViewerLoadResult r2 = SkeletonViewerLoader.LoadFromFile(skelBinary);
            bool aliasOk = r2.Ok && r2.Data != null && r2.Data.AnimationList.Count == 3;
            string bad = Path.Combine(dir, "bad.skelb");
            File.WriteAllText(bad, ViewerJson);
            SkeletonViewerLoadResult r3 = SkeletonViewerLoader.LoadFromFile(bad);
            bool badOk = !r3.Ok && r3.Data == null && r3.Error != null && r3.Error.Contains("BAD_MAGIC", StringComparison.Ordinal);
            string junk = Path.Combine(dir, "junk.skel");
            File.WriteAllText(junk, "{not-json");
            SkeletonViewerLoadResult r4 = SkeletonViewerLoader.LoadFromFile(junk);
            bool junkOk = !r4.Ok && r4.Error != null;
            SkeletonViewerLoadResult r5 = SkeletonViewerLoader.LoadFromFile(Path.Combine(dir, "missing.skel"));
            bool missingOk = !r5.Ok && r5.Error != null && r5.Error!.Contains("找不到", StringComparison.Ordinal);
            check(binOk && aliasOk && badOk && junkOk && missingOk,
                "P4V11 Viewer 接 SkeletonDataLoader：STSK .skelb 可读（3 动画）；.skel 里二进制按魔数可分派；.skelb 放 JSON → 明确 BAD_MAGIC 错误（不抛）；坏 JSON/缺文件 → Error 不崩",
                $"bin={binOk} alias={aliasOk} bad={badOk} junk={junkOk} missing={missingOk} err={r3.Error}");
        }
        catch (Exception ex) { check(false, "P4V11 异常", ex.GetType().Name + ": " + ex.Message); }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }

    // ==================== P4-V12：只读路由（不污染 IsEditable / 能力表） ====================
    private static void ReadOnlyRoutingChecks(Action<bool, string, string> check)
    {
        try
        {
            bool editableBefore = !AssetEditorRegistry.IsEditable(AssetCatalog.AssetKind.Skeleton)
                && !AssetEditorRegistry.ShouldShowEditButton(AssetCatalog.AssetKind.Skeleton)
                && !AssetEditorRegistry.IsEditable(AssetCatalog.AssetKind.SkeletonAtlas);
            string? opened = null;
            AssetEditorRegistry.RegisterReadOnly(AssetCatalog.AssetKind.Skeleton, uri => opened = uri);
            bool ro = AssetEditorRegistry.IsReadOnly(AssetCatalog.AssetKind.Skeleton)
                && AssetEditorRegistry.IsReadOnlyRegistered(AssetCatalog.AssetKind.Skeleton)
                && AssetEditorRegistry.ShouldShowViewButton(AssetCatalog.AssetKind.Skeleton);
            bool stillNotEditable = !AssetEditorRegistry.IsEditable(AssetCatalog.AssetKind.Skeleton)
                && !AssetEditorRegistry.ShouldShowEditButton(AssetCatalog.AssetKind.Skeleton);
            bool openView = AssetEditorRegistry.TryOpenReadOnly(AssetCatalog.AssetKind.Skeleton, "viewer.skel", out string why)
                && opened == "viewer.skel";
            bool editRejects = !AssetEditorRegistry.TryOpen(AssetCatalog.AssetKind.Skeleton, "viewer.skel", out string whyEdit)
                && whyEdit.Length > 0;
            bool viewRejectsEditable = !AssetEditorRegistry.TryOpenReadOnly(AssetCatalog.AssetKind.Animation, "x.anim", out _)
                && !AssetEditorRegistry.IsReadOnly(AssetCatalog.AssetKind.Animation);
            string tip = AssetEditorRegistry.ViewButtonTooltip(AssetCatalog.AssetKind.Skeleton, "viewer.skel");
            bool kindMap = AssetEditorRegistry.ToAssetKind(StoneEngine.Core.ScenePropertyAssetType.Skeleton) == AssetCatalog.AssetKind.Skeleton
                && AssetKindRegistry.Classify(".skelb") == AssetCatalog.AssetKind.Skeleton
                && AssetKindRegistry.Classify(".skel") == AssetCatalog.AssetKind.Skeleton
                && AssetKindRegistry.Classify(".skatlas") == AssetCatalog.AssetKind.SkeletonAtlas;
            bool editableKindsClean = !AssetEditorRegistry.EditableKinds.Contains(AssetCatalog.AssetKind.Skeleton);
            check(editableBefore && ro && stillNotEditable && openView && editRejects && viewRejectsEditable && tip.Contains("只读") && kindMap && editableKindsClean,
                "P4V12 只读路由：Skeleton 有只读能力+路由（ShouldShowViewButton）但 IsEditable/ShouldShowEditButton 仍 false、TryOpen 仍拒；TryOpenReadOnly 调起查看器；ToAssetKind(Skeleton)/.skelb→Skeleton 分类正确",
                $"ro={ro} stillNotEditable={stillNotEditable} openView={openView} editRejects={editRejects} tip={tip}");
        }
        catch (Exception ex) { check(false, "P4V12 异常", ex.GetType().Name + ": " + ex.Message); }
    }

    // ==================== P4-V13：SpineImportLauncher（参数/输出/缺工具/真实 E2E） ====================
    // ==================== P4V17x：预览 Skeleton 必须带 atlas（trim 区域几何不再放大）====================
    private static void ViewerTrimAtlasChecks(Action<bool, string, string> check)
    {
        try
        {
            string json = "{\"format\":\"stone-skeleton\",\"version\":1,\"skeleton\":{\"atlas\":\"Characters/trim.atlas\",\"width\":32,\"height\":16},\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"body\",\"bone\":\"root\",\"attachment\":\"body\"}],\"skins\":[{\"name\":\"default\",\"attachments\":{\"body\":{\"body\":{\"type\":\"region\",\"path\":\"body\",\"width\":32,\"height\":16}}}}],\"animations\":{}}";
            string atlasText = "trim_tex\nsize: 32, 32\nfilter: Linear,Linear\nrepeat: none\npma: false\nformat: RGBA8888\nbody\n  rotate: false\n  xy: 0, 0\n  size: 20, 10\n  orig: 32, 16\n  offset: 2, 3\n  index: -1\n";
            SkeletonData data = SkeletonJsonReader.Parse(System.Text.Encoding.UTF8.GetBytes(json), "trim.skel", "trim");
            SkeletonAtlas atlas = SkeletonAtlasParser.Parse(atlasText, "trim.skatlas");
            var gv = new SkeletonViewerState(data, "", null, atlas);
            var items = SkeletonViewerGeometry.Build(gv.Skeleton, atlas);
            var it = items.FirstOrDefault(x => !x.IsMesh);
            float minX = 1e9f, maxX = -1e9f, minY = 1e9f, maxY = -1e9f;
            if (it != null) foreach (var v in it.Vertices) { minX = MathF.Min(minX, v.X); maxX = MathF.Max(maxX, v.X); minY = MathF.Min(minY, v.Y); maxY = MathF.Max(maxY, v.Y); }
            bool ok = it != null && Near(maxX - minX, 20) && Near(maxY - minY, 10)
                && Near(minX, -14) && Near(maxX, 6) && Near(minY, -5) && Near(maxY, 5);
            check(ok, "P4V17x 骨骼预览 trim 区域几何（2026-12-22）：SkeletonViewerState 必须用带 atlas 的 Skeleton 构造；region(32×16 orig, 20×10 内容, offset 2,3) 预览四边形为 x[-14,6] y[-5,5]（不是未裁剪 32×16 → 手臂被拉大）",
                $"item={(it != null)} bbox=[{minX:F2},{maxX:F2}]×[{minY:F2},{maxY:F2}]");
        }
        catch (Exception ex) { check(false, "P4V17x 异常", ex.GetType().Name + ": " + ex.Message); }
    }

    private static void SpineImportChecks(Action<bool, string, string> check)
    {
        string dir = NewTempDir("stone_p4spine_");
        try
        {
            string json = Path.Combine(dir, "hero.json");
            string outSkel = Path.Combine(dir, "hero.skel");
            string atlas = Path.Combine(dir, "hero.atlas");
            string outAtlas = Path.Combine(dir, "hero.skatlas");
            var a1 = SpineImportLauncher.BuildArguments(json, outSkel);
            bool args1 = a1.SequenceEqual(new[] { "--spine", json, "--out", outSkel });
            var a2 = SpineImportLauncher.BuildArguments(json, outSkel, atlas, outAtlas, "rep.txt", true);
            bool args2 = a2.SequenceEqual(new[] { "--spine", json, "--out", outSkel, "--atlas", atlas, "--out-atlas", outAtlas, "--report", "rep.txt", "--best-effort" });
            bool argsThrow = false;
            try { SpineImportLauncher.BuildArguments(json, outSkel, null, outAtlas); } catch (ArgumentException) { argsThrow = true; }
            check(args1 && args2 && argsThrow,
                "P4V13 SpineImportLauncher.BuildArguments：严格默认 [--spine,--out]；含 atlas/out-atlas/report/best-effort 顺序稳定；out-atlas 无 atlas → ArgumentException",
                $"a1=[{string.Join(",", a1)}] a2=[{string.Join(",", a2)}] throw={argsThrow}");
            var a3 = SpineImportLauncher.BuildArguments(json, outSkel, atlas, outAtlas, "rep.txt", true, "4.1");
            bool args3 = a3.SequenceEqual(new[] { "--spine", json, "--out", outSkel, "--atlas", atlas, "--out-atlas", outAtlas, "--report", "rep.txt", "--best-effort", "--spine-version", "4.1" });
            check(args3, "P4V13b BuildArguments 追加 --spine-version 4.1（顺序稳定；旧调用不带版本时参数不变）", $"a3=[{string.Join(",", a3)}]");
            bool pickerOk = SpineVersionPicker.Versions.SequenceEqual(new[] { "4.0", "4.1", "4.2", "4.3" }) && SpineVersionPicker.Labels.Length == 4
                && SpineVersionPicker.Labels[3].Contains("4.3", StringComparison.Ordinal) && SpineVersionPicker.Labels[3].Contains("二进制", StringComparison.Ordinal) && SpineVersionPicker.Labels[2] == "4.2";
            check(pickerOk, "P4V13c 版本选择清单：4.0/4.1/4.2/4.3 四项；4.3 标注「JSON / 二进制基础子集」、4.2 为默认标签", string.Join(" | ", SpineVersionPicker.Labels));

            // ResolveOutputs：Content 内同目录；Content 外→Content/Skeletal；重名 _2 不覆盖
            string content = Path.Combine(dir, "Content");
            string innerDir = Path.Combine(content, "chars");
            Directory.CreateDirectory(innerDir);
            string innerJson = Path.Combine(innerDir, "hero.json");
            File.WriteAllText(innerJson, "{}");
            var o1 = SpineImportLauncher.ResolveOutputs(innerJson, null, content);
            bool o1ok = o1.SkeletonPath == Path.Combine(innerDir, "hero.skel") && o1.AtlasPath == null;
            var o2 = SpineImportLauncher.ResolveOutputs(innerJson, atlas, content);
            bool o2ok = o2.SkeletonPath == Path.Combine(innerDir, "hero.skel") && o2.AtlasPath == Path.Combine(innerDir, "hero_atlas.skatlas");
            File.WriteAllText(o2.SkeletonPath, "x");
            var o3 = SpineImportLauncher.ResolveOutputs(innerJson, atlas, content);
            bool o3ok = o3.SkeletonPath == Path.Combine(innerDir, "hero_2.skel") && o3.AtlasPath == Path.Combine(innerDir, "hero_2_atlas.skatlas");
            string outside = Path.Combine(dir, "outside.json");
            var o4 = SpineImportLauncher.ResolveOutputs(outside, null, content);
            bool o4ok = o4.SkeletonPath == Path.Combine(content, "Skeletal", "outside.skel");
            check(o1ok && o2ok && o3ok && o4ok,
                "P4V14 ResolveOutputs：Content 内→同目录 hero.skel/hero_atlas.skatlas（避免与骨骼同名）；已存在→hero_2.skel/hero_2_atlas.skatlas（不覆盖）；Content 外→Content/Skeletal/outside.skel",
                $"o1={o1.SkeletonPath} o3={o3.SkeletonPath} o4={o4.SkeletonPath}");

            // Spine 二进制 .skel：无论源文件在 Content 内外，转换产物始终写 Content/Skeletal（不覆盖源文件/不与源混放）
            string binOut = Path.Combine(dir, "binsrc", "spine_bin.skel");
            Directory.CreateDirectory(Path.GetDirectoryName(binOut)!);
            File.WriteAllText(binOut, "bin");
            var b1 = SpineImportLauncher.ResolveOutputs(binOut, atlas, content);
            var b2 = SpineImportLauncher.ResolveOutputs(Path.Combine(innerDir, "spine_in.skel"), atlas, content);
            bool binOk = SpineImportLauncher.IsBinarySkeletonInput(binOut) && !SpineImportLauncher.IsBinarySkeletonInput(innerJson)
                && b1.SkeletonPath == Path.Combine(content, "Skeletal", "spine_bin.skel") && b1.AtlasPath == Path.Combine(content, "Skeletal", "spine_bin_atlas.skatlas")
                && b2.SkeletonPath == Path.Combine(content, "Skeletal", "spine_in.skel") && b2.AtlasPath == Path.Combine(content, "Skeletal", "spine_in_atlas.skatlas");
            check(binOk, "P4V14b ResolveOutputs：Spine 二进制 .skel 输入（Content 外/内）→ 一律输出 Content/Skeletal/<stem>.skel + <stem>_atlas.skatlas；IsBinarySkeletonInput 区分 .skel/.json",
                $"b1={b1.SkeletonPath} b2={b2.SkeletonPath}");

            // P4V14c/d：atlas 自动匹配（同目录同名优先；唯一候选自动用；0 个跳过；多个才询问）
            string adA = Path.Combine(dir, "atlas_a"); Directory.CreateDirectory(adA);
            File.WriteAllText(Path.Combine(adA, "solo.atlas"), "x");
            var ac1 = SpineImportLauncher.FindAtlasCandidates(Path.Combine(adA, "other.json"));
            string adB = Path.Combine(dir, "atlas_b"); Directory.CreateDirectory(adB);
            File.WriteAllText(Path.Combine(adB, "hero.atlas"), "x"); File.WriteAllText(Path.Combine(adB, "hero2.atlas"), "x");
            var ac2 = SpineImportLauncher.FindAtlasCandidates(Path.Combine(adB, "hero.json"));
            string adC = Path.Combine(dir, "atlas_c"); Directory.CreateDirectory(adC);
            File.WriteAllText(Path.Combine(adC, "a.atlas"), "x"); File.WriteAllText(Path.Combine(adC, "b.atlas"), "x");
            var ac3 = SpineImportLauncher.FindAtlasCandidates(Path.Combine(adC, "other.json"));
            string adD = Path.Combine(dir, "atlas_d"); Directory.CreateDirectory(adD);
            var ac4 = SpineImportLauncher.FindAtlasCandidates(Path.Combine(adD, "nothing.json"));
            bool autoAtlasOk = ac1.Count == 1 && ac1[0] == Path.Combine(adA, "solo.atlas")
                && ac2.Count == 2 && ac2[0] == Path.Combine(adB, "hero.atlas")
                && ac3.Count == 2 && ac4.Count == 0;
            check(autoAtlasOk, "P4V14c atlas 自动匹配：同目录唯一候选→自动；同名优先排第一；0 候选→空（跳过对话框）；多个无同名→按文件名排序由 UI 询问",
                $"a1={ac1.Count} a2={ac2.Count} a3={ac3.Count} a4={ac4.Count}");

            // 缺失工具：显式不存在路径 → ToolMissing，不抛（输入先备好，确保走工具查找分支）
            File.WriteAllText(json, "{}");
            File.WriteAllText(atlas, "x");
            string missingTool = Path.Combine(dir, "no-such-StoneEngine.SpineImport.exe");
            SpineImportOutcome miss = SpineImportLauncher.Run(json, outSkel, explicitToolPath: missingTool, timeoutMs: 5000);
            bool missingOk = !miss.Success && miss.ToolMissing && miss.Message.Contains("未找到", StringComparison.Ordinal)
                && miss.Message.Contains("StoneEngine.SpineImport", StringComparison.Ordinal) && !File.Exists(outSkel);
            bool noThrow = SpineImportLauncher.FindToolExecutable(missingTool) == null;
            check(missingOk && noThrow, "P4V15 SpineImportLauncher 缺工具：Run(explicit 不存在路径) → Success=false/ToolMissing=true，Message 含构建提示，不抛、不产出文件",
                $"missingOk={missingOk} msg={miss.Message}");

            string line = SpineImportLauncher.FirstMeaningfulLine("noise\nERROR at x\nmore", "out");
            bool lineOk = line.Contains("ERROR", StringComparison.Ordinal);
            check(lineOk, "P4V16 FirstMeaningfulLine：优先取含 ERROR 的诊断行", line);

            // 真实 E2E：调用已构建的 StoneEngine.SpineImport（spin fixture → .skel/.skatlas → 读回校验）
            string? tool = SpineImportLauncher.FindToolExecutable();
            if (tool == null)
            {
                check(true, "P4V17 SpineImport E2E 跳过：工具未构建（缺失处理已在 P4V15 验证）", "-");
            }
            else
            {
                string root = FindRepoRoot();
                // hero_spine4.2.json 需要 spark 区域（atlas 夹具只有 body/tip/icon）→ 用与 hero_spine4.atlas 兼容的 hero_mix_spine4.3.json
                string fxJson = Path.Combine(root, "tools", "StoneEngine.SpineImport", "Fixtures", "hero_mix_spine4.3.json");
                string fxAtlas = Path.Combine(root, "tools", "StoneEngine.SpineImport", "Fixtures", "atlas", "hero_spine4.atlas");
                string outDir = Path.Combine(dir, "e2e");
                string eSkel = Path.Combine(outDir, "hero.skel");
                string eAtlas = Path.Combine(outDir, "hero.skatlas");
                SpineImportOutcome e2e = SpineImportLauncher.Run(fxJson, eSkel, fxAtlas, eAtlas);
                bool files = e2e.Success && e2e.ExitCode == 0 && File.Exists(eSkel) && File.Exists(eAtlas);
                bool parsed = false; bool hasAtlasRef = false;
                if (files)
                {
                    try
                    {
                        SkeletonData d = SkeletonJsonReader.Parse(File.ReadAllBytes(eSkel), eSkel, "hero");
                        parsed = d.AnimationList.Count > 0 && d.Bones.Count > 0;
                        hasAtlasRef = !string.IsNullOrEmpty(d.AtlasName) && File.ReadAllText(eAtlas).Length > 0;
                    }
                    catch { parsed = false; }
                }
                check(files && parsed && hasAtlasRef,
                    "P4V17 SpineImport 真实 E2E（进程）：hero_mix_spine4.3.json + hero_spine4.atlas → .skel/.skatlas；退出码 0；输出可被 SkeletonJsonReader 读回；atlas 非空",
                    $"tool={tool} files={files} exit={e2e.ExitCode} parsed={parsed} atlasRef={hasAtlasRef} msg={e2e.Message} err={Trunc(e2e.StdErr, 180)}");
            }

            if (tool != null)
            {
                // P4V17b：Spine 4.2 二进制 .skel 真实样本 → 自动识别/转换 → Stone 读回校验。
                string root2 = FindRepoRoot();
                string binDir = Path.Combine(root2, "tools", "StoneEngine.SpineImport", "Fixtures", "Binary");
                string binSkel = Path.Combine(binDir, "spineboy-ess.skel");
                string binAtlas = Path.Combine(binDir, "spineboy.atlas");
                if (!File.Exists(binSkel) || !File.Exists(binAtlas)) { check(false, "P4V17b 二进制夹具缺失", binDir); }
                else
                {
                    string bOut = Path.Combine(dir, "e2e_bin", "spineboy_ess.skel");
                    string bAtlas = Path.Combine(dir, "e2e_bin", "spineboy_ess.skatlas");
                    SpineImportOutcome b2e = SpineImportLauncher.Run(binSkel, bOut, binAtlas, bAtlas, bestEffort: true, timeoutMs: 120000, spineVersion: "4.2");
                    bool bfiles = b2e.Success && b2e.ExitCode == 0 && File.Exists(bOut) && File.Exists(bAtlas);
                    bool bparsed = false; string bdetail = "";
                    if (bfiles)
                    {
                        try
                        {
                            SkeletonData bd = SkeletonJsonReader.Parse(File.ReadAllBytes(bOut), bOut, "spineboy_ess");
                            bparsed = bd.Bones.Count == 18 && bd.Slots.Count == 20 && bd.AnimationList.Count == 8 && bd.Events.Count == 1
                                && bd.AnimationList.Any(a => a.Name == "idle" && a.Duration > 1.5d);
                            bdetail = $"bones={bd.Bones.Count} slots={bd.Slots.Count} anims={bd.AnimationList.Count} events={bd.Events.Count}";
                        }
                        catch (Exception ex) { bdetail = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(bfiles && bparsed,
                        "P4V17b Spine 4.2 binary .skel E2E（spineboy-ess，18 骨/20 槽/8 动画/1 事件）：--spine-version 4.2 校验 → 转换 → Stone 读回；exit 0（best-effort；atlas rotate 跳过为既有）",
                        $"files={bfiles} exit={b2e.ExitCode} {bdetail} msg={b2e.Message} err={Trunc(b2e.StdErr, 240)}");
                }

                // P4V17c：更完整的 spineboy-pro（约束/mesh/deform/clipping）；best-effort 下应成功。
                string proSkel = Path.Combine(binDir, "spineboy-pro.skel");
                if (!File.Exists(proSkel)) { check(false, "P4V17c 二进制夹具缺失", proSkel); }
                else
                {
                    string pOut = Path.Combine(dir, "e2e_bin", "spineboy_pro.skel");
                    string pAtlas = Path.Combine(dir, "e2e_bin", "spineboy_pro.skatlas");
                    SpineImportOutcome p2e = SpineImportLauncher.Run(proSkel, pOut, binAtlas, pAtlas, bestEffort: true, timeoutMs: 120000);
                    bool pfiles = p2e.Success && p2e.ExitCode == 0 && File.Exists(pOut) && File.Exists(pAtlas);
                    bool pparsed = false; string pdetail = "";
                    if (pfiles)
                    {
                        try
                        {
                            SkeletonData pd = SkeletonJsonReader.Parse(File.ReadAllBytes(pOut), pOut, "spineboy_pro");
                            pparsed = pd.Bones.Count == 67 && pd.Slots.Count == 52 && pd.AnimationList.Count == 11 && pd.Constraints.Count == 15;
                            pdetail = $"bones={pd.Bones.Count} slots={pd.Slots.Count} anims={pd.AnimationList.Count} constraints={pd.Constraints.Count}";
                        }
                        catch (Exception ex) { pdetail = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(pfiles && pparsed,
                        "P4V17c Spine 4.2 binary .skel E2E（spineboy-pro，67 骨/52 槽/11 动画/15 约束）：约束+mesh+非加权 deform 转换；clipping/加权 deform/atlas rotate 按 best-effort 跳过",
                        $"files={pfiles} exit={p2e.ExitCode} {pdetail} msg={p2e.Message} err={Trunc(p2e.StdErr, 240)}");
                }

                // P4V17d/e：Spine 4.0 / 4.1 二进制（真实导出版本）
                foreach (string ver in new[] { "4.0", "4.1" })
                {
                    string vs = Path.Combine(binDir, "spineboy-ess-" + ver + ".skel");
                    string va = Path.Combine(binDir, "spineboy-" + ver + ".atlas");
                    if (!File.Exists(vs) || !File.Exists(va)) { check(false, "P4V17d/e " + ver + " 夹具缺失", binDir); continue; }
                    string vo = Path.Combine(dir, "e2e_bin_" + ver.Replace(".", "_"), "spineboy_ess.skel");
                    string vat = Path.Combine(dir, "e2e_bin_" + ver.Replace(".", "_"), "spineboy_ess.skatlas");
                    SpineImportOutcome v2e = SpineImportLauncher.Run(vs, vo, va, vat, bestEffort: true, timeoutMs: 120000, spineVersion: ver);
                    bool vfiles = v2e.Success && v2e.ExitCode == 0 && File.Exists(vo) && File.Exists(vat);
                    bool vparsed = false; string vdetail = "";
                    if (vfiles)
                    {
                        try
                        {
                            SkeletonData vd = SkeletonJsonReader.Parse(File.ReadAllBytes(vo), vo, "spineboy_ess");
                            vparsed = vd.Bones.Count == 18 && vd.Slots.Count == 20 && vd.AnimationList.Count == 8 && vd.Events.Count == 1;
                            vdetail = $"bones={vd.Bones.Count} slots={vd.Slots.Count} anims={vd.AnimationList.Count}";
                        }
                        catch (Exception ex) { vdetail = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(vfiles && vparsed,
                        "P4V17" + (ver == "4.0" ? "d" : "e") + " Spine " + ver + " binary .skel E2E（spineboy-ess，18 骨/20 槽/8 动画）：版本头校验 → 版本分支解析 → Stone 读回",
                        $"files={vfiles} exit={v2e.ExitCode} {vdetail} msg={v2e.Message} err={Trunc(v2e.StdErr, 240)}");
                }

                // P4V17f：版本选择与文件头不一致 → 明确失败且不产出
                {
                    string misOut = Path.Combine(dir, "e2e_mismatch", "x.skel");
                    SpineImportOutcome mis = SpineImportLauncher.Run(Path.Combine(binDir, "spineboy-ess-4.1.skel"), misOut, null, null, bestEffort: true, timeoutMs: 120000, spineVersion: "4.0");
                    bool misOk = !mis.Success && !File.Exists(misOut) && (mis.Message.Contains("SPINE_VERSION_MISMATCH", StringComparison.Ordinal) || mis.StdErr.Contains("SPINE_VERSION_MISMATCH", StringComparison.Ordinal));
                    check(misOk, "P4V17f 版本选择校验：4.1 文件选 4.0 → SPINE_VERSION_MISMATCH，exit≠0，不写输出", $"success={mis.Success} exists={File.Exists(misOut)} msg={Trunc(mis.Message, 230)}");
                }

                // P4V17g：4.3 二进制基础子集（spineboy-ess-4.3 + atlas）→ PASS；读回 18 骨/20 槽/8 动画/1 事件
                {
                    string g43 = Path.Combine(dir, "e2e_43", "x.skel");
                    string g43a = Path.Combine(dir, "e2e_43", "x.skatlas");
                    SpineImportOutcome o43 = SpineImportLauncher.Run(Path.Combine(binDir, "spineboy-ess-4.3.skel"), g43, Path.Combine(binDir, "spineboy-4.3.atlas"), g43a, bestEffort: true, timeoutMs: 120000, spineVersion: "4.3");
                    bool ok43 = o43.Success && File.Exists(g43) && File.Exists(g43a);
                    string d43 = "";
                    if (ok43)
                    {
                        try
                        {
                            SkeletonData ld43 = SkeletonJsonReader.Parse(File.ReadAllBytes(g43), g43, "spineboy_ess_43");
                            ok43 = ld43.Bones.Count == 18 && ld43.Slots.Count == 20 && ld43.AnimationList.Count == 8 && ld43.Events.Count == 1;
                            d43 = $"bones={ld43.Bones.Count} slots={ld43.Slots.Count} anims={ld43.AnimationList.Count} events={ld43.Events.Count}";
                        }
                        catch (Exception ex) { ok43 = false; d43 = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(ok43, "P4V17g Spine 4.3 二进制基础子集（无约束 spineboy-ess-4.3 + atlas）：PASS，读回 18 骨/20 槽/8 动画/1 事件", $"success={o43.Success} {d43} msg={Trunc(o43.Message, 230)}");
                }

                // P4V17i：自编最小 4.3 二进制 IK 约束（无 atlas）：统一 constraints → ik[] → Stone IK 约束；stretch 求解生效。
                {
                    string i43 = Path.Combine(dir, "e2e_43_ik", "ik.skel");
                    SpineImportOutcome oi = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_ik.skel"), i43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okI = oi.Success && File.Exists(i43); string dI = "";
                    if (okI)
                    {
                        try
                        {
                            SkeletonData di = SkeletonJsonReader.Parse(File.ReadAllBytes(i43), i43, "ik43");
                            okI = di.Bones.Count == 3 && di.Constraints.Count == 1 && di.Constraints[0] is IkConstraintData iki && iki.Name == "ik1" && iki.Stretch && Near(iki.Mix, 1f) && iki.BendPositive;
                            if (okI)
                            {
                                var ski = new Skeleton(di); ski.UpdateWorldTransform();
                                Bone armI = ski.FindBone("arm")!;
                                okI &= Near(armI.ScaleX, 1.25f, 2e-3f);
                                dI = $"armX={armI.ScaleX:F3}";
                            }
                        }
                        catch (Exception ex) { okI = false; dI = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okI, "P4V17i 4.3 二进制统一 IK 约束（自编最小样本，无 atlas）：constraints[0] type=0 → Stone ik1（stretch/mix=1；bendPositive 不再取反、与 Spine 同符号）；arm.ScaleX=1.25（target 50 > len 40）", $"success={oi.Success} {dI} msg={Trunc(oi.Message, 220)}");
                }

                // P4V17j：自编最小 4.3 二进制 Path 约束 + path 附件 + position 时间轴（无 atlas）。
                {
                    string p43 = Path.Combine(dir, "e2e_43_path", "p.skel");
                    SpineImportOutcome op = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_path.skel"), p43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okP = op.Success && File.Exists(p43); string dP = "";
                    if (okP)
                    {
                        try
                        {
                            SkeletonData dp = SkeletonJsonReader.Parse(File.ReadAllBytes(p43), p43, "path43");
                            okP = dp.Constraints.Count == 1 && dp.Constraints[0] is PathConstraintData pcd && pcd.Name == "path1" && pcd.PositionMode == PathPositionMode.Percent && Near(pcd.Position, 0.25f) && Near(pcd.RotateMix, 1f) && Near(pcd.TranslateMix, 1f);
                            if (okP && dp.Animations.TryGetValue("go", out AnimationData? ag) && ag != null)
                            {
                                okP &= ag.ConstraintTimelineCount == 1 && ag.Timelines.OfType<ConstraintPropertyTimeline>().Any(t => t.ConstraintName == "path1" && t.Channel == ConstraintPropertyChannel.Position);
                                var skp = new Skeleton(dp); var stp = new SkeletalAnimationState(dp); stp.SetAnimation("go", false); stp.Seek(0.5); stp.Apply(skp);
                                var pci = (PathConstraintInstance)skp.Constraints[0];
                                okP &= Near(pci.EffectivePosition, 0.375f, 2e-4f);
                                dP = $"pos={pci.EffectivePosition:F3}";
                            }
                            else okP = false;
                        }
                        catch (Exception ex) { okP = false; dP = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okP, "P4V17j 4.3 二进制 Path 统一约束（自编样本，无 atlas）：path1 percent/pos=.25/mix=1；path 附件+position 时间轴读回，t=.5 → EffectivePosition=.375", $"success={op.Success} {dP} msg={Trunc(op.Message, 200)}");
                }

                // P4V17k：默认命名冲突避让：骨骼 spineboy / 图集 spineboy_atlas / 页 spineboy_tex；页 PNG 自动拷贝。
                {
                    string srcDir = Path.Combine(dir, "pages_src"); Directory.CreateDirectory(srcDir);
                    string srcAtlas = Path.Combine(srcDir, "page.atlas");
                    File.Copy(Path.Combine(binDir, "spineboy-4.3.atlas"), srcAtlas, overwrite: true);
                    string pngSrc = Path.Combine(FindRepoRoot(), "tools", "StoneEngine.ConsoleVerify", "TestAssets", "Skeletal", "hero_tex.png");
                    File.Copy(pngSrc, Path.Combine(srcDir, "spineboy.png"), overwrite: true);
                    string outDir = Path.Combine(dir, "pages_out"); string kOutSkel = Path.Combine(outDir, "spineboy.skel"); string kOutAtlas = Path.Combine(outDir, "spineboy_atlas.skatlas");
                    SpineImportOutcome oc = SpineImportLauncher.Run(Path.Combine(binDir, "spineboy-ess-4.3.skel"), kOutSkel, srcAtlas, kOutAtlas, bestEffort: true, timeoutMs: 120000, spineVersion: "4.3");
                    string dstPng = Path.Combine(outDir, "spineboy_tex.png");
                    bool copied = oc.Success && File.Exists(kOutAtlas) && File.Exists(dstPng) && new FileInfo(dstPng).Length == new FileInfo(pngSrc).Length;
                    bool counted = oc.StdOut.Contains("pageTexturesCopied=1", StringComparison.Ordinal);
                    bool namesOk = false;
                    if (copied) { try { SkeletonData kd = SkeletonJsonReader.Parse(File.ReadAllBytes(kOutSkel), kOutSkel, "spineboy"); string first = File.ReadAllLines(kOutAtlas).FirstOrDefault() ?? ""; namesOk = kd.AtlasName == "spineboy_atlas" && first == "spineboy_tex"; } catch { } }
                    check(copied && counted && namesOk, "P4V17k 命名冲突避让 + 页 PNG 自动拷贝：spineboy.skel / spineboy_atlas.skatlas / page=spineboy_tex → spineboy_tex.png；skeleton.atlas=spineboy_atlas；pageTexturesCopied=1", $"success={oc.Success} copied={copied} counted={counted} names={namesOk} msg={Trunc(oc.Message, 180)}");
                }

                // P4V17l：4.3 IK scaleYMode=volume + IK 时间轴 softness/bend/compress/stretch 属性通道。
                {
                    string k43 = Path.Combine(dir, "e2e_43_iktl", "ik.skel");
                    SpineImportOutcome okTl = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_ik_timeline.skel"), k43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool passTl = okTl.Success; string dtl = "";
                    if (passTl)
                    {
                        try
                        {
                            SkeletonData dl = SkeletonJsonReader.Parse(File.ReadAllBytes(k43), k43, "ik43tl");
                            passTl &= dl.Constraints.Count == 1 && dl.Constraints[0] is IkConstraintData ikd && ikd.ScaleYMode == IkScaleYMode.Volume && ikd.Stretch;
                            if (passTl && dl.Animations.TryGetValue("go", out AnimationData? agtl) && agtl != null)
                            {
                                passTl &= agtl.ConstraintTimelineCount == 5 && agtl.Timelines.OfType<ConstraintMixTimeline>().Any()
                                    && agtl.Timelines.OfType<ConstraintPropertyTimeline>().Any(t => t.ConstraintName == "ik1" && t.Channel == ConstraintPropertyChannel.Softness)
                                    && agtl.Timelines.OfType<ConstraintPropertyTimeline>().Any(t => t.ConstraintName == "ik1" && t.Channel == ConstraintPropertyChannel.BendPositive)
                                    && agtl.Timelines.OfType<ConstraintPropertyTimeline>().Any(t => t.ConstraintName == "ik1" && t.Channel == ConstraintPropertyChannel.Compress)
                                    && agtl.Timelines.OfType<ConstraintPropertyTimeline>().Any(t => t.ConstraintName == "ik1" && t.Channel == ConstraintPropertyChannel.Stretch);
                                var sk0 = new Skeleton(dl); var st0 = new SkeletalAnimationState(dl); sk0.UpdateWorldTransform();
                                bool baseVol = Near(sk0.FindBone("arm")!.ScaleX, 1.25f, 2e-4f) && Near(sk0.FindBone("arm")!.ScaleY, 0.8f, 2e-4f);
                                st0.SetAnimation("go", false); st0.Seek(0); st0.Apply(sk0); sk0.UpdateWorldTransform();
                                var ci0 = (IkConstraintInstance)sk0.Constraints[0];
                                bool tl0 = ci0.EffectiveScaleYMode == IkScaleYMode.Volume && Near(ci0.EffectiveSoftness, 2f) && !ci0.EffectiveBendPositive && ci0.EffectiveCompress && ci0.EffectiveStretch;
                                var sk1 = new Skeleton(dl); var st1 = new SkeletalAnimationState(dl); st1.SetAnimation("go", false); st1.Seek(1); st1.Apply(sk1); sk1.UpdateWorldTransform();
                                var ci1 = (IkConstraintInstance)sk1.Constraints[0];
                                bool tl1 = Near(ci1.EffectiveSoftness, 4f) && ci1.EffectiveBendPositive && !ci1.EffectiveCompress && ci1.EffectiveStretch;
                                passTl &= baseVol && tl0 && tl1;
                                dtl = $"baseVol={baseVol} t0=({ci0.EffectiveSoftness},{ci0.EffectiveBendPositive},{ci0.EffectiveCompress},{ci0.EffectiveStretch}) t1=({ci1.EffectiveSoftness},{ci1.EffectiveBendPositive},{ci1.EffectiveCompress},{ci1.EffectiveStretch}) sx={sk0.FindBone("arm")!.ScaleX:F3} sy={sk0.FindBone("arm")!.ScaleY:F3}";
                            }
                            else passTl = false;
                        }
                        catch (Exception ex) { passTl = false; dtl = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(passTl, "P4V17l 4.3 IK scaleYMode=volume + 时间轴属性（自编样本）：arm ScaleX=1.25/ScaleY=.8；t=0 soft2/bend+不变(false)/compress/stretch；t=1 soft4/bend 翻转/compress 关闭/stretch 保留", $"success={okTl.Success} {dtl} msg={Trunc(okTl.Message, 180)}");
                }

                // P4V17m：4.3 统一 Physics 约束（自编最小样本）：映射旧 physics[] → Stone PhysicsConstraintData。
                {
                    string p43 = Path.Combine(dir, "e2e_43_phys", "ph.skel");
                    SpineImportOutcome oph = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_physics.skel"), p43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okPh = oph.Success; string dph = "";
                    if (okPh)
                    {
                        try
                        {
                            SkeletonData dp = SkeletonJsonReader.Parse(File.ReadAllBytes(p43), p43, "phys43");
                            PhysicsConstraintData? phc = dp.Constraints.Count == 1 ? dp.Constraints[0] as PhysicsConstraintData : null;
                            okPh &= phc != null && phc.BoneName == "swing" && phc.X && phc.Y && phc.Rotate && phc.ScaleX && phc.ShearX
                                && Near(phc.Strength, 80f) && Near(phc.Damping, 0.6f) && Near(phc.Inertia, 0.8f) && Near(phc.Mass, 2.5f) && Near(phc.Mix, 0.5f) && Near(phc.Limit, 1000f)
                                && Near(phc.GravityX, 9.8f) && Near(phc.WindX, 3f);
                            okPh &= oph.StdOut.Contains("skipped=0", StringComparison.Ordinal) && oph.StdOut.Contains("scaleYMode=1", StringComparison.Ordinal);
                            dph = $"type={dp.Constraints[0].Type} strength={phc!.Strength} damp={phc.Damping} inertia={phc.Inertia} mass={phc.Mass} mix={phc.Mix} limit={phc.Limit} gx={phc.GravityX} wx={phc.WindX} skip0={oph.StdOut.Contains("skipped=0")} modeWarn={oph.StdOut.Contains("scaleYMode=1")}";
                        }
                        catch (Exception ex) { okPh = false; dph = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okPh, "P4V17m 4.3 二进制 Physics 统一约束（自编样本）：bone=swing；5 通道 true；strength=80/damping=.6/inertia=.8/mass=2.5/mix=.5/limit=1000/gravity=9.8/wind=3；scaleX 符号 encoding→uniform 警告；skipped=0", $"success={oph.Success} {dph} msg={Trunc(oph.Message, 180)}");
                }

                // P4V17n：4.3 Transform 统一约束 canonical From→To（同属性 1:1）→ 旧 transform 映射。
                {
                    string t43 = Path.Combine(dir, "e2e_43_tf", "tf.skel");
                    SpineImportOutcome otf = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_transform.skel"), t43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okTf = otf.Success; string dtf = "";
                    if (okTf)
                    {
                        try
                        {
                            SkeletonData dt = SkeletonJsonReader.Parse(File.ReadAllBytes(t43), t43, "tf43");
                            TransformConstraintData? tfc = dt.Constraints.Count == 1 ? dt.Constraints[0] as TransformConstraintData : null;
                            okTf &= tfc != null && tfc.SourceBoneName == "src" && tfc.BoneNames.Count == 1 && tfc.BoneNames[0] == "tgt"
                                && Near(tfc.Rotation, -10f * MathF.PI / 180f, 3e-4f) && Near(tfc.RotateMix, 0.5f) && Near(tfc.MixX, 0.25f) && tfc.MixY == 0f && tfc.MixScaleX == 0f && tfc.MixScaleY == 0f && tfc.ShearMix == 0f
                                && !tfc.Local && !tfc.Relative;
                            var skt = new Skeleton(dt); var tg = skt.FindBone("tgt")!;
                            float ang = MathF.Atan2(tg.World.M12, tg.World.M11) * 180f / MathF.PI;
                            okTf &= Near(ang, -20f, 0.05f) && Near(tg.World.M31, 2.5f, 0.02f);
                            dtf = $"rot={ang:F2}° wx={tg.World.M31:F3} ctor=({tfc!.Rotation:F4},{tfc.RotateMix},{tfc.MixX},{tfc.MixY})";
                        }
                        catch (Exception ex) { okTf = false; dtf = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okTf, "P4V17n 4.3 Transform 统一约束 canonical 子集（自编样本）：FromRotate/FromX → ToRotate/ToX（scale=1）；rotation 偏移 10、mix .5/.25；目标世界角 -20°、世界 X=2.5", $"success={otf.Success} {dtf} msg={Trunc(otf.Message, 180)}");
                }

                // P4V17o：4.3 附件 deform 时间轴 + mesh timelineSlots 跳过（自编最小 mesh 样本）。
                {
                    string df43 = Path.Combine(dir, "e2e_43_deform", "df.skel");
                    SpineImportOutcome odf = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_deform.skel"), df43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okDf = odf.Success; string ddf = "";
                    if (okDf)
                    {
                        try
                        {
                            SkeletonData dd = SkeletonJsonReader.Parse(File.ReadAllBytes(df43), df43, "df43");
                            okDf &= dd.Animations.TryGetValue("go", out AnimationData? adf) && adf != null;
                            DeformTimeline? dtf = adf?.Timelines.OfType<DeformTimeline>().FirstOrDefault();
                            okDf &= dtf != null && dtf.DeformLength == 8 && string.Equals(dtf.AttachmentKey, "quad", StringComparison.Ordinal);
                            if (dtf != null)
                            {
                                float[] v0 = dtf.EvaluateOffsets(0);
                                float[] vh = dtf.EvaluateOffsets(0.5);
                                okDf &= MathF.Abs(v0[0] - 1.5f) < 1e-4f && MathF.Abs(v0[1] + 2f) < 1e-4f && MathF.Abs(vh[0] - 0.75f) < 1e-4f && MathF.Abs(vh[1] + 1f) < 1e-4f;
                                ddf = $"len={dtf.DeformLength} key0=({v0[0]},{v0[1]}) half=({vh[0]},{vh[1]}) attach={dtf.AttachmentKey}";
                            }
                        }
                        catch (Exception ex) { okDf = false; ddf = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okDf, "P4V17o 4.3 附件 deform 时间轴（自编 mesh 样本）：1 个 mesh deferm 时间轴（DeformLength=8）；key0=(1.5,-2)；t=.5 线性=(0.75,-1)；mesh 的 4.3 timelineSlots 计数被正确跳读", $"success={odf.Success} {ddf} msg={Trunc(odf.Message, 180)}");
                }

                // P4V17p：4.3 加权 mesh deform（2I，官方 attachments.deform 形状）→ DeformTimeline.PerInfluence。
                {
                    string wf43 = Path.Combine(dir, "e2e_43_wdeform", "wf.skel");
                    SpineImportOutcome owf = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_weighted_deform.skel"), wf43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okWf = owf.Success; string dwf = "";
                    if (okWf)
                    {
                        try
                        {
                            SkeletonData dw = SkeletonJsonReader.Parse(File.ReadAllBytes(wf43), wf43, "wf43");
                            okWf &= dw.Animations.TryGetValue("go", out AnimationData? awf) && awf != null;
                            DeformTimeline? wdf = awf?.Timelines.OfType<DeformTimeline>().FirstOrDefault();
                            okWf &= wdf != null && wdf.PerInfluence && wdf.DeformLength == 8 && wdf.AttachmentKey == "quad";
                            if (wdf != null)
                            {
                                float[] w0 = wdf.EvaluateOffsets(0); float[] wh = wdf.EvaluateOffsets(0.5);
                                okWf &= MathF.Abs(w0[0] - 1f) < 1e-4f && MathF.Abs(w0[1] + 2f) < 1e-4f && MathF.Abs(w0[2] - 3f) < 1e-4f && MathF.Abs(w0[3] + 4f) < 1e-4f && MathF.Abs(w0[4] - 5f) < 1e-4f && MathF.Abs(w0[5] + 6f) < 1e-4f && w0[6] == 0f && w0[7] == 0f;
                                okWf &= MathF.Abs(wh[0] - 0.5f) < 1e-4f && MathF.Abs(wh[1] + 1f) < 1e-4f && MathF.Abs(wh[2] - 1.5f) < 1e-4f && MathF.Abs(wh[3] + 2f) < 1e-4f && MathF.Abs(wh[4] - 2.5f) < 1e-4f && MathF.Abs(wh[5] + 3f) < 1e-4f;
                                dwf = $"PerInfluence={wdf.PerInfluence} len={wdf.DeformLength} key0=[{string.Join(",", w0)}] half=[{string.Join(",", wh)}]";
                            }
                        }
                        catch (Exception ex) { okWf = false; dwf = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okWf, "P4V17p 4.3 加权 deform 时间轴（自编 3 顶点/4 影响 mesh，2I>2V）：PerInfluence=true、DeformLength=8；offset0 6 值 [1,-2,3,-4,5,-6] 补零 → 2I；t=.5 线性 [0.5,-1,1.5,-2,2.5,-3,0,0]", $"success={owf.Success} {dwf} msg={Trunc(owf.Message, 180)}");
                }

                // P4V17q：4.3 Physics 属性时间轴（inertia/strength/damping/mass/wind/gravity + mix；reset 警告跳过）。
                {
                    string pt43 = Path.Combine(dir, "e2e_43_phystl", "pt.skel");
                    SpineImportOutcome opt = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_physics_timeline.skel"), pt43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okPt = opt.Success; string dpt = "";
                    if (okPt)
                    {
                        try
                        {
                            SkeletonData dptd = SkeletonJsonReader.Parse(File.ReadAllBytes(pt43), pt43, "phystl43");
                            okPt &= dptd.Animations.TryGetValue("go", out AnimationData? apt) && apt != null;
                            var ptls = apt?.Timelines.OfType<ConstraintPropertyTimeline>().ToList() ?? new List<ConstraintPropertyTimeline>();
                            okPt &= ptls.Count == 6 && apt!.Timelines.OfType<ConstraintMixTimeline>().Any(t => t.Channel == ConstraintMixChannel.Mix)
                                && new[] { ConstraintPropertyChannel.PhysicsInertia, ConstraintPropertyChannel.PhysicsStrength, ConstraintPropertyChannel.PhysicsDamping, ConstraintPropertyChannel.PhysicsMass, ConstraintPropertyChannel.PhysicsWind, ConstraintPropertyChannel.PhysicsGravity }.All(c => ptls.Any(t => t.Channel == c));
                            var skp2 = new Skeleton(dptd); var stp2 = new SkeletalAnimationState(dptd); stp2.SetAnimation("go", false); stp2.Seek(0.5); stp2.Apply(skp2);
                            var pci2 = (PhysicsConstraintInstance)skp2.Constraints[0];
                            okPt &= Near(pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsInertia), 0.7f) && Near(pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsStrength), 70f)
                                && Near(pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsDamping), 0.4f) && Near(pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsMass), 2.0f)
                                && Near(pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsWind), 2f) && Near(pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsGravity), 7f)
                                && Near(pci2.GetEffectiveMix(ConstraintMixChannel.Mix), 0.5f);
                            var prtls = apt?.Timelines.OfType<PhysicsResetTimeline>().ToList() ?? new List<PhysicsResetTimeline>();
                            okPt &= prtls.Count == 1 && prtls[0].Times.Length == 2 && Near(prtls[0].Times[0], 0.5f, 1e-4f) && Near(prtls[0].Times[1], 1.0f, 1e-4f) && prtls[0].ConstraintName == "ph1" && opt.StdOut.Contains("skipped=0", StringComparison.Ordinal);
                            // physics reset 跨越：步进到 .4833 得非零偏移；Update 到 .5 → Apply 触发 ResetState。
                            var skq = new Skeleton(dptd); var stq = new SkeletalAnimationState(dptd); stq.SetAnimation("go", false); stq.Apply(skq);
                            var pcq = (PhysicsConstraintInstance)skq.Constraints[0];
                            for (int qi = 0; qi < 29; qi++) { stq.Update(1f / 60f); stq.Apply(skq); skq.AdvancePhysics(1.0 / 60.0); skq.UpdateWorldTransform(); }
                            float uBefore = pcq.GetOffset(PhysicsChannel.X);
                            stq.Update(1f / 60f); stq.Apply(skq);
                            float uAfterReset = pcq.GetOffset(PhysicsChannel.X);
                            okPt &= uBefore > 1e-4f && uAfterReset == 0f;
                            dpt = $"timelines={ptls.Count} inertia={pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsInertia):F2} strength={pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsStrength):F1} damping={pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsDamping):F2} mass={pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsMass):F2} wind={pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsWind):F1} gravity={pci2.GetEffectiveProperty(ConstraintPropertyChannel.PhysicsGravity):F1} mix={pci2.GetEffectiveMix(ConstraintMixChannel.Mix):F2} skip0={opt.StdOut.Contains("skipped=0")}";
                        }
                        catch (Exception ex) { okPt = false; dpt = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okPt, "P4V17q 4.3 Physics 属性时间轴（自编样本）：6 条 ConstraintPropertyTimeline + mix；t=.5 有效值 inertia=.7/strength=70/damping=.4/mass=2/wind=2/gravity=7/mix=.5；physicsReset times=[.5,1]（ph1）、skipped=0", $"success={opt.Success} {dpt} msg={Trunc(opt.Message, 180)}");
                }

                // P4V17r：4.3 Transform From/To 完整模型（跨属性、scale、clamp、localSource/localTarget、additive）。
                {
                    string ta43 = Path.Combine(dir, "e2e_43_tfadv", "ta.skel");
                    SpineImportOutcome ota = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_transform_adv.skel"), ta43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okTa = ota.Success; string dta = "";
                    if (okTa)
                    {
                        try
                        {
                            SkeletonData dtaD = SkeletonJsonReader.Parse(File.ReadAllBytes(ta43), ta43, "tfadv43");
                            TransformConstraintData? tf2 = dtaD.Constraints.Count == 2 ? dtaD.Constraints[0] as TransformConstraintData : null;
                            TransformConstraintData? tf3 = dtaD.Constraints.Count == 2 ? dtaD.Constraints[1] as TransformConstraintData : null;
                            okTa &= tf2 != null && tf3 != null && tf2.IsFromTo && tf3.IsFromTo && tf2.FromProperties!.Count == 3 && tf3.FromProperties!.Count == 1;
                            if (okTa && tf2 != null && tf3 != null)
                            {
                                var p0 = tf2.FromProperties![0]; var p1 = tf2.FromProperties[1]; var p2 = tf2.FromProperties[2];
                                okTa &= p0.FromType == 1 && p0.To.Count == 1 && p0.To[0].ToType == 2 && Near(p0.To[0].Offset, -4f) && Near(p0.To[0].Scale, -2f)
                                    && p1.FromType == 3 && p1.To[0].ToType == 4 && Near(p1.To[0].Offset, 1f) && Near(p1.To[0].Scale, 2f)
                                    && p2.FromType == 3 && p2.To[0].ToType == 1 && Near(p2.To[0].Max, 5f) && tf2.Clamp && !tf2.LocalSource && !tf2.LocalTarget && !tf2.Additive
                                    && tf3.LocalSource && tf3.LocalTarget && tf3.Additive && !tf3.Clamp && Near(tf3.FromProperties![0].To[0].Offset, -10f);
                                var ska = new Skeleton(dtaD);
                                var tgtA = ska.FindBone("tgt")!; var t2A = ska.FindBone("t2")!;
                                float xlen = MathF.Sqrt(tgtA.World.M11 * tgtA.World.M11 + tgtA.World.M12 * tgtA.World.M12); float ylenA = MathF.Sqrt(tgtA.World.M21 * tgtA.World.M21 + tgtA.World.M22 * tgtA.World.M22);
                                okTa &= Near(tgtA.World.M31, 1f, 2e-3f) && Near(tgtA.World.M32, -24f, 2e-3f) && Near(xlen, 1f, 2e-3f) && Near(ylenA, 3f, 2e-3f) && Near(tgtA.World.M22, 3f, 2e-3f)
                                    && Near(t2A.Rotation, -45f * MathF.PI / 180f, 2e-3f);
                                dta = $"props={tf2.FromProperties!.Count}/{tf3.FromProperties!.Count} tgt=({tgtA.World.M31:F2},{tgtA.World.M32:F2}) xlen={xlen:F3} ylen={ylenA:F3} t2rot={t2A.Rotation * 180f / MathF.PI:F2}°";
                            }
                        }
                        catch (Exception ex) { okTa = false; dta = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okTa, "P4V17r 4.3 Transform 完整 From/To（自编样本）：FromX→ToY（镜像后 offset=-4/scale=-2）→世界Y=-24；FromScaleX→ToScaleY（offset1/scale2）→Y 缩放 3；FromScaleX→ToX clamp[0,5]→X=1、X 缩放保持1；tf3 localSource/localTarget/additive → t2 旋转 -45°", $"success={ota.Success} {dta} msg={Trunc(ota.Message, 180)}");
                }

                // P4V17s：4.3 Slider 统一约束 + 动画 scrub（自编样本：driver.X→time→driven 动画移动 target）。
                {
                    string sl43 = Path.Combine(dir, "e2e_43_slider", "sl.skel");
                    SpineImportOutcome osl = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_slider.skel"), sl43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okSl = osl.Success; string dsl = "";
                    if (okSl)
                    {
                        try
                        {
                            SkeletonData dsd = SkeletonJsonReader.Parse(File.ReadAllBytes(sl43), sl43, "slider43");
                            SliderConstraintData? sc = dsd.Constraints.Count == 1 ? dsd.Constraints[0] as SliderConstraintData : null;
                            okSl &= sc != null && sc.AnimationName == "driven" && sc.HasProperty && sc.BoneName == "driver" && sc.Property == 1 && Near(sc.PropertyOffset, 0f) && Near(sc.Offset, 0.1f) && Near(sc.Scale, 0.01f) && Near(sc.Mix, 1f) && Near(sc.Time, 0f) && !sc.Loop && !sc.Additive;
                            var sks = new Skeleton(dsd); var tgs = sks.FindBone("target")!;
                            okSl &= tgs.X == 5.5f || Near(tgs.X, 5.5f, 2e-3f);
                            sks.UpdateWorldTransform();
                            okSl &= Near(sks.FindBone("target")!.World.M31, 5.5f, 2e-3f);
                            dsl = $"type={(sc == null ? -1 : (int)sc.Type)} anim={sc?.AnimationName} prop={sc?.Property} bone={sc?.BoneName} targetX={tgs.X:F3} worldX={sks.FindBone("target")!.World.M31:F3}";
                        }
                        catch (Exception ex) { okSl = false; dsl = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okSl, "P4V17s 4.3 Slider 约束（自编样本）：sl1 animation=driven；driver.X=100 → time=.1+100*.01=1.1；driven(t=1.1) translateX=5.5 → target.X=5.5；重复 Update 仍 5.5", $"success={osl.Success} {dsl} msg={Trunc(osl.Message, 180)}");
                }

                // P4V17t：4.3 Slider time/mix 时间轴（无驱动骨的 slider；SliderTime/SliderMix 属性通道驱动 scrub）。
                {
                    string slt43 = Path.Combine(dir, "e2e_43_slidertl", "slt.skel");
                    SpineImportOutcome oslt = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_slider_timeline.skel"), slt43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okSlt = oslt.Success; string dslt = "";
                    if (okSlt)
                    {
                        try
                        {
                            SkeletonData dsltD = SkeletonJsonReader.Parse(File.ReadAllBytes(slt43), slt43, "slidertl43");
                            SliderConstraintData? sc2 = dsltD.Constraints.Count == 1 ? dsltD.Constraints[0] as SliderConstraintData : null;
                            okSlt &= sc2 != null && sc2.AnimationName == "driven" && !sc2.HasProperty && Near(sc2.Time, 0f) && Near(sc2.Mix, 1f);
                            okSlt &= dsltD.Animations.TryGetValue("go", out AnimationData? ag2) && ag2 != null;
                            var ptl2 = ag2?.Timelines.OfType<ConstraintPropertyTimeline>().ToList() ?? new List<ConstraintPropertyTimeline>();
                            okSlt &= ptl2.Count == 2 && ptl2.Any(t => t.Channel == ConstraintPropertyChannel.SliderTime) && ptl2.Any(t => t.Channel == ConstraintPropertyChannel.SliderMix);
                            var skt2 = new Skeleton(dsltD); var stt2 = new SkeletalAnimationState(dsltD); stt2.SetAnimation("go", false); stt2.Seek(0.5); stt2.Apply(skt2); skt2.UpdateWorldTransform();
                            var ci2 = (SliderConstraintInstance)skt2.Constraints[0];
                            float tx2 = skt2.FindBone("target")!.X;
                            okSlt &= Near(ci2.EffectiveTime, 0.5f, 2e-3f) && Near(ci2.EffectiveMix, 0.75f, 2e-3f) && Near(tx2, 1.875f, 3e-3f);
                            dslt = $"time={ci2.EffectiveTime:F2} mix={ci2.EffectiveMix:F2} targetX={tx2:F3} timelines={ptl2.Count}";
                        }
                        catch (Exception ex) { okSlt = false; dslt = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okSlt, "P4V17t 4.3 Slider time/mix 时间轴（自编无驱动骨样本）：go 的 SliderTime(0→1)/SliderMix(.5→1)；t=.5 有效 time=.5/mix=.75；driven(t=.5) translateX=2.5 × .75 → target.X=1.875", $"success={oslt.Success} {dslt} msg={Trunc(oslt.Message, 180)}");
                }

                // P4V17u：4.3 drawOrderFolder 时间轴（folder a/b/c 重排为 b,c,a；d 保留）。
                {
                    string dof43 = Path.Combine(dir, "e2e_43_dof", "dof.skel");
                    SpineImportOutcome odof = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_draworderfolder.skel"), dof43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okDof = odof.Success; string ddof = "";
                    if (okDof)
                    {
                        try
                        {
                            SkeletonData ddofD = SkeletonJsonReader.Parse(File.ReadAllBytes(dof43), dof43, "dof43");
                            okDof &= ddofD.Animations.TryGetValue("go", out AnimationData? agdof) && agdof != null;
                            DrawOrderFolderTimeline? doft = agdof?.Timelines.OfType<DrawOrderFolderTimeline>().FirstOrDefault();
                            okDof &= doft != null && doft.FolderSlots.Length == 3 && doft.FolderSlots[0] == 0 && doft.FolderSlots[1] == 1 && doft.FolderSlots[2] == 2 && doft.Times.Length == 2 && Near(doft.Times[0], 0) && Near(doft.Times[1], 1);
                            var skdof = new Skeleton(ddofD); var stdof = new SkeletalAnimationState(ddofD); stdof.SetAnimation("go", false); stdof.Seek(0.5); stdof.Apply(skdof); skdof.UpdateWorldTransform();
                            string order05 = string.Join("", skdof.DrawOrder.Select(x => x.Data.Name));
                            stdof.Seek(1.0); stdof.Apply(skdof); skdof.UpdateWorldTransform();
                            string order10 = string.Join("", skdof.DrawOrder.Select(x => x.Data.Name));
                            okDof &= order05 == "bcad" && order10 == "abcd";
                            ddof = $"t0.5={order05} t1.0={order10} slots={doft?.FolderSlots.Length}";
                        }
                        catch (Exception ex) { okDof = false; ddof = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okDof, "P4V17u 4.3 drawOrderFolder 时间轴（自编样本）：folderSlots=[a,b,c]（d 在外）；key0 drawOrder=[b,c,a] → t=.5 全局顺序 b,c,a,d；key1 空→identity → t=1 全局 a,b,c,d", $"success={odof.Success} {ddof} msg={Trunc(odof.Message, 180)}");
                }

                // P4V17v：4.3 sequence 附件元数据（region：count/start/digits/setupIndex；选帧渲染仍待接）。
                {
                    string seq43 = Path.Combine(dir, "e2e_43_seq", "sq.skel");
                    SpineImportOutcome oseq = SpineImportLauncher.Run(Path.Combine(binDir, "selfmade_4.3_sequence_region.skel"), seq43, null, null, bestEffort: true, timeoutMs: 60000, spineVersion: "4.3");
                    bool okSeq = oseq.Success; string dseq = "";
                    if (okSeq)
                    {
                        try
                        {
                            SkeletonData dseqD = SkeletonJsonReader.Parse(File.ReadAllBytes(seq43), seq43, "seq43");
                            AttachmentData? att = null; bool gotAtt = dseqD.DefaultSkin != null && dseqD.DefaultSkin.TryGetAttachmentData("s", "seq", out att);
                            SequenceData? sqd = gotAtt && att is RegionAttachmentData rsa ? rsa.Sequence : null;
                            okSeq &= sqd != null && sqd.Count == 3 && sqd.Start == 1 && sqd.Digits == 2 && sqd.SetupIndex == 1 && sqd.GetRegionPath("seq", 0) == "seq_01" && sqd.GetRegionPath("seq", 2) == "seq_03";
                            dseq = $"had={gotAtt} seq={(sqd == null ? "null" : $"{sqd.Count}/{sqd.Start}/{sqd.Digits}/{sqd.SetupIndex}")}";
                        }
                        catch (Exception ex) { okSeq = false; dseq = ex.GetType().Name + ": " + ex.Message; }
                    }
                    check(okSeq, "P4V17v 4.3 sequence 附件元数据（自编 region 样本）：count=3 start=1 digits=2 setupIndex=1；GetRegionPath(seq,0)=seq_01、(seq,2)=seq_03（选帧渲染/sequence 时间轴仍待后续）", $"success={oseq.Success} {dseq} msg={Trunc(oseq.Message, 180)}");
                }

                // P4V17h：官方 Spine 4.2 JSON（Bone-2D legacy42，无 atlas）→ Editor 同口径 best-effort 导入成功。
                {
                    string legacy = Path.Combine(FindRepoRoot(), "templates", "SpineSombreroDemo", "assets_src", "free", "Bone2D-legacy42", "legacy42.json");
                    if (!File.Exists(legacy)) { check(false, "P4V17h legacy42 夹具缺失", legacy); }
                    else
                    {
                        string lOut = Path.Combine(dir, "legacy42_natlas", "legacy42.skel");
                        SpineImportOutcome l2e = SpineImportLauncher.Run(legacy, lOut, null, null, bestEffort: true, timeoutMs: 120000, spineVersion: "4.2");
                        bool lfiles = l2e.Success && l2e.ExitCode == 0 && File.Exists(lOut);
                        bool lparsed = false, ldeform = false, levents = false; string ldetail = "";
                        if (lfiles)
                        {
                            try
                            {
                                SkeletonData ld = SkeletonJsonReader.Parse(File.ReadAllBytes(lOut), lOut, "legacy42");
                                lparsed = ld.Bones.Count == 30 && ld.Slots.Count == 7 && ld.AnimationList.Count == 2 && ld.Constraints.Count == 10;
                                if (ld.Animations.TryGetValue("idle", out AnimationData lidle))
                                {
                                    DeformTimeline? dt = lidle.Timelines.OfType<DeformTimeline>().FirstOrDefault(d => d.SlotName == "tailMesh");
                                    DeformTimeline? adt = lidle.Timelines.OfType<DeformTimeline>().FirstOrDefault(d => d.SlotName == "armMesh");
                                    ldeform = lidle.DeformTimelineCount == 2 && dt != null && dt.KeyframeCount == 3
                                        && adt != null && adt.VertexCount == 4 && adt.DeformLength == 14 && adt.KeyframeCount == 2;
                                    float[] d05 = dt != null ? dt.EvaluateOffsets(0.5) : Array.Empty<float>();
                                    float[] d12 = dt != null ? dt.EvaluateOffsets(1.2) : Array.Empty<float>();
                                    ldeform &= d05.Length == 8 && Near(d05[0], 3f) && Near(d05[1], 2f) && Near(d05[3], -5f)
                                        && Near(d12[2], -6f) && Near(d12[3], -1f) && Near(d12[4], 2f) && Near(d12[5], -2f) && Near(d12[0], 0f);
                                    float[] a08 = adt != null ? adt.EvaluateOffsets(0.8) : Array.Empty<float>();
                                    ldeform &= a08.Length == 14 && Near(a08[0], 1f) && Near(a08[1], -2f) && Near(a08[3], -4f)
                                        && Near(a08[8], 7f) && Near(a08[9], -8f) && Near(a08[11], -1f) && Near(a08[13], -2f);
                                    var eq = new SkeletonEventQueue();
                                    lidle.EventTimeline?.CollectEvents(0, 2.0, lidle.Duration, false, eq);
                                    SkeletonEvent[] evs = eq.ToArray();
                                    levents = evs.Length == 2 && evs[1].Name == "footstep" && evs[1].IntValue == 3 && Near(evs[1].FloatValue, 1.5f) && evs[1].StringValue == "late";
                                }
                                ldetail = $"bones={ld.Bones.Count} slots={ld.Slots.Count} anims={ld.AnimationList.Count} constraints={ld.Constraints.Count} deform={ldeform} events={levents}";
                            }
                            catch (Exception ex) { ldetail = ex.GetType().Name + ": " + ex.Message; }
                        }
                        bool lzero = l2e.StdOut.Contains("skipped=0");
                        check(lfiles && lparsed && ldeform && levents && lzero,
                            "P4V17h 官方 Spine 4.2 JSON（legacy42，无 atlas，best-effort）：30 骨/7 槽/2 动画/10 约束；tailMesh 3-key 非加权 deform + armMesh 2-key 加权 deform（2I=14，首 14 值）+ 事件内联 payload；skipped=0",
                            $"files={lfiles} exit={l2e.ExitCode} {ldetail} zero={lzero} msg={l2e.Message} err={Trunc(l2e.StdErr, 220)}");
                    }
                }
            }
        }
        catch (Exception ex) { check(false, "P4V13-17 异常", ex.GetType().Name + ": " + ex.Message); }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }

    private static string Trunc(string s, int n) => string.IsNullOrEmpty(s) ? "" : (s.Length <= n ? s : s[..n]);

    /// <summary>测试临时目录：优先系统 TEMP；若被环境拒绝（例如受限子进程）回退到仓库 .temp/p4viewer_tests。</summary>
    private static string NewTempDir(string prefix)
    {
        string id = prefix + Guid.NewGuid().ToString("N");
        string cand = Path.Combine(Path.GetTempPath(), id);
        try { Directory.CreateDirectory(cand); return cand; }
        catch (Exception) { }
        string repo = Path.Combine(FindRepoRoot(), ".temp", "p4viewer_tests", id);
        Directory.CreateDirectory(repo);
        return repo;
    }

    private static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "src", "Engine", "StoneEngine.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("找不到仓库根。");
    }
}