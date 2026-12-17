using System;
using System.Collections.Generic;
using System.IO;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 项目文件面板：浏览工程根目录下的全部文件夹与文件（与「内容」面板只管 Content 资产互补）。
    /// 三栏：目录树 | 文件列表 | 基本信息；右键任意文件/文件夹弹出「在文件资源管理器中打开」。
    /// 所有条目用 PushID(完整路径) 保证稳定 ID，避免同名项冲突。
    /// </summary>
    public sealed class ProjectExplorerPanel
    {
        private readonly EditorApp _app;

        private string? _selected;    // 选中项完整路径（文件或文件夹）
        private string _currentDir = "";
        private string _treeRoot = "";
        private bool _treeDirty = true;
        private readonly List<string> _folderPaths = new(); // 工程根下全部目录（相对路径；""=工程根）
        private float _treeRatio = 0.24f;  // 目录树占比
        private float _listRatio = 0.55f;  // 文件列表 | 详情

        public ProjectExplorerPanel(EditorApp app)
        {
            _app = app;
        }

        public void Draw()
        {
            bool open = _app.Flags.ShowProjectBrowser;
            if (!ImGuiNET.ImGui.Begin("项目文件", ref open))
            {
                if (!open) _app.Flags.ShowProjectBrowser = false;
                ImGuiNET.ImGui.End();
                return;
            }

            if (_app.Project == null)
            {
                ImGuiNET.ImGui.TextDisabled("（未打开工程）");
                // ★ 必须 End()：Begin 已提交（返回 true），提前 return 不配对 End
                //   会让下一帧任何 End 触发 cimgui "Missing End()" 断言（白板工程点面板即崩，实测）。
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowProjectBrowser = false;
                return;
            }

            try
            {
                EnsureTree();
                float availX = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().X);
                float availH = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().Y);

                float minTree = MathF.Min(130f, availX);
                float treeW = MathF.Max(1f, Math.Clamp(availX * _treeRatio, minTree, MathF.Max(minTree, availX * 0.5f)));
                BeginChildPane("##proj_tree", new System.Numerics.Vector2(treeW, -1), DrawFolderTree);

                DrawSplitter(ref _treeRatio, availX, availH);
                ImGuiNET.ImGui.SameLine();

                float restX = MathF.Max(0f, availX - treeW);
                float minList = MathF.Min(110f, restX);
                float minDetail = MathF.Min(150f, restX);
                float listW = MathF.Max(1f, Math.Clamp(restX * _listRatio, minList, MathF.Max(minList, restX - minDetail)));
                if (restX < 260f) listW = restX * 0.5f;
                listW = MathF.Max(1f, listW); // BeginChild 尺寸必须非零
                BeginChildPane("##proj_files", new System.Numerics.Vector2(listW, -1), DrawFileList);

                DrawSplitter(ref _listRatio, restX, availH);
                ImGuiNET.ImGui.SameLine();

                BeginChildPane("##proj_detail", System.Numerics.Vector2.Zero, DrawDetail);
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowProjectBrowser = false;
            }
        }

        private static void BeginChildPane(string id, System.Numerics.Vector2 size, Action body)
        {
            ImGuiNET.ImGui.BeginChild(id, size, ImGuiChildFlags.None, ImGuiWindowFlags.HorizontalScrollbar);
            try { body(); }
            finally { ImGuiNET.ImGui.EndChild(); }
        }

        // ==================== 目录树 / 文件列表 ====================

        private void EnsureTree()
        {
            var project = _app.Project;
            if (project == null) return;
            string root = project.RootPath;
            if (root != _treeRoot)
            {
                _treeRoot = root;
                _treeDirty = true;
                _currentDir = root;
                _selected = null;
            }
            if (!_treeDirty) return;
            _treeDirty = false;

            _folderPaths.Clear();
            _folderPaths.Add("");
            if (Directory.Exists(root))
            {
                foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                    _folderPaths.Add(Path.GetRelativePath(root, d).Replace('\\', '/'));
            }
            _folderPaths.Sort(StringComparer.Ordinal);
        }

        private void DrawFolderTree()
        {
            string root = _app.Project!.RootPath;
            foreach (var rel in _folderPaths)
            {
                int depth = rel.Length == 0 ? 0 : rel.Split('/').Length;
                string full = rel.Length == 0 ? root : Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                bool cur = string.Equals(_currentDir, full, StringComparison.OrdinalIgnoreCase);

                ImGuiNET.ImGui.PushID("T" + rel);
                string label = (depth == 0 ? "[工程根]" : Path.GetFileName(rel)) + (cur ? "（当前）" : "");
                if (ImGuiNET.ImGui.Selectable(new string(' ', depth * 2) + label, cur))
                    _currentDir = Directory.Exists(full) ? full : root;
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    _ctxPath = full;
                EntryContextMenu(full);
                ImGuiNET.ImGui.PopID();
            }
        }

        private void DrawFileList()
        {
            if (string.IsNullOrEmpty(_currentDir) || !Directory.Exists(_currentDir))
            {
                ImGuiNET.ImGui.TextDisabled("（目录不存在）");
                return;
            }

            ImGuiNET.ImGui.TextDisabled(Path.GetRelativePath(_app.Project!.RootPath, _currentDir).Replace('\\', '/'));
            ImGuiNET.ImGui.Separator();

            foreach (var dir in new DirectoryInfo(_currentDir).GetDirectories())
            {
                ImGuiNET.ImGui.PushID("D" + dir.FullName);
                bool selected = string.Equals(_selected, dir.FullName, StringComparison.OrdinalIgnoreCase);
                ImGuiNET.ImGui.Selectable(dir.Name + "/", selected);
                if (ImGuiNET.ImGui.IsItemClicked())
                {
                    _selected = dir.FullName;
                    _currentDir = dir.FullName;
                }
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    _ctxPath = dir.FullName;
                EntryContextMenu(dir.FullName);
                ImGuiNET.ImGui.PopID();
            }

            foreach (var file in new DirectoryInfo(_currentDir).GetFiles())
            {
                ImGuiNET.ImGui.PushID("F" + file.FullName);
                bool selected = string.Equals(_selected, file.FullName, StringComparison.OrdinalIgnoreCase);
                ImGuiNET.ImGui.Selectable("  " + file.Name, selected);
                bool isSceneFile = file.Name.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase);
                if (ImGuiNET.ImGui.IsItemClicked())
                    _selected = file.FullName;
                // 双击场景文件 = 在标签页打开（P0 新增入口；拖拽是另一条路）
                if (isSceneFile && ImGuiNET.ImGui.IsItemHovered()
                    && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                {
                    _app.OpenSceneTab(file.FullName, focus: true);
                }
                // 拖拽场景文件 → 场景标签栏（Reload 只在标签栏松手时发生）
                if (isSceneFile && ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.SceneTabDragDrop.SetSource(file.FullName);
                    ImGuiNET.ImGui.EndDragDropSource();
                }
                // 纹理文件 → 视口创建 Sprite 节点（与「内容」面板同一条资产拖拽通道）。
                string? textureAssetName = TryTextureAssetName(file.FullName);
                if (textureAssetName != null && ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.AssetDragDrop.SetSource(textureAssetName);
                    ImGuiNET.ImGui.EndDragDropSource();
                }
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    _ctxPath = file.FullName;
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip($"{file.FullName} · {SizeLabel(file.FullName)}"
                        + (isSceneFile ? "\n双击 = 在标签页打开 · 可拖到视口标签栏"
                           : textureAssetName != null ? "\n可拖到视口创建 Sprite 节点" : ""));
                EntryContextMenu(file.FullName);
                ImGuiNET.ImGui.PopID();
            }
        }

        private string _ctxPath = "";

        /// <summary>
        /// 把 Content 目录内的纹理文件换算成资源管理器键名（相对 Content 去扩展名，'/' 分隔）。
        /// 不在 Content 下或不是纹理扩展名返回 null。
        /// </summary>
        private string? TryTextureAssetName(string fullPath)
        {
            if (_app.Project == null) return null;
            string ext = Path.GetExtension(fullPath).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") return null;
            string contentDir = Path.GetFullPath(_app.Project.ContentDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string full = Path.GetFullPath(fullPath);
            if (!full.StartsWith(contentDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return null;
            string rel = Path.GetRelativePath(contentDir, full).Replace('\\', '/');
            return rel[..^ext.Length];
        }

        /// <summary>条目右键菜单（BeginPopupContextItem：跟随上一可见条目，右键即弹出）。</summary>
        private void EntryContextMenu(string path)
        {
            if (!ImGuiNET.ImGui.BeginPopupContextItem("proj_item_ctx")) return;
            string target = string.IsNullOrEmpty(_ctxPath) ? path : _ctxPath;
            // 场景文件：标签页打开（与双击/拖拽同一 API）
            if (target.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase)
                && ImGuiNET.ImGui.MenuItem("在标签页打开"))
            {
                _app.OpenSceneTab(target, focus: true);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            if (ImGuiNET.ImGui.MenuItem("在文件资源管理器中打开"))
            {
                RevealInExplorer(target);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            if (ImGuiNET.ImGui.MenuItem("打开文件夹"))
            {
                string folder = Directory.Exists(target) ? target : Path.GetDirectoryName(target) ?? target;
                OpenFolder(folder);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.EndPopup();
        }

        // ==================== 详情 ====================

        private void DrawDetail()
        {
            if (string.IsNullOrEmpty(_selected))
            {
                ImGuiNET.ImGui.TextDisabled("（未选中）");
                return;
            }
            if (Directory.Exists(_selected))
            {
                ImGuiNET.ImGui.Text(Path.GetFileName(_selected));
                ImGuiNET.ImGui.TextDisabled($"目录：{_selected}");
                ImGuiNET.ImGui.TextDisabled($"修改：{Directory.GetLastWriteTime(_selected):yyyy-MM-dd HH:mm}");
                return;
            }
            if (!File.Exists(_selected))
            {
                ImGuiNET.ImGui.TextDisabled("（文件不存在）");
                return;
            }

            ImGuiNET.ImGui.Text(Path.GetFileName(_selected));
            ImGuiNET.ImGui.TextDisabled($"路径：{_selected}");
            ImGuiNET.ImGui.TextDisabled($"类型：{AssetKind(Path.GetExtension(_selected))} · {SizeLabel(_selected)}");
            ImGuiNET.ImGui.TextDisabled($"修改：{File.GetLastWriteTime(_selected):yyyy-MM-dd HH:mm}");
        }

        // ==================== 工具 ====================

        /// <summary>垂直分隔把手（不持久化，面板内自用）。</summary>
        private void DrawSplitter(ref float ratio, float availX, float availH)
        {
            const float splitterW = 6f;
            float safeX = MathF.Max(1f, availX);

            ImGuiNET.ImGui.SameLine(0f, 0f);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, System.Numerics.Vector2.Zero);
            ImGuiNET.ImGui.InvisibleButton("##proj_splitter", new System.Numerics.Vector2(splitterW, MathF.Max(1f, availH)));
            ImGuiNET.ImGui.PopStyleVar();

            bool active = ImGuiNET.ImGui.IsItemActive();
            bool hovering = ImGuiNET.ImGui.IsItemHovered();
            if (hovering || active)
            {
                ImGuiNET.ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
                var dl = ImGuiNET.ImGui.GetWindowDrawList();
                var min = ImGuiNET.ImGui.GetItemRectMin();
                var max = ImGuiNET.ImGui.GetItemRectMax();
                float cx = (min.X + max.X) * 0.5f;
                uint col = active
                    ? ImGuiNET.ImGui.GetColorU32(ImGuiCol.ButtonActive)
                    : ImGuiNET.ImGui.GetColorU32(ImGuiCol.ButtonHovered);
                dl.AddLine(new System.Numerics.Vector2(cx, min.Y + 2f), new System.Numerics.Vector2(cx, max.Y - 2f), col, 2f);
            }

            if (active)
            {
                var io = ImGuiNET.ImGui.GetIO();
                float minRatio = MathF.Min(110f, safeX) / safeX;
                float maxRatio = MathF.Max(minRatio, (safeX - MathF.Min(120f, safeX)) / safeX);
                ratio = Math.Clamp(ratio + io.MouseDelta.X / safeX, minRatio, maxRatio);
            }
        }

        /// <summary>在系统资源管理器中定位指定文件/文件夹。</summary>
        private static void RevealInExplorer(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                DebugLog.Error("[项目文件] 打开资源管理器失败", ex);
            }
        }

        /// <summary>直接打开指定文件夹（资源管理器窗口）。</summary>
        private static void OpenFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                DebugLog.Error("[项目文件] 打开文件夹失败", ex);
            }
        }

        private static string AssetKind(string ext) => ext switch
        {
            ".png" or ".jpg" or ".jpeg" => "纹理",
            ".json" => "JSON",
            ".wav" => "音频",
            ".ttf" or ".otf" => "字体",
            ".cs" => "C# 脚本",
            ".scene" => "场景",
            ".smgproj" => "工程文件",
            _ => "文件",
        };

        private static string SizeLabel(string path)
        {
            try
            {
                long len = new FileInfo(path).Length;
                return len switch
                {
                    >= (1 << 20) => $"{len / (double)(1 << 20):0.0} MB",
                    >= (1 << 10) => $"{len / (double)(1 << 10):0.0} KB",
                    _ => $"{len} B",
                };
            }
            catch { return "?"; }
        }
    }
}
