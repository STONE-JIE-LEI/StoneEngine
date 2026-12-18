using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Editor.Commands;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// 场景节点剪贴板：复制 / 原地复制 / 粘贴 / 剪切。
/// <para>
/// 剪贴板保存的是节点子树的<b>深拷贝快照</b>（<see cref="SceneDocumentCodec.CloneNode"/>）；
/// 粘贴/原地复制会为整棵子树重新分配 Guid（并重映射子树内部的节点引用），再通过
/// <see cref="DocSnapshotCommand"/> 写入文档，因此一次操作 = 一步撤销。
/// </para>
/// <para>
/// 粘贴目标：有选中节点时粘到选中节点下（最后子节点），无选中时粘到根节点；
/// 「原地复制」与原件同级、紧跟在原件之后，并保持完全相同的本地变换。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    private SceneNodeData? _nodeClipboard;

    /// <summary>内部节点剪贴板是否有可粘贴内容。</summary>
    public bool HasNodeClipboard => _nodeClipboard != null;

    /// <summary>当前是否可执行粘贴（有剪贴板内容、文档可用且不在运行/构建中）。</summary>
    public bool CanPasteNode => _nodeClipboard != null && Document != null && !IsPlaying && !IsPlayBuilding;

    /// <summary>把选中节点（含子树）复制到内部剪贴板；不改文档、不入撤销栈。</summary>
    public void CopySelectedNode()
    {
        if (Document == null || IsPlaying || IsPlayBuilding) return;
        SceneNodeData? node = FindSelectedDocNode();
        if (node == null) return;
        _nodeClipboard = SceneDocumentCodec.CloneNode(node);
        ShowToast("已复制节点：" + node.Name, 1.5f);
    }

    /// <summary>剪切选中节点：复制到内部剪贴板后删除；删除沿用原有引用确认与一步撤销。</summary>
    public void CutSelectedNode()
    {
        if (Document == null || IsPlaying || IsPlayBuilding) return;
        SceneNodeData? node = FindSelectedDocNode();
        if (node == null) return;
        Guid guid = node.Guid;
        string name = node.Name;
        _nodeClipboard = SceneDocumentCodec.CloneNode(node);
        RemoveNode(guid);
        if (Document != null && FindDocNode(Document, guid) == null)
            ShowToast("已剪切节点：" + name, 1.5f);
    }

    /// <summary>原地复制选中节点：同级、紧跟在原件之后，保持相同的本地变换。</summary>
    public void DuplicateSelectedNode()
    {
        if (Document == null || IsPlaying || IsPlayBuilding) return;
        SceneNodeData? source = FindSelectedDocNode();
        if (source == null) return;
        List<SceneNodeData>? siblings = FindSiblingList(source.Guid);
        if (siblings == null) return;

        SceneNodeData copy = SceneDocumentCodec.CloneNode(source);
        AssignFreshNodeGuids(copy);
        string baseName = string.IsNullOrWhiteSpace(source.Name) ? "节点" : source.Name;
        copy.Name = NextSpriteNodeName(siblings, baseName + " 副本");
        ApplyRootRenderOrder(copy, NodeOrdering.NextSiblingOrder(SiblingOrders(siblings)));
        Guid sourceGuid = source.Guid;
        Guid newGuid = copy.Guid;

        PushStructuralCommand(new DocSnapshotCommand("原地复制节点", Document, BindActiveSceneApply(), () =>
        {
            List<SceneNodeData>? currentSiblings = FindSiblingList(sourceGuid);
            if (currentSiblings == null) return;
            SceneNodeData? currentSource = FindDocNode(Document, sourceGuid);
            int index = currentSource == null ? -1 : currentSiblings.IndexOf(currentSource);
            currentSiblings.Insert(index >= 0 ? index + 1 : currentSiblings.Count, copy);
            SelectedNodeGuid = newGuid;
        }));
        ReloadScene();
    }

    /// <summary>
    /// 粘贴内部剪贴板：有选中节点时作为其最后一个子节点，无选中时挂到根节点。
    /// 新节点相对原快照偏移 (24, 24)，避免与原件完全重叠。
    /// </summary>
    public void PasteNode()
    {
        if (Document == null || _nodeClipboard == null || IsPlaying || IsPlayBuilding) return;
        SceneNodeData snapshot = _nodeClipboard;
        SceneNodeData? selectedParent = SelectedNodeGuid is Guid selectedGuid
            ? FindDocNode(Document, selectedGuid)
            : null;
        List<SceneNodeData> siblings = selectedParent?.Children ?? Document.Root.Children;

        SceneNodeData copy = SceneDocumentCodec.CloneNode(snapshot);
        AssignFreshNodeGuids(copy);
        string baseName = string.IsNullOrWhiteSpace(snapshot.Name) ? "节点" : snapshot.Name;
        copy.Name = NextSpriteNodeName(siblings, baseName);
        OffsetNodeLocalPosition(copy, 24f, 24f);
        ApplyRootRenderOrder(copy, NodeOrdering.NextSiblingOrder(SiblingOrders(siblings)));
        Guid newGuid = copy.Guid;
        Guid? parentGuid = selectedParent?.Guid;

        PushStructuralCommand(new DocSnapshotCommand("粘贴节点", Document, BindActiveSceneApply(), () =>
        {
            SceneNodeData? parent = parentGuid is Guid pg ? FindDocNode(Document, pg) : null;
            List<SceneNodeData> target = parent?.Children ?? Document.Root.Children;
            target.Add(copy);
            SelectedNodeGuid = newGuid;
        }));
        ReloadScene();
    }

    /// <summary>为克隆子树的每个节点分配新 Guid，并重映射子树内部的引用字段。</summary>
    private static void AssignFreshNodeGuids(SceneNodeData root)
    {
        var order = new List<SceneNodeData>();
        var map = new Dictionary<Guid, Guid>();
        Collect(root);
        foreach (SceneNodeData node in order)
            map[node.Guid] = Guid.NewGuid();

        foreach (SceneNodeData node in order)
        {
            node.Guid = map[node.Guid];
            if (node.ReferenceNodeGuid is Guid refGuid && map.TryGetValue(refGuid, out Guid freshRef))
                node.ReferenceNodeGuid = freshRef;
            if (node.ReferenceAttachTo is Guid attachTo && map.TryGetValue(attachTo, out Guid freshAttach))
                node.ReferenceAttachTo = freshAttach;
            // 引用克隆的来源标记只对父场景展开态有意义；新副本不再声明为原始展开体。
            node.ReferenceSourceGuid = null;
        }

        void Collect(SceneNodeData node)
        {
            order.Add(node);
            foreach (SceneNodeData child in node.Children)
                Collect(child);
        }
    }

    /// <summary>把节点根 Transform 的本地 Position 偏移 (dx, dy)（子节点相对位置保持不变）。</summary>
    private static void OffsetNodeLocalPosition(SceneNodeData node, float dx, float dy)
    {
        string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
        SceneComponentData? transform = node.Components.Find(c => c.Type == transformKey);
        if (transform == null) return;

        Vector3 position = Vector3.Zero;
        if (transform.Properties.TryGetValue("Position", out JsonElement? raw) && raw is JsonElement el)
        {
            try
            {
                position = el.Deserialize<Vector3>(SceneAssetSerializer.JsonOptions);
            }
            catch
            {
                position = Vector3.Zero;
            }
        }
        position.X += dx;
        position.Y += dy;
        transform.Properties["Position"] = SceneAssetSerializer.ValueToJson(position, typeof(Vector3));
    }

    /// <summary>给克隆节点的根级可渲染组件分配新的同级排序值（避免与原件排序值相同导致叠放顺序不确定）。</summary>
    private void ApplyRootRenderOrder(SceneNodeData node, int order)
    {
        foreach (SceneComponentData comp in node.Components)
        {
            if (IsRenderableComponentType(comp.Type))
                WriteOrderProperty(comp, order);
        }
    }
}
