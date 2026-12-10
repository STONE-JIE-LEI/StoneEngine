using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 组合场景图装载器：按 <see cref="SceneDocument.SubScenes"/> 递归装载 <c>.scene.json</c>，
    /// 产出 <see cref="SceneDocumentGraph"/>。
    /// <para>
    /// <b>健壮性原则</b>（与 <see cref="SceneBuilder"/> 的告警哲学一致）：任何问题都记
    /// <see cref="SceneDocumentGraph.Warnings"/> 而不抛异常 —— 缺失文件生成占位节点（<c>IsMissing</c>），
    /// 环形引用与超深直接跳过该条引用，空路径跳过。保证「部分损坏的工程仍能打开并修复」。
    /// </para>
    /// <para>
    /// <b>实例化语义</b>：同一路径只<b>读盘一次</b>（缓存），但每个引用都产生<b>独立的节点与独立文档实例</b>
    /// —— 因为引擎 <c>Scene.AddSubScene</c> 限制一个场景只能有一个父场景，
    /// 同一场景文件被两处引用必须是两份实例。
    /// </para>
    /// </summary>
    public sealed class SceneDocumentGraphLoader
    {
        /// <summary>递归深度上限（防御异常工程导致的爆栈/爆炸式装载）。</summary>
        public const int MaxDepth = 32;

        private readonly List<string> _warnings = new();

        /// <summary>
        /// 磁盘文件<b>文本</b>缓存（不是文档实例缓存）。
        /// 缓存文本而非实例，是为了同时满足两个要求：
        /// ① 同一路径只读盘一次；② 每个引用都得到<b>独立</b>的文档实例
        /// （引擎 <c>Scene.AddSubScene</c> 限制一个场景只能有一个父场景，
        ///  同一文件被两处引用必须是两份互不干扰的文档 —— 共享实例会让两处的编辑互相串改）。
        /// </summary>
        private readonly Dictionary<string, string> _sourceCache =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _activePaths =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>从入口场景文件装载整张组合场景图。</summary>
        /// <param name="rootScenePath">入口 <c>.scene.json</c> 路径（相对路径按当前工作目录解析）。</param>
        /// <returns>场景图（含告警；文件缺失时根为 <c>IsMissing</c> 占位节点）。</returns>
        public SceneDocumentGraph LoadFromFile(string rootScenePath, SceneDocument? externalParent = null)
        {
            if (string.IsNullOrWhiteSpace(rootScenePath))
                throw new ArgumentException("入口场景路径不能为空。", nameof(rootScenePath));

            string full = Path.GetFullPath(rootScenePath);
            if (!File.Exists(full))
            {
                _warnings.Add($"[SceneGraph] 入口场景文件不存在：{full}");
                var placeholder = new SceneDocument
                {
                    Name = Path.GetFileNameWithoutExtension(full),
                };
                return new SceneDocumentGraph(
                    new SceneGraphNode(placeholder, null, null, isMissing: true, referencedPath: full), _warnings);
            }

            string text = File.ReadAllText(full);
            _sourceCache[full] = text;
            var rootDoc = TryLoadDocument(full, out _)
                ?? throw new InvalidOperationException($"[SceneGraph] 入口场景装载返回空：{full}");
            return Load(rootDoc, full, externalParent);
        }

        /// <summary>以已装载的文档为根构建场景图（编辑器保存后重载等场景用）。</summary>
        /// <param name="rootDocument">入口场景文档。</param>
        /// <param name="rootFilePath">入口文档的绝对路径；null 表示纯内存文档（子引用按当前工作目录解析）。</param>
        /// <returns>场景图（含告警）。</returns>
        public SceneDocumentGraph Load(SceneDocument rootDocument, string? rootFilePath = null,
            SceneDocument? externalParent = null)
        {
            if (rootDocument == null) throw new ArgumentNullException(nameof(rootDocument));
            NodeTemplateCodec.RebuildInstanceLinks(rootDocument);

            string? rootFull = NormalizeFilePath(rootFilePath);
            if (rootFull != null)
            {
                // 根文件登记进「装载路径栈」：任何指回根文件的引用都是回环，必须拦截；
                // 同时缓存其文本，使真正合法的重复引用（理论上不存在）也能拿到独立实例。
                _activePaths.Add(rootFull);
                if (!_sourceCache.ContainsKey(rootFull))
                    _sourceCache[rootFull] = SceneAssetSerializer.Serialize(rootDocument);
            }

            var root = BuildNode(rootDocument, rootFull, null, depth: 0, isMissing: false, referencedPath: rootFull);

            if (rootFull != null) _activePaths.Remove(rootFull);

            var graph = new SceneDocumentGraph(root, _warnings);
            // ★ 引用展开：必须等整张图就绪（需要"直接父场景"的文档）；父在前，保证父已展开
            var referenceReport = new SceneNodeReferenceReport();
            // 关卡/独立装载：图根没有父场景时，用调用方提供的"外部父文档"解析根上的引用（外壳场景）
            SceneNodeReferenceCodec.ExpandGraph(graph, referenceReport, externalParent);
            graph.AddWarnings(referenceReport.Warnings);
            _warnings.AddRange(referenceReport.Warnings);
            return graph;
        }

        // ======================================================================
        //  内部
        // ======================================================================

        private SceneGraphNode BuildNode(SceneDocument doc, string? filePath, SceneSubSceneRef? reference,
            int depth, bool isMissing = false, string? referencedPath = null)
        {
            var node = new SceneGraphNode(doc, filePath, reference, isMissing, referencedPath);

            if (depth >= MaxDepth)
            {
                _warnings.Add($"[SceneGraph] 子场景嵌套超过 {MaxDepth} 层，`{node.PathLabel}` 之下的引用已跳过。");
                return node;
            }

            var refs = doc.SubScenes;
            if (refs == null || refs.Count == 0) return node;

            foreach (var subRef in refs.OrderBy(r => r.Order))
            {
                if (subRef == null) continue;

                if (string.IsNullOrWhiteSpace(subRef.Path))
                {
                    _warnings.Add($"[SceneGraph] `{node.PathLabel}` 存在空路径的子场景引用，已跳过。");
                    continue;
                }

                string childPath;
                try { childPath = ResolvePath(subRef.Path, filePath); }
                catch (Exception ex)
                {
                    _warnings.Add($"[SceneGraph] `{node.PathLabel}` 的子场景路径 `{subRef.Path}` 非法（{ex.Message}），已跳过。");
                    continue;
                }

                // —— 环检测：该文件已在当前递归路径上 = 回环 ——
                if (_activePaths.Contains(childPath))
                {
                    _warnings.Add(
                        $"[SceneGraph] 检测到环形子场景引用：`{node.PathLabel}` 引用的 `{subRef.Path}` " +
                        "已在祖先链上，已跳过以避免无限递归。");
                    continue;
                }

                var loaded = TryLoadDocument(childPath, out bool missing);
                SceneDocument childDoc;
                if (missing || loaded == null)
                {
                    missing = true;
                    _warnings.Add($"[SceneGraph] `{node.PathLabel}` 引用的子场景文件不存在：{childPath}（已生成占位节点）");
                    childDoc = new SceneDocument
                    {
                        Name = subRef.Name is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(childPath),
                    };
                }
                else
                {
                    childDoc = loaded;
                }

                _activePaths.Add(childPath);
                var child = BuildNode(childDoc, missing ? null : childPath, subRef, depth + 1, missing, childPath);
                _activePaths.Remove(childPath);

                node.AddChild(child);
            }

            return node;
        }

        /// <summary>
        /// 按绝对路径装载单个场景文档（每次调用都返回<b>新的</b>实例）。
        /// 供工作区「结构变更后重建图」为新引用补装载；文件不存在返回 null。
        /// </summary>
        /// <param name="absolutePath">绝对路径。</param>
        /// <returns>新文档实例；文件缺失返回 null。</returns>
        public SceneDocument? TryLoad(string absolutePath)
        {
            if (string.IsNullOrWhiteSpace(absolutePath)) return null;
            return TryLoadDocument(Path.GetFullPath(absolutePath), out _);
        }

        /// <summary>把引用路径解析为绝对路径（相对路径以<b>引用方文档所在目录</b>为基准）。</summary>
        /// <param name="refPath">引用里写的路径（可含 <c>..</c>，可混用 / 与 \）。</param>
        /// <param name="fromFilePath">引用方文档的绝对路径；null 时以当前工作目录为基准。</param>
        /// <returns>规范化后的绝对路径。</returns>
        public static string ResolveReferencePath(string refPath, string? fromFilePath)
        {
            string normalized = refPath
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            if (Path.IsPathRooted(normalized)) return Path.GetFullPath(normalized);

            string baseDir = fromFilePath != null ? Path.GetDirectoryName(fromFilePath) ?? "" : "";
            if (string.IsNullOrEmpty(baseDir)) baseDir = Environment.CurrentDirectory;
            return Path.GetFullPath(Path.Combine(baseDir, normalized));
        }

        private SceneDocument? TryLoadDocument(string absolutePath, out bool missing)
        {
            missing = false;
            if (!_sourceCache.TryGetValue(absolutePath, out var text))
            {
                if (!File.Exists(absolutePath))
                {
                    missing = true;
                    return null;
                }
                text = File.ReadAllText(absolutePath);
                _sourceCache[absolutePath] = text;
            }
            // 每次反序列化为独立实例（见 _sourceCache 注释）；
            // 装载后立即展开模板实例（内存恒展开），并把展开告警并入图告警。
            SceneDocument doc = SceneAssetSerializer.Deserialize(text);
            var templateReport = new NodeTemplateInflateReport();
            NodeTemplateCodec.Inflate(doc, NodeTemplateSources.Default, templateReport);
            foreach (string warning in templateReport.Warnings) _warnings.Add(warning);
            return doc;
        }

        /// <summary>把引用路径解析为绝对路径：相对路径以<b>引用方文档所在目录</b>为基准。</summary>
        private static string ResolvePath(string refPath, string? fromFilePath)
            => ResolveReferencePath(refPath, fromFilePath);

        private static string? NormalizeFilePath(string? path)
            => string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
    }
}
