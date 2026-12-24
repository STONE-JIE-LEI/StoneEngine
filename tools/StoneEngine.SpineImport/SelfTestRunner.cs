using System.Text;
using Microsoft.Xna.Framework;
using StoneEngine.Skeletal;

namespace StoneEngine.SpineImport;

/// <summary>
/// smoke harness：把 Fixtures/ 下自编 Spine 4.x 风格 JSON 经导入器转换 → SkeletonJsonReader.Parse 读回 → 逐项断言；
/// 同时对比 Fixtures/golden 的确定性快照，并覆盖 atlas、--best-effort、版本闸门与不支持项诊断。
/// 输出：逐项 PASS/FAIL + 汇总 SPINEIMPORT_SMOKE_PASS &lt;n&gt; / SPINEIMPORT_SMOKE_FAIL ...
/// </summary>
public static class SelfTestRunner
{
    private static int _passed;
    private static int _failed;
    private static readonly List<string> _failures = new();

    private static void Check(bool cond, string id, string label, string detail = "")
    {
        if (cond) { _passed++; Console.WriteLine("PASS  " + id + "  " + label); }
        else { _failed++; _failures.Add(id + " :: " + label + " :: " + detail); Console.WriteLine("FAIL  " + id + "  " + label + (detail.Length > 0 ? "  [" + detail + "]" : "")); }
    }

    public static int Run()
    {
        _passed = 0; _failed = 0; _failures.Clear();
        string dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        Console.WriteLine("StoneEngine.SpineImport smoke harness — fixtures: " + dir);
        if (!Directory.Exists(dir))
        {
            Console.Error.WriteLine("找不到 Fixtures 目录：" + dir);
            return 1;
        }

        RunOne("hero4.2", () => TestHero(dir));
        RunOne("mesh4.2", () => TestMesh(dir));
        RunOne("ik4.3", () => TestIk(dir));
        RunOne("legacy4.1", () => TestLegacy(dir));
        RunOne("p2c1", () => TestP2C1(dir));
        RunOne("top", () => TestTop(dir));
        RunOne("mix", () => TestMix(dir));
        RunOne("unsupported", () => TestUnsupportedAndVersion(dir));
        RunOne("linkedclip", () => TestLinkedMeshAndClipping());
        RunOne("atlas", () => TestAtlas(dir));
        RunOne("atlasrotate", () => TestAtlasRotate());

        Console.WriteLine();
        Console.WriteLine("-----");
        foreach (string f in _failures) Console.WriteLine("FAILED: " + f);
        if (_failed == 0)
        {
            Console.WriteLine("SPINEIMPORT_SMOKE_PASS " + _passed);
            return 0;
        }
        Console.WriteLine("SPINEIMPORT_SMOKE_FAIL failed=" + _failed + " passed=" + _passed);
        return 1;
    }

    private static void RunOne(string name, Action action)
    {
        try { action(); }
        catch (Exception ex) { Check(false, "EX-" + name, "测试块异常", ex.GetType().Name + ": " + ex.Message); }
    }

    private static string ReadFixture(string dir, string rel) => File.ReadAllText(Path.Combine(dir, rel), Encoding.UTF8);

    private static void CompareGolden(string dir, string goldenName, string actual, string id)
    {
        string p = Path.Combine(dir, "golden", goldenName);
        string actualNorm = actual.Replace("\r\n", "\n");
        if (Environment.GetEnvironmentVariable("SPINEIMPORT_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, actualNorm, new UTF8Encoding(false));
        }
        string? expected = File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n") : null;
        string why = expected == null ? "golden 文件缺失：" + p : (expected == actualNorm ? "" : "输出与 golden 不一致");
        Check(expected != null && expected == actualNorm, id, "golden 快照一致 " + goldenName, why);
    }

    private static bool Near(double a, double b, double tol = 1e-4) => Math.Abs(a - b) <= tol;
    private static double Deg(double d) => d * Math.PI / 180.0;

    private static BoneTimeline? FindBoneTimeline(SkeletonData data, AnimationData anim, string boneName, BoneChannel channel)
    {
        int bi = data.FindBoneIndex(boneName);
        foreach (SkeletonTimeline t in anim.Timelines)
            if (t is BoneTimeline bt && bt.BoneIndex == bi && bt.Channel == channel) return bt;
        return null;
    }

    private static AttachmentTimeline? FindAttachmentTimeline(AnimationData anim, int slotIndex)
    {
        foreach (SkeletonTimeline t in anim.Timelines)
            if (t is AttachmentTimeline at && at.SlotIndex == slotIndex) return at;
        return null;
    }

    private static MeshAttachmentData? GetMesh(SkinData? skin, string slot, string key)
    {
        if (skin != null && skin.TryGetAttachmentData(slot, key, out AttachmentData any) && any is MeshAttachmentData mesh) return mesh;
        return null;
    }

    private static RegionAttachmentData? GetRegion(SkinData? skin, string slot, string key)
    {
        if (skin != null && skin.TryGetAttachmentData(slot, key, out AttachmentData any) && any is RegionAttachmentData region) return region;
        return null;
    }

    // ------------------------------------------------------------------------------------------
    // Fixture 1: hero_spine4.2.json —— P1：bones/slots/default skin/region/events/rotate+translate+scale+shear/attachment
    // ------------------------------------------------------------------------------------------

    private static void TestHero(string dir)
    {
        string text = ReadFixture(dir, "hero_spine4.2.json");
        SpineImportResult result = SpineJsonImporter.Convert(text, "hero_spine4.2.json", "Characters/hero", "Characters/hero.atlas");
        Check(result.Success, "HERO-01", "转换成功且无 Error", "errors=" + result.Report.ErrorCount);
        Check(result.Report.Issues.Any(i => i.Code == "IGNORED_NONESSENTIAL"), "HERO-02", "非必要字段 images/color 记 INFO 而非失败", "");
        Check(result.SkelJson != null, "HERO-03", "产出 .skel JSON", "");
        if (result.SkelJson == null) return;
        CompareGolden(dir, "hero_spine4.2.skel", result.SkelJson, "HERO-GOLDEN");

        SkeletonData data = SkeletonJsonReader.Parse(result.SkelJson, "golden/hero_spine4.2.skel", "Characters/hero");
        Check(data.Name == "Characters/hero" && data.AtlasName == "Characters/hero.atlas" && data.Fps == 30f && Near(data.Width, 32) && Near(data.Height, 32),
            "HERO-04", "skeleton 元数据：resource/atlas/fps 30/32x32", $"name={data.Name} atlas={data.AtlasName}");
        Check(data.Bones.Count == 3, "HERO-05", "bones=3", "count=" + data.Bones.Count);
        BoneData arm = data.Bones[1];
        Check(arm.Name == "arm" && Near(arm.X, 16) && Near(arm.Y, -12) && Near(arm.Rotation, Deg(-30)) && Near(arm.ShearX, Deg(-10)) && Near(arm.ShearY, Deg(5)) && Near(arm.Length, 24),
            "HERO-06", "Y 翻转：arm y 12→-12、rotation 30→-30、shearX 10→-10、shearY -5→5", $"y={arm.Y} rot={arm.Rotation}");
        BoneData hand = data.Bones[2];
        Check(hand.Name == "hand" && Near(hand.Y, 4) && Near(hand.Rotation, Deg(20)) && Near(hand.X, 24) && Near(hand.ScaleX, 1.2) && Near(hand.ScaleY, 0.8) && hand.Inherit == InheritMode.OnlyTranslation,
            "HERO-07", "hand：y -4→4、rotation -20→20、scale 保持；inherit onlyTranslation 映射", $"inherit={hand.Inherit}");

        Check(data.Slots.Count == 3 && data.Slots[0].Name == "body" && data.Slots[0].AttachmentName == "body" && data.Slots[2].Name == "spark" && data.Slots[2].AttachmentName == null,
            "HERO-08", "slots=3；setup 附件名保留；spark 无 setup 附件", "count=" + data.Slots.Count);
        RegionAttachmentData? body = GetRegion(data.DefaultSkin, "body", "body");
        RegionAttachmentData? tip = GetRegion(data.DefaultSkin, "tip", "tip");
        RegionAttachmentData? spark = GetRegion(data.DefaultSkin, "spark", "spark");
        Check(body != null && Near(body.X, 16) && Near(body.Y, -8) && Near(body.Width, 32) && Near(body.Height, 16) && Near(body.Rotation, 0),
            "HERO-09", "region body：x 16、y 8→-8、32x16；Width/Height 保持", $"y={body?.Y}");
        Check(tip != null && Near(tip.X, -8) && Near(tip.Y, -8) && Near(tip.Width, 16) && Near(tip.Height, 16),
            "HERO-10", "region tip：x -8、y 8→-8、16x16", $"y={tip?.Y}");
        Check(spark != null && Near(spark.X, -4) && Near(spark.Y, 6) && Near(spark.Rotation, Deg(-15)) && spark.Color.R == 255 && spark.Color.G == 136 && spark.Color.B == 0 && spark.Color.A == 255,
            "HERO-11", "region spark：y -6→6、rotation 15→-15、color ff8800ff", $"y={spark?.Y} rot={spark?.Rotation}");

        Check(data.Events.Count == 3 && data.TryGetEvent("OnFootstep", out EventData evt1) && evt1.IntValue == 3 && evt1.ArgumentKind == StoneEngine.Animation.ScriptEventArgumentKind.Int,
            "HERO-12", "events=3；OnFootstep.int=3 → 唯一参数 Int", "");
        Check(data.TryGetEvent("OnEffect", out EventData evt2) && evt2.StringValue == "dust" && evt2.ArgumentKind == StoneEngine.Animation.ScriptEventArgumentKind.String,
            "HERO-13", "OnEffect.string=dust → 唯一参数 String", "");
        Check(data.TryGetEvent("OnTick", out EventData evt3) && evt3.ArgumentKind == StoneEngine.Animation.ScriptEventArgumentKind.None,
            "HERO-14", "OnTick 全默认 → None", "");

        Check(data.Animations.Count == 2 && data.GetAnimation("run") is { } run && Near(run.Duration, 0.5) && data.GetAnimation("idle") is { } idle && Near(idle.Duration, 1.0),
            "HERO-15", "animations=2；run.duration=0.5、idle.duration=1.0", $"run={data.GetAnimation("run")?.Duration} idle={data.GetAnimation("idle")?.Duration}");
        if (!data.TryGetAnimation("run", out AnimationData runAnim)) return;

        BoneTimeline? rootRot = FindBoneTimeline(data, runAnim, "root", BoneChannel.Rotate);
        BoneTimeline? rootTx = FindBoneTimeline(data, runAnim, "root", BoneChannel.TranslateX);
        BoneTimeline? rootTy = FindBoneTimeline(data, runAnim, "root", BoneChannel.TranslateY);
        Check(rootRot != null && rootRot.KeyframeCount == 3 && Near(rootRot.EvaluateRaw(0.25), Deg(-5)),
            "HERO-16", "root.rotate：首帧缺 time→0；5→-5（Y 翻转）", "v=" + rootRot?.EvaluateRaw(0.25));
        Check(rootTx != null && rootTy != null && Near(rootTx.EvaluateRaw(0.25), 10) && Near(rootTy.EvaluateRaw(0.25), -4) && rootTx.KeyframeCount == 3 && rootTy.KeyframeCount == 3,
            "HERO-17", "root.translate：(10,4) → translateX=10 / translateY=-4，两通道各 3 帧", $"x={rootTx?.EvaluateRaw(0.25)} y={rootTy?.EvaluateRaw(0.25)}");

        BoneTimeline? armRot = FindBoneTimeline(data, runAnim, "arm", BoneChannel.Rotate);
        Check(armRot != null && armRot.KeyframeCount == 3 && Near(armRot.EvaluateRaw(0), Deg(30)) && Near(armRot.EvaluateRaw(0.2), Deg(-30)) && Near(armRot.EvaluateRaw(0.4), Deg(30)),
            "HERO-18", "arm.rotate 关键值镜像：-30→+30、+30→-30、-30→+30", $"v0={armRot?.EvaluateRaw(0)} v02={armRot?.EvaluateRaw(0.2)}");
        Check(armRot != null && Near(armRot.EvaluateRaw(0.1), Deg(-18.144203388), 0.01),
            "HERO-19", "Spine 4.2 绝对 handle [0.05,-24,0.05,30] 归一化为 [0.25,0.1,0.25,1]：t=0.1 → progress≈0.802403 → -18.1442°", "v=" + armRot?.EvaluateRaw(0.1));
        BoneTimeline? armSx = FindBoneTimeline(data, runAnim, "arm", BoneChannel.ScaleX);
        BoneTimeline? armSy = FindBoneTimeline(data, runAnim, "arm", BoneChannel.ScaleY);
        Check(armSx != null && armSy != null && Near(armSx.EvaluateRaw(0.4), 1.5) && Near(armSy.EvaluateRaw(0.4), 0.5) && armSx.KeyframeCount == 2 && armSy.KeyframeCount == 2,
            "HERO-20", "arm.scale → scaleX/scaleY 两条时间轴；值 1→1.5 / 1→0.5（scale 不取反）", $"sx={armSx?.EvaluateRaw(0.4)} sy={armSy?.EvaluateRaw(0.4)}");
        BoneTimeline? armShx = FindBoneTimeline(data, runAnim, "arm", BoneChannel.ShearX);
        BoneTimeline? armShy = FindBoneTimeline(data, runAnim, "arm", BoneChannel.ShearY);
        Check(armShx != null && armShy != null && Near(armShx.EvaluateRaw(0.4), Deg(-10)) && Near(armShy.EvaluateRaw(0.4), Deg(10)),
            "HERO-21", "arm.shear → shearX=-10° / shearY=+10°（双向取反）", $"shx={armShx?.EvaluateRaw(0.4)} shy={armShy?.EvaluateRaw(0.4)}");

        int sparkSlot = data.FindSlotIndex("spark");
        AttachmentTimeline? sparkAtt = FindAttachmentTimeline(runAnim, sparkSlot);
        Check(sparkAtt != null && sparkAtt.KeyframeCount == 2 && sparkAtt.Times[0] == 0 && sparkAtt.Times[1] == 0.3 && sparkAtt.Names[0] == "spark" && sparkAtt.Names[1] == null,
            "HERO-22", "slots.spark.attachment → attachment 时间轴（0: spark，0.3: null 清空）", "names=" + (sparkAtt == null ? "null" : string.Join(",", sparkAtt.Names)));
        AttachmentTimeline? bodyAtt = FindAttachmentTimeline(runAnim, data.FindSlotIndex("body"));
        Check(bodyAtt != null && bodyAtt.Names.Count == 1 && bodyAtt.Names[0] == "body", "HERO-23", "slots.body.attachment → attachment 时间轴", "");
        EventTimeline? evtTl = runAnim.EventTimeline;
        Check(evtTl != null && evtTl.KeyframeCount == 2 && evtTl.Names[0] == "OnFootstep" && evtTl.Names[1] == "OnEffect" && Near(evtTl.Times[0], 0.1) && Near(evtTl.Times[1], 0.3),
            "HERO-24", "events 时间轴：0.1 OnFootstep / 0.3 OnEffect", "");

        if (data.TryGetAnimation("idle", out AnimationData idleAnim))
        {
            BoneTimeline? idleRoot = FindBoneTimeline(data, idleAnim, "root", BoneChannel.Rotate);
            Check(idleRoot != null && Near(idleRoot.EvaluateRaw(0.5), Deg(-4)), "HERO-25", "idle.root.rotate t=0.5：4→-4（Y 翻转）", "v=" + idleRoot?.EvaluateRaw(0.5));
        }
    }

    // ------------------------------------------------------------------------------------------
    // Fixture 2: hero_mesh_spine4.2.json —— P2-A：多皮肤（default 非 index 0）+ weighted/unweighted mesh
    // ------------------------------------------------------------------------------------------

    private static void TestMesh(string dir)
    {
        string text = ReadFixture(dir, "hero_mesh_spine4.2.json");
        SpineImportResult result = SpineJsonImporter.Convert(text, "hero_mesh_spine4.2.json", "Characters/hero_mesh", "Characters/hero_mesh.atlas");
        Check(result.Success, "MESH-01", "转换成功且无 Error", "errors=" + result.Report.ErrorCount);
        Check(result.SkelJson != null, "MESH-02", "产出 .skel JSON", "");
        if (result.SkelJson == null) return;
        CompareGolden(dir, "hero_mesh_spine4.2.skel", result.SkelJson, "MESH-GOLDEN");
        SkeletonData data = SkeletonJsonReader.Parse(result.SkelJson, "golden/hero_mesh_spine4.2.skel", "Characters/hero_mesh");

        Check(data.Skins.Count == 2 && data.Skins[0].Name == "alt" && data.Skins[1].Name == "default" && data.DefaultSkin != null && data.DefaultSkin.Name == "default",
            "MESH-03", "多皮肤按文件序 [alt, default]；DefaultSkin 按名查找而非 index 0", "skins=" + string.Join(",", data.Skins.Select(s => s.Name)));
        Check(data.RequiredAtlasRegions.SequenceEqual(new[] { "cloak_alt", "cloak", "badge", "tag" }),
            "MESH-04", "RequiredAtlasRegions 出现序去重 = [cloak_alt, cloak, badge, tag]", string.Join(",", data.RequiredAtlasRegions));

        MeshAttachmentData? weighted = GetMesh(data.DefaultSkin, "cloak", "cloak");
        Check(weighted != null && weighted.Weighted && weighted.VertexCount == 4 && weighted.Uvs.Count == 8 && weighted.Triangles.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }) && weighted.Hull.SequenceEqual(new[] { 0, 1, 2, 3 }) && Near(weighted.Width, 32) && Near(weighted.Height, 32),
            "MESH-05", "default.cloak：加权 mesh V=4、2 tri、hull 4→[0,1,2,3]、width/height 32", $"v={weighted?.VertexCount} hull={weighted?.Hull.Count}");
        if (weighted != null)
        {
            MeshInfluenceData[] w0 = weighted.Influences[0];
            Check(w0.Length == 2 && w0[0].BoneName == "arm" && w0[1].BoneName == "hand" && Near(w0[0].Weight, 0.25) && Near(w0[1].Weight, 0.75) && w0[0].BoneIndex == 1 && w0[1].BoneIndex == 2,
                "MESH-06", "加权顶点 0：bone 索引 0/1→arm/hand；权重 [1,3] 归一化为 .25/.75", $"w={w0[0].Weight}/{w0[1].Weight}");
            MeshInfluenceData[] w1 = weighted.Influences[1];
            Check(Near(w1[0].X, 16) && Near(w1[0].Y, 8) && Near(w1[1].X, 4) && Near(w1[1].Y, 0),
                "MESH-07", "加权顶点 1 绑定局部 y 取反：arm (16,-8)→(16,8)、hand (4,0)→(4,0)", $"armY={w1[0].Y} handY={w1[1].Y}");
            MeshInfluenceData[] w2 = weighted.Influences[2];
            MeshInfluenceData[] w3 = weighted.Influences[3];
            Check(Near(w2[0].Y, -8) && Near(w2[1].Y, -12) && Near(w3[0].Y, -8) && Near(w3[1].Y, -12),
                "MESH-08", "加权顶点 2/3 局部 y 取反：arm 8→-8、hand 12→-12", $"w2=({w2[0].Y},{w2[1].Y}) w3=({w3[0].Y},{w3[1].Y})");
        }

