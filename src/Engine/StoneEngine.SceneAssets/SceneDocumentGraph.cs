using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 组合场景图中的一个节点：一份 <see cref="SceneDocument"/> + 它在图中的位置。
    /// <para>
    /// 节点与文档是<b>一对一</b>的 —— 同一个 <c>.scene.json</c> 文件被两处引用会产生
    /// <b>两个独立的节点与两份独立的文档实例</b>（分别回读盘），这与引擎
    /// <c>Scene.AddSubScene</c> 要求「一个场景只能有一个父场景」一致。
    /// </para>
    /// </summary>
    public sealed class SceneGraphNode
    {
        private readonly List<SceneGraphNode> _children = new();
        private SceneDocument _document;

        /// <summary>本节点承载的场景文档。</summary>
        public SceneDocument Document => _document;

        /// <summary>文档的磁盘绝对路径；<see langword="null"/> 表示纯内存文档（尚未落盘或文件缺失）。</summary>
        public string? FilePath { get; private set; }

        /// <summary>
        /// 由父引用解析出的<b>绝对路径</b>（根节点即自身路径）。即使文件缺失也会保留，
        /// 便于编辑器展示并在「重新指定路径」时给出原始位置。
        /// </summary>
        public string? ReferencedPath { get; }

        /// <summary>父场景文档中对本节点的引用；根节点为 <see langword="null"/>。</summary>
        public SceneSubSceneRef? Reference { get; }

        /// <summary>父节点；根节点为 <see langword="null"/>。</summary>
        public SceneGraphNode? Parent { get; internal set; }

        /// <summary>直接子节点（按装载顺序）。</summary>
        public IReadOnlyList<SceneGraphNode> Children => _children;

        /// <summary>是否为根节点（无父）。</summary>
        public bool IsRoot => Parent == null;

        /// <summary>是否为缺失占位节点：引用指向的文件不存在（此时 <see cref="FilePath"/> 为 null）。</summary>
        public bool IsMissing { get; }

        /// <summary>
        /// 层深（根为 0）。
        /// <para>
        /// 沿 <see cref="Parent"/> 链实时计算，而不是在 <see cref="AddChild"/> 时赋值 ——
        /// 装载器是「先递归构建子节点、再挂到父上」，赋值式 Depth 会让孙节点在父节点尚未挂树时
        /// 就按错误的父层深算出结果（顶层节点的 Parent 还是 null）。
        /// </para>
        /// </summary>
        public int Depth
        {
            get
            {
                int depth = 0;
                for (var n = Parent; n != null; n = n.Parent) depth++;
                return depth;
            }
        }

        /// <summary>引用声明的显示名；未声明时回退文档名。</summary>
        public string DisplayName => Reference?.Name is { Length: > 0 } n ? n : Document.Name;

        /// <summary>装配顺序（根部恒为 0）。</summary>
        public int Order => Reference?.Order ?? 0;

        /// <summary>是否参与装配（根部恒为 true）。</summary>
        public bool Enabled => Reference?.Enabled ?? true;

        /// <summary>
        /// 本节点所属场景是否允许声明主相机。根节点恒为 true；
        /// 子节点取 <see cref="SceneSubSceneRef.DeclaresMainCamera"/>。
        /// </summary>
        public bool DeclaresMainCamera => IsRoot || (Reference?.DeclaresMainCamera ?? false);

        /// <summary>面包屑路径标签，如 <c>Main / Level / UI</c>（编辑器场景树/状态栏用）。</summary>
        public string PathLabel
        {
            get
            {
                var parts = new List<string>();
                for (var n = this; n != null; n = n.Parent) parts.Add(n.DisplayName);
                parts.Reverse();
                return string.Join(" / ", parts);
            }
        }

        /// <summary>构造节点。</summary>
        /// <param name="document">承载的场景文档（不可为 null）。</param>
        /// <param name="filePath">文档自身的磁盘绝对路径；null 表示内存文档（或缺失占位）。</param>
        /// <param name="reference">来自父场景的引用；根节点传 null。</param>
        /// <param name="isMissing">是否为文件缺失的占位节点。</param>
        /// <param name="referencedPath">由父引用解析出的绝对路径（根节点传自身路径）。</param>
        public SceneGraphNode(SceneDocument document, string? filePath = null,
            SceneSubSceneRef? reference = null, bool isMissing = false, string? referencedPath = null)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            FilePath = filePath;
            Reference = reference;
            IsMissing = isMissing;
            ReferencedPath = referencedPath ?? filePath;
        }

        /// <summary>
        /// 替换本节点承载的文档<b>实例</b>（撤销/重做用：命令栈保存的是整份文档快照）。
        /// <para>
        /// 只换文档本体，节点在图中的身份（父子关系、引用、路径）保持不变 ——
        /// 因此选择状态、活动场景、脏标记都无需跟着重算。
        /// </para>
        /// </summary>
        /// <param name="document">新文档（不可为 null）。</param>
        public void SetDocument(SceneDocument document)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            // 撤销/重做走 JSON 快照替换 ⇐ 运行时指针（TemplateInstanceRoot）不落盘，必须重建
            NodeTemplateCodec.RebuildInstanceLinks(_document);
        }

        /// <summary>追加子节点（建立双向引用）。</summary>
        public void AddChild(SceneGraphNode child)
        {
            if (child == null) throw new ArgumentNullException(nameof(child));
            child.Parent = this;
            _children.Add(child);
        }

        /// <summary>
        /// 绑定/更换本节点文档的磁盘路径（「另存为」用）。
        /// <para>
        /// 只改本节点的路径记录，<b>不会</b>同步改写父场景引用里的相对路径 ——
        /// 那属于工作区语义，由 <see cref="SceneWorkspace.SaveNodeAs"/> 负责。
        /// </para>
        /// </summary>
        /// <param name="absolutePath">新的绝对路径；null 表示解绑（变回纯内存文档）。</param>
        public void BindFilePath(string? absolutePath)
            => FilePath = string.IsNullOrWhiteSpace(absolutePath) ? null : Path.GetFullPath(absolutePath);

        /// <summary>前序遍历本节点及全部后代（父在子之前 = 装配所需的顺序）。</summary>
        public IEnumerable<SceneGraphNode> EnumeratePreOrder()
        {
            yield return this;
            foreach (var child in _children)
                foreach (var n in child.EnumeratePreOrder())
                    yield return n;
        }

        /// <summary>
        /// 前序遍历「实际会被装配」的节点：本节点被禁用时，其<b>整棵子树</b>一并跳过
        /// （禁用一个场景意味着它不进场景树，其子场景自然也无处可挂）。
        /// </summary>
        public IEnumerable<SceneGraphNode> EnumerateAssembled()
        {
            if (!Enabled) yield break;
            yield return this;
            foreach (var child in _children)
                foreach (var n in child.EnumerateAssembled())
                    yield return n;
        }

        /// <summary>本节点及全部后代中「参与装配」的节点数（含自身；禁用的子树不计）。</summary>
        public int CountEnabled() => EnumerateAssembled().Count();

        /// <inheritdoc/>
        public override string ToString() => $"{PathLabel}{(IsMissing ? "（缺失）" : "")}";
    }

    /// <summary>
    /// 组合场景图：一棵由 <see cref="SceneGraphNode"/> 组成的树，根节点对应入口
    /// <c>.scene.json</c>，子节点对应其 <see cref="SceneDocument.SubScenes"/> 引用。
    /// 由 <see cref="SceneDocumentGraphLoader"/> 装载产生，是编辑器工作区与运行时装配共同的数据源。
    /// </summary>
    public sealed class SceneDocumentGraph
    {
        private readonly List<string> _warnings;

        /// <summary>根节点（入口场景文档）。</summary>
        public SceneGraphNode Root { get; }

        /// <summary>装载期的告警（缺失文件、环形引用、超深、空路径等）——不抛异常，交由调用方展示。</summary>
        public IReadOnlyList<string> Warnings => _warnings;

        /// <summary>图中的场景总数（含根，含被禁用与缺失的占位节点）。</summary>
        public int Count => Root.EnumeratePreOrder().Count();

        /// <summary>是否存在缺失文件的占位节点。</summary>
        public bool HasMissing => Root.EnumeratePreOrder().Any(n => n.IsMissing);

        /// <summary>构造场景图。</summary>
        /// <param name="root">根节点。</param>
        /// <param name="warnings">装载告警（可为 null）。</param>
        public SceneDocumentGraph(SceneGraphNode root, IEnumerable<string>? warnings = null)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            _warnings = warnings == null ? new List<string>() : new List<string>(warnings);
        }

        /// <summary>追加装载告警（图构造之后才产生的：模板/引用展开告警）。</summary>
        internal void AddWarnings(IEnumerable<string>? warnings)
        {
            if (warnings == null) return;
            foreach (string warning in warnings) _warnings.Add(warning);
        }

        /// <summary>
        /// 构造"以某节点为根的子树图"（只用于<b>聚焦视图</b>：在共享子场景标签里只装配该子场景及其子级）。
        /// <para>★ 节点对象原样复用（不复制文档），因此编辑仍然写同一份文档；只是视图范围收窄。</para>
        /// </summary>
        public static SceneDocumentGraph FromSubtree(SceneGraphNode subtreeRoot, IEnumerable<string>? warnings = null)
        {
            if (subtreeRoot == null) throw new ArgumentNullException(nameof(subtreeRoot));
            return new SceneDocumentGraph(subtreeRoot, warnings);
        }

        /// <summary>前序遍历整张图（根在最先）。</summary>
        public IEnumerable<SceneGraphNode> EnumeratePreOrder() => Root.EnumeratePreOrder();

        /// <summary>按文档实例查找节点；未找到返回 null。</summary>
        public SceneGraphNode? FindByDocument(SceneDocument document)
            => EnumeratePreOrder().FirstOrDefault(n => ReferenceEquals(n.Document, document));

        /// <summary>按磁盘路径查找节点（忽略大小写与路径分隔符差异）；未找到返回 null。</summary>
        public SceneGraphNode? FindByFilePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string full;
            try { full = Path.GetFullPath(path); }
            catch { return null; }
            return EnumeratePreOrder().FirstOrDefault(n =>
                n.FilePath != null && string.Equals(n.FilePath, full, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 运行时/编辑期「实际会参与装配」的节点：跳过 <see cref="SceneGraphNode.Enabled"/> 为 false 者，
        /// 且被禁用节点的整棵子树一并跳过。
        /// </summary>
        public IEnumerable<SceneGraphNode> EnumerateEnabled() => Root.EnumerateAssembled();
    }
}
