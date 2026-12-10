using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.Data
{
    /// <summary>工程场景树中的一项（一行）。</summary>
    public sealed class ProjectSceneEntry
    {
        /// <summary>绝对路径（规范化）。</summary>
        public string Path { get; init; } = string.Empty;

        /// <summary>相对工程根（<c>/</c> 分隔；供显示/写入工程清单）。</summary>
        public string RelativePath { get; init; } = string.Empty;

        /// <summary>显示名（文件名去掉 <c>.scene.json</c>）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>层级深度（根 = 0，按引用关系推导）。</summary>
        public int Depth { get; init; }

        /// <summary>父场景绝对路径（根为 null）。</summary>
        public string? ParentPath { get; init; }

        /// <summary>是否在工程的场景清单里（<c>.smgproj.Scenes</c>）。</summary>
        public bool InProjectList { get; init; }

        /// <summary>是否为启动场景。</summary>
        public bool IsEntry { get; init; }

        /// <summary>文件是否存在。</summary>
        public bool Exists { get; init; }

        /// <summary>是否已被某个标签打开。</summary>
        public bool IsOpenTab { get; init; }

        /// <summary>当前活动标签的组合图里是否有它。</summary>
        public bool InActiveTab { get; init; }

        /// <summary>直接子场景数（引用数）。</summary>
        public int ChildCount { get; init; }

        /// <inheritdoc/>
        public override string ToString() => $"{Name}{(Depth > 0 ? $" (d{Depth})" : "")}";
    }

    /// <summary>
    /// <b>工程级场景树</b>：把「工程的场景清单 + 各场景的 SubScenes 引用 + 已打开标签」合成一棵按父子排列的树。
    /// <para>
    /// 为什么需要它：标签模型下每个标签只持有自己的组合图，若场景面板只列"当前标签的图"，
    /// 用户根本看不到工程里其它场景，也就无法从面板把它们"打开成标签"（每行都已在当前标签内 ⇒ 只会聚焦自己）。
    /// </para>
    /// <para>
    /// ★ 只做<b>只读</b>扫描：按文件 mtime 缓存各场景的引用列表，解析失败只记缺失，不抛。
    /// </para>
    /// </summary>
    public sealed class ProjectSceneIndex
    {
        private readonly Dictionary<string, (long Stamp, string[] Refs)> _refCache =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>按显示顺序（父在前、子紧随）排列的全部场景。</summary>
        public IReadOnlyList<ProjectSceneEntry> Entries { get; private set; } = Array.Empty<ProjectSceneEntry>();

        /// <summary>清空（未打开工程）。</summary>
        public void RebuildEmpty()
        {
            _refCache.Clear();
            Entries = Array.Empty<ProjectSceneEntry>();
        }

        /// <summary>重建场景树。</summary>
        /// <param name="project">工程。</param>
        /// <param name="openTabPaths">已打开的标签路径（用于"已打开"标记）。</param>
        /// <param name="activeTabPaths">当前活动标签工作区里的场景路径（用于"当前标签"标记）。</param>
        public void Rebuild(EditorProject project, IEnumerable<string>? openTabPaths = null,
            IEnumerable<string>? activeTabPaths = null)
        {
            var openSet = new HashSet<string>(
                (openTabPaths ?? Array.Empty<string>()).Where(p => !string.IsNullOrEmpty(p)),
                StringComparer.OrdinalIgnoreCase);
            var activeSet = new HashSet<string>(
                (activeTabPaths ?? Array.Empty<string>()).Where(p => !string.IsNullOrEmpty(p)),
                StringComparer.OrdinalIgnoreCase);

            // ① 候选：工程清单 + 启动场景（清单里可能漏掉入口）
            var candidates = new List<string>();
            var inList = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rel in project.Scenes ?? new List<string>())
            {
                string? abs = Resolve(project, rel);
                if (abs == null) continue;
                if (inList.Add(abs)) candidates.Add(abs);
            }
            string? entryPath = Resolve(project, project.EntryScene);
            if (entryPath != null && inList.Add(entryPath)) candidates.Add(entryPath);

            // ② 读引用（缓存 + 递归展开被引用但不在清单里的文件）
            var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>(candidates);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                if (!seen.Add(current)) continue;
                string[] refs = ReadRefs(current);
                var listed = new List<string>();
                foreach (string child in refs)
                {
                    if (child.Equals(current, StringComparison.OrdinalIgnoreCase)) continue;   // 自引用
                    if (!parentOf.ContainsKey(child)) { parentOf[child] = current; listed.Add(child); }
                    if (!seen.Contains(child)) queue.Enqueue(child);
                }
                children[current] = listed;
            }

            // ③ 根 = 没有父的候选；再按引用深度优先铺开
            var roots = candidates.Where(c => !parentOf.ContainsKey(c))
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
            var ordered = new List<ProjectSceneEntry>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Walk(string path, string? parent, int depth)
            {
                if (!visited.Add(path)) return;   // 环保护
                string[] refs = ReadRefs(path);
                ordered.Add(BuildEntry(project, path, parent, depth, inList, entryPath, openSet, activeSet, refs.Length));
                foreach (string child in refs)
                {
                    if (child.Equals(path, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!children.TryGetValue(path, out var listed) || !listed.Contains(child)) continue;
                    Walk(child, path, depth + 1);
                }
            }
            foreach (string root in roots) Walk(root, null, 0);
            // 环里的孤立节点（互相引用、无根）：兜底铺平，保证"一个都不漏"
            foreach (string candidate in candidates)
                if (!visited.Contains(candidate)) Walk(candidate, null, 0);

            Entries = ordered;
        }

        /// <summary>按绝对路径查条目。</summary>
        public ProjectSceneEntry? Find(string? absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath)) return null;
            foreach (ProjectSceneEntry entry in Entries)
                if (string.Equals(entry.Path, absolutePath, StringComparison.OrdinalIgnoreCase))
                    return entry;
            return null;
        }

        private static ProjectSceneEntry BuildEntry(EditorProject project, string path, string? parent, int depth,
            HashSet<string> inList, string? entryPath, HashSet<string> openSet, HashSet<string> activeSet, int childCount)
        {
            bool exists = File.Exists(path);
            string rel = SafeRelative(project, path);
            return new ProjectSceneEntry
            {
                Path = path,
                RelativePath = rel,
                Name = SceneTabTitle(path),
                Depth = depth,
                ParentPath = parent,
                InProjectList = inList.Contains(path),
                IsEntry = entryPath != null && path.Equals(entryPath, StringComparison.OrdinalIgnoreCase),
                Exists = exists,
                IsOpenTab = openSet.Contains(path),
                InActiveTab = activeSet.Contains(path),
                ChildCount = childCount,
            };
        }

        /// <summary>读取某场景的 SubScenes 引用（绝对路径；按 mtime 缓存；失败返回空）。</summary>
        private string[] ReadRefs(string path)
        {
            long stamp = 0;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists) stamp = info.LastWriteTimeUtc.Ticks ^ info.Length;
            }
            catch { }
            if (_refCache.TryGetValue(path, out var cached) && cached.Stamp == stamp && stamp != 0)
                return cached.Refs;

            string[] refs = Array.Empty<string>();
            if (stamp != 0)
            {
                try
                {
                    // ★ 不走 SceneAssetSerializer.Deserialize：它按 .scene.json 全量建模（含组件字典），
                    //   只为拿 SubScenes 不值当；这里直接读 JSON 的 SubScenes 数组。
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("SubScenes", out JsonElement list)
                        && list.ValueKind == JsonValueKind.Array)
                    {
                        string baseDir = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory;
                        var resolved = new List<string>();
                        foreach (JsonElement element in list.EnumerateArray())
                        {
                            if (element.ValueKind != JsonValueKind.Object) continue;
                            if (!element.TryGetProperty("Path", out JsonElement pathElement)) continue;
                            string? rel = pathElement.GetString();
                            if (string.IsNullOrWhiteSpace(rel)) continue;
                            try
                            {
                                resolved.Add(Path.GetFullPath(Path.Combine(baseDir,
                                    rel.Replace('\\', Path.DirectorySeparatorChar)
                                       .Replace('/', Path.DirectorySeparatorChar))));
                            }
                            catch { /* 非法路径：跳过 */ }
                        }
                        refs = resolved.ToArray();
                    }
                }
                catch (Exception ex)
                {
                    StoneEngine.Core.DebugLog.Warn($"[场景树] 读取引用失败：{path}（{ex.GetType().Name}）");
                }
            }
            _refCache[path] = (stamp, refs);
            return refs;
        }

        private static string? Resolve(EditorProject project, string? relative)
        {
            if (string.IsNullOrWhiteSpace(relative)) return null;
            try
            {
                if (Path.IsPathRooted(relative)) return Path.GetFullPath(relative);
                string rel = relative.Replace('\\', Path.DirectorySeparatorChar)
                                     .Replace('/', Path.DirectorySeparatorChar);
                // ★ 工程清单里的路径约定是"相对 ScenesDir"（UpdateProjectSceneList / EntryScene 均如此）；
                //   老工程也可能是相对根目录 —— 先按 ScenesDir 解析，命中则用，否则回落根目录。
                string byScenes = Path.GetFullPath(Path.Combine(project.ScenesDir, rel));
                if (File.Exists(byScenes)) return byScenes;
                return Path.GetFullPath(Path.Combine(project.RootPath, rel));
            }
            catch { return null; }
        }

        private static string SafeRelative(EditorProject project, string absolute)
        {
            try
            {
                string rel = Path.GetRelativePath(project.RootPath, absolute).Replace('\\', '/');
                return rel.StartsWith("../", StringComparison.Ordinal) ? absolute.Replace('\\', '/') : rel;
            }
            catch { return absolute.Replace('\\', '/'); }
        }

        private static string SceneTabTitle(string path)
        {
            string name = Path.GetFileName(path);
            return name.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase)
                ? name[..^".json".Length]
                : name;
        }
    }
}