        MeshAttachmentData? altCloak = GetMesh(data.GetSkin("alt"), "cloak", "cloak");
        Check(altCloak != null && !altCloak.Weighted && altCloak.VertexCount == 3 && altCloak.Path == "cloak_alt" && altCloak.Color.R == 255 && altCloak.Color.G == 128 && altCloak.Color.B == 128 && altCloak.Color.A == 255,
            "MESH-09", "alt.cloak：非加权 V=3、path cloak_alt、color ff8080ff", $"path={altCloak?.Path}");
        Check(altCloak != null && Near(altCloak.Influences[0][0].X, -4) && Near(altCloak.Influences[0][0].Y, -2) && Near(altCloak.Influences[1][0].Y, -2) && Near(altCloak.Influences[2][0].Y, 12),
            "MESH-10", "alt.cloak 非加权顶点 y 取反：[-4,2,20,2,8,-12] → y=[-2,-2,12]", "");

        MeshAttachmentData? defaultAlt = GetMesh(data.DefaultSkin, "cloak", "cloak_alt");
        Check(defaultAlt != null && !defaultAlt.Weighted && defaultAlt.VertexCount == 3 && defaultAlt.Path == "cloak_alt" && defaultAlt.Color.R == 255 && defaultAlt.Color.G == 204 && defaultAlt.Color.B == 0,
            "MESH-11", "default.cloak_alt：非加权 V=3、path cloak_alt、color ffcc00ff", "");
        Check(defaultAlt != null && Near(defaultAlt.Influences[0][0].Y, -10) && Near(defaultAlt.Influences[1][0].Y, -10) && Near(defaultAlt.Influences[2][0].Y, 8),
            "MESH-12", "default.cloak_alt 顶点 y 取反：[10,10,-8] → [-10,-10,8]", "");

        MeshAttachmentData? badge = GetMesh(data.DefaultSkin, "badge", "badge");
        Check(badge != null && !badge.Weighted && badge.VertexCount == 4 && badge.Triangles.Count == 6 && badge.Hull.SequenceEqual(new[] { 0, 1, 2, 3 }) && badge.Color.R == 128 && badge.Color.G == 255 && badge.Color.A == 255,
            "MESH-13", "badge mesh：V=4、2 tri、hull、color 80ffffff→(128,255,255,255)", "");
        Check(badge != null && Near(badge.Influences[0][0].Y, 8) && Near(badge.Influences[2][0].Y, -8),
            "MESH-14", "badge 顶点 y 取反：[-8,-8,8,-8,8,8,-8,8] → 首=-8→8、第 3=8→-8", "");
        Check(result.Report.Issues.Any(i => i.Code == "IGNORED_NONESSENTIAL" && i.Path.Contains("edges")),
            "MESH-15", "mesh.edges 作为 nonessential 字段记 INFO 并忽略", "");

        RegionAttachmentData? tag = GetRegion(data.DefaultSkin, "tag", "tag");
        Check(tag != null && Near(tag.X, 6) && Near(tag.Y, -6) && Near(tag.Width, 8) && Near(tag.Height, 8), "MESH-16", "tag region：y 6→-6、8x8", "");
        Check(Near(data.Bones[1].Y, -8) && Near(data.Bones[1].Rotation, Deg(-30)) && Near(data.Bones[1].ShearX, Deg(-10)) && Near(data.Bones[2].Rotation, Deg(15)),
            "MESH-17", "mesh 夹具骨骼 Y 翻转：arm y -8 / rot -30 / shearX -10；hand rot 15", "");

