using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>引用展开报告（告警 + 计数；自检断言与日志用）。</summary>
    public sealed class SceneNodeReferenceReport
    {
        /// <summary>告警（缺目标/非法位置/环等）。</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>成功展开的引用实例数。</summary>
        public int Expanded { get; set; }

        /// <summary>因父场景节点不存在而<b>自动移除</b>的引用数。</summary>
        public int RemovedMissingTarget { get; set; }

        /// <summary>因非法位置（根场景引用/嵌套引用/环/层级超限）被移除的引用数。</summary>
        public int RemovedInvalid { get; set; }

        /// <summary>并入引用下的临时子节点数。</summary>
        public int MergedTempChildren { get; set; }
    }

    /// <summary>
    /// <b>跨场景节点引用</b>（子场景 → 直接父场景的节点）的折叠/展开。
    /// <para>
    /// 语义（用户定调，不可动摇）：
    /// <list type="bullet">
    /// <item>引用是<b>指针</b>：磁盘只存"目标节点 Guid + 覆盖表 + 用户临时子节点"，目标子树整棵不落盘。</item>
    /// <item>装载时把目标子树克隆进<b>本子场景</b>；只有本子场景的 Scene 会跑它的初始化/更新/渲染/脚本。</item>
    /// <item>子场景里对引用节点的删除/销毁/子节点操作<b>只作用于这份克隆</b>，父场景文档与其它子场景零影响。</item>
    /// <item>目标节点被父场景删除 ⇒ 引用<b>自动移除</b>（覆盖与临时子节点一并丢弃，并给出告警）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 与模板实例的关系：共用"实例根 + 覆盖表"结构；v1 禁止嵌套（引用目标子树内不得再含引用，引用节点内也不得放模板实例）。
    /// </para>
    /// </summary>
    public static class SceneNodeReferenceCodec
    {
        /// <summary>展开深度上限（防手编文件构造的深链）。</summary>
        public const int MaxDepth = 8;

        // ==================================================================
        //  折叠（写盘前）
        // ==================================================================

        /// <summary>把引用节点折叠成磁盘形态（只留标记 + 覆盖表 + 临时子节点）。原地修改传入副本。</summary>
        public static void FoldInPlace(SceneDocument document)
        {
            if (document?.Root == null) return;
            FoldNode(document.Root);
        }

        private static void FoldNode(SceneNodeData node)
        {
            foreach (SceneNodeData child in node.Children.ToArray()) FoldNode(child);
            if (node.ReferenceNodeGuid is not Guid) return;

            // 用户临时子节点 = 非克隆体（ReferenceSourceGuid 为空）的节点；克隆体整棵丢弃
            var temp = new List<SceneNodeData>();
            CollectTempChildren(node, null, temp);
            if (temp.Count > 0)
            {
                var collection = new ReferenceChildCollection();
                foreach (SceneNodeData child in temp) collection.Add(child);
                node.ReferenceChildren = collection;
            }
            else if (node.ReferenceChildren is not { Count: > 0 })
            {
                // ★ 幂等：磁盘态再折叠一次时没有内存临时子节点，必须保留已有集合（否则用户子节点被抹掉）
                node.ReferenceChildren = null;
            }

            node.Children.Clear();
            // 目标自带的属性/组件不落盘（唯一事实源在父场景）；用户改过的部分在覆盖表里
            node.Properties.Clear();
            node.Components.Clear();
            node.ReferenceSourceGuid = null;
            node.ReferenceExpanded = false;
        }

        private static void CollectTempChildren(SceneNodeData parent, Guid? attachTo, List<SceneNodeData> output)
        {
            foreach (SceneNodeData child in parent.Children)
            {
                if (child.ReferenceSourceGuid is Guid sourceGuid)
                {
                    // 克隆体：继续下钻，用户挂在它下面的子节点归属到它
                    CollectTempChildren(child, sourceGuid, output);
                }
                else
                {
                    child.ReferenceAttachTo = attachTo;
                    output.Add(child);
                }
            }
        }

        // ==================================================================
        //  展开（装载后）
        // ==================================================================

        /// <summary>按组合图展开全部引用（父场景必须是图里该子场景的直接父）。</summary>
        public static void ExpandGraph(SceneDocumentGraph graph, SceneNodeReferenceReport? report = null,
            SceneDocument? externalParent = null)
        {
            if (graph?.Root == null) return;
            report ??= new SceneNodeReferenceReport();
            var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Walk(SceneGraphNode node)
            {
                SceneDocument? doc = node.Document;
                if (doc?.Root != null)
                {
                    // 关卡图没有父节点：允许调用方提供"外部父文档"（外壳场景），
                    // 这样关卡里的引用可以指向外壳节点（只在本关卡场景内生效）。
                    SceneDocument? parentDoc = node.Parent?.Document ?? externalParent;
                    ExpandChildren(doc.Root, parentDoc, node.PathLabel, report, visiting, 0);
                }
                foreach (SceneGraphNode child in node.Children) Walk(child);
            }

            Walk(graph.Root);
        }

        /// <summary>展开单个文档里的引用（父文档为 null ⇒ 根场景，其中的引用按非法移除）。</summary>
        public static void ExpandDocument(SceneDocument document, SceneDocument? parentDocument,
            SceneNodeReferenceReport? report = null)
        {
            report ??= new SceneNodeReferenceReport();
            if (document?.Root == null) return;
            ExpandChildren(document.Root, parentDocument, document.Name, report,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
        }

        private static void ExpandChildren(SceneNodeData parent, SceneDocument? parentDoc, string docLabel,
            SceneNodeReferenceReport report, HashSet<string> visiting, int depth)
        {
            for (int i = 0; i < parent.Children.Count; i++)
            {
                SceneNodeData child = parent.Children[i];
                if (child.ReferenceNodeGuid is Guid && !child.ReferenceExpanded && !LooksExpanded(child))
                {
                    SceneNodeData? expanded = Expand(child, parentDoc, docLabel, report, visiting, depth);
                    if (expanded == null)
                    {
                        parent.Children.RemoveAt(i);   // 缺目标/非法 ⇒ 自动移除引用
                        i--;
                        continue;
                    }
                    parent.Children[i] = expanded;
                    continue;
                }
                ExpandChildren(child, parentDoc, docLabel, report, visiting, depth);
            }
        }

        private static bool LooksExpanded(SceneNodeData node)
            => node.Children.Any(c => c.ReferenceSourceGuid is Guid);

        private static SceneNodeData? Expand(SceneNodeData data, SceneDocument? parentDoc, string docLabel,
            SceneNodeReferenceReport report, HashSet<string> visiting, int depth)
        {
            Guid targetGuid = data.ReferenceNodeGuid!.Value;
            if (parentDoc == null)
            {
                // 只允许引用"直接父场景"：根场景没有父 ⇒ 非法
                report.RemovedInvalid++;
                report.Warnings.Add($"[引用] 《{docLabel}》是根场景，不支持引用节点（目标 {targetGuid}），已移除该引用");
                return null;
            }
            if (depth >= MaxDepth)
            {
                report.RemovedInvalid++;
                report.Warnings.Add($"[引用] 《{docLabel}》引用嵌套超过 {MaxDepth} 层（目标 {targetGuid}），已移除");
                return null;
            }

            SceneNodeData? target = FindByGuid(parentDoc.Root, targetGuid);
            if (target == null)
            {
                // 决策：父场景删了节点 ⇒ 自动移除引用（不留占位）
                report.RemovedMissingTarget++;
                report.Warnings.Add(
                    $"[引用] 《{docLabel}》引用的父场景节点 {targetGuid} 已不存在，引用已自动移除");
                return null;
            }
            if (target.ReferenceNodeGuid is Guid || ContainsReference(target))
            {
                report.RemovedInvalid++;
                report.Warnings.Add($"[引用] 《{docLabel}》的目标节点 {targetGuid} 内部含引用（v1 不支持嵌套），已移除该引用");
                return null;
            }

            string key = docLabel + "|" + targetGuid;
            if (!visiting.Add(key))
            {
                report.RemovedInvalid++;
                report.Warnings.Add($"[引用] 《{docLabel}》检测到引用环（目标 {targetGuid}），已移除");
                return null;
            }
            try
            {
                Guid instanceGuid = data.Guid;
                SceneNodeData expanded = SceneDocumentCodec.CloneNode(target);
                ClearReferenceMarkers(expanded);
                AssignInstanceIds(expanded, instanceGuid, isRoot: true);
                expanded.ReferenceNodeGuid = targetGuid;
                expanded.TemplateOverrides = data.TemplateOverrides;   // 实例覆盖（模板/引用共用结构）
                expanded.ReferenceExpanded = true;
                expanded.Enabled = data.Enabled;
                expanded.Children.Clear();

                foreach (SceneNodeData sourceChild in cloneChildrenOf(target, instanceGuid))
                    expanded.Children.Add(sourceChild);

                ApplyOverrides(expanded, data.TemplateOverrides, report);

                // 临时子节点：磁盘态存在 ReferenceChildren 里；归位到对应克隆节点下
                if (data.ReferenceChildren is { Count: > 0 } temps)
                {
                    foreach (SceneNodeData temp in temps.ToList())
                    {
                        SceneNodeData? attach = FindBySourceGuid(expanded, temp.ReferenceAttachTo) ?? expanded;
                        attach.Children.Add(temp);
                        report.MergedTempChildren++;
                    }
                    data.ReferenceChildren.Clear();
                }
                data.ReferenceChildren = null;

                MarkInstanceRoot(expanded, expanded);
                // 临时子节点自身可能还带引用（指向同一父场景）——继续展开
                ExpandChildren(expanded, parentDoc, docLabel, report, visiting, depth + 1);

                report.Expanded++;
                return expanded;
            }
            finally
            {
                visiting.Remove(key);
            }
        }

        /// <summary>把目标子树的子节点按实例 Guid 派生后逐个克隆（根已在外部克隆）。</summary>
        private static IEnumerable<SceneNodeData> cloneChildrenOf(SceneNodeData target, Guid instanceGuid)
        {
            foreach (SceneNodeData child in target.Children)
            {
                SceneNodeData clone = SceneDocumentCodec.CloneNode(child);
                ClearReferenceMarkers(clone);
                AssignInstanceIds(clone, instanceGuid, isRoot: false);
                yield return clone;
            }
        }

        private static void AssignInstanceIds(SceneNodeData node, Guid instanceGuid, bool isRoot)
        {
            Guid source = node.Guid;
            node.ReferenceSourceGuid = source;
            node.ReferenceInstanceRoot ??= null;   // 稍后统一挂指针
            node.Guid = isRoot ? instanceGuid : DeriveNodeId(instanceGuid, source);
            foreach (SceneNodeData child in node.Children)
                AssignInstanceIds(child, instanceGuid, isRoot: false);
        }

        /// <summary>给展开子树挂"引用实例根"指针（检查器覆盖判断 O(1)）。</summary>
        private static void MarkInstanceRoot(SceneNodeData node, SceneNodeData instanceRoot)
        {
            if (node.ReferenceSourceGuid is Guid) node.ReferenceInstanceRoot = instanceRoot;
            foreach (SceneNodeData child in node.Children) MarkInstanceRoot(child, instanceRoot);
        }

        private static void ClearReferenceMarkers(SceneNodeData node)
        {
            node.ReferenceNodeGuid = null;
            node.ReferenceSourceGuid = null;
            node.ReferenceAttachTo = null;
            node.ReferenceChildren = null;
            node.ReferenceExpanded = false;
            node.ReferenceInstanceRoot = null;
            // 模板实例标记同理不跟随：引用是"当前值快照 + 子场景覆盖"，不再依赖模板资产
            node.TemplateAsset = null;
            node.TemplateNodeId = null;
            node.IsTemplateRoot = false;
            node.TemplateRevision = 0;
            node.TemplateAttachTo = null;
            node.TemplateExpanded = false;
            foreach (SceneNodeData child in node.Children) ClearReferenceMarkers(child);
        }

        /// <summary>子树内是否含引用根（模板保存/嵌套判定用）。</summary>
        public static bool ContainsReference(SceneNodeData node)
        {
            if (node.ReferenceNodeGuid is Guid) return true;
            foreach (SceneNodeData child in node.Children)
                if (ContainsReference(child)) return true;
            return false;
        }

        /// <summary>
        /// 重新展开某文档里的引用（父文档改动后调用）：先折叠回"标记 + 覆盖 + 临时子节点"，再按父文档重新克隆。
        /// <para>覆盖与临时子节点会保留；派生 Guid 稳定（同一引用根 + 来源 Guid）。</para>
        /// </summary>
        public static void RefreshInPlace(SceneDocument document, SceneDocument parentDocument,
            SceneNodeReferenceReport? report = null)
        {
            if (document?.Root == null || parentDocument?.Root == null) return;
            FoldInPlace(document);
            ExpandDocument(document, parentDocument, report);
        }

        /// <summary>父场景文档内按 Guid 找节点（含根）。</summary>
        public static SceneNodeData? FindByGuid(SceneNodeData? root, Guid guid)
        {
            if (root == null) return null;
            if (root.Guid == guid) return root;
            foreach (SceneNodeData child in root.Children)
            {
                SceneNodeData? hit = FindByGuid(child, guid);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>在展开子树里按"来源节点 Guid"找节点（含引用根）。</summary>
        public static SceneNodeData? FindBySourceGuid(SceneNodeData? root, Guid? sourceGuid)
        {
            if (root == null || sourceGuid is not Guid id) return null;
            if (root.ReferenceSourceGuid == id || root.ReferenceNodeGuid == id) return root;
            foreach (SceneNodeData child in root.Children)
            {
                SceneNodeData? hit = FindBySourceGuid(child, id);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>派生实例内子节点 Guid（确定性；同一引用根内不同来源不碰撞）。</summary>
        public static Guid DeriveNodeId(Guid referenceRoot, Guid sourceGuid)
        {
            Span<byte> buffer = stackalloc byte[32];
            referenceRoot.TryWriteBytes(buffer[..16]);
            sourceGuid.TryWriteBytes(buffer[16..]);
            Span<byte> hash = stackalloc byte[16];
            MD5.HashData(buffer, hash);
            var derived = new Guid(hash);
            return derived == Guid.Empty ? new Guid("c4d5e6f7-a8b9-4c0d-9e1f-2a3b4c5d6e7f") : derived;
        }

        private static void ApplyOverrides(SceneNodeData instanceRoot, List<TemplatePropertyOverride>? overrides,
            SceneNodeReferenceReport report)
        {
            if (overrides == null || overrides.Count == 0) return;
            foreach (TemplatePropertyOverride item in overrides)
            {
                SceneNodeData? target = FindBySourceGuid(instanceRoot, item.NodeId);
                if (target == null)
                {
                    report.Warnings.Add($"[引用] 覆盖目标不在目标子树内（{item.Name}），跳过");
                    continue;
                }
                if (string.Equals(item.Kind, TemplateOverrideKinds.Field, StringComparison.OrdinalIgnoreCase))
                {
                    if (item.Value is not JsonElement fieldValue) continue;
                    switch (item.Name)
                    {
                        case "Name": target.Name = fieldValue.GetString() ?? target.Name; break;
                        case "Enabled": target.Enabled = fieldValue.ValueKind != JsonValueKind.False; break;
                        case "TimeScale": target.TimeScale = fieldValue.GetSingle(); break;
                        case "TimeScaleMode":
                            target.TimeScaleMode = Enum.TryParse(fieldValue.GetString(), out TimeScaleMode mode)
                                ? mode : target.TimeScaleMode;
                            break;
                    }
                    continue;
                }

                IDictionary<string, JsonElement?>? bag = string.Equals(item.Host, TemplateOverrideHosts.Node,
                    StringComparison.Ordinal)
                    ? target.Properties
                    : target.Components.FirstOrDefault(c => string.Equals(c.Type, item.Host, StringComparison.Ordinal))?.Properties;
                if (bag == null) continue;
                if (item.Value is JsonElement value) bag[item.Name] = value.Clone();
                else bag.Remove(item.Name);
            }
        }
    }
}
