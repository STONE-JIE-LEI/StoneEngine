using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 组合场景工作区：在 <see cref="SceneDocumentGraph"/> 之上补上编辑器/工具需要的
    /// 「当前活动场景 + 脏标记 + 落盘」这层状态。
    /// <para>
    /// 分层理由：这些语义（哪些文档改过、当前在编辑哪一个、保存整棵树）与 UI 无关，
    /// 任何场景资产工具都需要；放在 <see cref="SceneAssets"/> 里可以<b>不依赖图形设备</b>回归验证，
    /// 编辑器只做转发与展示。
    /// </para>
    /// <para>
    /// <b>结构性变更（增删子场景引用）后必须 <see cref="Reload"/> 重建工作区</b> ——
    /// 图的层级是从 <see cref="SceneDocument.SubScenes"/> 递归推导出来的，
    /// 与编辑器既有「结构变更即整树重建」的风格保持一致，避免增量补丁与递归装载产生两套真相。
    /// </para>
    /// </summary>
    public sealed class SceneWorkspace
    {
        private readonly HashSet<SceneGraphNode> _dirty = new();

        /// <summary>组合场景图（根文档 + 全部后代子场景文档）。</summary>
        public SceneDocumentGraph Graph { get; }

        /// <summary>根节点（入口场景）。</summary>
        public SceneGraphNode Root => Graph.Root;

        /// <summary>
        /// 当前「活动场景」节点（编辑/检查器的操作对象）。默认根节点。
        /// 赋值 null 会被归一化为根节点 —— 工作区始终有一个活动场景。
        /// </summary>
        public SceneGraphNode ActiveNode
        {
            get => _activeNode;
            set => _activeNode = value ?? Root;
        }

        private SceneGraphNode _activeNode;

        /// <summary>当前活动场景文档（= <see cref="ActiveNode"/>.Document）。</summary>
        public SceneDocument ActiveDocument => ActiveNode.Document;

        /// <summary>当前活动场景的磁盘路径（未落盘为 null）。</summary>
        public string? ActiveFilePath => ActiveNode.FilePath;

        /// <summary>装载告警（转发自 <see cref="SceneDocumentGraph.Warnings"/>）。</summary>
        public IReadOnlyList<string> Warnings => Graph.Warnings;

        /// <summary>是否存在未落盘/缺失文件的节点。</summary>
        public bool HasMissingFiles => Graph.HasMissing;

        /// <summary>构造工作区。</summary>
        /// <param name="graph">已装载的组合场景图。</param>
        public SceneWorkspace(SceneDocumentGraph graph)
        {
            Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            _activeNode = graph.Root;
        }

        /// <summary>从入口场景文件装载工作区。</summary>
        public static SceneWorkspace Load(string rootScenePath)
            => new(new SceneDocumentGraphLoader().LoadFromFile(rootScenePath));

        /// <summary>
        /// 重新装载整棵树（外部改文件后、或确实想丢弃内存状态时调用）。
        /// <para>
        /// ⚠️ <b>会重新读盘，未保存的改动（含新加但未落盘的子场景引用）会丢失</b>。
        /// 场景<b>结构变更</b>请用 <see cref="RebuildFromMemory"/> —— 它复用内存文档，
        /// 只为新引用装载文件。
        /// </para>
        /// <para>
        /// 会尽量保留「活动场景」：按<b>磁盘路径</b>优先匹配，其次按<b>面包屑路径标签</b>匹配，
        /// 都匹配不上则回退根节点。这样保存/重建后用户不会莫名其妙被踢回根场景。
        /// </para>
        /// </summary>
        /// <returns>重载后的新工作区实例（原实例不做原地修改）。</returns>
        public SceneWorkspace Reload()
        {
            string? activePath = ActiveNode.FilePath;
            string activeLabel = ActiveNode.PathLabel;

            SceneWorkspace next;
            var loader = new SceneDocumentGraphLoader();
            next = Root.FilePath != null
                ? new SceneWorkspace(loader.LoadFromFile(Root.FilePath))
                : new SceneWorkspace(loader.Load(Root.Document, Root.FilePath));

            var restored = activePath != null ? next.Graph.FindByFilePath(activePath) : null;
            restored ??= next.Graph.EnumeratePreOrder().FirstOrDefault(n => n.PathLabel == activeLabel);
            next.ActiveNode = restored ?? next.Root;
            return next;
        }

        // ======================================================================
        //  脏标记
        // ======================================================================

        /// <summary>指定节点所属文档是否有未保存改动。</summary>
        public bool IsDirty(SceneGraphNode node) => node != null && _dirty.Contains(node);

        /// <summary>是否存在任何未保存改动。</summary>
        public bool HasUnsavedChanges => _dirty.Count > 0;

        /// <summary>未保存改动的场景数。</summary>
        public int DirtyCount => _dirty.Count;

        /// <summary>标记指定场景为「已修改」（文档被就地编辑后调用）。</summary>
        public void MarkDirty(SceneGraphNode node)
        {
            if (EditsBlocked) return;
            if (node != null) _dirty.Add(node);
        }

        /// <summary>标记当前活动场景为「已修改」。</summary>
        public void MarkActiveDirty() => MarkDirty(ActiveNode);

        /// <summary>清除指定场景的脏标记。</summary>
        public void MarkClean(SceneGraphNode node) => _dirty.Remove(node);

        /// <summary>枚举全部未保存的场景。</summary>
        public IEnumerable<SceneGraphNode> EnumerateDirty()
            => Graph.EnumeratePreOrder().Where(n => _dirty.Contains(n));

        // ======================================================================
        //  落盘
        // ======================================================================

        /// <summary>
        /// <b>宿主写盘闸门</b>：为 <c>true</c> 时所有落盘方法直接跳过（不写任何文件）。
        /// <para>编辑器视口预览（F6）期间打开——运行期的改动都是临时的，结束预览即丢弃。
        /// 由宿主在进入/退出预览时<b>成对</b>设置，本类不自行复位。</para>
        /// <para>★ 放这里而不是逐入口判断：新增保存路径只要经过本类，就自动被闸门覆盖，
        /// 不会出现"某个面板漏挡、遮罩上的'不写盘'变成假承诺"。</para>
        /// </summary>
        public static bool WritesBlocked { get; set; }

        /// <summary>
        /// <b>宿主编辑闸门</b>：为 <c>true</c> 时 <see cref="MarkDirty"/> 直接忽略。
        /// <para>运行会话期间文档是"只读底稿"：任何把运行期改动标成"设计态已修改"的路径
        /// 都会让停止运行后的重建（ReloadScene）把运行时值当成设计值保留。
        /// 与 <see cref="WritesBlocked"/> 成对设置（一个管磁盘、一个管内存脏标记）。</para>
        /// </summary>
        public static bool EditsBlocked { get; set; }

        /// <summary>
        /// 保存指定场景到它自己的磁盘路径。
        /// </summary>
        /// <param name="node">要保存的场景节点。</param>
        /// <returns>true 表示已写盘；false 表示该节点尚无磁盘路径（需先另存为）。</returns>
        public bool SaveNode(SceneGraphNode node)
        {
            if (WritesBlocked) return false;
            if (node == null) return false;
            if (node.FilePath == null) return false;

            // 缺失占位节点：文档是空壳，写盘会把「引用一个不存在文件」变成「引用一个空文件」，
            // 静默制造一个看似正常的空场景 —— 必须由调用方显式先修正路径。
            if (node.IsMissing) return false;

            SceneAssetSerializer.SaveToFile(node.Document, node.FilePath);
            _dirty.Remove(node);
            return true;
        }

        /// <summary>保存所有「有磁盘路径且已修改」的场景。</summary>
        /// <returns>实际写盘的场景数。</returns>
        public int SaveAll()
        {
            if (WritesBlocked) return 0;
            int saved = 0;
            foreach (var node in EnumerateDirty().ToList())
            {
                if (SaveNode(node)) saved++;
            }
            return saved;
        }

        /// <summary>
        /// 把场景另存到新路径：更新节点路径，并<b>同步改写父场景引用中的相对路径</b>，
        /// 否则父场景 JSON 仍指向旧文件。
        /// </summary>
        /// <param name="node">场景节点。</param>
        /// <param name="absolutePath">新的绝对路径。</param>
        /// <param name="writeNow">true 时立即写盘。</param>
        /// <returns>实际写入的绝对路径。</returns>
        public string SaveNodeAs(SceneGraphNode node, string absolutePath, bool writeNow = true)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (string.IsNullOrWhiteSpace(absolutePath))
                throw new ArgumentException("目标路径不能为空。", nameof(absolutePath));

            string full = Path.GetFullPath(absolutePath);
            node.BindFilePath(full);

            // 父场景的引用同样要改，否则父 JSON 指向旧文件（下次装载又回去读旧路径）
            if (node.Reference != null && node.Parent != null)
            {
                node.Reference.Path = MakeRelativePath(node.Parent.FilePath, full);
                MarkDirty(node.Parent);
            }

            if (writeNow) SceneAssetSerializer.SaveToFile(node.Document, full);
            _dirty.Remove(node);
            return full;
        }

        /// <summary>把 <paramref name="targetPath"/> 表示为相对 <paramref name="fromFilePath"/> 所在目录的路径（统一 / 分隔）。</summary>
        public static string MakeRelativePath(string? fromFilePath, string targetPath)
        {
            string normalizedTarget = targetPath.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(fromFilePath)) return normalizedTarget;

            string? fromDir = Path.GetDirectoryName(fromFilePath);
            if (string.IsNullOrEmpty(fromDir)) return normalizedTarget;

            return Path.GetRelativePath(fromDir, targetPath).Replace('\\', '/');
        }

        /// <summary>按「文档实例」找图节点。</summary>
        public SceneGraphNode? FindNode(SceneDocument document) => Graph.FindByDocument(document);

        /// <summary>按磁盘路径找图节点。</summary>
        public SceneGraphNode? FindNodeByPath(string path) => Graph.FindByFilePath(path);

        // ======================================================================
        //  子场景引用（结构）操作
        // ======================================================================
        //
        //  这一组方法只改【文档数据】（父场景的 SubScenes 列表 + 相关文档的清屏色），
        //  不改图的层级 —— 层级是从 SubScenes 递归推导出来的，改完必须调
        //  ApplyStructureChange()（或 RebuildFromMemory()）重建图。
        //
        //  ★ 为什么不用 Reload()：Reload 会重新读盘，把其它场景【未保存的改动】丢掉。
        //    RebuildFromMemory() 复用内存中的文档实例，只为新引用装载文件。

        /// <summary>枚举某节点的兄弟（同父的全部子节点）；根节点返回仅含自身的序列。</summary>
        public IEnumerable<SceneGraphNode> SiblingsOf(SceneGraphNode node)
            => node.Parent?.Children ?? new[] { node };

        /// <summary>枚举「实际参与装配」的场景（跳过被禁用者及其整棵子树）。</summary>
        public IEnumerable<SceneGraphNode> EnumerateEnabled() => Graph.EnumerateEnabled();

        /// <summary>
        /// 在 <paramref name="parent"/> 下追加一条子场景引用（同一文件被多处引用会各自实例化）。
        /// </summary>
        /// <param name="parent">父场景节点。</param>
        /// <param name="sceneFilePath">被引用场景文件的绝对路径。</param>
        /// <param name="name">显示名；null/空则用文件名。</param>
        /// <param name="order">装配顺序；null 时追加到末尾（比现有最大 Order 大 10）。</param>
        /// <returns>新建的引用对象（已加入 <paramref name="parent"/> 的文档）。</returns>
        public SceneSubSceneRef AddSubSceneRef(SceneGraphNode parent, string sceneFilePath,
            string? name = null, int? order = null)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            if (string.IsNullOrWhiteSpace(sceneFilePath))
                throw new ArgumentException("场景文件路径不能为空。", nameof(sceneFilePath));

            string full = Path.GetFullPath(sceneFilePath);
            var reference = new SceneSubSceneRef
            {
                // 相对【父场景文档所在目录】—— 工程整体可迁移
                Path = MakeRelativePath(parent.FilePath, full),
                Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(full) : name,
                Order = order ?? (parent.Document.SubScenes.Count == 0
                    ? 0
                    : parent.Document.SubScenes.Max(r => r.Order) + 10),
                Enabled = true,
            };
            parent.Document.SubScenes.Add(reference);
            MarkDirty(parent);
            return reference;
        }

        /// <summary>移除一条子场景引用。根节点不可移除。</summary>
        /// <returns>移除成功返回 true；目标是根节点或无引用返回 false。</returns>
        public bool RemoveSubSceneRef(SceneGraphNode node)
        {
            if (node?.Reference == null || node.Parent == null) return false;
            if (!node.Parent.Document.SubScenes.Remove(node.Reference)) return false;
            MarkDirty(node.Parent);
            return true;
        }

        /// <summary>设置子场景引用的装配顺序。</summary>
        public void SetSubSceneOrder(SceneGraphNode node, int order)
        {
            if (node?.Reference == null) return;
            if (node.Reference.Order == order) return;
            node.Reference.Order = order;
            MarkDirty(node.Parent ?? node);
        }

        /// <summary>
        /// 在兄弟间上移/下移子场景（<paramref name="delta"/> 为 -1 / +1），
        /// 重排后按视觉顺序把 Order 重写为 0、10、20…（保持「Order 升序 == 显示顺序」）。
        /// </summary>
        /// <returns>确实发生了移动返回 true。</returns>
        public bool MoveSubScene(SceneGraphNode node, int delta)
        {
            if (node?.Reference == null || node.Parent == null || delta == 0) return false;

            var ordered = node.Parent.Children.OrderBy(c => c.Order).ToList();
            int index = ordered.IndexOf(node);
            int target = index + delta;
            if (index < 0 || target < 0 || target >= ordered.Count) return false;

            (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
            for (int i = 0; i < ordered.Count; i++)
            {
                var siblingRef = ordered[i].Reference;
                if (siblingRef != null) siblingRef.Order = i * 10;
            }

            MarkDirty(node.Parent);
            return true;
        }

        /// <summary>启用/禁用一条子场景引用（禁用 = 连同整棵子树不参与装配）。</summary>
        public void SetSubSceneEnabled(SceneGraphNode node, bool enabled)
        {
            if (node?.Reference == null) return;
            if (node.Reference.Enabled == enabled) return;
            node.Reference.Enabled = enabled;
            MarkDirty(node.Parent ?? node);
        }

        /// <summary>设置某场景的清屏色（null = 清除，改回「继承上层」）。</summary>
        public void SetSceneClearColor(SceneGraphNode node, Microsoft.Xna.Framework.Color? color)
        {
            if (node == null) return;
            string? hex = color.HasValue ? SceneAssetSerializer.ColorToHex(color.Value) : null;
            if (node.Document.ClearColor == hex) return;
            node.Document.ClearColor = hex;
            MarkDirty(node);
        }

        /// <summary>
        /// 本场景「继承上层」时实际会拿到的清屏色（十六进制）；父链上完全没有显式值则返回 null
        /// （此时运行时按黑处理）。
        /// <para>
        /// 语义：沿<b>父链</b>取<b>最深</b>的显式值 —— 最近的祖先写了就用它，否则继续往上找。
        /// </para>
        /// <para>
        /// 用途：编辑器在「继承」状态下预览该颜色、以及取消继承时把它固化成显式值 ——
        /// 否则用户看到的就是一个空黑色块，无从判断勾选框到底在做什么。
        /// </para>
        /// </summary>
        /// <param name="node">目标场景节点。</param>
        /// <returns>十六进制颜色（如 <c>#1a1c22ff</c>），或 null。</returns>
        public static string? ResolveInheritedClearColorHex(SceneGraphNode node)
        {
            for (var parent = node?.Parent; parent != null; parent = parent.Parent)
            {
                if (!string.IsNullOrEmpty(parent.Document.ClearColor))
                    return parent.Document.ClearColor;
            }
            return null;
        }

        // ======================================================================
        //  结构变更后重建图
        // ======================================================================

        /// <summary>
        /// 按<b>内存中的文档</b>重建整张图（子场景引用增删/排序/启用后调用）。
        /// <para>
        /// 与 <see cref="Reload"/> 的关键区别：<b>不重新读盘</b> —— 既有场景复用当前内存里的
        /// 文档实例（未保存的改动照旧保留），只有<b>新出现的引用</b>才会去磁盘装载。
        /// 因此结构变更不会静默丢弃其它场景的编辑。
        /// </para>
        /// <para>
        /// 同一文件被多处引用时，第一处复用内存文档、后续各处克隆（与装载器的实例化语义一致）。
        /// </para>
        /// </summary>
        /// <returns>重建后的新工作区（尽量保留活动场景）。</returns>
        public SceneWorkspace RebuildFromMemory()
        {
            string? activePath = ActiveNode.FilePath;
            string activeLabel = ActiveNode.PathLabel;

            // ★ 脏标记必须跟着搬过去：图重建后节点实例是新的，而脏集合挂在工作区上。
            //   不迁移的话「改了但没保存」会被静默忘掉 —— 下次「保存全部」会漏掉这些场景。
            //   按【文档实例】引用相等迁移（既有节点复用同一份文档）。
            var dirtyDocuments = new HashSet<SceneDocument>(
                _dirty.Select(n => n.Document), ReferenceEqualityComparer.Instance);

            // FilePath → 旧节点（供子引用复用内存文档）
            var byPath = new Dictionary<string, SceneGraphNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in Graph.EnumeratePreOrder())
                if (n.FilePath != null) byPath.TryAdd(n.FilePath, n);

            var warnings = new List<string>();
            var reusedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var activePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loader = new SceneDocumentGraphLoader();

            if (Root.FilePath != null) activePaths.Add(Root.FilePath);

            var newRoot = RebuildNode(Root.Document, Root.FilePath, null, Root.IsMissing,
                Root.ReferencedPath, loader, byPath, reusedPaths, activePaths, warnings, depth: 0);

            var next = new SceneWorkspace(new SceneDocumentGraph(newRoot, warnings));
            foreach (var n in next.Graph.EnumeratePreOrder())
                if (dirtyDocuments.Contains(n.Document)) next.MarkDirty(n);

            var restored = activePath != null ? next.Graph.FindByFilePath(activePath) : null;
            restored ??= next.Graph.EnumeratePreOrder().FirstOrDefault(n => n.PathLabel == activeLabel);
            next.ActiveNode = restored ?? next.Root;
            return next;
        }

        private static SceneGraphNode RebuildNode(
            SceneDocument document,
            string? filePath,
            SceneSubSceneRef? reference,
            bool isMissing,
            string? referencedPath,
            SceneDocumentGraphLoader loader,
            Dictionary<string, SceneGraphNode> byPath,
            HashSet<string> reusedPaths,
            HashSet<string> activePaths,
            List<string> warnings,
            int depth)
        {
            var node = new SceneGraphNode(document, filePath, reference, isMissing, referencedPath);

            if (depth >= SceneDocumentGraphLoader.MaxDepth)
            {
                warnings.Add($"[SceneGraph] 子场景嵌套超过 {SceneDocumentGraphLoader.MaxDepth} 层，`{node.PathLabel}` 之下的引用已跳过。");
                return node;
            }

            var refs = document.SubScenes;
            if (refs == null || refs.Count == 0) return node;

            foreach (var subRef in refs.OrderBy(r => r.Order))
            {
                if (subRef == null) continue;
                if (string.IsNullOrWhiteSpace(subRef.Path))
                {
                    warnings.Add($"[SceneGraph] `{node.PathLabel}` 存在空路径的子场景引用，已跳过。");
                    continue;
                }

                string childPath;
                try { childPath = SceneDocumentGraphLoader.ResolveReferencePath(subRef.Path, filePath); }
                catch (Exception ex)
                {
                    warnings.Add($"[SceneGraph] `{node.PathLabel}` 的子场景路径 `{subRef.Path}` 非法（{ex.Message}），已跳过。");
                    continue;
                }

                if (activePaths.Contains(childPath))
                {
                    warnings.Add($"[SceneGraph] 检测到环形子场景引用：`{node.PathLabel}` 引用的 `{subRef.Path}` 已在祖先链上，已跳过。");
                    continue;
                }

                SceneDocument childDoc;
                string? childFilePath;
                bool missing = false;

                if (byPath.TryGetValue(childPath, out var previous))
                {
                    // 复用内存文档（保留未保存改动）；同一路径第二次被引用时克隆，保证实例互相独立
                    bool firstUse = reusedPaths.Add(childPath);
                    childDoc = firstUse ? previous.Document : CloneDocument(previous.Document);
                    childFilePath = previous.FilePath;
                }
                else
                {
                    var loaded = loader.TryLoad(childPath);
                    if (loaded == null)
                    {
                        missing = true;
                        warnings.Add($"[SceneGraph] `{node.PathLabel}` 引用的子场景文件不存在：{childPath}（已生成占位节点）");
                        childDoc = new SceneDocument
                        {
                            Name = subRef.Name is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(childPath),
                        };
                        childFilePath = null;
                    }
                    else
                    {
                        childDoc = loaded;
                        childFilePath = childPath;
                    }
                }

                activePaths.Add(childPath);
                var child = RebuildNode(childDoc, missing ? null : childFilePath, subRef, missing,
                    childPath, loader, byPath, reusedPaths, activePaths, warnings, depth + 1);
                activePaths.Remove(childPath);

                node.AddChild(child);
            }

            return node;
        }

        /// <summary>深克隆文档（JSON 往返，隔离引用）。</summary>
        private static SceneDocument CloneDocument(SceneDocument document)
            => SceneAssetSerializer.Deserialize(SceneAssetSerializer.Serialize(document));

        /// <inheritdoc/>
        public override string ToString()
            => $"SceneWorkspace[{Graph.Count} 场景, 活动={ActiveNode.PathLabel}, 脏={_dirty.Count}]";
    }
}
