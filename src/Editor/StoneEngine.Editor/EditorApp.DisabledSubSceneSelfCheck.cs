using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// 「禁用子场景 + 共享标签编辑」回归：<c>--selfcheck-disabled</c>。
/// <para>
/// 复现用户报告的链路：主场景 + 子场景共享标签 → 禁用子场景 → 在共享标签里编辑 → 重新启用 → 主场景应看到改动。
/// 同时断言：禁用态的共享标签有可见标记、且仍能装配自身的编辑视口。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    private bool _disabledSelfCheckRan;

    /// <summary>执行禁用态编辑回归。</summary>
    public void RunDisabledSubSceneSelfCheck(bool keepStateForShot = false)
    {
        if (_disabledSelfCheckRan) return;
        _disabledSelfCheckRan = true;

        var failures = new List<string>();
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"[Dis] {(ok ? "PASS" : "FAIL")}  {name}" + (detail.Length > 0 ? $"  （{detail}）" : ""));
            if (!ok) failures.Add(name + (detail.Length > 0 ? "：" + detail : ""));
        }

        string root = CreateSelfCheckRoot("selfcheck-disabled");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Data", "Scenes"));
            Directory.CreateDirectory(Path.Combine(root, "Data", "Content"));
            Project = EditorProject.Create(root, "DisabledCheck");
            string scenesDir = Project.ScenesDir;
            string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));

            var parentDoc = new SceneDocument { Name = "P" };
            parentDoc.Root.Children.Add(ProbeNode3("Hero", Guid.NewGuid(), 10f, transformKey));
            parentDoc.SubScenes.Add(new SceneSubSceneRef { Path = "C.scene.json", Name = "C", Order = 0 });
            var childDoc = new SceneDocument { Name = "C" };
            Guid childNodeGuid = Guid.NewGuid();
            childDoc.Root.Children.Add(ProbeNode3("LevelThing", childNodeGuid, 1f, transformKey));
            string pPath = Path.Combine(scenesDir, "P.scene.json");
            string cPath = Path.Combine(scenesDir, "C.scene.json");
            SceneAssetSerializer.SaveToFile(parentDoc, pPath);
            SceneAssetSerializer.SaveToFile(childDoc, cPath);
            Project.Scenes.Add("P.scene.json");
            Project.Scenes.Add("C.scene.json");
            Project.EntryScene = "P.scene.json";
            Project.Save();
            EnsureProjectDefaultScene();

            SceneTab? mainTab = ActiveTab;
            SceneTab? sharedTab = OpenSceneTabStandalone(cPath, focus: true);
            Check("1. 共享子场景标签已打开", sharedTab is { IsSharedSubSceneTab: true },
                $"tab={sharedTab?.Title}");
            Check("1b. 未禁用时标签无禁用标记", !IsTabSceneDisabled(sharedTab), "-");

            ActivateTab(mainTab!);
            SceneGraphNode? cNode = Workspace!.Graph.FindByFilePath(Path.GetFullPath(cPath));
            SetSubSceneEnabled(cNode, enabled: false);
            Check("2. 主场景禁用子场景后：打开的子场景标签显示 [已禁用]",
                IsTabSceneDisabled(sharedTab), $"disabled={IsTabSceneDisabled(sharedTab)}");

            bool activated = ActivateTab(sharedTab!);
            Check("3. 被禁用的子场景仍可在独立视口打开（禁用只影响父装配）",
                activated && EditScene?.GraphNode != null && IsViewRootDisabled,
                $"activated={activated} viewRootDisabled={IsViewRootDisabled}");

            if (keepStateForShot)
            {
                Console.WriteLine("[Dis] 取证模式：保留\"禁用子场景 + 共享标签\"现场");
                return;
            }

            // 禁用状态下编辑：新增节点（走真实结构命令 + 标脏）
            AddNode(null, null, "DisabledEdit");
            bool docHasEdit = Document!.Root.Children.Any(c => c.Name == "DisabledEdit");
            Check("4. 禁用状态下编辑落到文档", docHasEdit, $"has={docHasEdit}");

            // 保存（此时应保存到新工作区，不能因为换绑丢失）
            SaveAllScenes();
            string diskAfterDisabledEdit = File.ReadAllText(cPath);
            Check("5. 禁用状态下的编辑已写盘", diskAfterDisabledEdit.Contains("DisabledEdit", StringComparison.Ordinal),
                $"written={diskAfterDisabledEdit.Contains("DisabledEdit")}");

            ActivateTab(mainTab!);
            SetSubSceneEnabled(Workspace!.Graph.FindByFilePath(Path.GetFullPath(cPath)), enabled: true);
            SceneDocument? childInMain = Workspace.Graph.FindByFilePath(Path.GetFullPath(cPath))?.Document;
            bool mainSeesEdit = childInMain != null && childInMain.Root.Children.Any(c => c.Name == "DisabledEdit");
            Check("6. 重新启用后主场景看到禁用期间的编辑", mainSeesEdit,
                $"nodes={childInMain?.Root.Children.Count}");
            Check("7. 重新启用后子场景参与装配", Workspace.EnumerateEnabled()
                .Any(n => n.Reference != null && string.Equals(n.FilePath, Path.GetFullPath(cPath), StringComparison.OrdinalIgnoreCase)),
                $"enabled={Workspace.EnumerateEnabled().Count()}");

            // 保存后再从磁盘装载一次，确认不是"只在内存里对"
            SceneWorkspace reloaded = SceneWorkspace.Load(pPath);
            SceneDocument? diskChild = reloaded.Graph.FindByFilePath(Path.GetFullPath(cPath))?.Document;
            Check("8. 磁盘往返后编辑仍在", diskChild != null
                && diskChild.Root.Children.Any(c => c.Name == "DisabledEdit"),
                $"nodes={diskChild?.Root.Children.Count}");
        }
        catch (Exception ex)
        {
            failures.Add("异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[Dis] FAIL  自检异常：" + ex);
        }
        finally
        {
            if (!keepStateForShot)
            {
                try { Project = null; } catch { }
                _tabs.Clear();
                ActiveTab = null;
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }

        if (failures.Count > 0)
            throw new InvalidOperationException("[SelfCheck] 禁用子场景回归失败（" + failures.Count + " 项）：\n  - "
                + string.Join("\n  - ", failures));
        Console.WriteLine("[SelfCheck] DISABLED_ALL_PASS");
    }

    private static SceneNodeData ProbeNode3(string name, Guid id, float x, string transformKey)
    {
        var node = new SceneNodeData { Name = name, Guid = id };
        var transform = new SceneComponentData { Type = transformKey };
        transform.Properties["Position"] = SceneAssetSerializer.ValueToJson(new Vector3(x, 0f, 0f), typeof(Vector3));
        node.Components.Add(transform);
        return node;
    }
}
