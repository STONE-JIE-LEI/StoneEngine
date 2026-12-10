using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// EditorApp 的<b>节点模板（P2：创作与实例化 UI）</b>。
/// <para>
/// 数据层（折叠/展开/覆盖）在引擎 <see cref="NodeTemplateCodec"/>；这里只做编辑器动作：
/// 另存为模板、模板标签、实例化、拆离、模板保存后的实例同步。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    /// <summary>「另存为模板」对话框状态（UI 帧之间不持有实例，与「添加节点」同款）。</summary>
    internal bool ShowSaveTemplateDialog;
    internal Guid TemplateDialogNodeGuid;
    internal string TemplateDialogAssetName = "Templates/NewTemplate";
    internal string TemplateDialogDescription = string.Empty;
    internal bool TemplateDialogReplaceOriginal = true;
    internal string TemplateDialogError = string.Empty;

    /// <summary>最近的模板操作结果（供自检/状态栏读取）。</summary>
    public string LastTemplateMessage { get; private set; } = string.Empty;

    /// <summary>模板资产扩展名（转发常量，UI 少一处字面量）。</summary>
    public const string TemplateExtension = NodeTemplateAsset.Extension;

    // ======================================================================
    //  路径 / 资产名
    // ======================================================================

    /// <summary>模板资产路径（Content 下；已存在/不存在都返回路径，不检查存在性）。</summary>
    public string? ResolveTemplatePath(string assetName)
    {
        if (Project == null || string.IsNullOrWhiteSpace(assetName)) return null;
        string rel = assetName.Replace('\\', '/').Trim();
        if (rel.EndsWith(TemplateExtension, StringComparison.OrdinalIgnoreCase))
            rel = rel[..^TemplateExtension.Length];
        return Path.GetFullPath(Path.Combine(Project.ContentDir,
            (rel + TemplateExtension).Replace('/', Path.DirectorySeparatorChar)));
    }

    /// <summary>由磁盘路径反推资产名（相对 Content、去扩展、<c>/</c> 分隔）。</summary>
    public string AssetNameForTemplatePath(string fullPath)
    {
        if (Project != null)
        {
            string rel = Path.GetRelativePath(Project.ContentDir, fullPath).Replace('\\', '/');
            if (!rel.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(rel))
            {
                if (rel.EndsWith(TemplateExtension, StringComparison.OrdinalIgnoreCase))
                    rel = rel[..^TemplateExtension.Length];
                return rel;
            }
        }
        return Path.GetFileNameWithoutExtension(fullPath);
    }

    /// <summary>下一个可用的模板资产名（<c>Templates/&lt;Base&gt;</c> → 冲突时追加序号）。</summary>
    public string NextTemplateAssetName(string baseName)
    {
        string stem = string.IsNullOrWhiteSpace(baseName) ? "Template" : baseName.Trim();
        if (!stem.Contains('/')) stem = "Templates/" + stem;
        string candidate = stem;
        for (int i = 2; i < 1000; i++)
        {
            string? path = ResolveTemplatePath(candidate);
            if (path == null || !File.Exists(path)) return candidate;
            candidate = stem + i;
        }
        return stem + Guid.NewGuid().ToString("N")[..4];
    }

    // ======================================================================
    //  另存为模板
    // ======================================================================

    /// <summary>打开「另存为模板」对话框（层级面板右键入口）。</summary>
    public bool RequestSaveNodeAsTemplate(Guid nodeGuid)
    {
        SceneNodeData? node = Document == null ? null : FindDocNode(Document, nodeGuid);
        if (node == null) { ShowToast("请先选中一个节点", 3f); return false; }
        if (NodeTemplateAsset.ContainsInstances(node))
        {
            ShowToast("该节点子树内含模板实例，v1 不支持嵌套模板", 5f);
            return false;
        }
        if (SceneNodeReferenceCodec.ContainsReference(node))
        {
            ShowToast("该节点子树内含\"父场景引用\"，不能存为模板（先用「拆离实例/移除引用」脱钩）", 5f);
            return false;
        }
        TemplateDialogNodeGuid = nodeGuid;
        TemplateDialogAssetName = NextTemplateAssetName(node.Name);
        TemplateDialogDescription = string.Empty;
        TemplateDialogReplaceOriginal = true;
        TemplateDialogError = string.Empty;
        ShowSaveTemplateDialog = true;
        return true;
    }

    /// <summary>
    /// 把节点保存为模板资产；<paramref name="replaceOriginal"/> = 用实例替换原节点（一条可撤销命令）。
    /// </summary>
    /// <returns>成功返回资产名（失败返回 null）。</returns>
    public string? SaveNodeAsTemplate(Guid nodeGuid, string assetName, string description, bool replaceOriginal)
    {
        if (RejectWriteDuringPlay("保存模板")) return null;
        if (Document == null || Project == null) { LastTemplateMessage = "未打开工程/场景"; return null; }
        SceneNodeData? node = Document == null ? null : FindDocNode(Document, nodeGuid);
        if (node == null) { LastTemplateMessage = "节点不存在"; return null; }
        if (NodeTemplateAsset.ContainsInstances(node)) { LastTemplateMessage = "v1 不支持嵌套模板"; return null; }
        if (SceneNodeReferenceCodec.ContainsReference(node))
        {
            LastTemplateMessage = "子树内含父场景引用，不能存为模板（先移除引用/拆离该子树）";
            ShowToast(LastTemplateMessage, 5f);
            return null;
        }

        string? path = ResolveTemplatePath(assetName);
        if (path == null) { LastTemplateMessage = "模板路径非法"; return null; }
        bool exists = File.Exists(path);
        if (exists && !ConfirmOverwriteTemplate(assetName)) return null;

        try
        {
            var asset = new NodeTemplateAsset
            {
                Name = Path.GetFileNameWithoutExtension(path),
                Description = description ?? string.Empty,
                Revision = exists ? NodeTemplateAsset.LoadFromFile(path).Revision + 1 : 1,
                Guid = exists ? NodeTemplateAsset.LoadFromFile(path).Guid : Guid.NewGuid(),
                SavedUtc = DateTime.UtcNow.ToString("o"),
                Source = new NodeTemplateSourceInfo
                {
                    Scene = SceneFile != null && Project != null
                        ? Path.GetRelativePath(Project.RootPath, SceneFile).Replace('\\', '/') : null,
                    Node = ActiveSceneNode?.PathLabel,
                },
            };
            asset.Root = SceneDocumentCodec.CloneNode(node);
            ClearTemplateMarkers(asset.Root);
            asset.SaveToFile(path);

            RefreshCatalog();   // assets.json / 资源注册 / 下拉列表

            string resolvedName = AssetNameForTemplatePath(path);
            if (replaceOriginal)
            {
                ReplaceNodeWithTemplateInstance(nodeGuid, resolvedName, asset);
            }
            else
            {
                Workspace?.MarkDirty(ActiveSceneNode);
                ReloadScene();
            }
            LastTemplateMessage = "已保存模板：" + resolvedName + (replaceOriginal ? "（原节点已替换为实例）" : "");
            DebugLog.Info("[模板] " + LastTemplateMessage);
            ShowToast(LastTemplateMessage, 4f);
            return resolvedName;
        }
        catch (Exception ex)
        {
            LastTemplateMessage = "保存模板失败：" + ex.Message;
            DebugLog.Error("[模板] 保存失败", ex);
            ShowToast(LastTemplateMessage, 5f);
            return null;
        }
    }

    /// <summary>覆写已有模板的确认（非交互环境直接放行，由自检断言兜底）。</summary>
    private static bool ConfirmOverwriteTemplate(string assetName)
    {
        return System.Windows.Forms.MessageBox.Show(
            $"模板《{assetName}》已存在，是否覆盖？", "覆盖模板",
            System.Windows.Forms.MessageBoxButtons.YesNo,
            System.Windows.Forms.MessageBoxIcon.Question) == System.Windows.Forms.DialogResult.Yes;
    }

    /// <summary>把节点替换成模板实例（原地、可撤销；Transform 以覆盖保底，视觉不跳）。</summary>
    private void ReplaceNodeWithTemplateInstance(Guid nodeGuid, string assetName, NodeTemplateAsset asset)
    {
        SceneNodeData? node = Document == null ? null : FindDocNode(Document, nodeGuid);
        List<SceneNodeData>? siblings = FindSiblingList(nodeGuid);
        if (node == null || siblings == null) return;
        int index = siblings.IndexOf(node);
        if (index < 0) return;

        // 记录原 Transform（Position/Rotation/Scale），替换后写成覆盖 —— 否则实例会回到模板里的位置
        var preserved = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
        string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
        SceneComponentData? sourceTransform = node.Components.FirstOrDefault(c => c.Type == transformKey);
        if (sourceTransform != null)
        {
            foreach (string key in new[] { "Position", "Rotation", "Scale" })
                if (sourceTransform.Properties.TryGetValue(key, out JsonElement? value) && value.HasValue)
                    preserved[key] = value;
        }

        Guid instanceGuid = Guid.NewGuid();
        PushStructuralCommand(new DocSnapshotCommand("另存为模板并替换", Document, BindActiveSceneApply(), () =>
        {
            var instance = new SceneNodeData
            {
                Name = node.Name,
                Guid = instanceGuid,
                IsTemplateRoot = true,
                TemplateAsset = assetName,
                TemplateRevision = asset.Revision,
            };
            siblings[index] = instance;
            NodeTemplateCodec.Inflate(Document, SceneAssetSerializer.TemplateSource);
            SceneNodeData? expanded = FindDocNode(Document, instanceGuid);
            if (expanded != null && expanded.TemplateNodeId is Guid rootTemplateId)
            {
                SceneComponentData? targetTransform = expanded.Components.FirstOrDefault(c => c.Type == transformKey);
                foreach (var pair in preserved)
                {
                    AddOrReplaceOverride(expanded, rootTemplateId, TemplateOverrideKinds.Property,
                        transformKey, pair.Key, pair.Value);
                    // 覆盖表只影响"下次展开"；当前内存树已展开，必须同步写进组件，否则视觉跳回模板值
                    if (targetTransform != null && pair.Value.HasValue)
                        targetTransform.Properties[pair.Key] = pair.Value;
                }
            }
            SelectedNodeGuid = instanceGuid;
        }));
        ReloadScene();
    }

    /// <summary>清掉一棵子树上的全部模板标记（保存为模板时用：模板根不应带实例身份）。</summary>
    private static void ClearTemplateMarkers(SceneNodeData node)
    {
        node.TemplateAsset = null;
        node.TemplateNodeId = null;
        node.IsTemplateRoot = false;
        node.TemplateRevision = 0;
        node.TemplateAttachTo = null;
        node.TemplateOverrides = null;
        node.TemplateExpanded = false;
        foreach (SceneNodeData child in node.Children) ClearTemplateMarkers(child);
    }

    // ======================================================================
    //  实例化 / 拆离
    // ======================================================================

    /// <summary>
    /// 在当前场景实例化模板。
    /// </summary>
    /// <param name="assetName">模板资产名（如 <c>Templates/Player</c>）。</param>
    /// <param name="parentGuid">父节点（null = 根）。</param>
    /// <param name="worldPosition">世界落点（null = 模板自带位置）。</param>
    /// <returns>新实例根 Guid；失败返回 null。</returns>
    public Guid? InstantiateTemplate(string assetName, Guid? parentGuid, Vector3? worldPosition)
    {
        if (Document == null || Project == null) return null;
        string? path = ResolveTemplatePath(assetName);
        if (path == null || !File.Exists(path))
        {
            ShowToast("模板不存在：" + assetName, 4f);
            return null;
        }
        NodeTemplateAsset asset;
        try { asset = NodeTemplateAsset.LoadFromFile(path); }
        catch (Exception ex)
        {
            ShowToast("模板解析失败：" + ex.Message, 5f);
            DebugLog.Error("[模板] 解析失败", ex);
            return null;
        }
        if (asset.ContainsInstances())
        {
            ShowToast("模板内暂不支持嵌套模板（v1）", 5f);
            return null;
        }

        string resolved = AssetNameForTemplatePath(path);
        string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
        Guid instanceGuid = Guid.NewGuid();
        Guid parent = parentGuid ?? Guid.Empty;
        PushStructuralCommand(new DocSnapshotCommand("实例化模板", Document, BindActiveSceneApply(), () =>
        {
            var instance = new SceneNodeData
            {
                Name = asset.Root.Name,
                Guid = instanceGuid,
                IsTemplateRoot = true,
                TemplateAsset = resolved,
                TemplateRevision = asset.Revision,
            };
            List<SceneNodeData> target = parent != Guid.Empty && FindDocNode(Document, parent) is { } parentNode
                ? parentNode.Children
                : Document.Root.Children;
            target.Add(instance);
            // ★ 内存里必须立刻展开：展开原本只发生在"装载"，否则新建的实例在编辑器里是个空节点
            NodeTemplateCodec.Inflate(Document, SceneAssetSerializer.TemplateSource);
            if (worldPosition is Vector3 pos && FindDocNode(Document, instanceGuid) is { } expanded
                && expanded.TemplateNodeId is Guid rootTemplateId)
            {
                JsonElement? value = SceneAssetSerializer.ValueToJson(pos, typeof(Vector3));
                AddOrReplaceOverride(expanded, rootTemplateId, TemplateOverrideKinds.Property,
                    transformKey, "Position", value);
                SceneComponentData? transform = expanded.Components.FirstOrDefault(c => c.Type == transformKey);
                if (transform != null && value.HasValue) transform.Properties["Position"] = value;
            }
            SelectedNodeGuid = instanceGuid;
        }));
        ReloadScene();
        LastTemplateMessage = "已实例化模板：" + resolved;
        return instanceGuid;
    }

    /// <summary>在一份实例根的覆盖表里新增/替换一条覆盖（同键去重）。</summary>
    public static void AddOrReplaceOverride(SceneNodeData instanceRoot, Guid templateNodeId,
        string kind, string host, string name, JsonElement? value)
    {
        instanceRoot.TemplateOverrides ??= new List<TemplatePropertyOverride>();
        var existing = instanceRoot.TemplateOverrides.FirstOrDefault(o =>
            o.NodeId == templateNodeId && string.Equals(o.Host, host, StringComparison.Ordinal)
            && string.Equals(o.Name, name, StringComparison.Ordinal));
        if (existing != null)
        {
            existing.Kind = kind;
            existing.Value = value;
            return;
        }
        instanceRoot.TemplateOverrides.Add(new TemplatePropertyOverride
        {
            NodeId = templateNodeId, Kind = kind, Host = host, Name = name, Value = value,
        });
    }

    /// <summary>沿文档父链找到最近的实例根（节点本身是实例根则返回自身）。</summary>
    public SceneNodeData? FindInstanceRoot(Guid nodeGuid)
    {
        SceneNodeData? node = Document == null ? null : FindDocNode(Document, nodeGuid);
        if (node == null || Document == null) return null;
        SceneNodeData? current = node;
        while (current != null)
        {
            if (current.IsTemplateRoot && !string.IsNullOrEmpty(current.TemplateAsset)) return current;
            current = FindDocParent(Document.Root, current.Guid);
        }
        return null;
    }

    /// <summary>
    /// 拆离实例：子树转成普通节点（清标记；覆盖值已在内存在展开树里，等于"烧录"）。
    /// 结构命令，可撤销。
    /// </summary>
    public bool UnpackInstance(Guid anyNodeGuid)
    {
        SceneNodeData? instanceRoot = FindInstanceRoot(anyNodeGuid);
        if (instanceRoot == null)
        {
            ShowToast("所选节点不在模板实例内", 3.5f);
            return false;
        }
        Guid rootGuid = instanceRoot.Guid;
        PushStructuralCommand(new DocSnapshotCommand("拆离模板实例", Document, BindActiveSceneApply(), () =>
        {
            SceneNodeData? root = FindDocNode(Document, rootGuid);
            if (root != null) ClearTemplateMarkers(root);
            SelectedNodeGuid = rootGuid;
        }));
        ReloadScene();
        LastTemplateMessage = "已拆离模板实例（此后与模板脱钩）";
        DebugLog.Info("[模板] " + LastTemplateMessage);
        ShowToast(LastTemplateMessage, 4f);
        return true;
    }

    // ======================================================================
    //  覆盖（P3）：判断 / 写回 / 还原
    // ======================================================================

    /// <summary>节点的实例根（优先用展开期挂好的运行时指针；没有指针时回退树搜索）。</summary>
    public static SceneNodeData? InstanceRootOf(SceneNodeData? node)
    {
        if (node == null) return null;
        // 模板实例根
        if (node.IsTemplateRoot && !string.IsNullOrEmpty(node.TemplateAsset)) return node;
        if (node.TemplateInstanceRoot != null) return node.TemplateInstanceRoot;
        // 跨场景引用实例（含引用根自身与克隆体）
        return ReferenceRootOf(node);
    }

    /// <summary>实例内节点的"来源节点 Id"：模板实例用 TemplateNodeId，引用实例用 ReferenceSourceGuid。</summary>
    private static Guid? InstanceSourceId(SceneNodeData? node)
    {
        if (node == null) return null;
        if (node.TemplateNodeId is Guid templateId) return templateId;
        if (node.ReferenceSourceGuid is Guid sourceId) return sourceId;
        return node.ReferenceNodeGuid;   // 引用根：目标节点 Guid
    }

    /// <summary>覆盖宿主的判定：节点自身属性用 <c>$node</c>，组件属性用组件类型键。</summary>
    public static string ResolveOverrideHost(SceneNodeData node, string typeKey)
        => node.Components.Any(c => string.Equals(c.Type, typeKey, StringComparison.Ordinal))
            ? typeKey
            : TemplateOverrideHosts.Node;

    /// <summary>该属性当前是否处于"实例覆盖"状态（检查器标 [覆盖] 用；O(覆盖数)）。</summary>
    public bool IsTemplateOverride(SceneNodeData? node, string typeKey, string propName)
    {
        SceneNodeData? root = InstanceRootOf(node);
        if (root?.TemplateOverrides == null || InstanceSourceId(node) is not Guid tid) return false;
        string host = ResolveOverrideHost(node!, typeKey);
        foreach (TemplatePropertyOverride item in root.TemplateOverrides)
        {
            if (item.NodeId == tid && string.Equals(item.Host, host, StringComparison.Ordinal)
                && string.Equals(item.Name, propName, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>该组件/节点宿主上是否存在任意覆盖（检查器组件头据此默认展开，让覆盖显式可见）。</summary>
    public bool HasTemplateOverrideForHost(SceneNodeData? node, string typeKey)
    {
        SceneNodeData? root = InstanceRootOf(node);
        if (root?.TemplateOverrides == null || InstanceSourceId(node) is not Guid tid) return false;
        string host = ResolveOverrideHost(node!, typeKey);
        foreach (TemplatePropertyOverride item in root.TemplateOverrides)
            if (item.NodeId == tid && string.Equals(item.Host, host, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// 把一次属性写入路由成"实例覆盖"。仅在<b>非播放态</b>、且目标节点是模板派生节点时生效。
    /// <para>
    /// ★ 文档里的属性值<b>仍然照写</b>：检查器/拾取读的是内存文档与实况组件，不写会让 UI 显示旧值；
    /// 落盘时模板派生节点的组件/属性会被 <see cref="NodeTemplateCodec.Deflate"/> 整棵剥掉，
    /// 所以"覆盖表才是持久真相"这一点没有被破坏。
    /// </para>
    /// </summary>
    /// <returns>true = 已写入覆盖表。</returns>
    public bool TryWriteTemplateOverride(Guid nodeGuid, string typeKey, string propName, object? value,
        ScenePropertyInfo? info, bool nodeHost)
    {
        if (IsPlaying || Document == null || info == null) return false;
        SceneNodeData? node = FindDocNode(Document, nodeGuid);
        SceneNodeData? root = InstanceRootOf(node);
        if (node == null || InstanceSourceId(node) is not Guid tid || root == null) return false;

        string host = nodeHost ? TemplateOverrideHosts.Node : typeKey;
        JsonElement? json = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
        AddOrReplaceOverride(root, tid, TemplateOverrideKinds.Property, host, propName, json);
        return true;
    }

    /// <summary>还原单条覆盖（值回落到模板基准；一条结构命令，可撤销）。</summary>
    public bool RevertTemplateOverride(SceneNodeData node, string typeKey, string propName)
    {
        if (Document == null) return false;
        SceneNodeData? root = InstanceRootOf(node);
        if (root?.TemplateOverrides == null || InstanceSourceId(node) is not Guid tid) return false;
        string host = ResolveOverrideHost(node, typeKey);
        TemplatePropertyOverride? record = root.TemplateOverrides.FirstOrDefault(o =>
            o.NodeId == tid && string.Equals(o.Host, host, StringComparison.Ordinal)
            && string.Equals(o.Name, propName, StringComparison.Ordinal));
        if (record == null) return false;

        JsonElement? baseValue = ReadInstanceBase(root, tid, host, propName);

        Guid nodeGuid = node.Guid;
        PushStructuralCommand(new DocSnapshotCommand("还原模板覆盖", Document!, BindActiveSceneApply(), () =>
        {
            SceneNodeData? target = FindDocNode(Document!, nodeGuid);
            SceneNodeData? targetRoot = InstanceRootOf(target);
            targetRoot?.TemplateOverrides?.RemoveAll(o =>
                o.NodeId == tid && string.Equals(o.Host, host, StringComparison.Ordinal)
                && string.Equals(o.Name, propName, StringComparison.Ordinal));
            WriteDocProperty(target, host, propName, baseValue);
        }));
        ReloadScene();
        LastTemplateMessage = "已还原覆盖：" + propName;
        return true;
    }

    /// <summary>还原实例上的全部覆盖（一条可撤销命令）。</summary>
    public int RevertAllTemplateOverrides(Guid instanceRootGuid)
    {
        if (Document == null) return 0;
        SceneNodeData? root = FindDocNode(Document, instanceRootGuid);
        if (root?.TemplateOverrides is not { Count: > 0 } overrides) return 0;
        int count = overrides.Count;
        PushStructuralCommand(new DocSnapshotCommand("还原全部模板覆盖", Document!, BindActiveSceneApply(), () =>
        {
            SceneNodeData? target = FindDocNode(Document!, instanceRootGuid);
            if (target?.TemplateOverrides == null) return;
            foreach (TemplatePropertyOverride record in target.TemplateOverrides.ToList())
            {
                SceneNodeData? node = FindInstanceNodeBySource(target, record.NodeId);
                JsonElement? baseValue = ReadInstanceBase(target, record.NodeId, record.Host, record.Name)
                    ?? record.Value;   // 基准找不到时保持现值
                WriteDocProperty(node, record.Host, record.Name, baseValue);
            }
            target.TemplateOverrides.Clear();
        }));
        ReloadScene();
        LastTemplateMessage = $"已还原 {count} 条覆盖";
        ShowToast(LastTemplateMessage, 4f);
        return count;
    }

    /// <summary>实例内按来源 Id 找节点（模板实例按 TemplateNodeId；引用实例按来源/目标 Guid）。</summary>
    private static SceneNodeData? FindInstanceNodeBySource(SceneNodeData root, Guid sourceId)
    {
        if (root.ReferenceNodeGuid is Guid || root.ReferenceSourceGuid is Guid)
            return SceneNodeReferenceCodec.FindBySourceGuid(root, sourceId);
        return NodeTemplateCodec.FindByTemplateId(root, sourceId);
    }

    /// <summary>读"实例覆盖"的基准值：模板实例取 .sntpl，引用实例取直接父场景文档。</summary>
    private JsonElement? ReadInstanceBase(SceneNodeData instanceRoot, Guid sourceId, string host, string propName)
    {
        if (instanceRoot.ReferenceNodeGuid is Guid || instanceRoot.ReferenceSourceGuid is Guid)
        {
            SceneDocument? parentDoc = FindParentDocumentOf(instanceRoot);
            if (parentDoc == null) return null;
            SceneNodeData? target = SceneNodeReferenceCodec.FindByGuid(parentDoc.Root, sourceId);
            return ReadTemplateBase(target, host, propName);
        }
        NodeTemplateAsset? template = LoadInstanceTemplate(instanceRoot);
        return template == null ? null
            : ReadTemplateBase(FindTemplateNode(template.Root, sourceId), host, propName);
    }

    /// <summary>找到"包含该节点的子场景文档"的父场景文档（引用基准用）。</summary>
    private SceneDocument? FindParentDocumentOf(SceneNodeData node)
    {
        if (Workspace == null || node == null) return null;
        foreach (SceneGraphNode scene in Workspace.Graph.EnumeratePreOrder())
        {
            if (scene.Document == null || scene.Parent?.Document == null) continue;
            if (!ReferenceEquals(scene.Document, Document) && !ContainsInstanceNode(scene.Document.Root, node)) continue;
            if (ContainsInstanceNode(scene.Document.Root, node)) return scene.Parent.Document;
        }
        return null;
    }

    private static bool ContainsInstanceNode(SceneNodeData parent, SceneNodeData node)
    {
        if (ReferenceEquals(parent, node)) return true;
        foreach (SceneNodeData child in parent.Children)
            if (ContainsInstanceNode(child, node)) return true;
        return false;
    }

    /// <summary>读取实例对应的模板资产（失败返回 null，不抛）。</summary>
    private NodeTemplateAsset? LoadInstanceTemplate(SceneNodeData instanceRoot)
    {
        string? path = ResolveTemplatePath(instanceRoot.TemplateAsset ?? string.Empty);
        if (path == null || !File.Exists(path)) return null;
        try { return NodeTemplateAsset.LoadFromFile(path); }
        catch (Exception ex)
        {
            DebugLog.Warn("[模板] 读取模板基准失败：" + ex.Message);
            return null;
        }
    }

    /// <summary>模板内按节点 Id 找节点。</summary>
    private static SceneNodeData? FindTemplateNode(SceneNodeData? root, Guid nodeId)
    {
        if (root == null) return null;
        if (root.Guid == nodeId) return root;
        foreach (SceneNodeData child in root.Children)
        {
            SceneNodeData? hit = FindTemplateNode(child, nodeId);
            if (hit != null) return hit;
        }
        return null;
    }

    /// <summary>取模板里某属性的基准值（无 = null）。</summary>
    private static JsonElement? ReadTemplateBase(SceneNodeData? templateNode, string host, string propName)
    {
        if (templateNode == null) return null;
        if (string.Equals(host, TemplateOverrideHosts.Node, StringComparison.Ordinal))
            return templateNode.Properties.TryGetValue(propName, out JsonElement? nodeValue) ? nodeValue : null;
        SceneComponentData? component = templateNode.Components.FirstOrDefault(
            c => string.Equals(c.Type, host, StringComparison.Ordinal));
        return component != null && component.Properties.TryGetValue(propName, out JsonElement? value) ? value : null;
    }

    /// <summary>把值直接写回内存文档（还原用；不走覆盖路由）。</summary>
    private static void WriteDocProperty(SceneNodeData? node, string host, string propName, JsonElement? value)
    {
        if (node == null) return;
        IDictionary<string, JsonElement?>? bag = string.Equals(host, TemplateOverrideHosts.Node, StringComparison.Ordinal)
            ? node.Properties
            : node.Components.FirstOrDefault(c => string.Equals(c.Type, host, StringComparison.Ordinal))?.Properties;
        if (bag == null) return;
        if (value is JsonElement element) bag[propName] = element.Clone();
        else bag.Remove(propName);
    }

    // ======================================================================
    //  模板标签（编辑 .sntpl）
    // ======================================================================

    /// <summary>打开模板标签（同文件已开则聚焦）。</summary>
    public SceneTab? OpenTemplateTab(string path, bool focus = true)
    {
        if (string.IsNullOrWhiteSpace(path) || Project == null) return null;
        string full = Path.GetFullPath(path);
        SceneTab? same = _tabs.FirstOrDefault(t => t.Kind == TabKind.Template
            && t.CanonicalPath != null && string.Equals(t.CanonicalPath, full, StringComparison.OrdinalIgnoreCase));
        if (same != null)
        {
            if (focus) ActivateTab(same);
            return same;
        }

        NodeTemplateAsset asset;
        try { asset = NodeTemplateAsset.LoadFromFile(full); }
        catch (Exception ex)
        {
            ShowToast("打开模板失败：" + ex.Message, 5f);
            DebugLog.Error("[模板] 打开失败", ex);
            return null;
        }

        var doc = asset.ToSceneDocument();
        var tab = new SceneTab("tmpl:" + full.ToLowerInvariant(), TabKind.Template,
            "[模板] " + asset.Name, full)
        {
            Workspace = new SceneWorkspace(new SceneDocumentGraph(new SceneGraphNode(doc))),
        };
        _tabs.Add(tab);
        if (focus) ActivateTab(tab);
        return tab;
    }

    /// <summary>保存活动模板标签（写 .sntpl，revision+1，随后同步实例）。</summary>
    public bool SaveActiveTemplate() => ActiveTab is { Kind: TabKind.Template } tab && SaveTemplateTab(tab);

    /// <summary>保存指定模板标签。</summary>
    public bool SaveTemplateTab(SceneTab tab)
    {
        if (tab?.Kind != TabKind.Template || tab.CanonicalPath == null || tab.Workspace == null) return false;
        if (IsPlaying) { ShowToast("运行预览中不能保存模板", 3.5f); return false; }
        SceneDocument doc = tab.Workspace.Root.Document;
        if (doc.Root.Children.Count == 0)
        {
            ShowToast("模板没有根节点，无法保存", 4f);
            return false;
        }
        if (NodeTemplateAsset.ContainsInstances(doc.Root))
        {
            ShowToast("模板内暂不支持嵌套模板（v1）：先拆离内层实例", 5f);
            return false;
        }
        try
        {
            NodeTemplateAsset asset = NodeTemplateAsset.LoadFromFile(tab.CanonicalPath);
            asset.ApplyFromSceneDocument(doc);
            asset.SaveToFile(tab.CanonicalPath);
            tab.Workspace.MarkClean(tab.Workspace.Root);
            tab.RebindPath(tab.CanonicalPath);
            tab.Title = "[模板] " + asset.Name;
            RefreshCatalog();
            string assetName = AssetNameForTemplatePath(tab.CanonicalPath);
            int synced = SyncTemplateInstances(assetName, tab);
            LastTemplateMessage = $"模板《{asset.Name}》已保存（rev {asset.Revision}），同步 {synced} 个标签";
            DebugLog.Info("[模板] " + LastTemplateMessage);
            ShowToast(LastTemplateMessage, 4f);
            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Error("[模板] 保存失败", ex);
            ShowToast("保存模板失败：" + ex.Message, 5f);
            return false;
        }
    }

    /// <summary>
    /// 模板保存后同步实例：能安全刷新的（无未保存改动）从磁盘重载；有未保存改动的标记待刷新。
    /// </summary>
    public int SyncTemplateInstances(string assetName, SceneTab? exceptTab)
    {
        int affected = 0;
        foreach (SceneTab tab in _tabs.ToList())
        {
            if (ReferenceEquals(tab, exceptTab) || tab.Kind != TabKind.Scene || tab.Workspace == null) continue;
            if (!HasInstanceOf(tab.Workspace, assetName)) continue;
            affected++;
            if (ReferenceEquals(tab, ActiveTab))
            {
                if (!TryRefreshTabFromDisk(tab))
                    ShowToast($"模板已更新；当前标签有未保存改动，保存后重新打开可见新内容", 5f);
            }
            else
            {
                tab.NeedsReload = true;
            }
        }
        return affected;
    }

    /// <summary>
    /// 刷新标签的模板戳；返回<b>是否有模板在编辑器外被改动</b>。
    /// <para>首次见到的模板只记戳（不算改动）；之后戳不一致 ⇒ true。</para>
    /// </summary>
    public bool RefreshTemplateStamps(SceneTab tab)
    {
        if (tab?.Workspace == null || tab.Kind != TabKind.Scene) return false;
        var source = SceneAssetSerializer.TemplateSource;
        if (source == null) return false;
        bool changed = false;
        foreach (SceneGraphNode node in tab.Workspace.Graph.EnumeratePreOrder())
        {
            if (node.Document == null) continue;
            foreach (SceneNodeData instance in NodeTemplateCodec.EnumerateInstances(node.Document.Root))
            {
                string name = instance.TemplateAsset ?? string.Empty;
                if (name.Length == 0) continue;
                long stamp = source.GetStamp(name);
                if (tab.TemplateStamps.TryGetValue(name, out long old) && old != stamp && stamp != 0)
                    changed = true;
                tab.TemplateStamps[name] = stamp;
            }
        }
        return changed;
    }

    /// <summary>标签工作区里是否存在该模板的实例。</summary>
    public static bool HasInstanceOf(SceneWorkspace workspace, string assetName)
    {
        foreach (SceneGraphNode node in workspace.Graph.EnumeratePreOrder())
        {
            if (node.Document == null) continue;
            foreach (SceneNodeData instance in NodeTemplateCodec.EnumerateInstances(node.Document.Root))
                if (string.Equals(instance.TemplateAsset, assetName, StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        return false;
    }

    /// <summary>
    /// 从磁盘重载标签文档（模板同步用）。仅在<b>无未保存改动</b>时执行，
    /// 且只换文档不换标签身份 —— 相机/选择保留。
    /// </summary>
    public bool TryRefreshTabFromDisk(SceneTab tab)
    {
        if (tab?.Workspace == null || tab.CanonicalPath == null) return false;
        // 共享子场景视图不拥有文档：刷新由拥有者标签做，这里直接清标记（同一实例自然更新）
        if (tab.IsSharedSubSceneTab) { tab.NeedsReload = false; return false; }
        if (tab.Workspace.HasUnsavedChanges) { tab.NeedsReload = true; return false; }
        try
        {
            SceneWorkspace ws = SceneWorkspace.Load(tab.CanonicalPath);
            EnsureMainCameraNode(ws.Root.Document);
            ws.ActiveNode = ws.Root;
            tab.Workspace = ws;
            tab.NeedsReload = false;
            tab.TemplateStamps.Clear();
            RefreshTemplateStamps(tab);
            tab.SceneFileStamps.Clear();
            RefreshSceneFileStamps(tab);
            tab.ExternalChangeDetected = false;
            if (ReferenceEquals(tab, ActiveTab))
            {
                SelectedNodeGuid = null;
                ReloadScene(preserveCamera: true);
            }
            DebugLog.Info("[模板] 已从磁盘刷新标签《" + tab.Title + "》");
            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Error("[模板] 刷新标签失败", ex);
            tab.NeedsReload = true;
            return false;
        }
    }
}
