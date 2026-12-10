using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// 场景文件「外部改动戳 + 原子写 + 冲突保护」回归：<c>--selfcheck-stamp</c>。
/// </summary>
public sealed partial class EditorApp
{
    private bool _stampSelfCheckRan;

    /// <summary>执行外部改动回归。</summary>
    public void RunSceneStampSelfCheck()
    {
        if (_stampSelfCheckRan) return;
        _stampSelfCheckRan = true;

        var failures = new List<string>();
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"[Stamp] {(ok ? "PASS" : "FAIL")}  {name}" + (detail.Length > 0 ? $"  （{detail}）" : ""));
            if (!ok) failures.Add(name + (detail.Length > 0 ? "：" + detail : ""));
        }

        string root = CreateSelfCheckRoot("selfcheck-stamp");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Data", "Scenes"));
            Directory.CreateDirectory(Path.Combine(root, "Data", "Content"));
            Project = EditorProject.Create(root, "StampCheck");
            string scenePath = Path.Combine(Project.ScenesDir, "P.scene.json");
            var doc = new SceneDocument { Name = "P" };
            doc.Root.Children.Add(new SceneNodeData { Name = "Before", Guid = Guid.NewGuid() });
            SceneAssetSerializer.SaveToFile(doc, scenePath);
            Project.Scenes.Add("P.scene.json");
            Project.EntryScene = "P.scene.json";
            Project.Save();
            EnsureProjectDefaultScene();
            SceneTab tab = ActiveTab!;

            // 1) 干净标签 + 外部改动 ⇒ 激活即重载
            var external = SceneAssetSerializer.Deserialize(File.ReadAllText(scenePath));
            external.Root.Children.Add(new SceneNodeData { Name = "External", Guid = Guid.NewGuid() });
            SceneAssetSerializer.SaveToFile(external, scenePath);
            ActivateTab(tab);
            bool reloaded = Document!.Root.Children.Any(c => c.Name == "External");
            Check("1. 外部改动 + 干净标签 ⇒ 激活即从磁盘重载", reloaded,
                $"hasExternal={reloaded}");

            // 2) 脏标签 + 外部改动 ⇒ 置冲突标记，保存全部跳过（不覆盖外部）
            AddNode(null, null, "Local");
            var external2 = SceneAssetSerializer.Deserialize(File.ReadAllText(scenePath));
            external2.Root.Children.Add(new SceneNodeData { Name = "External2", Guid = Guid.NewGuid() });
            SceneAssetSerializer.SaveToFile(external2, scenePath);
            ActivateTab(tab);
            bool conflict = tab.ExternalChangeDetected;
            int savedAll = SaveAllScenes();
            string disk = File.ReadAllText(scenePath);
            Check("2. 脏标签 + 外部改动 ⇒ 标记冲突；保存全部跳过（不静默覆盖）",
                conflict && !disk.Contains("\"Local\"", StringComparison.Ordinal)
                && disk.Contains("External2", StringComparison.Ordinal),
                $"conflict={conflict} savedAll={savedAll} localOnDisk={disk.Contains("\"Local\"")}");

            // 3) 显式确认覆盖 ⇒ 写入本地版本并清标记
            ExternalConflictSaveOverride = _ => true;
            SaveScene(Workspace!.Root);
            ExternalConflictSaveOverride = null;
            string disk2 = File.ReadAllText(scenePath);
            Check("3. 显式确认覆盖 ⇒ 写盘并清除冲突标记",
                disk2.Contains("\"Local\"", StringComparison.Ordinal) && !tab.ExternalChangeDetected,
                $"localOnDisk={disk2.Contains("\"Local\"")} conflict={tab.ExternalChangeDetected}");

            // 5) 打开无相机的场景：文档不得被编辑器改写（不得补 MainCameraNode）
            string barePath = Path.Combine(Project.ScenesDir, "Bare.scene.json");
            var bare = new SceneDocument { Name = "Bare" };
            bare.Root.Children.Add(new SceneNodeData { Name = "OnlyNode", Guid = Guid.NewGuid() });
            SceneAssetSerializer.SaveToFile(bare, barePath);
            SceneTab? bareTab = OpenSceneTab(barePath, focus: true);
            bool bareHasCamera = Document!.Root.Children.Any(c => c.Name == "MainCameraNode");
            Check("5. 打开场景不改写文档（不补主相机节点），编辑器仍有视图相机",
                bareTab != null && !bareHasCamera && EditScene?.EditorCamera != null,
                $"hasCameraNode={bareHasCamera} viewCamera={(EditScene?.EditorCamera != null)}");
            if (bareTab != null) CloseTab(bareTab, guard: false);

            // 6) 预览快照与 F5 同源：全部落盘才能预览
            bool previewOk = TryBuildPreviewGraph(out _, out string previewError);
            Check("6. 预览快照要求全部场景落盘（与 F5 同源）", previewOk, previewError);

            string parked = scenePath + ".bak";
            File.Move(scenePath, parked);
            bool previewBlocked = !TryBuildPreviewGraph(out _, out string blockedError)
                && blockedError.Contains("尚未落盘", StringComparison.Ordinal);
            File.Move(parked, scenePath);
            Check("7. 场景文件缺失 ⇒ 预览中止并说明原因", previewBlocked,
                $"blocked={previewBlocked}");

            // 4) 原子写：目录里不残留临时文件
            bool leftovers = Directory.EnumerateFiles(Project.ScenesDir, "*.tmp-*").Any();
            Check("4. 原子写不残留临时文件", !leftovers, $"leftovers={leftovers}");
        }
        catch (Exception ex)
        {
            failures.Add("异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[Stamp] FAIL  自检异常：" + ex);
        }
        finally
        {
            ExternalConflictSaveOverride = null;
            try { Project = null; } catch { }
            _tabs.Clear();
            ActiveTab = null;
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }

        if (failures.Count > 0)
            throw new InvalidOperationException("[SelfCheck] 外部改动回归失败（" + failures.Count + " 项）：\n  - "
                + string.Join("\n  - ", failures));
        Console.WriteLine("[SelfCheck] STAMP_ALL_PASS");
    }
}