        if (data.TryGetAnimation("swap", out AnimationData swap))
        {
            AttachmentTimeline? at = FindAttachmentTimeline(swap, data.FindSlotIndex("cloak"));
            Check(Near(swap.Duration, 0.25) && at != null && at.Names.SequenceEqual(new[] { "cloak", "cloak_alt" }) && Near(at.Times[1], 0.25),
                "MESH-18", "swap：attachment 时间轴 0→cloak / 0.25→cloak_alt；duration=0.25", "");
            DeformTimeline? dt = null;
            foreach (SkeletonTimeline tl in swap.Timelines) if (tl is DeformTimeline d) dt = d;
            Check(dt != null && dt.SlotIndex == data.FindSlotIndex("cloak") && dt.AttachmentKey == "cloak" && dt.VertexCount == 4 && dt.KeyframeCount == 2,
                "MESH-19", "hero_mesh 加权 mesh 的 deform：Spine default.slot.attachment 对象 → deform 条目（slot cloak / key cloak / V=4 / 2 keys）", dt == null ? "no deform timeline" : $"slot={dt.SlotIndex} key={dt.AttachmentKey} V={dt.VertexCount}");
            float[] off25 = dt?.EvaluateOffsets(0.25) ?? Array.Empty<float>();
            Check(off25.Length == 8 && off25.SequenceEqual(new[] { 4f, 0f, 4f, 0f, 0f, 6f, 0f, 6f }),
                "MESH-20", "加权 mesh deform 偏移：输入 [4,0,4,0,0,-6,0,-6] → Y 镜像后 [4,0,4,0,0,6,0,6]（顶点顺序原样）", string.Join(",", off25));
        }
        else Check(false, "MESH-18", "swap 动画存在", "missing");
    }

    // ------------------------------------------------------------------------------------------
    // Fixture 3: hero_ik_spine4.3.json —— P2-B：4.3 constraints[]（ik + transform）与 (order, 文件序)
    // ------------------------------------------------------------------------------------------

    private static void TestIk(string dir)
    {
        string text = ReadFixture(dir, "hero_ik_spine4.3.json");
        SpineImportResult result = SpineJsonImporter.Convert(text, "hero_ik_spine4.3.json", "Characters/hero_ik", "Characters/hero.atlas");
        Check(result.Success, "IK-01", "转换成功且无 Error", "errors=" + result.Report.ErrorCount);
        Check(result.SkelJson != null, "IK-02", "产出 .skel JSON", "");
        if (result.SkelJson == null) return;
        CompareGolden(dir, "hero_ik_spine4.3.skel", result.SkelJson, "IK-GOLDEN");
        SkeletonData data = SkeletonJsonReader.Parse(result.SkelJson, "golden/hero_ik_spine4.3.skel", "Characters/hero_ik");

        Check(data.Constraints.Count == 6 && data.Constraints.Select(c => c.Name).SequenceEqual(new[] { "xf_world_abs", "ik_leg", "xf_local_rel", "ik_head", "xf_world_rel", "xf_local_abs" }),
            "IK-03", "constraints=6 且文件序保留", string.Join(",", data.Constraints.Select(c => c.Name)));
        Check(data.SortedConstraints.Select(c => c.Name).SequenceEqual(new[] { "ik_head", "ik_leg", "xf_local_rel", "xf_world_rel", "xf_world_abs", "xf_local_abs" }),
            "IK-04", "求解序 (order, 文件序) = ik_head(0) → ik_leg(10) → xf_local_rel(20) → xf_world_rel(30) → xf_world_abs(40,idx0) → xf_local_abs(40,idx5)", string.Join(",", data.SortedConstraints.Select(c => c.Name)));
        Check(data.Constraints.Select(c => c.DataIndex).SequenceEqual(new[] { 0, 1, 2, 3, 4, 5 }), "IK-05", "DataIndex 0..5 = 文件序", "");

        IkConstraintData? ikLeg = data.SortedConstraints.FirstOrDefault(c => c.Name == "ik_leg") as IkConstraintData;
        Check(ikLeg != null && ikLeg.Order == 10 && ikLeg.DataIndex == 1 && ikLeg.BoneNames.SequenceEqual(new[] { "upper", "lower" }) && ikLeg.TargetBoneName == "ik_target"
              && Near(ikLeg.Mix, 1) && ikLeg.BendPositive && ikLeg.Compress && ikLeg.Stretch && ikLeg.Uniform && Near(ikLeg.Softness, 0),
            "IK-06", "ik_leg：target 保持；bendPositive true→true（2026-12-21 不再镜像取反）；compress/stretch/uniform 保留；mix=1 softness=0", $"bend={ikLeg?.BendPositive}");
        IkConstraintData? ikHead = data.Constraints.FirstOrDefault(c => c.Name == "ik_head") as IkConstraintData;
        Check(ikHead != null && ikHead.Order == 0 && ikHead.DataIndex == 3 && ikHead.BoneNames.SequenceEqual(new[] { "head" }) && ikHead.TargetBoneName == "head_target" && !ikHead.BendPositive,
            "IK-07", "ik_head：1 骨；bendPositive false→false（不再镜像取反）；order=0、DataIndex=3", $"bend={ikHead?.BendPositive}");

        TransformConstraintData? xfAbs = data.Constraints.FirstOrDefault(c => c.Name == "xf_world_abs") as TransformConstraintData;
        Check(xfAbs != null && xfAbs.Order == 40 && xfAbs.SourceBoneName == "src" && xfAbs.BoneNames.SequenceEqual(new[] { "wf_a", "wf_b" })
              && Near(xfAbs.Rotation, Deg(-20)) && Near(xfAbs.X, 5) && Near(xfAbs.Y, 10) && Near(xfAbs.ScaleX, 0.25) && Near(xfAbs.ScaleY, 0.25) && Near(xfAbs.ShearY, Deg(-5))
              && Near(xfAbs.RotateMix, 0.5) && Near(xfAbs.TranslateMix, 1) && Near(xfAbs.ScaleMix, 0.5) && Near(xfAbs.ShearMix, 1) && !xfAbs.Local && !xfAbs.Relative,
            "IK-08", "xf_world_abs：Spine target→Stone source=src；rotation 20→-20、y -10→10、shearY 5→-5；x/scale/mix/local/relative 保留", $"source={xfAbs?.SourceBoneName} rot={xfAbs?.Rotation}");
        TransformConstraintData? xfLocalRel = data.Constraints.FirstOrDefault(c => c.Name == "xf_local_rel") as TransformConstraintData;
        Check(xfLocalRel != null && xfLocalRel.Order == 20 && xfLocalRel.SourceBoneName == "head" && xfLocalRel.BoneNames.SequenceEqual(new[] { "lf_a", "lf_b" })
              && Near(xfLocalRel.Rotation, Deg(-15)) && Near(xfLocalRel.X, 4) && Near(xfLocalRel.Y, 6) && Near(xfLocalRel.ScaleX, 0.25) && Near(xfLocalRel.ScaleY, -0.5) && Near(xfLocalRel.ShearY, Deg(-10))
              && Near(xfLocalRel.RotateMix, 0.5) && Near(xfLocalRel.TranslateMix, 1) && Near(xfLocalRel.ScaleMix, 0.5) && Near(xfLocalRel.ShearMix, 1) && xfLocalRel.Local && xfLocalRel.Relative,
            "IK-09", "xf_local_rel：source=head；rotation -15°、y 6、shearY -10°；scaleY 保持 -0.5；local+relative=true", $"source={xfLocalRel?.SourceBoneName}");
        TransformConstraintData? xfWorldRel = data.Constraints.FirstOrDefault(c => c.Name == "xf_world_rel") as TransformConstraintData;
        Check(xfWorldRel != null && xfWorldRel.Order == 30 && xfWorldRel.SourceBoneName == "upper" && Near(xfWorldRel.Rotation, Deg(-10)) && Near(xfWorldRel.X, 8) && Near(xfWorldRel.Y, -4) && Near(xfWorldRel.ShearY, Deg(-8)) && Near(xfWorldRel.ScaleY, -0.25) && !xfWorldRel.Local && xfWorldRel.Relative,
            "IK-10", "xf_world_rel：source=upper；rotation -10°、y -4、shearY -8°、scaleY -0.25；local=false relative=true", "");
        TransformConstraintData? xfLocalAbs = data.Constraints.FirstOrDefault(c => c.Name == "xf_local_abs") as TransformConstraintData;
        Check(xfLocalAbs != null && xfLocalAbs.Order == 40 && xfLocalAbs.DataIndex == 5 && xfLocalAbs.SourceBoneName == "src" && xfLocalAbs.BoneNames.SequenceEqual(new[] { "la_a" }) && Near(xfLocalAbs.Rotation, Deg(-30)) && Near(xfLocalAbs.X, 7) && Near(xfLocalAbs.Y, -3) && Near(xfLocalAbs.ShearY, Deg(-12)) && xfLocalAbs.Local && !xfLocalAbs.Relative,
            "IK-11", "xf_local_abs：source=src、la_a；rotation -30°、y -3、shearY -12°；local=true relative=false；order 40 tie 文件序 idx5", "");

        Check(Near(data.Bones[1].Y, -70) && Near(data.Bones[5].Y, -40) && Near(data.Bones[7].Y, -40) && Near(data.Bones[7].Rotation, Deg(-20)) && Near(data.Bones[8].Y, 8) && Near(data.Bones[8].Rotation, Deg(-25)) && Near(data.Bones[8].ShearY, Deg(-10)) && Near(data.Bones[13].Y, -10) && Near(data.Bones[11].Rotation, Deg(20)) && Near(data.Bones[11].ShearY, Deg(-15)),
            "IK-12", "约束夹具骨骼全量 Y 翻转：upper/head/anchor/src/wf_b 等 y、rotation、shearY 取反", $"upperY={data.Bones[1].Y} srcY={data.Bones[8].Y}");
        RegionAttachmentData? body = GetRegion(data.DefaultSkin, "body", "body");
        RegionAttachmentData? marker = GetRegion(data.DefaultSkin, "marker", "marker");
        Check(body != null && Near(body.Y, -8) && marker != null && Near(marker.Y, 0) && Near(marker.X, 8) && marker.Path == "tip", "IK-13", "region body y -8；marker path tip、x 8 y 0", "");

        // 仅做一次运行时构造/求解烟测：确认 6 个已映射约束可被 Skeleton 求解链消费（不比对数值）。
        var skeleton = new Skeleton(data);
        int poseBefore = skeleton.PoseVersion;
        skeleton.UpdateWorldTransform();
        Check(skeleton.Constraints.Count == 6 && poseBefore == 1 && skeleton.PoseVersion == poseBefore + 1, "IK-14", "Skeleton 构造 + UpdateWorldTransform 可消费 6 约束（构造后 PoseVersion=1，更新后 +1）", $"poseBefore={poseBefore} pose={skeleton.PoseVersion}");
    }

    // ------------------------------------------------------------------------------------------
    // Fixture 4: hero41_legacy.json —— 4.1：transform 继承字段 + 根级 ik/transform 数组
    // ------------------------------------------------------------------------------------------

    private static void TestLegacy(string dir)
    {
        string text = ReadFixture(dir, "hero41_legacy.json");
        SpineImportResult result = SpineJsonImporter.Convert(text, "hero41_legacy.json", "Characters/legacy", "Characters/legacy.atlas");
        Check(result.Success, "LEG-01", "转换成功且无 Error", "errors=" + result.Report.ErrorCount);
        Check(result.SkelJson != null, "LEG-02", "产出 .skel JSON", "");
        if (result.SkelJson == null) return;
        CompareGolden(dir, "hero41_legacy.skel", result.SkelJson, "LEG-GOLDEN");
        SkeletonData data = SkeletonJsonReader.Parse(result.SkelJson, "golden/hero41_legacy.skel", "Characters/legacy");

        BoneData follower = data.Bones[3];
        Check(follower.Name == "follower" && follower.Inherit == InheritMode.NoScale && Near(follower.Y, 6) && Near(follower.Rotation, Deg(-15)) && Near(follower.ShearY, Deg(-10)) && Near(follower.X, 12) && Near(follower.ScaleX, 1.2) && Near(follower.ScaleY, 0.8),
            "LEG-03", "4.1 骨骼 transform:noScale → inherit noScale；y -6→6、rotation 15→-15、shearY 10→-10", $"inherit={follower.Inherit}");
        Check(Near(data.Bones[1].Y, -10) && Near(data.Bones[1].Rotation, Deg(-30)) && Near(data.Bones[2].Y, -30), "LEG-04", "anchor/target 骨骼 y 取反", "");
        Check(data.Constraints.Count == 2 && data.Constraints[0].Name == "ik_follow" && data.Constraints[1].Name == "xf_follow", "LEG-05", "根级 ik 数组先于 transform 数组合并：文件序 [ik_follow, xf_follow]", string.Join(",", data.Constraints.Select(c => c.Name)));
        Check(data.SortedConstraints.Select(c => c.Name).SequenceEqual(new[] { "xf_follow", "ik_follow" }), "LEG-06", "求解序按 order：xf_follow(1) → ik_follow(2)", string.Join(",", data.SortedConstraints.Select(c => c.Name)));
        IkConstraintData? ik = data.Constraints[0] as IkConstraintData;
        Check(ik != null && ik.Order == 2 && ik.BoneNames.SequenceEqual(new[] { "follower" }) && ik.TargetBoneName == "target" && Near(ik.Mix, 0.5) && !ik.BendPositive && ik.Compress && ik.Stretch && ik.Uniform,
            "LEG-07", "ik_follow：无 type 的根数组对象；target 保留；bendPositive false→false（不再镜像取反）；mix/compress/stretch/uniform 保留", $"bend={ik?.BendPositive}");
        TransformConstraintData? xf = data.Constraints[1] as TransformConstraintData;
        Check(xf != null && xf.Order == 1 && xf.SourceBoneName == "anchor" && xf.BoneNames.SequenceEqual(new[] { "follower" }) && Near(xf.Rotation, Deg(-5)) && Near(xf.X, 3) && Near(xf.Y, 4) && Near(xf.ScaleX, 0.1) && Near(xf.ScaleY, -0.2) && Near(xf.ShearY, Deg(-6))
              && Near(xf.RotateMix, 0.75) && Near(xf.TranslateMix, 1) && Near(xf.ScaleMix, 0.5) && Near(xf.ShearMix, 0.25) && xf.Local && xf.Relative,
            "LEG-08", "xf_follow：Spine target=anchor→source；rotation -5°、y -4→4、shearY -6°；mixes/local/relative 保留", $"source={xf?.SourceBoneName}");
        RegionAttachmentData? mark = GetRegion(data.DefaultSkin, "mark", "mark");
        RegionAttachmentData? body = GetRegion(data.DefaultSkin, "body", "body");
        Check(mark != null && Near(mark.X, 4) && Near(mark.Y, -3) && Near(mark.Rotation, Deg(-10)) && body != null && Near(body.Y, -8), "LEG-09", "region mark：y -3、rotation -10；body y -8", "");
        Check(data.Slots.Count == 2 && data.Slots[1].Name == "mark" && data.Slots[1].Color.R == 255 && data.Slots[1].Color.G == 238 && data.Slots[1].Color.B == 221 && data.Slots[1].Color.A == 204, "LEG-10", "slot color ffeeddcc 保留", "");
    }

    // ------------------------------------------------------------------------------------------
    // Fixture 5: hero_p2c1_spine4.2.json —— P2-C1：槽颜色 / inherit / deform / drawOrder / point / bbox
    //   输入按 Spine Y-up + Stone hero_fx 的镜像编写；转换后应复现 hero_fx 的数值（README P2-C1 表）。
    // ------------------------------------------------------------------------------------------

    private static void TestP2C1(string dir)
    {
        string text = ReadFixture(dir, "hero_p2c1_spine4.2.json");
        SpineImportResult result = SpineJsonImporter.Convert(text, "hero_p2c1_spine4.2.json", "Characters/hero_p2c1", "Characters/hero_mesh.atlas");
        Check(result.Success, "P2C1-01", "复合用例转换成功且无 Error", "errors=" + result.Report.ErrorCount);
        Check(result.SkelJson != null, "P2C1-02", "产出 .skel JSON", "");
        if (result.SkelJson == null) return;
        CompareGolden(dir, "hero_p2c1_spine4.2.skel", result.SkelJson, "P2C1-GOLDEN");
        SkeletonData data = SkeletonJsonReader.Parse(result.SkelJson, "golden/hero_p2c1_spine4.2.skel", "Characters/hero_p2c1");

        Check(data.Bones.Count == 4 && data.Slots.Count == 5 && data.Skins.Count == 1 && data.DefaultSkin?.AttachmentCount == 5 && data.Constraints.Count == 0,
            "P2C1-03", "结构：4 骨 / 5 slot / 1 default skin / 5 附件（1 mesh + 2 region + 1 point + 1 bbox）/ 0 约束",
            $"bones={data.Bones.Count} slots={data.Slots.Count} skins={data.Skins.Count} atts={data.DefaultSkin?.AttachmentCount} constraints={data.Constraints.Count}");
        Check(data.RequiredAtlasRegions.SequenceEqual(new[] { "cloak_alt", "badge", "tag" }),
            "P2C1-04", "RequiredAtlasRegions = [cloak_alt, badge, tag]；marker/hitbox（point/bbox path）不进图集", string.Join(",", data.RequiredAtlasRegions));
        Check(Near(data.Bones[1].Y, 30) && Near(data.Bones[1].Rotation, Deg(30)) && Near(data.Bones[1].ScaleX, 1.5) && Near(data.Bones[1].ScaleY, 0.8) && Near(data.Bones[2].Rotation, Deg(10)) && Near(data.Bones[3].X, 20),
            "P2C1-05", "Y 翻转骨：anchor y -30→30、rotation -30→30；pivot rotation -10→10；tip x20", "");

        MeshAttachmentData? body = GetMesh(data.DefaultSkin, "body", "body");
        Check(body != null && !body.Weighted && body.VertexCount == 4 && body.Path == "cloak_alt" && body.Triangles.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 })
              && Near(body.Influences[0][0].X, -8) && Near(body.Influences[0][0].Y, -8) && Near(body.Influences[1][0].Y, -8) && Near(body.Influences[2][0].Y, 8) && Near(body.Influences[3][0].Y, 8),
            "P2C1-06", "body mesh：V=4/2tri、path cloak_alt；顶点 Y 取反恢复 hero_fx 局部点 (-8,-8),(8,-8),(8,8),(-8,8)", "");
        RegionAttachmentData? badge = GetRegion(data.DefaultSkin, "badge", "badge");
        RegionAttachmentData? tag = GetRegion(data.DefaultSkin, "tag", "tag");
        Check(badge != null && Near(badge.X, 10) && Near(badge.Y, 0) && Near(badge.Width, 16) && Near(badge.Height, 16) && tag != null && Near(tag.Width, 8) && Near(tag.Height, 8),
            "P2C1-07", "region badge 16x16 center(10,0)、tag 8x8", "");

        PointAttachmentData? pointData = null;
        if (data.DefaultSkin != null && data.DefaultSkin.TryGetAttachmentData("fx_point", "marker", out AttachmentData pa) && pa is PointAttachmentData pd) pointData = pd;
        Check(pointData != null && Near(pointData.X, 10) && Near(pointData.Y, -4) && Near(pointData.Rotation, Deg(15)) && pointData.Path == "marker",
            "P2C1-08", "point 附件 marker：x10、y 4→-4、rotation -15→15、path 缺省=marker；color 缺省白", $"y={pointData?.Y} rot={pointData?.Rotation}");
        BoundingBoxAttachmentData? bboxData = null;
        if (data.DefaultSkin != null && data.DefaultSkin.TryGetAttachmentData("fx_hit", "hitbox", out AttachmentData ba) && ba is BoundingBoxAttachmentData bd) bboxData = bd;
        Check(bboxData != null && bboxData.VertexCount == 4 && Near(bboxData.Vertices[0].X, -8) && Near(bboxData.Vertices[0].Y, -8) && Near(bboxData.Vertices[1].X, 8) && Near(bboxData.Vertices[1].Y, -8) && Near(bboxData.Vertices[2].X, 8) && Near(bboxData.Vertices[2].Y, 8) && Near(bboxData.Vertices[3].X, -8) && Near(bboxData.Vertices[3].Y, 8) && bboxData.Path == "hitbox",
            "P2C1-09", "boundingbox hitbox：Spine 扁平 8 数字 → 4 个 {x,y}（-8,-8……），Y 取反；vertexCount 不进 Stone JSON", $"V={bboxData?.VertexCount}");

        if (!data.TryGetAnimation("fx", out AnimationData fx)) { Check(false, "P2C1-10", "动画 fx 存在", "missing"); return; }
        Check(Near(fx.Duration, 1.0) && fx.Timelines.Count == 6 && fx.KeyframeCount == 18 && fx.SlotColorTimelineCount == 3 && fx.InheritTimelineCount == 1 && fx.DeformTimelineCount == 1 && fx.DrawOrderTimelineCount == 1 && fx.BoneTimelineCount == 0 && fx.AttachmentTimelineCount == 0 && fx.EventTimeline == null,
            "P2C1-10", "fx 计数：duration 1.0、Timelines 6、Keyframes 18、color 3 / inherit 1 / deform 1 / drawOrder 1 / bone 0 / attachment 0 / event null",
            $"dur={fx.Duration} tl={fx.Timelines.Count} keys={fx.KeyframeCount} color={fx.SlotColorTimelineCount} inh={fx.InheritTimelineCount} def={fx.DeformTimelineCount} draw={fx.DrawOrderTimelineCount}");

        SlotColorTimeline? rgbaTl = fx.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.Kind == SlotColorKind.Rgba);
        SlotColorTimeline? rgbTl = fx.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.Kind == SlotColorKind.Rgb);
        SlotColorTimeline? alphaTl = fx.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.Kind == SlotColorKind.Alpha);
        bool colorsEval = rgbaTl != null && rgbTl != null && alphaTl != null
            && rgbaTl.SlotIndex == data.FindSlotIndex("badge") && rgbTl.SlotIndex == data.FindSlotIndex("tag") && alphaTl.SlotIndex == data.FindSlotIndex("tag")
            && Near(rgbaTl.Evaluate(0)[0], 1) && Near(rgbaTl.Evaluate(0.25)[0], 0.5) && Near(rgbaTl.Evaluate(0.25)[1], 0.5) && Near(rgbaTl.Evaluate(0.5)[1], 1) && Near(rgbaTl.Evaluate(1)[2], 1)
            && Near(rgbTl.Evaluate(0.25)[1], 0.5) && Near(rgbTl.KeyframeCount, 3) && Near(alphaTl.Evaluate(0.25)[0], 0.75) && Near(alphaTl.Evaluate(0.5)[0], 0.5);
        Check(colorsEval, "P2C1-11", "槽颜色时间轴：rgba(badge)/rgb(tag)/alpha(tag)；值原样透传，0.25 处 0.5/0.5 与 alpha 0.75", "");

        InheritTimeline? inhTl = fx.Timelines.OfType<InheritTimeline>().FirstOrDefault();
        Check(inhTl != null && inhTl.BoneIndex == data.FindBoneIndex("pivot") && inhTl.KeyframeCount == 3 && inhTl.Evaluate(0.5, InheritMode.Normal) == InheritMode.NoScale && inhTl.Evaluate(0.25, InheritMode.Normal) == InheritMode.Normal && inhTl.Evaluate(1.0, InheritMode.Normal) == InheritMode.Normal,
            "P2C1-12", "inherit 时间轴：pivot 0 normal → 0.5 noScale → 1 normal；离散取值", "");
        DeformTimeline? defTl = fx.Timelines.OfType<DeformTimeline>().FirstOrDefault();
        float[] defHalf = defTl?.EvaluateOffsets(0.5) ?? Array.Empty<float>();
        float[] defPre = defTl?.EvaluateOffsets(-0.1) ?? Array.Empty<float>();
        Check(defTl != null && defTl.SlotIndex == data.FindSlotIndex("body") && defTl.AttachmentKey == "body" && defTl.VertexCount == 4 && defTl.KeyframeCount == 3
              && defHalf.SequenceEqual(new[] { 4f, 0f, 4f, 0f, 0f, 6f, 0f, 6f }) && defPre.SequenceEqual(new[] { 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }),
            "P2C1-13", "deform：Spine skin.slot.attachment 对象 → deform 条目（body/body/V4）；dy 取反 [4,0,4,0,0,6,0,6]；t<首帧全 0", string.Join(",", defHalf));
        DrawOrderTimeline? drawTl = fx.Timelines.OfType<DrawOrderTimeline>().FirstOrDefault();
        IReadOnlyList<DrawOrderOffset>? dHalf = drawTl?.EvaluateOffsets(0.5);
        Check(drawTl != null && drawTl.KeyframeCount == 3 && drawTl.Times.SequenceEqual(new[] { 0d, 0.5d, 1d }) && dHalf != null && dHalf.Count == 2 && dHalf[0].SlotIndex == data.FindSlotIndex("body") && dHalf[0].Offset == 2 && dHalf[1].SlotIndex == data.FindSlotIndex("tag") && dHalf[1].Offset == -2
              && drawTl.EvaluateOffsets(0) == null && drawTl.EvaluateOffsets(1.0) == null,
            "P2C1-14", "drawOrder：3 keys；0.5 offsets [body+2, tag-2]；0/1 无 offsets→setup（Evaluates null）", "");

        // ---- 运行时采样（t=0/.25/.5/.75/1）：验证映射后的数据在真实 Skeleton+state 上复现 hero_fx README 的表 ----
        var sk = new Skeleton(data);
        var state = new SkeletalAnimationState(data);
        state.SetAnimation("fx", loop: false);
        double[] times = { 0d, 0.25d, 0.5d, 0.75d, 1.0d };
        string[] inheritExp = { "Normal", "Normal", "NoScale", "NoScale", "Normal" };
        string[] drawExp = { "body,badge,tag,fx_point,fx_hit", "body,badge,tag,fx_point,fx_hit", "tag,badge,body,fx_point,fx_hit", "tag,badge,body,fx_point,fx_hit", "body,badge,tag,fx_point,fx_hit" };
        (int R, int G, int B, int A)[] badgeExp = { (255, 0, 0, 255), (128, 128, 0, 255), (0, 255, 0, 255), (0, 128, 128, 255), (0, 0, 255, 255) };
        (int R, int G, int B, int A)[] tagExp = { (255, 0, 0, 255), (128, 128, 0, 191), (0, 255, 0, 128), (0, 128, 128, 191), (0, 0, 255, 255) };
        float[]?[] deformExp = { null, new float[] { 2, 0, 2, 0, 0, 3, 0, 3 }, new float[] { 4, 0, 4, 0, 0, 6, 0, 6 }, new float[] { 2, 0, 2, 0, 0, 3, 0, 3 }, null };
        (double X, double Y, double Rot)[] tipExp = { (90.1776, 62.1783, 35.3724), (90.1776, 62.1783, 35.3724), (82.2889, 56.5778, 35.3724), (82.2889, 56.5778, 35.3724), (90.1776, 62.1783, 35.3724) };
        (double X, double Y, double Rot)[] pointExp = { (104.7541, 68.5591, 50.3724), (104.7541, 68.5591, 50.3724), (92.7585, 59.1050, 50.3724), (92.7585, 59.1050, 50.3724), (104.7541, 68.5591, 50.3724) };
        (double X, double Y)[][] bodyExp =
        {
            new[] { (85.4549, 50.8905), (104.8124, 64.6331), (94.9004, 73.4660), (75.5429, 59.7234) },
            new[] { (87.8746, 52.6083), (107.2321, 66.3509), (93.0419, 75.1222), (73.6844, 61.3796) },
            new[] { (83.6584, 47.7390), (96.7049, 57.0012), (80.7077, 72.6246), (67.6612, 63.3624) },
            new[] { (82.0276, 46.5812), (95.0741, 55.8434), (82.4444, 70.1783), (69.3979, 60.9161) },
            new[] { (85.4549, 50.8905), (104.8124, 64.6331), (94.9004, 73.4660), (75.5429, 59.7234) },
        };
        (double X, double Y)[] bboxNoScale = { (80.3967, 45.4234), (93.4433, 54.6856), (84.1811, 67.7321), (71.1345, 58.4699) };

        bool tipOk = true, colorOk = true, inhOk = true, defOk = true, drawOk = true, pointOk = true, bodyOk = true, bboxOk = true;
        string tipDetail = "", colorDetail = "", inhDetail = "", defDetail = "", drawDetail = "", pointDetail = "", bodyDetail = "", bboxDetail = "";
        int bodySlot = data.FindSlotIndex("body"); int fxHitSlot = data.FindSlotIndex("fx_hit");
        var world = new Vector2[4];
        for (int k = 0; k < times.Length; k++)
        {
            state.Seek(times[k]);
            state.Apply(sk);
            sk.UpdateWorldTransform();

            Bone tip = sk.FindBone("tip")!;
            Vector2 tp = tip.WorldPosition; double tr = tip.WorldRotation * 180d / Math.PI;
            if (!(Near(tp.X, tipExp[k].X, 0.05) && Near(tp.Y, tipExp[k].Y, 0.05) && Near(tr, tipExp[k].Rot, 0.02))) { tipOk = false; tipDetail += $"t={times[k]}:({tp.X:F4},{tp.Y:F4},{tr:F4}) "; }

            StoneEngine.Skeletal.Slot bs = sk.FindSlot("badge")!; StoneEngine.Skeletal.Slot ts = sk.FindSlot("tag")!;
            if (!(bs.Color.R == badgeExp[k].R && bs.Color.G == badgeExp[k].G && bs.Color.B == badgeExp[k].B && bs.Color.A == badgeExp[k].A
                  && ts.Color.R == tagExp[k].R && ts.Color.G == tagExp[k].G && ts.Color.B == tagExp[k].B && ts.Color.A == tagExp[k].A))
            { colorOk = false; colorDetail += $"t={times[k]}: badge=({bs.Color.R},{bs.Color.G},{bs.Color.B},{bs.Color.A}) tag=({ts.Color.R},{ts.Color.G},{ts.Color.B},{ts.Color.A}) "; }

            string inh = sk.FindBone("pivot")!.Inherit.ToString();
            if (inh != inheritExp[k]) { inhOk = false; inhDetail += $"t={times[k]}:{inh} "; }

            float[]? off = sk.GetDeformOffsets(bodySlot, "body");
            bool defKeyOk = deformExp[k] == null ? off == null : (off != null && off.Length == 8 && off.SequenceEqual(deformExp[k]!));
            if (!defKeyOk) { defOk = false; defDetail += $"t={times[k]}:{(off == null ? "null" : string.Join(",", off))} "; }

            string draw = string.Join(",", sk.DrawOrder.Select(s => s.Name));
            if (draw != drawExp[k]) { drawOk = false; drawDetail += $"t={times[k]}:{draw} "; }

            PointAttachment? point = sk.FindSlot("fx_point")!.Point;
            if (point == null) { pointOk = false; pointDetail += $"t={times[k]}:null "; }
            else
            {
                Vector2 pw = point.ToWorld(sk.FindSlot("fx_point")!); double pr = point.WorldRotation(sk.FindSlot("fx_point")!) * 180d / Math.PI;
                if (!(Near(pw.X, pointExp[k].X, 0.05) && Near(pw.Y, pointExp[k].Y, 0.05) && Near(pr, pointExp[k].Rot, 0.02))) { pointOk = false; pointDetail += $"t={times[k]}:({pw.X:F4},{pw.Y:F4},{pr:F4}) "; }
            }

            if (sk.ComputeWorldVertices(bodySlot, world))
            {
                for (int v = 0; v < 4; v++)
                    if (!(Near(world[v].X, bodyExp[k][v].X, 0.05) && Near(world[v].Y, bodyExp[k][v].Y, 0.05))) { bodyOk = false; bodyDetail += $"t={times[k]} v{v}:({world[v].X:F4},{world[v].Y:F4}) "; }
            }
            else { bodyOk = false; bodyDetail += $"t={times[k]}:ComputeWorldVertices=false "; }

            if (k == 0 || k == 2)
            {
                var bbBuf = new Vector2[4];
                bool bboxComputed = sk.ComputeWorldVertices(fxHitSlot, bbBuf);
                (double X, double Y)[] bexp = k == 0 ? bodyExp[0] : bboxNoScale;
                for (int v = 0; v < 4; v++)
                    if (!bboxComputed || !(Near(bbBuf[v].X, bexp[v].X, 0.05) && Near(bbBuf[v].Y, bexp[v].Y, 0.05))) { bboxOk = false; bboxDetail += $"t={times[k]} v{v}:({bbBuf[v].X:F4},{bbBuf[v].Y:F4}) computed={bboxComputed} "; }
            }
        }

        Check(tipOk, "P2C1-15", "运行时 tip 世界：normal (90.1776,62.1783) rW35.3724° / noScale (82.2889,56.5778) rW35.3724°（inherit 时间轴生效，2026-12-21 NoScale 修正）", tipDetail);
        Check(colorOk, "P2C1-16", "运行时槽颜色字节（t=0/.25/.5/.75/1）：badge/tag 与 hero_fx README 表逐项一致（含 0.5→128、0.75→191 字节公式）", colorDetail);
        Check(inhOk, "P2C1-17", "运行时 Bone.Inherit：0/.25 normal、.5/.75 noScale、1 normal", inhDetail);
        Check(defOk, "P2C1-18", "运行时 deform：t0/t1 无偏移(null)，.25/.75=[2,0,2,0,0,3,0,3]，.5=[4,0,4,0,0,6,0,6]", defDetail);
        Check(drawOk, "P2C1-19", "运行时 DrawOrder：.5/.75 = [tag,badge,body,fx_point,fx_hit]，其余 setup 序", drawDetail);
        Check(pointOk, "P2C1-20", "运行时 point marker：normal ToWorld (104.7541,68.5591) rot 50.3724° / noScale (92.7585,59.1050) rot 50.3724°", pointDetail);
        Check(bodyOk, "P2C1-21", "运行时 body mesh 世界顶点 5 个时刻（inherit×deform×tip 世界耦合）与 hero_fx README 表一致（±0.05px）", bodyDetail);
        Check(bboxOk, "P2C1-22", "运行时 boundingbox hitbox 世界顶点：t0 normal 与 .5 noScale 与 README 表一致；ComputeWorldVertices 对 bbox 返回 true", bboxDetail);
    }

    // ------------------------------------------------------------------------------------------
    // Fixture 6: hero_top_spine4.2.json —— P3a-1：slot.dark + rgb2/rgba2（DarkColor）+ 四 blend
    // ------------------------------------------------------------------------------------------

    private static void TestTop(string dir)
    {
        string text = ReadFixture(dir, "hero_top_spine4.2.json");
        SpineImportResult result = SpineJsonImporter.Convert(text, "hero_top_spine4.2.json", "Characters/hero_top", "Characters/hero_top.atlas");
        Check(result.Success, "TOP-01", "P3a-1 夹具转换成功且无 Error", "errors=" + result.Report.ErrorCount);
        Check(result.SkelJson != null, "TOP-02", "产出 .skel JSON", "");
        if (result.SkelJson == null) return;
        CompareGolden(dir, "hero_top_spine4.2.skel", result.SkelJson, "TOP-GOLDEN");
        SkeletonData data = SkeletonJsonReader.Parse(result.SkelJson, "golden/hero_top_spine4.2.skel", "Characters/hero_top");

        Check(data.Slots.Count == 5 && data.Bones.Count == 1 && data.Skins.Count == 1 && data.Animations.Count == 1, "TOP-03", "结构：5 slot / 1 骨 / 1 skin / 1 动画", $"slots={data.Slots.Count}");
        SkeletalBlendMode[] expBlend = { SkeletalBlendMode.Normal, SkeletalBlendMode.Normal, SkeletalBlendMode.Additive, SkeletalBlendMode.Multiply, SkeletalBlendMode.Screen };
        bool blendOk = true; string blendDetail = "";
        for (int i = 0; i < expBlend.Length; i++)
        {
            if (i >= data.Slots.Count || data.Slots[i].Blend != expBlend[i]) { blendOk = false; blendDetail += $"slots[{i}]={data.Slots[i].Blend} "; }
        }
        Check(blendOk, "TOP-04", "四 blend 映射：body/badge=Normal、add=Additive、mul=Multiply、scr=Screen", blendDetail);
        Check(result.SkelJson.Contains("\"blend\": \"additive\"") && result.SkelJson.Contains("\"blend\": \"multiply\"") && result.SkelJson.Contains("\"blend\": \"screen\"") && !result.SkelJson.Contains("\"blend\": \"normal\""),
            "TOP-05", "blend 输出：非 normal 写出 additive/multiply/screen；normal（默认）不写出", "");

        Check(data.Slots[0].Color.R == 255 && data.Slots[0].Color.G == 255 && data.Slots[0].Color.B == 255 && data.Slots[0].Color.A == 255
              && data.Slots[0].DarkColor.R == 255 && data.Slots[0].DarkColor.G == 128 && data.Slots[0].DarkColor.B == 64 && data.Slots[0].DarkColor.A == 255
              && data.Slots[1].Color.R == 128 && data.Slots[1].Color.G == 255 && data.Slots[1].Color.B == 255 && data.Slots[1].Color.A == 255
              && data.Slots[1].DarkColor.R == 255 && data.Slots[1].DarkColor.G == 255 && data.Slots[1].DarkColor.B == 255 && data.Slots[1].DarkColor.A == 255
              && data.Slots[2].Color.R == 255 && data.Slots[2].Color.G == 128 && data.Slots[2].Color.B == 0 && data.Slots[2].Color.A == 255
              && data.Slots[2].DarkColor.R == 128 && data.Slots[2].DarkColor.G == 64 && data.Slots[2].DarkColor.B == 192 && data.Slots[2].DarkColor.A == 255
              && data.Slots[3].DarkColor.R == 255 && data.Slots[4].DarkColor.R == 255,
            "TOP-06", "slot.dark 解析/归一化：body ff8040ff；badge 白；add 6 位 FF8000→ff8000ff、8040C0→8040c0ff；缺省 dark=白",
            $"bodyDark=({data.Slots[0].DarkColor.R},{data.Slots[0].DarkColor.G},{data.Slots[0].DarkColor.B},{data.Slots[0].DarkColor.A}) add=({data.Slots[2].Color.R},{data.Slots[2].Color.G},{data.Slots[2].Color.B}) addDark=({data.Slots[2].DarkColor.R},{data.Slots[2].DarkColor.G},{data.Slots[2].DarkColor.B})");

        if (!data.TryGetAnimation("top", out AnimationData top)) { Check(false, "TOP-07", "动画 top 存在", "missing"); return; }
        Check(Near(top.Duration, 1.0) && top.Timelines.Count == 5 && top.SlotColorTimelineCount == 5 && top.BoneTimelineCount == 0 && top.InheritTimelineCount == 0 && top.DeformTimelineCount == 0 && top.DrawOrderTimelineCount == 0,
            "TOP-07", "top：duration 1.0、Timelines 5、SlotColorTimelineCount 5（body rgba2/rgb/alpha + badge rgba/rgb2）、其余计数 0",
            $"dur={top.Duration} tl={top.Timelines.Count} color={top.SlotColorTimelineCount} bone={top.BoneTimelineCount}");

        int bodySlot = data.FindSlotIndex("body"); int badgeSlot = data.FindSlotIndex("badge");
        SlotColorTimeline? bodyRgba2 = top.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.SlotIndex == bodySlot && t.Kind == SlotColorKind.Rgba2);
        SlotColorTimeline? bodyRgb = top.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.SlotIndex == bodySlot && t.Kind == SlotColorKind.Rgb);
        SlotColorTimeline? bodyAlpha = top.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.SlotIndex == bodySlot && t.Kind == SlotColorKind.Alpha);
        SlotColorTimeline? badgeRgba = top.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.SlotIndex == badgeSlot && t.Kind == SlotColorKind.Rgba);
        SlotColorTimeline? badgeRgb2 = top.Timelines.OfType<SlotColorTimeline>().FirstOrDefault(t => t.SlotIndex == badgeSlot && t.Kind == SlotColorKind.Rgb2);
        float[] ba2 = bodyRgba2?.Evaluate(0.25) ?? Array.Empty<float>();
        float[] brgb = bodyRgb?.Evaluate(0.25) ?? Array.Empty<float>();
        float[] balpha = bodyAlpha?.Evaluate(0.25) ?? Array.Empty<float>();
        float[] brgba = badgeRgba?.Evaluate(0.25) ?? Array.Empty<float>();
        float[] brgb2 = badgeRgb2?.Evaluate(0.25) ?? Array.Empty<float>();
        Check(bodyRgba2 != null && bodyRgb != null && bodyAlpha != null && badgeRgba != null && badgeRgb2 != null
              && ba2.Length == 4 && Near(ba2[0], 0.5) && Near(ba2[1], 0.25) && Near(ba2[2], 0.625) && Near(ba2[3], 1)
              && brgb.Length == 3 && Near(brgb[0], 0.5) && Near(brgb[1], 1) && Near(brgb[2], 0.5)
              && balpha.Length == 1 && Near(balpha[0], 0.75)
              && brgba.Length == 4 && Near(brgba[0], 1) && Near(brgba[1], 1) && Near(brgba[2], 0.5) && Near(brgba[3], 1)
              && brgb2.Length == 3 && Near(brgb2[0], 0.5) && Near(brgb2[1], 0.5) && Near(brgb2[2], 1),
            "TOP-08", "槽时间轴求值 t=.25：body rgba2=[.5,.25,.625,1] / rgb=[.5,1,.5] / alpha=.75；badge rgba=[1,1,.5,1] / rgb2=[.5,.5,1]",
            $"ba2=[{string.Join(",", ba2)}] brgb=[{string.Join(",", brgb)}] brgb2=[{string.Join(",", brgb2)}]");

        // 运行时采样：light 的 rgba/rgb/alpha 与 dark 的 rgb2/rgba2 共存，分别写 Slot.Color / Slot.DarkColor。
        var sk = new Skeleton(data);
        var state = new SkeletalAnimationState(data);
        state.SetAnimation("top", loop: false);
        double[] times = { 0d, 0.25d, 0.5d, 0.75d, 1.0d };
        (int R, int G, int B, int A)[] bodyLight = { (255, 255, 255, 255), (128, 255, 128, 191), (0, 255, 0, 128), (128, 255, 128, 191), (255, 255, 255, 255) };
        (int R, int G, int B, int A)[] bodyDark = { (255, 128, 64, 255), (128, 64, 159, 255), (0, 0, 255, 255), (128, 64, 159, 255), (255, 128, 64, 255) };
        (int R, int G, int B, int A)[] badgeLight = { (255, 255, 255, 255), (255, 255, 128, 255), (255, 255, 0, 255), (255, 255, 128, 255), (255, 255, 255, 255) };
        (int R, int G, int B, int A)[] badgeDark = { (255, 255, 255, 255), (128, 128, 255, 255), (0, 0, 255, 255), (128, 128, 255, 255), (255, 255, 255, 255) };
        bool lightOk = true, darkOk = true, otherOk = true; string lightDetail = "", darkDetail = "", otherDetail = "";
        for (int k = 0; k < times.Length; k++)
        {
            state.Seek(times[k]);
            state.Apply(sk);
            sk.UpdateWorldTransform();
            Color bc = sk.FindSlot("body")!.Color; Color bd = sk.FindSlot("body")!.DarkColor;
            Color gc = sk.FindSlot("badge")!.Color; Color gd = sk.FindSlot("badge")!.DarkColor;
            if (!(bc.R == bodyLight[k].R && bc.G == bodyLight[k].G && bc.B == bodyLight[k].B && bc.A == bodyLight[k].A && gc.R == badgeLight[k].R && gc.G == badgeLight[k].G && gc.B == badgeLight[k].B && gc.A == badgeLight[k].A))
            { lightOk = false; lightDetail += $"t={times[k]}: body=({bc.R},{bc.G},{bc.B},{bc.A}) badge=({gc.R},{gc.G},{gc.B},{gc.A}) "; }
            if (!(bd.R == bodyDark[k].R && bd.G == bodyDark[k].G && bd.B == bodyDark[k].B && bd.A == bodyDark[k].A && gd.R == badgeDark[k].R && gd.G == badgeDark[k].G && gd.B == badgeDark[k].B && gd.A == badgeDark[k].A))
            { darkOk = false; darkDetail += $"t={times[k]}: body=({bd.R},{bd.G},{bd.B},{bd.A}) badge=({gd.R},{gd.G},{gd.B},{gd.A}) "; }
            Color ac = sk.FindSlot("add")!.Color; Color ad = sk.FindSlot("add")!.DarkColor;
            Color mc = sk.FindSlot("mul")!.Color; Color md = sk.FindSlot("mul")!.DarkColor;
            Color sc = sk.FindSlot("scr")!.Color; Color sd = sk.FindSlot("scr")!.DarkColor;
            if (!(ac.R == 255 && ac.G == 128 && ac.B == 0 && ac.A == 255 && ad.R == 128 && ad.G == 64 && ad.B == 192 && ad.A == 255 && mc.R == 255 && mc.G == 255 && mc.B == 255 && mc.A == 255 && md.R == 255 && md.A == 255 && sc.R == 255 && sc.A == 255 && sd.R == 255 && sd.A == 255))
            { otherOk = false; otherDetail += $"t={times[k]}: add=({ac.R},{ac.G},{ac.B},{ac.A})/dark=({ad.R},{ad.G},{ad.B},{ad.A}) mul=({mc.R},{mc.G},{mc.B},{mc.A}) "; }
        }
        Check(lightOk, "TOP-09", "运行时 light 颜色：body rgb+alpha 与 badge rgba（与 dark 时间轴共存）5 个时刻字节=表", lightDetail);
        Check(darkOk, "TOP-10", "运行时 DarkColor：body rgba2 与 badge rgb2（仅 RGB，A 保持=255）5 个时刻字节=表", darkDetail);
        Check(otherOk, "TOP-11", "运行时 add/mul/scr 槽颜色/暗色保持 setup（add color ff8000ff dark 8040c0ff；mul/scr 默认白）", otherDetail);

        sk.SetToSetupPose();
        Color rb = sk.FindSlot("body")!.Color; Color rbd = sk.FindSlot("body")!.DarkColor; Color rg = sk.FindSlot("badge")!.Color; Color rgd = sk.FindSlot("badge")!.DarkColor;
        Check(rb.R == 255 && rb.G == 255 && rb.B == 255 && rb.A == 255 && rbd.R == 255 && rbd.G == 128 && rbd.B == 64 && rbd.A == 255 && rg.R == 128 && rg.G == 255 && rg.B == 255 && rg.A == 255 && rgd.R == 255 && rgd.G == 255 && rgd.B == 255 && rgd.A == 255,
            "TOP-12", "SetToSetupPose 复位 Slot.Color 与 Slot.DarkColor 到 setup（body dark=ff8040ff；badge color=80ffffff/dark=白）", "");

        // 双色通道互斥：rgba2 + rgb2 同 slot 同动画 → Reader DUPLICATE_CHANNEL；本工具透传后由输出校验报错。
        string dup = "{\"skeleton\":{\"spine\":\"4.2.43\",\"width\":8,\"height\":8},\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"a\"}],\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"a\":{\"type\":\"region\",\"width\":8,\"height\":8}}}}],\"animations\":{\"an\":{\"slots\":{\"s\":{\"rgba2\":[{\"time\":0,\"value\":[1,1,1,1]}],\"rgb2\":[{\"time\":0,\"value\":[1,1,1]}]}}}}}";
        SpineImportResult dupRes = SpineJsonImporter.Convert(dup, "dup.json", "Characters/dup", "Characters/dup.atlas");
        Check(!dupRes.Success && dupRes.SkelJson == null && dupRes.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "DUPLICATE_CHANNEL" && i.Path.Contains("animations.an.slots.s")),
            "TOP-13", "rgba2 与 rgb2 同 slot 同动画 → 输出校验报 DUPLICATE_CHANNEL（不产出）；light 与 dark 通道彼此独立", "errors=" + dupRes.Report.ErrorCount);
    }

    private static bool MixIs(Skeleton sk, string name, ConstraintMixChannel ch, double expected)
        => sk.TryGetConstraint(name, out ConstraintInstance ci) && Near(ci.GetEffectiveMix(ch), expected, 1e-4);

    // ------------------------------------------------------------------------------------------
    // Fixture 7: hero_mix_spine4.3.json —— P3a-2b：约束 mix 时间轴（generic constraints + Spine 原生段）+ path/physics 约束
    // ------------------------------------------------------------------------------------------

    private static void TestMix(string dir)
    {
        string text = ReadFixture(dir, "hero_mix_spine4.3.json");
        SpineImportResult result = SpineJsonImporter.Convert(text, "hero_mix_spine4.3.json", "Characters/hero_mix", "Characters/hero_mix.atlas");
        Check(result.Success, "MIX-01", "P3a-2b 复合夹具转换成功且无 Error", "errors=" + result.Report.ErrorCount);
        Check(result.SkelJson != null, "MIX-02", "产出 .skel JSON", "");
        if (result.SkelJson == null) return;
        CompareGolden(dir, "hero_mix_spine4.3.skel", result.SkelJson, "MIX-GOLDEN");
        SkeletonData data = SkeletonJsonReader.Parse(result.SkelJson, "golden/hero_mix_spine4.3.skel", "Characters/hero_mix");

        Check(data.Bones.Count == 12 && data.Slots.Count == 2 && data.Skins.Count == 1 && data.DefaultSkin?.AttachmentCount == 2 && data.Constraints.Count == 5
              && data.Constraints.Select(c => c.Type).SequenceEqual(new[] { ConstraintType.Ik, ConstraintType.Transform, ConstraintType.Path, ConstraintType.Physics, ConstraintType.Physics })
              && data.Constraints.Select(c => c.Name).SequenceEqual(new[] { "ik_leg", "xf_follow", "path_main", "phy_sway", "phy_tail" }),
            "MIX-03", "结构：12 骨 / 2 slot / 2 附件（region+path）/ 5 约束（ik, transform, path, physics×2，文件序）",
            $"bones={data.Bones.Count} slots={data.Slots.Count} constraints={data.Constraints.Count}");
        Check(data.RequiredAtlasRegions.SequenceEqual(new[] { "body" }), "MIX-04", "RequiredAtlasRegions=[body]；path 附件不进图集", string.Join(",", data.RequiredAtlasRegions));

        PathAttachmentData? pathAtt = null;
        if (data.DefaultSkin != null && data.DefaultSkin.TryGetAttachmentData("track", "track", out AttachmentData anyAtt) && anyAtt is PathAttachmentData pad) pathAtt = pad;
        Check(pathAtt != null && pathAtt.ControlPointCount == 7 && !pathAtt.Closed && pathAtt.ConstantSpeed
              && Near(pathAtt.Vertices[0].X, 0) && Near(pathAtt.Vertices[0].Y, 0) && Near(pathAtt.Vertices[1].X, 20) && Near(pathAtt.Vertices[1].Y, 40) && Near(pathAtt.Vertices[3].X, 80) && Near(pathAtt.Vertices[3].Y, 0) && Near(pathAtt.Vertices[6].X, 140) && Near(pathAtt.Vertices[6].Y, 40),
            "MIX-05", "path 附件：Spine 扁平 vertices（7 点/2 段）+ constantSpeed=true → Stone [{x,y}]（Y 取反）+ constantSpeed；closed 缺省 false", $"points={pathAtt?.ControlPointCount}");

        PathConstraintData? pc = data.Constraints[2] as PathConstraintData;
        Check(pc != null && pc.Order == 30 && pc.BoneNames.SequenceEqual(new[] { "b0", "b1", "b2" }) && pc.TargetSlotName == "track" && pc.PositionMode == PathPositionMode.Percent && pc.SpacingMode == PathSpacingMode.Length && pc.RotateMode == PathRotateMode.Tangent
              && Near(pc.Rotation, 0) && Near(pc.Position, 0) && Near(pc.Spacing, 24) && Near(pc.RotateMix, 1) && Near(pc.TranslateMix, 1),
            "MIX-06", "path 约束 path_main：bones b0/b1/b2 → target slot track；percent/length/tangent；spacing 24；mixes 1", "");

        PhysicsConstraintData? ph0 = data.Constraints[3] as PhysicsConstraintData;
        PhysicsConstraintData? ph1 = data.Constraints[4] as PhysicsConstraintData;
        Check(ph0 != null && ph0.BoneName == "phy" && ph0.Order == 40 && ph0.X && !ph0.Y && ph0.Rotate && !ph0.ScaleX && !ph0.ShearX
              && Near(ph0.Strength, 100) && Near(ph0.Damping, 1) && Near(ph0.Inertia, 1) && Near(ph0.Mass, 1) && Near(ph0.Mix, 1) && Near(ph0.Limit, 5000)
              && Near(ph0.GravityX, 40) && Near(ph0.GravityY, 0) && Near(ph0.WindX, -10) && Near(ph0.WindY, 0),
            "MIX-07", "Spine 4.2 physics → Stone §17（phy_sway）：x=1/rotate=1→bool 开关；strength100,damping1,inertia1,mass1,mix1,limit5000（Spine 默认补齐）；gravity 40/wind -10 标量→[40,0]/[-10,0]", "");
        Check(ph1 != null && ph1.BoneName == "tail" && ph1.Order == 50 && ph1.X && ph1.Y && ph1.Rotate && ph1.ScaleX && ph1.ShearX
              && Near(ph1.Strength, 50) && Near(ph1.Damping, 8) && Near(ph1.Inertia, 0.5) && Near(ph1.Mass, 2) && Near(ph1.Mix, 0.5) && Near(ph1.Limit, 100)
              && Near(ph1.GravityX, 20) && Near(ph1.GravityY, 10) && Near(ph1.WindX, -5) && Near(ph1.WindY, 0),
            "MIX-08", "physics（phy_tail）：五通道全开；strength50/damping8/inertia.5/mass2/mix.5/limit100；数组 gravity [20,-10]→[20,10]（Y 镜像）；wind -5→[-5,0]", "");

        if (!data.TryGetAnimation("timeline", out AnimationData timeline) || !data.TryGetAnimation("native", out AnimationData native)) { Check(false, "MIX-09", "动画 timeline/native 存在", "missing"); return; }
        Check(Near(timeline.Duration, 1.0) && timeline.Timelines.Count == 9 && timeline.ConstraintTimelineCount == 9 && timeline.KeyframeCount == 27 && timeline.BoneTimelineCount == 0 && timeline.SlotColorTimelineCount == 0
              && Near(native.Duration, 1.0) && native.Timelines.Count == 8 && native.ConstraintTimelineCount == 8 && native.KeyframeCount == 24 && native.BoneTimelineCount == 0,
            "MIX-09", "动画计数：timeline 9 条/27 key；native 8 条/24 key（ConstraintTimelineCount 各 9/8；duration 1.0）",
            $"timeline={timeline.Timelines.Count}/{timeline.KeyframeCount} native={native.Timelines.Count}/{native.KeyframeCount}");

        ConstraintMixTimeline? FindMix(AnimationData a, string nm, ConstraintMixChannel ch) => a.Timelines.OfType<ConstraintMixTimeline>().FirstOrDefault(t => t.ConstraintName == nm && t.Channel == ch);
        ConstraintMixTimeline? tik = FindMix(timeline, "ik_leg", ConstraintMixChannel.Mix);
        ConstraintMixTimeline? txr = FindMix(timeline, "xf_follow", ConstraintMixChannel.RotateMix);
        ConstraintMixTimeline? txt = FindMix(timeline, "xf_follow", ConstraintMixChannel.TranslateMix);
        ConstraintMixTimeline? txs = FindMix(timeline, "xf_follow", ConstraintMixChannel.ScaleMix);
        ConstraintMixTimeline? txh = FindMix(timeline, "xf_follow", ConstraintMixChannel.ShearMix);
        ConstraintMixTimeline? tpr = FindMix(timeline, "path_main", ConstraintMixChannel.RotateMix);
        ConstraintMixTimeline? tpt = FindMix(timeline, "path_main", ConstraintMixChannel.TranslateMix);
        ConstraintMixTimeline? tps = FindMix(timeline, "phy_sway", ConstraintMixChannel.Mix);
        ConstraintMixTimeline? tptail = FindMix(timeline, "phy_tail", ConstraintMixChannel.Mix);
        Check(tik != null && txr != null && txt != null && txs != null && txh != null && tpr != null && tpt != null && tps != null && tptail != null
              && tik.ConstraintIndex == 0 && txr.ConstraintIndex == 1 && tpr.ConstraintIndex == 2 && tps.ConstraintIndex == 3 && tptail.ConstraintIndex == 4,
            "MIX-10", "generic constraints：9 条通道时间轴全部解析（ik.mix；transform 4 mix；path 2 mix；physics mix×2），ConstraintIndex=文件序", "");
        bool tvOk = tik!.Values.SequenceEqual(new[] { 0f, 1f, 0f }) && Near(tik.Evaluate(0.25), 0) && Near(tik.Evaluate(0.5), 1) && Near(tik.Evaluate(0.75), 0.5)
            && txr!.Values.SequenceEqual(new[] { 0.5f, 1f, 0.5f }) && txt!.Values.SequenceEqual(new[] { 1f, 0.25f, 1f }) && txs!.Values.SequenceEqual(new[] { 0.5f, 0.75f, 0.5f }) && txh!.Values.SequenceEqual(new[] { 0.25f, 1f, 0.25f })
            && tpr!.Values.SequenceEqual(new[] { 0f, 0.5f, 1f }) && tpt!.Values.SequenceEqual(new[] { 0.25f, 1f, 0.25f }) && tps!.Values.SequenceEqual(new[] { 1f, 0.5f, 1f }) && tptail!.Values.SequenceEqual(new[] { 0.5f, 1f, 0.5f });
        Check(tvOk, "MIX-11", "generic 时序值：ik mix [0,1,0]（首帧 stepped → .25=0/.5=1/.75=.5）；transform 4 通道/path 2 通道/physics 2 通道数值与输入一致", "");

        ConstraintMixTimeline? nik = FindMix(native, "ik_leg", ConstraintMixChannel.Mix);
        ConstraintMixTimeline? nxr = FindMix(native, "xf_follow", ConstraintMixChannel.RotateMix);
        ConstraintMixTimeline? nxt = FindMix(native, "xf_follow", ConstraintMixChannel.TranslateMix);
        ConstraintMixTimeline? nxs = FindMix(native, "xf_follow", ConstraintMixChannel.ScaleMix);
        ConstraintMixTimeline? nxh = FindMix(native, "xf_follow", ConstraintMixChannel.ShearMix);
        ConstraintMixTimeline? npr = FindMix(native, "path_main", ConstraintMixChannel.RotateMix);
        ConstraintMixTimeline? npt = FindMix(native, "path_main", ConstraintMixChannel.TranslateMix);
        ConstraintMixTimeline? nps = FindMix(native, "phy_sway", ConstraintMixChannel.Mix);
        Check(nik != null && nxr != null && nxt != null && nxs != null && nxh != null && npr != null && npt != null && nps != null
              && nik.Values.SequenceEqual(new[] { 0f, 1f, 0f })
              && nxr.Values.SequenceEqual(new[] { 0.5f, 1f, 0.5f }) && nxt.Values.SequenceEqual(new[] { 1f, 1f, 1f }) && nxs.Values.SequenceEqual(new[] { 0.5f, 1f, 0.5f }) && nxh.Values.SequenceEqual(new[] { 0.25f, 1f, 0.25f })
              && npr.Values.SequenceEqual(new[] { 0f, 0.5f, 1f }) && npt.Values.SequenceEqual(new[] { 0.25f, 1f, 0.25f }) && nps.Values.SequenceEqual(new[] { 1f, 0.5f, 1f }),
            "MIX-12", "Spine 原生段 → Stone：ik（数组,mix 字段）/transform（数组,4 mix；中间 key 缺省字段按 Spine 默认 1 补齐 → translateMix 恒 1）/path.mix（rotateMix/translateMix）/physics.mix（value）", "");

        // 运行时：状态机 Apply 后 ConstraintInstance 的有效 mix 读 override（IK/Transform/Path/Physics 求解器均读 GetEffectiveMix）。
        var sk = new Skeleton(data);
        var state = new SkeletalAnimationState(data);
        state.SetAnimation("timeline", loop: false);
        state.Seek(0.25); state.Apply(sk); sk.UpdateWorldTransform();
        bool rt25 = MixIs(sk, "ik_leg", ConstraintMixChannel.Mix, 0) && MixIs(sk, "xf_follow", ConstraintMixChannel.RotateMix, 0.75) && MixIs(sk, "xf_follow", ConstraintMixChannel.TranslateMix, 0.625) && MixIs(sk, "xf_follow", ConstraintMixChannel.ScaleMix, 0.625) && MixIs(sk, "xf_follow", ConstraintMixChannel.ShearMix, 0.625)
            && MixIs(sk, "path_main", ConstraintMixChannel.RotateMix, 0.25) && MixIs(sk, "path_main", ConstraintMixChannel.TranslateMix, 0.625) && MixIs(sk, "phy_sway", ConstraintMixChannel.Mix, 0.75) && MixIs(sk, "phy_tail", ConstraintMixChannel.Mix, 0.75);
        Check(rt25, "MIX-13", "运行时 t=.25 有效 mix：ik 0（stepped）；xf .75/.625/.625/.625；path .25/.625；physics .75/.75", "");
        state.Seek(0.5); state.Apply(sk); sk.UpdateWorldTransform();
        bool rt50 = MixIs(sk, "ik_leg", ConstraintMixChannel.Mix, 1) && MixIs(sk, "xf_follow", ConstraintMixChannel.RotateMix, 1) && MixIs(sk, "xf_follow", ConstraintMixChannel.TranslateMix, 0.25) && MixIs(sk, "xf_follow", ConstraintMixChannel.ScaleMix, 0.75) && MixIs(sk, "xf_follow", ConstraintMixChannel.ShearMix, 1)
            && MixIs(sk, "path_main", ConstraintMixChannel.RotateMix, 0.5) && MixIs(sk, "path_main", ConstraintMixChannel.TranslateMix, 1) && MixIs(sk, "phy_sway", ConstraintMixChannel.Mix, 0.5) && MixIs(sk, "phy_tail", ConstraintMixChannel.Mix, 1);
        Check(rt50, "MIX-14", "运行时 t=.5 有效 mix：ik 1；xf 1/.25/.75/1；path .5/1；physics .5/1", "");
        sk.SetToSetupPose();
        bool resetOk = sk.TryGetConstraint("ik_leg", out ConstraintInstance ikInst) && ikInst.GetMixOverride(ConstraintMixChannel.Mix) == null && Near(ikInst.GetEffectiveMix(ConstraintMixChannel.Mix), 1)
            && sk.TryGetConstraint("xf_follow", out ConstraintInstance xfInst) && xfInst.GetMixOverride(ConstraintMixChannel.RotateMix) == null && Near(xfInst.GetEffectiveMix(ConstraintMixChannel.RotateMix), 0.5)
            && sk.TryGetConstraint("path_main", out ConstraintInstance pathInst) && Near(pathInst.GetEffectiveMix(ConstraintMixChannel.RotateMix), 1)
            && sk.TryGetConstraint("phy_sway", out ConstraintInstance phyInst) && Near(phyInst.GetEffectiveMix(ConstraintMixChannel.Mix), 1);
        Check(resetOk, "MIX-15", "SetToSetupPose 清空 mix override：GetMixOverride=null，GetEffectiveMix 回落到 Data 声明的 mix（ik1/xf.5/path1/physics1）", "");

        // physics 通道影响系数为 0..1 小数：Stone §17 只有 bool 开关 → 严格 ERROR；best-effort 按 >0 启用近似并保留诊断。
        string fracJson = "{\"skeleton\":{\"spine\":\"4.2.43\",\"width\":8,\"height\":8},\"bones\":[{\"name\":\"root\"},{\"name\":\"arm\",\"parent\":\"root\",\"x\":10,\"y\":5}],\"slots\":[{\"name\":\"s\",\"bone\":\"root\",\"attachment\":\"a\"}],\"skins\":[{\"name\":\"default\",\"attachments\":{\"s\":{\"a\":{\"type\":\"region\",\"width\":8,\"height\":8}}}}],\"physics\":[{\"name\":\"ph\",\"bone\":\"arm\",\"x\":0.5,\"rotate\":1}]}";
        SpineImportResult fracStrict = SpineJsonImporter.Convert(fracJson, "frac.json", "Characters/frac", "Characters/frac.atlas");
        Check(!fracStrict.Success && fracStrict.SkelJson == null && fracStrict.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "PHYSICS_CHANNEL_INFLUENCE_UNSUPPORTED" && i.Path == "physics[0].x"),
            "MIX-16", "physics 通道影响系数 x=0.5（0..1 小数）→ 严格模式 PHYSICS_CHANNEL_INFLUENCE_UNSUPPORTED（Stone §17 仅 bool 开关）", "errors=" + fracStrict.Report.ErrorCount);
        SpineImportResult fracSoft = SpineJsonImporter.Convert(fracJson, "frac.json", "Characters/frac", "Characters/frac.atlas", null, bestEffort: true);
        bool fracSoftOk = fracSoft.Success && fracSoft.SkelJson != null;
        if (fracSoftOk)
        {
            SkeletonData fd = SkeletonJsonReader.Parse(fracSoft.SkelJson!, "frac", "Characters/frac");
            fracSoftOk = fd.Constraints.Count == 1 && fd.Constraints[0] is PhysicsConstraintData fph && fph.X && fph.Rotate && !fph.Y && fracSoft.Report.SkippedCount >= 1 && fracSoft.Report.ErrorCount == 0;
        }
        Check(fracSoftOk, "MIX-17", "--best-effort：x=0.5 → SKIPPED 诊断 + 按 >0 启用该通道近似（输出可读回，X/Rotate=true）", "skipped=" + fracSoft.Report.SkippedCount);
    }

    // ------------------------------------------------------------------------------------------
    // Negative: 仍不支持的附件/约束/时间轴 + bad version
    // ------------------------------------------------------------------------------------------
    // 2026-12-21：atlas rotate:90 的转换与 mesh regionUV → page UV（rotate 映射）
    private static void TestAtlasRotate()
    {
        const string atlasText = "rot.png\nsize: 100, 100\nfilter: Linear,Linear\nrepeat: none\nrot\n  rotate: 90\n  bounds: 10, 20, 30, 40\n";
        SpineAtlasConversionResult ar = SpineAtlasConverter.Convert(atlasText, "rot.atlas", "Characters", bestEffort: false);
        bool conv = ar.Success && ar.SkatlasText != null && ar.SkatlasText.Contains("rotate: true") && ar.RegionInfos.TryGetValue("rot", out AtlasRegionImportInfo? ri) && ri != null && ri.Rotate;
        Check(conv, "AR-01", "atlas rotate:90 → .skatlas rotate:true；RegionInfos 记录 Rotate/Packed/Page", "errors=" + ar.Report.ErrorCount);
        string json = "{\"skeleton\":{\"spine\":\"4.2.43\",\"width\":100,\"height\":100},\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"m\",\"bone\":\"root\",\"attachment\":\"mesh\"}],\"skins\":[{\"name\":\"default\",\"attachments\":{\"m\":{\"mesh\":{\"type\":\"mesh\",\"path\":\"rot\",\"uvs\":[0,0,1,0,1,1,0,1],\"triangles\":[0,1,2,0,2,3],\"vertices\":[0,0,10,0,10,10,0,10]}}}}]}";
        SpineImportResult sr = SpineJsonImporter.Convert(json, "rotmesh.json", "Characters/rot", "Characters/rot.atlas", ar.RegionSizes, bestEffort: false, ar.RegionInfos);
        Check(sr.Success && sr.SkelJson != null, "AR-02", "rotate 90 mesh JSON 严格导入成功", "errors=" + sr.Report.ErrorCount);
        if (sr.SkelJson == null) return;
        SkeletonData d = SkeletonJsonReader.Parse(sr.SkelJson, "rotmesh", "Characters/rot");
        AttachmentData? any = null;
        bool gotMesh = d.DefaultSkin != null && d.DefaultSkin.TryGetAttachmentData("m", "mesh", out any);
        MeshAttachmentData? md = any as MeshAttachmentData;
        bool uvOk = gotMesh && md != null && md.Uvs.Count == 8
            && Near(md.Uvs[0], 0.1) && Near(md.Uvs[1], 0.5)
            && Near(md.Uvs[2], 0.1) && Near(md.Uvs[3], 0.2)
            && Near(md.Uvs[4], 0.5) && Near(md.Uvs[5], 0.2)
            && Near(md.Uvs[6], 0.5) && Near(md.Uvs[7], 0.5);
        Check(uvOk, "AR-03", "rotate 90 mesh regionUV → page UV： (0,0)→(.1,.5)、(1,0)→(.1,.2)、(1,1)→(.5,.2)、(0,1)→(.5,.5)", $"uvOk={uvOk}");
    }

    // 2026-12-21：官方 linkedmesh / clipping → Stone（正向）
    private static void TestLinkedMeshAndClipping()
    {
        string json = """
        {
          "skeleton": { "hash": "linkedclip", "spine": "4.2.43", "width": 32, "height": 32 },
          "bones": [ { "name": "root" } ],
          "slots": [
            { "name": "body", "bone": "root", "attachment": "body" },
            { "name": "meshSlot", "bone": "root" },
            { "name": "clipSlot", "bone": "root", "attachment": "clip" }
          ],
          "skins": [ { "name": "default", "attachments": {
            "body": { "body": { "type": "region", "x": 0, "y": 0, "width": 16, "height": 16 } },
            "meshSlot": {
              "base": { "type": "mesh", "path": "mesh", "uvs": [0,0,1,0,1,1], "triangles": [0,1,2], "vertices": [0,0,10,0,10,10] },
              "link": { "type": "linkedmesh", "path": "mesh", "parent": "base", "width": 16, "height": 16, "color": "ff8040ff" }
            },
            "clipSlot": { "clip": { "type": "clipping", "end": "clipSlot", "vertices": [-5,5,5,5,5,-5] } }
          } } ]
        }
        """;
        SpineImportResult r = SpineJsonImporter.Convert(json, "linkedclip.json", "Characters/lc", "Characters/lc.atlas", null, bestEffort: false);
        Check(r.Success && r.SkelJson != null, "LC-01", "官方 linkedmesh/clipping JSON 严格模式导入成功", "errors=" + r.Report.ErrorCount + " " + r.Report.Issues.FirstOrDefault()?.Message);
        if (r.SkelJson == null) return;
        SkeletonData d = SkeletonJsonReader.Parse(r.SkelJson, "linkedclip", "Characters/lc");
        bool linkOk = d.DefaultSkin != null && d.DefaultSkin.TryGetAttachmentData("meshSlot", "link", out AttachmentData? linkAny) && linkAny is MeshAttachmentData lm
            && lm.VertexCount == 3 && !lm.Weighted && lm.Path == "mesh" && lm.Width == 16f && lm.Height == 16f;
        Check(linkOk, "LC-02", "linkedmesh → default 皮肤 meshSlot/link 克隆父 base（3 顶点、unweighted、path=mesh、width/height=16）", "");
        bool clipOk = d.DefaultSkin != null && d.DefaultSkin.TryGetAttachmentData("clipSlot", "clip", out AttachmentData? clipAny) && clipAny is ClippingAttachmentData cl
            && cl.VertexCount == 3 && cl.EndSlot == "clipSlot"
            && MathF.Abs(cl.Vertices[0].X + 5f) < 1e-4f && MathF.Abs(cl.Vertices[0].Y + 5f) < 1e-4f
            && MathF.Abs(cl.Vertices[1].X - 5f) < 1e-4f && MathF.Abs(cl.Vertices[1].Y + 5f) < 1e-4f
            && MathF.Abs(cl.Vertices[2].X - 5f) < 1e-4f && MathF.Abs(cl.Vertices[2].Y - 5f) < 1e-4f;
        Check(clipOk, "LC-03", "clipping → endSlot=clipSlot、3 顶点扁平 [-5,5,5,5,5,-5] y 取反 → (-5,-5),(5,-5),(5,5)", "");
    }


    private static void TestUnsupportedAndVersion(string dir)
    {
        string text = ReadFixture(dir, "unsupported_p2c.json");
        SpineImportResult strict = SpineJsonImporter.Convert(text, "unsupported_p2c.json", "Characters/u", "Characters/u.atlas", null, bestEffort: false);
        Check(!strict.Success && strict.SkelJson == null, "UNS-01", "严格模式（默认）：含不支持项 → 失败且不产出 .skel", "success=" + strict.Success);
        Check(strict.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "LINKEDMESH_PARENT_NOT_MESH" && i.Path.Contains("linked")) && !strict.Report.Issues.Any(i => i.Code == "ATTACHMENT_TYPE_UNSUPPORTED"), "UNS-02", "诊断：linkedmesh 父附件 body 是 region → LINKEDMESH_PARENT_NOT_MESH（clipping 已支持，不再 ATTACHMENT_TYPE_UNSUPPORTED）", "");
        Check(!strict.Report.Issues.Any(i => i.Code == "CONSTRAINT_TYPE_UNSUPPORTED" && i.Path == "slider"), "UNS-03", "2026-12-21：slider 约束现已支持（不再报 CONSTRAINT_TYPE_UNSUPPORTED；fixture slider 转正）", "");
        Check(!strict.Report.Issues.Any(i => i.Code == "CONSTRAINT_NONMIX_TIMELINE_UNSUPPORTED" && i.Path.Contains("bendPositive")), "UNS-04", "2026-12-21：IK bendPositive 现已作为 ConstraintPropertyTimeline 支持（不再报 CONSTRAINT_NONMIX_TIMELINE_UNSUPPORTED）", "");
        string ghostText = text.Replace("\"constraints\": {\n        \"ik_leg\"", "\"constraints\": {\n        \"ghost\": { \"mix\": [ { \"time\": 0, \"value\": 1 } ] },\n        \"ik_leg\"");
        SpineImportResult ghostRes = SpineJsonImporter.Convert(ghostText, "unsupported_ghost.json", "Characters/u", "Characters/u.atlas", null, bestEffort: false);
        Check(ghostRes.SkelJson == null && ghostRes.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "REF_NOT_FOUND" && i.Path.Contains("ghost")), "UNS-05", "诊断：约束时间轴引用不存在的约束 ghost → REF_NOT_FOUND（独立严格模式用例）", "");
        Check(strict.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "SLOT_COLOR_UNSUPPORTED" && i.Path.Contains("alpha2")), "UNS-06", "诊断：仍不支持的槽时间轴 alpha2 → SLOT_COLOR_UNSUPPORTED", "");
        Check(strict.Report.ErrorCount >= 3, "UNS-07", "严格模式一次列出全部不支持项（≥3 条 Error；bendPositive/clipping/linkedmesh/slider 已支持或改为父类型诊断）", "errors=" + strict.Report.ErrorCount);
        Check(strict.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "CONSTRAINT_CHANNEL_UNSUPPORTED" && i.Path.Contains("ik_leg.rotateMix")), "UNS-13", "诊断：ik 约束的时间轴通道 rotateMix → CONSTRAINT_CHANNEL_UNSUPPORTED", "");

        SpineImportResult soft = SpineJsonImporter.Convert(text, "unsupported_p2c.json", "Characters/u", "Characters/u.atlas", null, bestEffort: true);
        Check(soft.Success && soft.SkelJson != null, "UNS-08", "--best-effort：跳过不支持项后成功产出", "errors=" + soft.Report.ErrorCount);
        Check(soft.Report.ErrorCount == 0 && soft.Report.SkippedCount >= 3, "UNS-09", "--best-effort：0 Error、≥3 Skipped（保留诊断；bendPositive/clipping/slider 已转为支持项，linkedmesh 父非 mesh 仍跳过）", "skipped=" + soft.Report.SkippedCount);
        if (soft.SkelJson != null)
        {
            SkeletonData data = SkeletonJsonReader.Parse(soft.SkelJson, "best-effort", "Characters/u");
            Check(data.Bones.Count == 2 && data.Slots.Count == 1 && data.Skins.Count == 1 && data.Constraints.Count == 2 && data.Constraints[0] is IkConstraintData ikData && ikData.Name == "ik_leg" && data.Constraints[1] is SliderConstraintData slData && slData.Name == "sl_leg" && slData.AnimationName == "wave" && data.DefaultSkin != null && GetRegion(data.DefaultSkin, "body", "body") != null,
                "UNS-10", "--best-effort 输出可被 Reader 解析：2 骨 / 1 slot / 1 skin / 1 region / ik_leg + sl_leg（Slider）2 约束", $"bones={data.Bones.Count} constraints={data.Constraints.Count} regions={data.DefaultSkin?.AttachmentCount}");
            Check(data.TryGetAnimation("wave", out AnimationData wave) && wave.BoneTimelineCount == 1 && FindBoneTimeline(data, wave, "root", BoneChannel.Rotate) != null && wave.ConstraintTimelineCount == 2 && wave.Timelines.OfType<ConstraintMixTimeline>().Any(t => t.ConstraintName == "ik_leg" && t.Channel == ConstraintMixChannel.Mix) && wave.Timelines.OfType<ConstraintPropertyTimeline>().Any(t => t.ConstraintName == "ik_leg" && t.Channel == ConstraintPropertyChannel.BendPositive),
                "UNS-11", "--best-effort 保留可支持部分：wave.bones.root.rotate + ik_leg.mix + ik_leg.bendPositive 属性时间轴 + clipping（body/clip）；linkedmesh 父非 mesh/alpha2/ghost/rotateMix 跳过；slider 已转正", "");
        }

        string bad = ReadFixture(dir, "bad_version.json");
        SpineImportResult v = SpineJsonImporter.Convert(bad, "bad_version.json", "Characters/bad", "Characters/bad.atlas");
        Check(!v.Success && v.SkelJson == null && v.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "UNSUPPORTED_SPINE_VERSION" && i.Path == "skeleton.spine"),
            "UNS-12", "版本闸门：Spine 5.0.1 → UNSUPPORTED_SPINE_VERSION，不产出", "errors=" + v.Report.ErrorCount);
    }

    // ------------------------------------------------------------------------------------------
    // Atlas：Spine 4.x .atlas（bounds/offsets 新式 + xy/size 旧式）→ .skatlas；+ region 尺寸回退 + pma 负例
    // ------------------------------------------------------------------------------------------

    private static void TestAtlas(string dir)
    {
        string text = ReadFixture(dir, "atlas/hero_spine4.atlas");
        SpineAtlasConversionResult result = SpineAtlasConverter.Convert(text, "atlas/hero_spine4.atlas", "Characters", bestEffort: false);
        Check(result.Success && result.SkatlasText != null, "ATL-01", "atlas 转换成功并产出 .skatlas", "errors=" + result.Report.ErrorCount);
        if (result.SkatlasText == null) return;
        CompareGolden(dir, "hero_spine4.skatlas", result.SkatlasText, "ATL-GOLDEN");
        SkeletonAtlas atlas = SkeletonAtlasParser.Parse(result.SkatlasText, "golden/hero_spine4.skatlas");
        Check(atlas.Pages.Count == 2 && atlas.RegionCount == 3 && atlas.Pages[0].Name == "Characters/hero_tex" && atlas.Pages[1].Name == "Characters/hero_extra_tex",
            "ATL-02", "多页：2 页 3 区域；页名=输出目录前缀+纹理 basename（去 .png）", string.Join(",", atlas.Pages.Select(p => p.Name)));
        Check(atlas.Pages[0].Filter == SkeletalFilter.Linear && atlas.Pages[1].Filter == SkeletalFilter.Point && atlas.Pages[0].Width == 32 && atlas.Pages[1].Width == 16,
            "ATL-03", "filter Linear→Linear / Nearest→Point；页尺寸 32x32、16x16", "");
        Check(atlas.TryGetRegion("body", out AtlasRegion? body) && body != null && body.X == 0 && body.Y == 0 && body.Width == 32 && body.Height == 16 && body.PageIndex == 0,
            "ATL-04", "新式 bounds/offsets → body xy(0,0) size(32,16) 未裁剪", "");
        Check(atlas.TryGetRegion("tip", out AtlasRegion? tip) && tip != null && tip.X == 0 && tip.Y == 16 && tip.Width == 16 && tip.Height == 16, "ATL-05", "tip xy(0,16) size(16,16)", "");
        Check(atlas.TryGetRegion("icon", out AtlasRegion? icon) && icon != null && icon.X == 0 && icon.Y == 0 && icon.Width == 16 && icon.Height == 16 && icon.PageIndex == 1,
            "ATL-06", "旧式 xy/size/orig/offset 页的 icon 也映射为 xy(0,0) size(16,16) page1", "");
        Check(result.RegionSizes.TryGetValue("body", out (int Width, int Height) bodySize) && bodySize == (32, 16) && result.RegionSizes.TryGetValue("icon", out (int Width, int Height) iconSize) && iconSize == (16, 16),
            "ATL-07", "RegionSizes 回退表：body(32,16)、icon(16,16)", "");
        Check(result.Report.Issues.Any(i => i.Code == "IGNORED_NONESSENTIAL" && i.Message.Contains("edges")), "ATL-08", "atlas 区域 edges 记 INFO 忽略", "");

        // region 缺省 width/height：用 atlas 的 RegionSizes 回退。
        string fallbackJson = "{\"skeleton\":{\"spine\":\"4.2.43\",\"width\":32,\"height\":16},\"bones\":[{\"name\":\"root\"}],\"slots\":[{\"name\":\"body\",\"bone\":\"root\",\"attachment\":\"body\"}],\"skins\":[{\"name\":\"default\",\"attachments\":{\"body\":{\"body\":{\"type\":\"region\"}}}}]}";
        SpineImportResult fb = SpineJsonImporter.Convert(fallbackJson, "fallback.json", "Characters/fb", "Characters/fb.atlas", result.RegionSizes, bestEffort: false);
        RegionAttachmentData? fbRegion = fb.Success && fb.SkelJson != null ? GetRegion(SkeletonJsonReader.Parse(fb.SkelJson, "fb", "Characters/fb").DefaultSkin, "body", "body") : null;
        Check(fbRegion != null && Near(fbRegion.Width, 32) && Near(fbRegion.Height, 16) && fb.Report.Issues.Any(i => i.Code == "ATLAS_SIZE_FALLBACK"),
            "ATL-09", "region 缺 width/height 时用 --atlas 区域尺寸回退（32x16）并记 INFO", $"w={fbRegion?.Width} h={fbRegion?.Height}");

        string pmaAtlas = "pma_tex.png\nsize: 8, 8\npma: true\ntrimbody\n  bounds: 0, 0, 8, 8\n  offsets: 1, 2, 10, 12\n  rotate: false\n";
        SpineAtlasConversionResult pma = SpineAtlasConverter.Convert(pmaAtlas, "pma.atlas", "Characters", bestEffort: false);
        bool pmaOk = pma.Success && pma.SkatlasText != null && pma.SkatlasText.Contains("pma: true") && pma.SkatlasText.Contains("orig: 10, 12") && pma.SkatlasText.Contains("offset: 1, 2") && pma.RegionSizes.TryGetValue("trimbody", out var ts) && ts == (10, 12);
        Check(pmaOk, "ATL-10", "2026-12-21 pma:true + trim 已支持：输出 pma:true / orig 10,12 / offset 1,2；RegionSizes 用 orig", "errors=" + pma.Report.ErrorCount + " pma=" + pma.SkatlasText?.Contains("pma: true"));

        // 提供 --atlas 时：全部 region/mesh path 必须在图集存在（hero_spine4.2 的 spark 不在示例 atlas 中）。
        string heroText = ReadFixture(dir, "hero_spine4.2.json");
        SpineImportResult cross = SpineJsonImporter.Convert(heroText, "hero_spine4.2.json", "Characters/hero", "Characters/hero.atlas", result.RegionSizes, bestEffort: false);
        Check(!cross.Success && cross.SkelJson == null && cross.Report.Issues.Any(i => i.Level == ImportIssueLevel.Error && i.Code == "REGION_NOT_FOUND" && i.Path.Contains("spark")),
            "ATL-11", "提供 --atlas 时校验全部 region/mesh path 存在：spark 缺失 → REGION_NOT_FOUND 且不产出", "errors=" + cross.Report.ErrorCount);
    }
}
