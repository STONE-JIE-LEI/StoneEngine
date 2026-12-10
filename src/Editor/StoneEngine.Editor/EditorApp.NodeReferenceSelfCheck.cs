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
/// 跨场景节点引用（子场景 → 直接父场景）编辑器自检：<c>--selfcheck-noderef</c>。
/// <para>覆盖：创建引用、覆盖只落子场景、父场景隔离、落盘往返、父节点删除的确认/取消与自动移除。</para>
/// </summary>
public sealed partial class EditorApp
{
    private bool _nodeRefSelfCheckRan;

    /// <summary>执行引用自检（Ticking 一次性触发）。</summary>
    public void RunNodeReferenceSelfCheck()
    {
        if (_nodeRefSelfCheckRan) return;
        _nodeRefSelfCheckRan = true;

        var failures = new List<string>();
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "[Ref] PASS" : "[Ref] FAIL")}  {name}" + (detail.Length > 0 ? $"  （{detail}）" : ""));
            if (!ok) failures.Add(name + (detail.Length > 0 ? "：" + detail : ""));
        }

        string root = CreateSelfCheckRoot("selfcheck-noderef");
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(Path.Combine(root, "Data", "Scenes"));
            Directory.CreateDirectory(Path.Combine(root, "Data", "Content"));
            Project = EditorProject.Create(root, "RefCheck");
            string scenesDir = Project.ScenesDir;
            string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));

            Guid playerGuid = Guid.NewGuid(), hatGuid = Guid.NewGuid();
            var parentDoc = new SceneDocument { Name = "P" };
            var player = ProbeNode("Player", playerGuid, 10f, transformKey);
            player.Children.Add(ProbeNode("Hat", hatGuid, 1f, transformKey));
            parentDoc.Root.Children.Add(player);
            parentDoc.SubScenes.Add(new SceneSubSceneRef { Path = "C.scene.json", Name = "C", Order = 0 });
            string parentPath = Path.Combine(scenesDir, "P.scene.json");
            string childPath = Path.Combine(scenesDir, "C.scene.json");
            SceneAssetSerializer.SaveToFile(parentDoc, parentPath);
            SceneAssetSerializer.SaveToFile(new SceneDocument { Name = "C" }, childPath);
            Project.Scenes.Add("P.scene.json");
            Project.Scenes.Add("C.scene.json");
            Project.EntryScene = "P.scene.json";
            Project.Save();
            EnsureProjectDefaultScene();

            SceneGraphNode? childScene = Workspace?.Graph.EnumeratePreOrder().FirstOrDefault(n => !n.IsRoot);
            if (childScene == null) throw new InvalidOperationException("组合图里没有子场景");
            SetActiveScene(childScene);
            Check("1. 子场景可建引用（父场景文档可用）", CanCreateNodeReference(out string reason), reason);
            var candidates = EnumerateNodeReferenceCandidates();
            Check("2. 候选来自直接父场景", candidates.Any(c => c.Guid == playerGuid),
                $"count={candidates.Count}");

            Guid? referenceGuid = CreateNodeReference(playerGuid);
            SceneNodeData? refRoot = referenceGuid is Guid g ? FindDocNode(Document!, g) : null;
            SceneNodeData? hatClone = refRoot == null ? null : SceneNodeReferenceCodec.FindBySourceGuid(refRoot, hatGuid);
            Check("3. 引用已创建并立即展开（子场景内可见克隆子树）",
                refRoot is { ReferenceNodeGuid: Guid } && refRoot.ReferenceNodeGuid == playerGuid
                && hatClone != null && IsInReferenceInstance(hatClone),
                $"root={(refRoot != null)} hat={(hatClone != null)}");

            SceneNodeData parentPlayerInDoc = SceneNodeReferenceCodec.FindByGuid(
                Workspace!.Graph.Root.Document!.Root, playerGuid)!;
            SetProperty(referenceGuid!.Value, transformKey, "Position", new Vector3(55f, 0f, 0f));
            SceneNodeData? refAfter = FindDocNode(Document!, referenceGuid!.Value);
            Check("4. 子场景内改属性 → 落覆盖，父场景不变",
                refAfter != null && IsTemplateOverride(refAfter, transformKey, "Position")
                && Math.Abs(ReadTransformX(refAfter, transformKey) - 55f) < 0.001f
                && Math.Abs(ReadTransformX(parentPlayerInDoc, transformKey) - 10f) < 0.001f,
                $"refX={ReadTransformX(refAfter!, transformKey)} parentX={ReadTransformX(parentPlayerInDoc, transformKey)}");

            // 落盘往返：覆盖保持、父场景不动
            SaveAllScenes();
            SceneWorkspace reloaded = SceneWorkspace.Load(parentPath);
            SceneGraphNode? reloadedChild = reloaded.Graph.EnumeratePreOrder().FirstOrDefault(n => !n.IsRoot);
            SceneNodeData? reloadedRef = reloadedChild?.Document?.Root.Children
                .FirstOrDefault(c => c.ReferenceNodeGuid == playerGuid);
            Check("5. 落盘往返：引用与覆盖保持（子场景 55 / 父场景 10）",
                reloadedRef != null && Math.Abs(ReadTransformX(reloadedRef, transformKey) - 55f) < 0.001f
                && Math.Abs(ReadTransformX(SceneNodeReferenceCodec.FindByGuid(reloaded.Graph.Root.Document!.Root, playerGuid)!, transformKey) - 10f) < 0.001f,
                $"refX={ReadTransformX(reloadedRef!, transformKey)}");
            string childDisk = File.ReadAllText(childPath);
            Check("6. 磁盘不落克隆子树（只存引用标记/覆盖）",
                childDisk.Contains("ReferenceNodeGuid", StringComparison.Ordinal)
                && !childDisk.Contains("\"Hat\"", StringComparison.Ordinal),
                $"hat={childDisk.Contains("\"Hat\"")}");

            // ---- P0-2) 父文档改动后，子场景的引用克隆要自动刷新（无需重新打开） ----
            SetActiveScene(Workspace!.Graph.Root);
            SetProperty(hatGuid, transformKey, "Position", new Vector3(33f, 0f, 0f));
            SceneNodeData? cloneHatAfterParentEdit = SceneNodeReferenceCodec.FindBySourceGuid(
                FindDocNode(Workspace.Graph.EnumeratePreOrder().First(n => !n.IsRoot).Document!, referenceGuid!.Value), hatGuid);
            Check("5b. 父场景改属性 ⇒ 子场景引用克隆同步（33）",
                cloneHatAfterParentEdit != null && Math.Abs(ReadTransformX(cloneHatAfterParentEdit, transformKey) - 33f) < 0.001f,
                $"cloneX={(cloneHatAfterParentEdit == null ? float.NaN : ReadTransformX(cloneHatAfterParentEdit, transformKey))}");

            RemoveNode(hatGuid);
            SceneGraphNode childGraphNode = Workspace!.Graph.EnumeratePreOrder().First(n => !n.IsRoot);
            SceneNodeData? refRootNow = childGraphNode.Document!.Root.Children.FirstOrDefault(c => c.ReferenceNodeGuid == playerGuid);
            bool hatGoneFromClone = refRootNow != null
                && SceneNodeReferenceCodec.FindBySourceGuid(refRootNow, hatGuid) == null;
            Check("5c. 父场景删子节点 ⇒ 子场景引用克隆同步移除", hatGoneFromClone,
                $"cloneChildren={refRootNow?.Children.Count}");

            // ---- P0-1) 含引用的子树不能存模板 ----
            SetActiveScene(childGraphNode);
            string? templateRejected = null;
            SceneNodeData? refForTemplate = FindDocNode(childGraphNode.Document!, referenceGuid!.Value);
            if (refForTemplate != null)
                templateRejected = SaveNodeAsTemplate(refForTemplate.Guid, "Templates/ShouldFail", "", replaceOriginal: false);
            Check("5d. 含父场景引用的子树被拒绝存为模板",
                templateRejected == null && LastTemplateMessage.Contains("引用", StringComparison.Ordinal),
                $"result={templateRejected ?? "<null>"} msg={LastTemplateMessage}");
            SetActiveScene(Workspace!.Graph.Root);
            IReadOnlyList<string>? shownList = null;
            NodeReferenceDeleteConfirmOverride = (name, list) => { shownList = list; return false; };
            RemoveNode(playerGuid);
            bool keptAfterCancel = FindDocNode(Document!, playerGuid) != null;
            Check("7. 删除父节点：取消后节点与引用都保留，且弹窗列出引用清单",
                keptAfterCancel && shownList is { Count: > 0 } && shownList.Any(l => l.Contains("C", StringComparison.Ordinal)),
                $"kept={keptAfterCancel} list={(shownList == null ? "-" : string.Join("|", shownList))}");

            NodeReferenceDeleteConfirmOverride = (name, list) => true;
            RemoveNode(playerGuid);
            bool parentGone = FindDocNode(Document!, playerGuid) == null;
            bool refsGone = !Workspace!.Graph.EnumeratePreOrder()
                .Where(n => !n.IsRoot && n.Document != null)
                .SelectMany(n => n.Document!.Root.Children)
                .Any(c => ReferenceRootOf(c) != null);
            Check("8. 确认删除：父节点移除 + 子场景引用自动移除",
                parentGone && refsGone, $"parentGone={parentGone} refsGone={refsGone}");
            NodeReferenceDeleteConfirmOverride = null;

            // ---- 8b) 跨文档一步撤销：父节点与各子场景引用同时恢复 ----
            Commands.Undo();
            bool parentRestored = FindDocNode(Document!, playerGuid) != null;
            SceneDocument childDocAfterUndo = Workspace!.Graph.EnumeratePreOrder()
                .First(n => !n.IsRoot).Document!;
            bool refRestored = ContainsReferenceTo(childDocAfterUndo.Root, playerGuid);
            Check("8b. 删除父节点 + 引用移除 = 一次撤销全部恢复",
                parentRestored && refRestored,
                $"parent={parentRestored} ref={refRestored}");

            Console.WriteLine($"[Ref] 诊断：{LastNodeReferenceMessage}");
        }
        catch (Exception ex)
        {
            failures.Add("异常：" + ex.GetType().Name + " " + ex.Message);
            Console.WriteLine("[Ref] FAIL  自检异常：" + ex);
        }
        finally
        {
            NodeReferenceDeleteConfirmOverride = null;
            try { Project = null; } catch { }
            _tabs.Clear();
            ActiveTab = null;
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException("[SelfCheck] 节点引用自检失败（" + failures.Count + " 项）：\n  - "
                + string.Join("\n  - ", failures));
        }
        Console.WriteLine("[SelfCheck] NODEREF_UI_ALL_PASS");
    }

    private static bool ContainsReferenceTo(SceneNodeData parent, Guid targetGuid)
    {
        foreach (SceneNodeData child in parent.Children)
        {
            if (child.ReferenceNodeGuid == targetGuid) return true;
            if (ContainsReferenceTo(child, targetGuid)) return true;
        }
        return false;
    }

    private static SceneNodeData ProbeNode(string name, Guid id, float x, string transformKey)
    {
        var node = new SceneNodeData { Name = name, Guid = id };
        var transform = new SceneComponentData { Type = transformKey };
        transform.Properties["Position"] = SceneAssetSerializer.ValueToJson(new Vector3(x, 0f, 0f), typeof(Vector3));
        node.Components.Add(transform);
        return node;
    }
}
