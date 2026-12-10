using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// EditorApp 的<b>跨场景节点引用</b>（子场景 → 直接父场景的节点）。
/// <para>
/// 语义（用户定调）：引用是指针，装载时把父场景节点整棵子树克隆进<b>当前子场景</b>；
/// 在子场景里对它做任何改动（含删除/子节点增删）都只作用于本场景内这份克隆，
/// 父场景与其它子场景零影响。父场景删除目标节点 ⇒ 引用自动移除（带引用清单确认）。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    /// <summary>「引用父场景节点」对话框状态。</summary>
    internal bool ShowNodeReferenceDialog;
    internal Guid NodeReferenceTargetSceneGuid;
    internal string NodeReferenceFilter = string.Empty;

    /// <summary>父节点删除时的引用确认（自检可替换）。参数：待删节点名 + 引用清单；返回 true = 继续删除。</summary>
    public Func<string, IReadOnlyList<string>, bool>? NodeReferenceDeleteConfirmOverride { get; set; }

    /// <summary>引用候选（父场景里的一个节点）。</summary>
    public sealed record NodeReferenceCandidate(Guid Guid, string Label, int Depth, bool IsTemplateInstance);

    /// <summary>当前活动场景能否建引用（必须是非根的<b>子场景</b>，父场景文档必须可用）。</summary>
    public bool CanCreateNodeReference(out string reason)
    {
        SceneGraphNode? active = ActiveSceneNode;
        if (active == null || active.IsRoot)
        {
            reason = "当前编辑的是根场景；引用只能在子场景里创建";
            return false;
        }
        if (active.Parent?.Document == null)
        {
            reason = "找不到直接父场景的文档";
            return false;
        }
        if (active.Document == null)
        {
            reason = "当前子场景没有文档";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    /// <summary>列出当前子场景可引用的父场景节点（排除根、排除"内部已含引用"的子树）。</summary>
    public List<NodeReferenceCandidate> EnumerateNodeReferenceCandidates()
    {
        var list = new List<NodeReferenceCandidate>();
        if (!CanCreateNodeReference(out _)) return list;
        SceneDocument parentDoc = ActiveSceneNode!.Parent!.Document!;
        void Walk(SceneNodeData node, int depth)
        {
            if (ContainsReferenceOrInstance(node)) return;
            list.Add(new NodeReferenceCandidate(node.Guid,
                new string(' ', depth * 2) + node.Name, depth,
                node.IsTemplateRoot && !string.IsNullOrEmpty(node.TemplateAsset)));
            foreach (SceneNodeData child in node.Children) Walk(child, depth + 1);
        }
        foreach (SceneNodeData child in parentDoc.Root.Children) Walk(child, 0);
        return list;
    }

    private static bool ContainsReferenceOrInstance(SceneNodeData node)
    {
        if (node.ReferenceNodeGuid is Guid) return true;
        if (node.IsTemplateRoot && !string.IsNullOrEmpty(node.TemplateAsset)) return true;
        foreach (SceneNodeData child in node.Children)
            if (ContainsReferenceOrInstance(child)) return true;
        return false;
    }

    /// <summary>打开「引用父场景节点…」对话框。</summary>
    public bool RequestNodeReference()
    {
        if (!CanCreateNodeReference(out string reason))
        {
            ShowToast(reason, 4f);
            return false;
        }
        NodeReferenceFilter = string.Empty;
        ShowNodeReferenceDialog = true;
        return true;
    }

    /// <summary>
    /// 在当前子场景创建引用节点（一条结构命令）。创建后立即展开，编辑器可见其克隆内容。
    /// </summary>
    /// <param name="targetNodeGuid">父场景里的目标节点 Guid。</param>
    /// <returns>新引用根的 Guid；失败返回 null。</returns>
    public Guid? CreateNodeReference(Guid targetNodeGuid)
    {
        if (RejectWriteDuringPlay("创建节点引用")) return null;
        if (!CanCreateNodeReference(out string reason)) { ShowToast(reason, 4f); return null; }
        SceneGraphNode activeNode = ActiveSceneNode!;
        SceneDocument parentDoc = activeNode.Parent!.Document!;
        SceneDocument childDoc = activeNode.Document!;
        SceneNodeData? target = SceneNodeReferenceCodec.FindByGuid(parentDoc.Root, targetNodeGuid);
        if (target == null) { ShowToast("目标节点不在直接父场景里", 4f); return null; }

        Guid referenceGuid = Guid.NewGuid();
        string targetName = target.Name;
        PushStructuralCommand(new DocSnapshotCommand("引用父场景节点", childDoc, BindActiveSceneApply(), () =>
        {
            var referenceRoot = new SceneNodeData
            {
                Name = targetName,
                Guid = referenceGuid,
                ReferenceNodeGuid = targetNodeGuid,
            };
            childDoc.Root.Children.Add(referenceRoot);
            // 立即展开（装载期才展开的话，编辑器里会是一个空节点）
            SceneNodeReferenceCodec.ExpandDocument(childDoc, parentDoc);
            SelectedNodeGuid = referenceGuid;
        }));
        ReloadScene();
        LastNodeReferenceMessage = $"已引用父场景节点《{targetName}》（只在本子场景内生效）";
        DebugLog.Info("[引用] " + LastNodeReferenceMessage);
        ShowToast(LastNodeReferenceMessage, 4f);
        return referenceGuid;
    }

    /// <summary>
    /// 父文档改动后刷新"持有指向它的引用"的直接子场景文档（折叠 + 按父文档重新展开）。
    /// <para>
    /// ★ 引用是"装载时快照 + 子场景覆盖"的语义：父文档改了而子场景不刷新，编辑器所见就会与重载后不一致。
    /// 这里在父文档的每次应用（属性写入/结构命令）后统一刷新；覆盖与临时子节点保留。
    /// </para>
    /// </summary>
    /// <param name="parentDoc">被修改的父场景文档。</param>
    /// <param name="reload">是否立即重建视口（调用方已自行 ReloadScene 时传 false）。</param>
    /// <returns>被刷新的子场景数。</returns>
    public int RefreshReferenceClonesForScene(SceneGraphNode? parentScene, bool reload = true)
    {
        if (Workspace == null || parentScene?.Document == null) return 0;
        // ★ 必须按"父场景图节点"而不是文档引用定位：撤销/命令应用会用快照替换文档对象，
        //   用 ReferenceEquals(doc) 判断会失效（曾导致"父场景删了子节点、子场景克隆还留着"）。
        SceneDocument parentDoc = parentScene.Document;
        int refreshed = 0;
        foreach (SceneGraphNode child in parentScene.Children)
        {
            if (child.Document == null || child.IsMissing) continue;
            if (!SceneNodeReferenceCodec.ContainsReference(child.Document.Root)) continue;
            SceneNodeReferenceCodec.RefreshInPlace(child.Document, parentDoc);
            refreshed++;
        }
        // 预览关卡不在组合图里，RefreshInPlace 的循环扫不到它；外壳根部改动要单独标脏预览。
        if (parentScene.IsRoot) MarkPreviewLevelRefreshIfNeeded();
        if (refreshed > 0 && reload) ReloadScene(preserveCamera: true);
        return refreshed;
    }

    /// <summary>最近一次引用操作结果。</summary>
    public string LastNodeReferenceMessage { get; private set; } = string.Empty;

    /// <summary>某节点是否处在"引用实例"里（引用根或克隆体）。</summary>
    public static bool IsInReferenceInstance(SceneNodeData? node)
    {
        if (node == null) return false;
        if (node.ReferenceNodeGuid is Guid) return true;
        return node.ReferenceSourceGuid is Guid;
    }

    /// <summary>引用实例根（引用根自身或克隆体所属的根）。</summary>
    public static SceneNodeData? ReferenceRootOf(SceneNodeData? node)
    {
        if (node == null) return null;
        if (node.ReferenceNodeGuid is Guid) return node;
        return node.ReferenceInstanceRoot;
    }

    /// <summary>
    /// 在当前工作区里找出"引用了该节点"的全部子场景引用（父节点删除前用）。
    /// </summary>
    public List<(SceneGraphNode Scene, SceneNodeData ReferenceRoot)> FindReferencesTo(Guid nodeGuid)
    {
        var hits = new List<(SceneGraphNode, SceneNodeData)>();
        if (Workspace == null) return hits;
        foreach (SceneGraphNode scene in Workspace.Graph.EnumeratePreOrder())
        {
            if (scene.Document == null || scene.IsRoot) continue;
            foreach (SceneNodeData child in scene.Document.Root.Children)
            {
                foreach (SceneNodeData reference in EnumerateReferenceRoots(child))
                    if (reference.ReferenceNodeGuid == nodeGuid) hits.Add((scene, reference));
            }
        }
        return hits;
    }

    private static IEnumerable<SceneNodeData> EnumerateReferenceRoots(SceneNodeData node)
    {
        if (node.ReferenceNodeGuid is Guid) yield return node;
        foreach (SceneNodeData child in node.Children)
            foreach (SceneNodeData item in EnumerateReferenceRoots(child))
                yield return item;
    }

    /// <summary>
    /// 父节点删除前的引用确认：列出"哪些子场景引用了它"，用户确认后继续（引用会在同一命令里被移除）。
    /// </summary>
    public bool ConfirmDeleteWithReferences(SceneNodeData node, out int referenceCount)
    {
        var hits = FindReferencesTo(node.Guid);
        referenceCount = hits.Count;
        if (hits.Count == 0) return true;
        var lines = hits
            .GroupBy(h => h.Scene.PathLabel, StringComparer.Ordinal)
            .Select(g => $"{g.Key}（{g.Count()} 处引用）")
            .ToList();
        if (NodeReferenceDeleteConfirmOverride != null)
            return NodeReferenceDeleteConfirmOverride(node.Name, lines);
        string list = string.Join("\n", lines.Select(l => "  · " + l));
        return System.Windows.Forms.MessageBox.Show(
            $"节点《{node.Name}》正被以下子场景引用：\n\n{list}\n\n" +
            "删除后这些引用会<b>自动移除</b>（子场景里该引用的所有内容与覆盖一起消失，父场景其它节点不受影响）。\n\n确定删除？",
            "删除被引用的节点", System.Windows.Forms.MessageBoxButtons.YesNo,
            System.Windows.Forms.MessageBoxIcon.Warning) == System.Windows.Forms.DialogResult.Yes;
    }

    /// <summary>
    /// 构造"移除各子场景里指向该节点的引用"的文档命令（<b>不</b>入栈；调用方与父节点删除组成 CompositeCommand）。
    /// <para>★ Undo 由组合命令逆序执行：先恢复父节点、再恢复各子场景引用。</para>
    /// </summary>
    public List<DocSnapshotCommand> CreateReferenceRemovalCommands(Guid targetGuid)
    {
        var commands = new List<DocSnapshotCommand>();
        if (Workspace == null) return commands;
        foreach (SceneGraphNode scene in Workspace.Graph.EnumeratePreOrder().ToList())
        {
            if (scene.Document == null || scene.IsRoot) continue;
            if (!HasReferenceTo(scene.Document.Root, targetGuid)) continue;
            SceneGraphNode captured = scene;
            commands.Add(new DocSnapshotCommand("移除引用（父节点删除）", captured.Document!,
                d => ApplyDocumentToScene(captured, d),
                () => RemoveReferenceNodes(captured.Document!.Root, targetGuid)));
        }
        return commands;
    }

    private static bool HasReferenceTo(SceneNodeData parent, Guid targetGuid)
    {
        foreach (SceneNodeData child in parent.Children)
        {
            if (child.ReferenceNodeGuid == targetGuid) return true;
            if (HasReferenceTo(child, targetGuid)) return true;
        }
        return false;
    }

    /// <summary>定位到引用目标（切到父场景并选中该节点）。</summary>
    public bool LocateReferenceTarget(SceneNodeData referenceRoot)
    {
        if (referenceRoot?.ReferenceNodeGuid is not Guid target || Document == null || Workspace == null)
            return false;
        SceneGraphNode? scene = Workspace.Graph.FindByDocument(Document);
        SceneGraphNode? parent = scene?.Parent;
        if (parent == null) return false;
        SetActiveScene(parent);
        SelectNode(target);
        return true;
    }

    /// <summary>从当前工作区所有子场景文档里移除"指向该节点"的引用（删除父节点时调用）。</summary>
    public int RemoveReferencesTo(Guid nodeGuid)
    {
        int removed = 0;
        if (Workspace == null) return 0;
        foreach (SceneGraphNode scene in Workspace.Graph.EnumeratePreOrder())
        {
            if (scene.Document == null || scene.IsRoot) continue;
            removed += RemoveReferenceNodes(scene.Document.Root, nodeGuid);
        }
        return removed;
    }

    private static int RemoveReferenceNodes(SceneNodeData parent, Guid targetGuid)
    {
        int removed = 0;
        for (int i = 0; i < parent.Children.Count; i++)
        {
            SceneNodeData child = parent.Children[i];
            if (child.ReferenceNodeGuid == targetGuid) { parent.Children.RemoveAt(i); i--; removed++; continue; }
            removed += RemoveReferenceNodes(child, targetGuid);
        }
        return removed;
    }
}
