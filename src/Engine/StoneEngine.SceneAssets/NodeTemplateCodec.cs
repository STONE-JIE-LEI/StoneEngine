using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 场景文档的<b>内存态</b>深拷贝（裸 JSON 往返，<b>不</b>经模板折叠/展开）。
    /// <para>
    /// ★ 铁律：撤销快照、命令栈、模板实例化都用这里 —— 若接到 <c>SaveToFile/LoadFromFile</c> 上，
    /// 每撤销一步都会读一遍模板文件（并可能把展开态重放成重复子树）。
    /// 磁盘格式转换只发生在 <see cref="SceneAssetSerializer.SaveToFile"/> / <see cref="LoadFromFile"/>。
    /// </para>
    /// </summary>
    public static class SceneDocumentCodec
    {
        /// <summary>深拷贝一份文档（展开态进、展开态出，无 IO）。</summary>
        public static SceneDocument Clone(SceneDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            string json = JsonSerializer.Serialize(document, SceneAssetSerializer.JsonOptions);
            var clone = JsonSerializer.Deserialize<SceneDocument>(json, SceneAssetSerializer.JsonOptions)
                ?? throw new InvalidOperationException("[SceneAssets] 文档深拷贝失败（反序列化结果为空）。");
            clone.MigrateLegacyNodes();
            return clone;
        }

        /// <summary>深拷贝单个节点子树（同样无 IO）。</summary>
        public static SceneNodeData CloneNode(SceneNodeData node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            string json = JsonSerializer.Serialize(node, SceneAssetSerializer.JsonOptions);
            return JsonSerializer.Deserialize<SceneNodeData>(json, SceneAssetSerializer.JsonOptions)
                ?? new SceneNodeData();
        }
    }

    /// <summary>展开报告：告警 + 计数（自检断言与日志用）。</summary>
    public sealed class NodeTemplateInflateReport
    {
        /// <summary>装载告警（缺失/循环/孤儿覆盖等）。</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>成功展开的实例数。</summary>
        public int InstancesExpanded { get; set; }

        /// <summary>因模板缺失/损坏/循环而退化为占位的实例数。</summary>
        public int Placeholders { get; set; }

        /// <summary>找不到宿主的覆盖条数（停放，不应用）。</summary>
        public int DanglingOverrides { get; set; }

        /// <summary>被循环保护拦下的展开次数。</summary>
        public int CycleRejections { get; set; }
    }

    /// <summary>
    /// 模板实例的<b>折叠 / 展开</b>编解码（P1 数据层）。
    /// <para>
    /// 语义（不可动摇）：
    /// <list type="bullet">
    /// <item><b>磁盘恒折叠</b>：实例只落"根 + 标记 + 覆盖表 + 用户附件"，模板派生节点整棵剥掉。</item>
    /// <item><b>内存恒展开</b>：装载即展开成完整子树，编辑器/运行时/检查器看到同一棵树。</item>
    /// <item>覆盖表与模板属性<b>物理分离</b>：模板改了 ⇒ 未覆盖项取新值，覆盖项保持不变。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class NodeTemplateCodec
    {
        /// <summary>展开深度上限（防手编文件构造的超深嵌套/环）。</summary>
        public const int MaxDepth = 8;

        // ==================================================================
        //  折叠（写盘前）
        // ==================================================================

        /// <summary>
        /// 生成"磁盘形态"的文档副本：实例只留根 + 覆盖表 + 用户附件。
        /// <para>不修改入参（内部先做内存态深拷贝）。</para>
        /// </summary>
        public static SceneDocument Deflate(SceneDocument document)
        {
            SceneDocument clone = SceneDocumentCodec.Clone(document);
            DeflateNode(clone.Root);
            return clone;
        }

        /// <summary>原地折叠（调用方已持有副本；写盘链路用这个避免重复深拷贝）。</summary>
        public static void DeflateInPlace(SceneDocument document)
        {
            if (document?.Root != null) DeflateNode(document.Root);
        }

        private static void DeflateNode(SceneNodeData node)
        {
            foreach (SceneNodeData child in node.Children.ToArray()) DeflateNode(child);
            if (!node.IsTemplateRoot || string.IsNullOrEmpty(node.TemplateAsset)) return;

            // 收集用户附件（子树里 TemplateAsset == null 的节点），并记录各自挂载点
            var attachments = new List<SceneNodeData>();
            CollectAttachments(node, null, isInstanceRoot: true, attachments);

            node.Children.Clear();
            node.Children.AddRange(attachments);
            // 模板派生内容由模板提供：磁盘不存（否则模板改了这里还是旧值，等于第二份真相）
            node.Properties.Clear();
            node.Components.Clear();
            node.TemplateExpanded = false;
        }

        /// <summary>
        /// 收集附件并归一化挂载点。
        /// <para>
        /// ★ 规则：<b>挂在实例根下</b>的附件<b>保留</b>已有的 <see cref="SceneNodeData.TemplateAttachTo"/>
        /// （磁盘折叠态再存一次时必须幂等）；<b>挂在模板节点下</b>的附件按位置重算（位置才是真相）。
        /// 早期实现无条件覆盖，导致"从磁盘读回来再保存"就把深层挂载点抹成根挂载（自检 P1.4 实测）。
        /// </para>
        /// </summary>
        private static void CollectAttachments(SceneNodeData parent, Guid? attachTo, bool isInstanceRoot,
            List<SceneNodeData> output)
        {
            foreach (SceneNodeData child in parent.Children)
            {
                if (string.IsNullOrEmpty(child.TemplateAsset))
                {
                    if (!isInstanceRoot) child.TemplateAttachTo = attachTo;
                    output.Add(child);
                }
                else
                {
                    // 模板派生节点：继续下钻，附件挂到最近的模板节点上（找不到则回落实例根）
                    CollectAttachments(child, child.TemplateNodeId ?? attachTo, isInstanceRoot: false, output);
                }
            }
        }

        // ==================================================================
        //  展开（装载后）
        // ==================================================================

        /// <summary>展开文档里的全部模板实例（幂等：已展开的实例会被跳过）。</summary>
        public static SceneDocument Inflate(SceneDocument document, INodeTemplateSource? source,
            NodeTemplateInflateReport? report = null)
        {
            if (document == null) return document!;
            report ??= new NodeTemplateInflateReport();
            if (!ContainsTemplates(document.Root)) return document;

            var context = new InflateContext(source, report);
            document.Root = context.InflateNode(document.Root, 0);
            return document;
        }

        /// <summary>子树内是否存在"待展开"的模板实例根。</summary>
        public static bool ContainsTemplates(SceneNodeData? node)
        {
            if (node == null) return false;
            if (node.IsTemplateRoot && !string.IsNullOrEmpty(node.TemplateAsset) && !node.TemplateExpanded
                && !LooksExpanded(node)) return true;
            foreach (SceneNodeData child in node.Children)
                if (ContainsTemplates(child)) return true;
            return false;
        }

        /// <summary>
        /// 结构启发式：实例根已经带模板派生子节点 ⇒ 判定为"已展开"。
        /// <para>
        /// 存在的理由：<see cref="SceneNodeData.TemplateExpanded"/> 是内存态（不落盘），
        /// 而场景图装载器会用 JSON 往返复制文档 —— 往返后标记丢失，靠结构判断避免二次展开。
        /// 折叠态实例根的子节点只有用户附件（TemplateAsset 为 null），不会误判。
        /// </para>
        /// </summary>
        private static bool LooksExpanded(SceneNodeData instanceRoot)
        {
            string asset = instanceRoot.TemplateAsset ?? string.Empty;
            foreach (SceneNodeData child in instanceRoot.Children)
            {
                if (!string.IsNullOrEmpty(child.TemplateAsset)
                    && string.Equals(child.TemplateAsset, asset, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private sealed class InflateContext
        {
            private readonly INodeTemplateSource? _source;
            private readonly NodeTemplateInflateReport _report;
            private readonly Dictionary<string, NodeTemplateAsset?> _cache = new(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _visiting = new(StringComparer.OrdinalIgnoreCase);
            private int _depth;

            public InflateContext(INodeTemplateSource? source, NodeTemplateInflateReport report)
            {
                _source = source;
                _report = report;
            }

            public SceneNodeData InflateNode(SceneNodeData node, int depth)
            {
                if (node.IsTemplateRoot && !string.IsNullOrEmpty(node.TemplateAsset))
                {
                    if (node.TemplateExpanded || LooksExpanded(node)) return node;   // 已展开：幂等
                    return Expand(node, depth);
                }
                for (int i = 0; i < node.Children.Count; i++)
                    node.Children[i] = InflateNode(node.Children[i], depth);
                return node;
            }

            private SceneNodeData Expand(SceneNodeData data, int depth)
            {
                string assetName = data.TemplateAsset!;
                if (depth >= MaxDepth)
                {
                    _report.Warnings.Add($"[模板] 嵌套层级超过 {MaxDepth}，已停止展开：《{data.Name}》→ {assetName}");
                    _report.CycleRejections++;
                    return MakePlaceholder(data, "层级超限");
                }
                if (!TryGetTemplate(assetName, out NodeTemplateAsset? template))
                    return MakePlaceholder(data, "模板缺失");
                if (!_visiting.Add(assetName))
                {
                    _report.Warnings.Add($"[模板] 循环引用被拦截：《{data.Name}》→ {assetName}");
                    _report.CycleRejections++;
                    return MakePlaceholder(data, "循环引用");
                }

                _depth++;
                try
                {
                    SceneNodeData expanded = SceneDocumentCodec.CloneNode(template!.Root);
                    AssignInstanceIds(expanded, data.Guid, assetName);
                    MarkInstanceRoot(expanded, expanded);
                    expanded.TemplateRevision = template.Revision;
                    expanded.TemplateOverrides = data.TemplateOverrides;
                    expanded.TemplateAttachTo = null;
                    expanded.TemplateExpanded = true;
                    expanded.Enabled = data.Enabled;
                    // 实例根的字段覆盖（Name/Enabled/…）在应用覆盖时统一处理；先继承文档侧的 Enabled。
                    // 模板自带的子节点已在 CloneNode(template.Root) 里带出（Id 已按实例根派生）。

                    // 附件：先展开（附件内可能含别的实例），再按 TemplateAttachTo 挂回去
                    foreach (SceneNodeData attachment in data.Children)
                    {
                        SceneNodeData inflated = InflateNode(attachment, depth);
                        SceneNodeData target = FindByTemplateId(expanded, inflated.TemplateAttachTo) ?? expanded;
                        if (inflated.TemplateAttachTo is Guid wanted && ReferenceEquals(target, expanded)
                            && FindByTemplateId(expanded, wanted) == null)
                        {
                            _report.Warnings.Add(
                                $"[模板] 附件《{inflated.Name}》的挂载点已不存在，已挂到实例根：《{data.Name}》");
                        }
                        target.Children.Add(inflated);
                    }

                    ApplyOverrides(expanded, data.TemplateOverrides);
                    _report.InstancesExpanded++;
                    return expanded;
                }
                finally
                {
                    _visiting.Remove(assetName);
                    _depth--;
                }
            }

            private bool TryGetTemplate(string assetName, out NodeTemplateAsset? template)
            {
                if (_cache.TryGetValue(assetName, out template)) return template != null;
                template = null;
                if (_source == null)
                {
                    _report.Warnings.Add($"[模板] 装载源未配置，实例《{assetName}》保留为占位（编辑器/Player 启动时必须设置）");
                    _cache[assetName] = null;
                    return false;
                }
                if (!_source.TryLoad(assetName, out string json, out string? error))
                {
                    _report.Warnings.Add($"[模板] 读取失败《{assetName}》：{error}");
                    _cache[assetName] = null;
                    return false;
                }
                NodeTemplateAsset? parsed = NodeTemplateAsset.Parse(json, out string? parseError);
                if (parsed == null)
                {
                    _report.Warnings.Add($"[模板] 解析失败《{assetName}》：{parseError}");
                    _cache[assetName] = null;
                    return false;
                }
                // ★ v1 禁止嵌套：模板里再含实例 ⇒ 整份模板判为无效（否则 AssignInstanceIds 会把
                //   内层实例标记静默改写成普通节点，用户看到的是"嵌套悄悄失效"而不是明确拒绝）
                if (parsed.ContainsInstances())
                {
                    _report.Warnings.Add($"[模板] 《{assetName}》含嵌套模板实例（v1 不支持）→ 按无效模板处理");
                    _cache[assetName] = null;
                    return false;
                }
                _cache[assetName] = parsed;
                template = parsed;
                return true;
            }

            private SceneNodeData MakePlaceholder(SceneNodeData data, string reason)
            {
                _report.Placeholders++;
                var attachments = new List<SceneNodeData>();
                foreach (SceneNodeData child in data.Children)
                {
                    if (string.IsNullOrEmpty(child.TemplateAsset))
                        attachments.Add(InflateNode(child, _depth));
                }
                data.Name = $"[模板缺失] {data.Name}";
                data.IsTemplateRoot = true;
                data.TemplateExpanded = true;   // 不再反复尝试（下次装载会重新读）
                data.TemplateInstanceRoot = data;
                data.Properties.Clear();
                data.Components.Clear();
                data.Children.Clear();
                data.Children.AddRange(attachments);
                _report.Warnings.Add($"[模板] 实例《{data.Name}》退化为占位（{reason}）");
                return data;
            }

            private void ApplyOverrides(SceneNodeData instanceRoot, List<TemplatePropertyOverride>? overrides)
            {
                if (overrides == null || overrides.Count == 0) return;
                foreach (TemplatePropertyOverride item in overrides)
                {
                    SceneNodeData? target = FindByTemplateId(instanceRoot, item.NodeId);
                    if (target == null)
                    {
                        _report.DanglingOverrides++;
                        _report.Warnings.Add($"[模板] 覆盖目标节点不存在（{item.Name}），已停放：《{instanceRoot.Name}》");
                        continue;
                    }

                    if (string.Equals(item.Kind, TemplateOverrideKinds.Field, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!ApplyFieldOverride(target, item))
                        {
                            _report.DanglingOverrides++;
                            _report.Warnings.Add($"[模板] 字段覆盖无法应用：{item.Name}（节点 {target.Name}）");
                        }
                        continue;
                    }

                    IDictionary<string, JsonElement?>? bag = null;
                    if (string.Equals(item.Host, TemplateOverrideHosts.Node, StringComparison.OrdinalIgnoreCase))
                    {
                        bag = target.Properties;
                    }
                    else
                    {
                        foreach (SceneComponentData component in target.Components)
                        {
                            if (string.Equals(component.Type, item.Host, StringComparison.Ordinal)) { bag = component.Properties; break; }
                        }
                    }
                    if (bag == null)
                    {
                        _report.DanglingOverrides++;
                        _report.Warnings.Add($"[模板] 覆盖宿主不存在：{item.Host}.{item.Name}（节点 {target.Name}）");
                        continue;
                    }
                    if (item.Value is JsonElement value) bag[item.Name] = value.Clone();
                    else bag.Remove(item.Name);
                }
            }

            private static bool ApplyFieldOverride(SceneNodeData node, TemplatePropertyOverride item)
            {
                if (item.Value is not JsonElement value) return false;
                switch (item.Name)
                {
                    case "Name":
                        node.Name = value.GetString() ?? node.Name;
                        return true;
                    case "Enabled":
                        node.Enabled = value.ValueKind != JsonValueKind.False;
                        return true;
                    case "TimeScale":
                        node.TimeScale = value.GetSingle();
                        return true;
                    case "TimeScaleMode":
                        node.TimeScaleMode = Enum.TryParse(value.GetString(), out TimeScaleMode mode)
                            ? mode : node.TimeScaleMode;
                        return true;
                    default:
                        return false;
                }
            }
        }

        // ==================================================================
        //  实例 Id 派生
        // ==================================================================

        /// <summary>
        /// 由「实例根 Guid + 模板内节点 Id」派生实例子节点 Guid。
        /// <para>
        /// ★ 必须<b>确定性</b>：存档/脚本按 Guid 引用子节点时，跨会话必须命中同一个节点；
        /// 复制实例（新根 Guid）⇒ 全部子 Id 自然变化 ⇒ 不可能碰撞。
        /// </para>
        /// </summary>
        public static Guid DeriveNodeId(Guid instanceRoot, Guid templateNodeId)
        {
            Span<byte> buffer = stackalloc byte[32];
            instanceRoot.TryWriteBytes(buffer[..16]);
            templateNodeId.TryWriteBytes(buffer[16..]);
            Span<byte> hash = stackalloc byte[16];
            MD5.HashData(buffer, hash);
            // 全零退化为合法随机（概率 2^-128；这里只保证不产出空 Guid 的边界）
            var derived = new Guid(hash);
            return derived == Guid.Empty ? new Guid("b7c3f1d4-5a6e-4f8b-9c21-0d3e5f7a9b11") : derived;
        }

        /// <summary>给实例内每个模板派生节点挂上"所属实例根"运行时指针（检查器 O(1) 判断覆盖用）。</summary>
        private static void MarkInstanceRoot(SceneNodeData node, SceneNodeData instanceRoot)
        {
            if (!string.IsNullOrEmpty(node.TemplateAsset)) node.TemplateInstanceRoot = instanceRoot;
            foreach (SceneNodeData child in node.Children) MarkInstanceRoot(child, instanceRoot);
        }

        private static void AssignInstanceIds(SceneNodeData node, Guid instanceRootGuid, string templateAsset, bool isRoot = true)
        {
            Guid templateId = node.Guid;
            node.TemplateNodeId = templateId;
            node.TemplateAsset = templateAsset;
            node.IsTemplateRoot = isRoot;
            node.TemplateExpanded = true;
            // ★ 实例根必须沿用"场景里持久化的实例 Guid"（data.Guid）：
            //   克隆模板时根节点带的是模板内 Guid，若不覆盖 ⇒ 每次保存/装载实例根身份都会变，
            //   存档/脚本按 Guid 的引用全部失联（自检 P2 实测：替换后 FindDocNode 立刻找不到）。
            node.Guid = isRoot ? instanceRootGuid : DeriveNodeId(instanceRootGuid, templateId);
            foreach (SceneNodeData child in node.Children)
                AssignInstanceIds(child, instanceRootGuid, templateAsset, isRoot: false);
        }

        /// <summary>在实例子树里按模板节点 Id 找节点（含根）。</summary>
        public static SceneNodeData? FindByTemplateId(SceneNodeData? root, Guid? templateNodeId)
        {
            if (root == null || templateNodeId is not Guid id) return null;
            if (root.TemplateNodeId == id) return root;
            foreach (SceneNodeData child in root.Children)
            {
                SceneNodeData? hit = FindByTemplateId(child, id);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>深拷贝一个节点（模板实例化/折叠展开共用；无 IO 之外的第二套逻辑）。</summary>
        public static SceneNodeData? CloneNodeData(SceneNodeData? node)
            => node == null ? null : SceneDocumentCodec.CloneNode(node);

        /// <summary>
        /// 重建"实例根"运行时指针。文档被 JSON 快照替换（撤销/重做/命令回放）后指针会丢，
        /// 而检查器判断覆盖、覆盖写回都依赖它 —— 这是<b>文档替换后的必经一步</b>。
        /// </summary>
        public static void RebuildInstanceLinks(SceneDocument? document)
        {
            if (document?.Root == null) return;
            foreach (SceneNodeData instance in EnumerateInstances(document.Root))
                MarkInstanceRoot(instance, instance);
        }

        /// <summary>枚举文档中的实例根（统计/同步用）。</summary>
        public static IEnumerable<SceneNodeData> EnumerateInstances(SceneNodeData? root)
        {
            if (root == null) yield break;
            if (root.IsTemplateRoot && !string.IsNullOrEmpty(root.TemplateAsset)) yield return root;
            foreach (SceneNodeData child in root.Children)
                foreach (SceneNodeData item in EnumerateInstances(child))
                    yield return item;
        }
    }
}
