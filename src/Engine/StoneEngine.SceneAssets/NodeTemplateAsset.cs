using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// <b>节点模板资产</b>（<c>.sntpl</c>，v1）：一棵可复用的节点子树。
    /// <para>
    /// ★ 结构与 <see cref="SceneNodeData"/> 完全同构 ⇒ 装载/属性回填/必备组件补齐全部复用
    /// <see cref="SceneBuilder"/> 的既有逻辑，不需要第二套节点解析器。
    /// 模板里节点的 <see cref="SceneNodeData.Guid"/> 是<b>模板内节点 Id</b>（不是场景身份），
    /// 实例化时由 <see cref="NodeTemplateCodec.DeriveNodeId"/> 派生实例侧 Guid。
    /// </para>
    /// <para>
    /// ★ v1 <b>禁止嵌套模板</b>（模板内含实例）：保存前用 <see cref="ContainsInstances"/> 校验并拒绝。
    /// </para>
    /// </summary>
    public sealed class NodeTemplateAsset
    {
        /// <summary>文件扩展名（含点）。</summary>
        public const string Extension = ".sntpl";

        /// <summary>当前格式版本。</summary>
        public const int CurrentFormatVersion = 1;

        /// <summary>格式版本。</summary>
        public int FormatVersion { get; set; } = CurrentFormatVersion;

        /// <summary>模板资产身份（跨会话稳定；改名/移动不变）。</summary>
        public Guid Guid { get; set; } = Guid.NewGuid();

        /// <summary>模板名（显示用；与资产名不同 —— 资产名是文件路径去扩展）。</summary>
        public string Name { get; set; } = "Template";

        /// <summary>描述（人看）。</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>版本号（每次保存 +1；用于陈旧提示与日志）。</summary>
        public int Revision { get; set; } = 1;

        /// <summary>保存时间（ISO 8601，人看）。</summary>
        public string? SavedUtc { get; set; }

        /// <summary>溯源信息（人看，不参与逻辑）。</summary>
        public NodeTemplateSourceInfo? Source { get; set; }

        /// <summary>模板根节点（模板内节点 Id = 各节点的 <see cref="SceneNodeData.Guid"/>）。</summary>
        public SceneNodeData Root { get; set; } = new() { Name = "Root" };

        /// <summary>解析 JSON；失败返回 null 并给出错误摘要（不抛异常，调用方决定降级策略）。</summary>
        public static NodeTemplateAsset? Parse(string json, out string? error)
        {
            error = null;
            try
            {
                var asset = JsonSerializer.Deserialize<NodeTemplateAsset>(json, SceneAssetSerializer.JsonOptions);
                if (asset == null)
                {
                    error = "反序列化结果为空";
                    return null;
                }
                if (asset.FormatVersion > CurrentFormatVersion)
                {
                    error = $"格式版本 v{asset.FormatVersion} 高于当前支持 v{CurrentFormatVersion}";
                    return null;
                }
                asset.Root ??= new SceneNodeData { Name = asset.Name };
                asset.NormalizeIds();
                return asset;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        /// <summary>序列化为 JSON 文本（缩进、可 diff、可手编）。</summary>
        public string ToJson() => JsonSerializer.Serialize(this, SceneAssetSerializer.JsonOptions);

        /// <summary>从磁盘读模板（失败抛 <see cref="InvalidOperationException"/>，带路径与原因）。</summary>
        public static NodeTemplateAsset LoadFromFile(string path)
        {
            string json = File.ReadAllText(path);
            var asset = Parse(json, out string? error);
            if (asset == null)
                throw new InvalidOperationException($"[模板] 解析失败：{path} → {error}");
            return asset;
        }

        /// <summary>写入磁盘（自动建目录）。</summary>
        public void SaveToFile(string path)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson());
        }

        /// <summary>
        /// 是否包含模板实例（v1 禁止嵌套；保存前必须为 false）。
        /// <para>只看 <see cref="SceneNodeData.IsTemplateRoot"/>：普通节点上的残留标记不算。</para>
        /// </summary>
        public bool ContainsInstances() => ContainsInstances(Root);

        /// <summary>子树内是否存在模板实例根。</summary>
        public static bool ContainsInstances(SceneNodeData node)
        {
            if (node == null) return false;
            if (node.IsTemplateRoot && !string.IsNullOrEmpty(node.TemplateAsset)) return true;
            foreach (var child in node.Children)
                if (ContainsInstances(child)) return true;
            return false;
        }

        /// <summary>
        /// 桥到场景文档（模板编辑标签用）：<c>doc.Root.Children = [模板根]</c>，其余元数据映射到文档字段。
        /// <para>返回的是<b>深拷贝</b>：编辑文档不会改到本资产对象。</para>
        /// </summary>
        public SceneDocument ToSceneDocument()
        {
            var doc = new SceneDocument
            {
                Name = Name,
                Guid = Guid,
                Root = new SceneNodeData { Name = "Root" },
            };
            SceneNodeData clone = NodeTemplateCodec.CloneNodeData(Root) ?? new SceneNodeData { Name = Name };
            clone.TemplateAsset = null;
            clone.TemplateNodeId = null;
            clone.IsTemplateRoot = false;
            clone.TemplateAttachTo = null;
            clone.TemplateOverrides = null;
            doc.Root.Children.Add(clone);
            return doc;
        }

        /// <summary>从场景文档回写（模板标签保存用）：取 <c>Root.Children[0]</c> 作为模板根。</summary>
        public void ApplyFromSceneDocument(SceneDocument doc)
        {
            if (doc?.Root?.Children is not { Count: > 0 } children)
                throw new InvalidOperationException("[模板] 文档没有根节点，无法写回模板。");
            SceneNodeData clone = NodeTemplateCodec.CloneNodeData(children[0])
                ?? throw new InvalidOperationException("[模板] 节点深拷贝失败。");
            clone.TemplateAsset = null;
            clone.TemplateNodeId = null;
            clone.IsTemplateRoot = false;
            clone.TemplateAttachTo = null;
            clone.TemplateOverrides = null;
            Root = clone;
            Revision++;
            SavedUtc = DateTime.UtcNow.ToString("o");
        }

        /// <summary>确保模板内节点 Id 唯一且非空（手编文件的兜底：重复即重发）。</summary>
        private void NormalizeIds()
        {
            var seen = new HashSet<Guid>();
            var queue = new Queue<SceneNodeData>();
            queue.Enqueue(Root);
            while (queue.Count > 0)
            {
                SceneNodeData node = queue.Dequeue();
                if (node.Guid == Guid.Empty || !seen.Add(node.Guid))
                {
                    node.Guid = Guid.NewGuid();
                    seen.Add(node.Guid);
                }
                foreach (var child in node.Children) queue.Enqueue(child);
            }
        }
    }

    /// <summary>模板溯源信息（仅供人看）。</summary>
    public sealed class NodeTemplateSourceInfo
    {
        /// <summary>来源场景（相对工程根，<c>/</c> 分隔）。</summary>
        public string? Scene { get; set; }

        /// <summary>来源节点路径（显示名链）。</summary>
        public string? Node { get; set; }
    }
}
