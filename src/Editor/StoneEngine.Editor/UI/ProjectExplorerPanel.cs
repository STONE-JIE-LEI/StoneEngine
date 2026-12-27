using System;
using System.IO;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 项目文件面板：左栏只展示文件夹层级（展开/折叠），右栏以“大图标 + 图标下方名称”的网格
    /// 展示当前文件夹中的文件（不显示子文件夹、不显示详情/预览）。
    /// 与「内容」面板共享 <see cref="FileTreeView"/>、<see cref="FileIconGridView"/> 与图标系统。
    /// </summary>
    public sealed class ProjectExplorerPanel
    {
        private readonly EditorApp _app;
        private readonly EditorIconRegistry? _icons;
        private readonly FileOperationDialog _dialogs;
        private FileTreeView? _folders;        // 左栏：仅文件夹层级
        private FileIconGridView? _files;       // 右栏：当前文件夹下的文件大图标网格
        private string _treeRoot = string.Empty;
        private string _selectedFolder = string.Empty; // 左栏选中文件夹
        private string? _selected;      // 当前选中文件完整路径；null = 未选中
        private bool _showHidden;
        private float _folderRatio = 0.24f;

        public ProjectExplorerPanel(EditorApp app, EditorIconRegistry? icons = null)
        {
            _app = app;
            _icons = icons;
            _dialogs = new FileOperationDialog("project_fileop") { Completed = OnFileOperationCompleted };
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
                ImGuiNET.ImGui.TextDisabled("未打开工程");
                // ★ 必须 End()：Begin 已提交（返回 true），提前 return 不配对 End
                //   会让下一帧任何 End 触发 cimgui "Missing End()" 断言（白板工程点面板即崩，实测）。
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowProjectBrowser = false;
                return;
            }

            try
            {
                EnsureTrees();
                DrawToolbar();
                ImGuiNET.ImGui.Separator();

                float availX = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().X);
                float availH = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().Y);

                // 两栏：文件夹树 | 当前文件夹文件的“大图标 + 名称”网格
                float folderWidth = MathF.Max(1f, availX * _folderRatio);
                BeginChildPane("##proj_folders", new System.Numerics.Vector2(folderWidth, -1), DrawFolderPane);
                DrawSplitter("##proj_split_folder", ref _folderRatio, availX, availH, 0.14f, 0.38f);
                ImGuiNET.ImGui.SameLine();
                BeginChildPane("##proj_files", System.Numerics.Vector2.Zero, DrawFilesPane);
                _dialogs.Draw();
            }
            finally
            {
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

        private void EnsureTrees()
        {
            var project = _app.Project;
            if (project == null) return;
            string root = project.RootPath;
            if (_folders == null || _files == null
                || !string.Equals(_treeRoot, root, StringComparison.OrdinalIgnoreCase))
            {
                _treeRoot = root;
                _selectedFolder = root;
                _selected = null;
                _folders = new FileTreeView(_icons)
                {
                    ShowFiles = false,
                    AutoExpandDepth = 0,
                    OnSelected = OnFolderTreeSelected,
                    ContextMenuContent = OnTreeContextMenu,
                    Tooltip = TreeTooltip,
                };
                _folders.Configure(root, project.Name, 0);
                _folders.SelectedPath = root;
                _files = new FileIconGridView(_icons)
                {
                    OnSelected = OnFileGridSelected,
                    OnActivated = OnTreeActivated,
                    ContextMenuContent = OnTreeContextMenu,
                    ContextMenuEmpty = OnGridEmptyContextMenu,
                    DragSource = OnTreeDragSource,
                    Tooltip = TreeTooltip,
                };
                ConfigureFileGridRoot();
            }
            _folders!.Filter = IsVisible;
            _files!.Filter = IsVisible;

            if (!Directory.Exists(_selectedFolder))
            {
                _selectedFolder = root;
                _selected = null;
                _folders.SelectedPath = root;
                ConfigureFileGridRoot();
            }
        }

        private void ConfigureFileGridRoot()
        {
            _files?.Configure(_selectedFolder);
        }

        private bool IsVisible(FileTreeEntry entry)
        {
            if (_showHidden) return true;
            if (entry.Name.StartsWith(".", StringComparison.Ordinal)) return false;
            if (entry.IsDirectory
                && (entry.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.Equals("obj", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.Equals("Builds", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)))
                return false;
            return true;
        }

        private void DrawToolbar()
        {
            if (ImGuiNET.ImGui.Button("刷新"))
                RefreshViews();
            ImGuiNET.ImGui.SameLine();
            bool hasFolder = Directory.Exists(_selectedFolder);
            if (!hasFolder) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("打开目录") && hasFolder)
            {
                if (_selected != null && File.Exists(_selected)) RevealInExplorer(_selected);
                else OpenFolder(_selectedFolder);
            }
            if (!hasFolder) ImGuiNET.ImGui.EndDisabled();
            EditorUiKit.TopTip("在资源管理器中打开");
            ImGuiNET.ImGui.SameLine();
            bool showHidden = _showHidden;
            if (ImGuiNET.ImGui.Checkbox("显示隐藏", ref showHidden))
            {
                _showHidden = showHidden;
                // 隐藏目录可能包含当前选中的文件夹：切回隐藏时回到工程根，避免右侧根被过滤器隐藏。
                if (!_showHidden && _app.Project != null)
                {
                    _selectedFolder = _app.Project.RootPath;
                    _selected = null;
                    _folders!.SelectedPath = _selectedFolder;
                    ConfigureFileGridRoot();
                }
                RefreshViews();   // 过滤条件变化：清缓存，保留已有展开状态
            }
            EditorUiKit.TopTip("显示隐藏文件与生成目录");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("折叠"))
                _folders?.CollapseAll();
            EditorUiKit.TopTip("折叠全部");

            ImGuiNET.ImGui.SameLine(0f, 14f);
            string root = _app.Project!.RootPath;
            string relative = Path.GetRelativePath(root, _selectedFolder ?? root).Replace('\\', '/');
            ImGuiNET.ImGui.TextDisabled(relative == "." || relative.Length == 0 ? "项目" : relative);
            EditorUiKit.TopTip(root);
        }

        private void RefreshViews()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_selectedFolder)) _selectedFolder = _app.Project.RootPath;
            if (_files != null && !string.Equals(_files.RootPath, _selectedFolder, StringComparison.OrdinalIgnoreCase))
                ConfigureFileGridRoot();
            _folders?.Refresh();
            _files?.Refresh();
            if (_selected != null && !File.Exists(_selected)) _selected = null;
            if (_files != null) _files.SelectedPath = _selected;
            _folders!.SelectedPath = _selectedFolder;
        }

        private void DrawFolderPane()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_app.Project.RootPath))
            {
                ImGuiNET.ImGui.TextDisabled("工程目录不存在");
                return;
            }
            _folders?.Draw();
        }

        private void DrawFilesPane()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_selectedFolder))
            {
                ImGuiNET.ImGui.TextDisabled("文件夹不存在");
                return;
            }
            _files?.Draw();
        }

        // ==================== 树事件 ====================

        /// <summary>左栏文件夹选中：右栏切换到该文件夹的文件网格（清空文件选中）。</summary>
        private void OnFolderTreeSelected(FileTreeEntry entry)
        {
            if (!entry.IsDirectory) return;
            _selectedFolder = entry.FullPath;
            _selected = null;
            ConfigureFileGridRoot();
            _folders!.SelectedPath = entry.FullPath;
        }

        /// <summary>右栏文件网格选中。</summary>
        private void OnFileGridSelected(FileTreeEntry entry)
        {
            _selected = entry.FullPath;
            _files!.SelectedPath = entry.FullPath;
        }

        /// <summary>新建/重命名/删除完成后同步左栏文件夹、右栏文件网格与选中项。</summary>
        private void OnFileOperationCompleted(FileOperationResult result)
        {
            if (_app.Project == null) return;
            string root = _app.Project.RootPath;
            string oldPath = result.OldPath ?? string.Empty;
            string newPath = result.NewPath ?? string.Empty;

            switch (result.Kind)
            {
                case FileOperationKind.NewFolder:
                    if (newPath.Length > 0)
                    {
                        _folders?.Expand(Path.GetDirectoryName(newPath) ?? root);
                        _selectedFolder = newPath;
                        _selected = null;
                    }
                    break;
                case FileOperationKind.NewFile:
                    if (newPath.Length > 0)
                    {
                        _selectedFolder = Path.GetDirectoryName(newPath) ?? root;
                        _selected = newPath;
                    }
                    break;
                case FileOperationKind.Rename:
                    if (newPath.Length > 0)
                    {
                        if (result.IsDirectory)
                        {
                            if (string.Equals(_selectedFolder, oldPath, StringComparison.OrdinalIgnoreCase))
                                _selectedFolder = newPath;
                            else if (_selectedFolder.StartsWith(oldPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                                _selectedFolder = newPath + _selectedFolder[oldPath.Length..];
                            _folders?.Expand(Path.GetDirectoryName(newPath) ?? root);
                            _selected = null;
                        }
                        else if (_selected != null && string.Equals(_selected, oldPath, StringComparison.OrdinalIgnoreCase))
                        {
                            _selected = newPath;
                        }
                    }
                    break;
                case FileOperationKind.Delete:
                    if (result.IsDirectory
                        && (string.Equals(_selectedFolder, oldPath, StringComparison.OrdinalIgnoreCase)
                            || _selectedFolder.StartsWith(oldPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                    {
                        string parent = Path.GetDirectoryName(oldPath) ?? root;
                        _selectedFolder = Directory.Exists(parent) ? parent : root;
                    }
                    _selected = null;
                    break;
            }

            _app.RefreshCatalog();
            if (!Directory.Exists(_selectedFolder)) _selectedFolder = root;
            if (_files != null && !string.Equals(_files.RootPath, _selectedFolder, StringComparison.OrdinalIgnoreCase))
                ConfigureFileGridRoot();
            RefreshViews();
        }

        private void OnTreeActivated(FileTreeEntry entry)
        {
            if (entry.IsDirectory) return;
            if (entry.Name.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase))
            {
                _app.OpenSceneTab(entry.FullPath, focus: true);
                return;
            }
            OpenWithDefaultApplication(entry.FullPath);
        }

        private void OnTreeDragSource(FileTreeEntry entry)
        {
            if (entry.IsDirectory || !File.Exists(entry.FullPath)) return;

            // 场景文件 → 场景标签栏（Reload 只在标签栏松手时发生）。
            if (entry.Name.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase))
            {
                if (ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.SceneTabDragDrop.SetSource(entry.FullPath);
                    ImGuiNET.ImGui.EndDragDropSource();
                }
                return;
            }

            // 纹理文件 → 视口创建 Sprite 节点（与「内容」面板同一条资产拖拽通道）。
            string? textureAssetName = TryTextureAssetName(entry.FullPath);
            if (textureAssetName != null && ImGuiNET.ImGui.BeginDragDropSource())
            {
                StoneEngine.Editor.Scenes.AssetDragDrop.SetSource(textureAssetName);
                ImGuiNET.ImGui.EndDragDropSource();
            }
        }

        private string? TreeTooltip(FileTreeEntry entry)
        {
            if (entry.IsDirectory)
            {
                return entry.RelativePath.Length == 0
                    ? $"工程根目录\n{entry.FullPath}"
                    : $"文件夹 · 双击展开/折叠\n{entry.FullPath}";
            }

            string hint = string.Empty;
            if (entry.Name.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase))
                hint = "\n双击 = 在标签页打开 · 可拖到场景标签栏";
            else if (TryTextureAssetName(entry.FullPath) != null)
                hint = "\n可拖到视口创建 Sprite 节点";

            string size = string.Empty;
            try { size = $" · {SizeLabel(entry.FullPath)}"; } catch { }
            return $"{entry.FullPath}{size}" + hint;
        }

        private void OnTreeContextMenu(FileTreeEntry entry)
        {
            string target = entry.FullPath;
            bool isDir = entry.IsDirectory;

            if (!isDir && target.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase)
                && ImGuiNET.ImGui.MenuItem("在标签页打开"))
            {
                _app.OpenSceneTab(target, focus: true);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            if (!isDir && ImGuiNET.ImGui.MenuItem("用默认应用打开"))
            {
                OpenWithDefaultApplication(target);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }

            // ---- 文件/文件夹快捷操作（新建 / 重命名 / 删除到回收站）----
            bool isRoot = isDir && entry.RelativePath.Length == 0;
            ImGuiNET.ImGui.Separator();
            if (isDir)
            {
                if (ImGuiNET.ImGui.MenuItem("新建文件夹"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestNewFolder(target, _treeRoot);
                }
                if (ImGuiNET.ImGui.MenuItem("新建文件"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestNewFile(target, _treeRoot);
                }
                if (!isRoot && ImGuiNET.ImGui.MenuItem("重命名文件夹"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestRename(target, _treeRoot);
                }
                if (!isRoot && ImGuiNET.ImGui.MenuItem("删除文件夹"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestDelete(target, _treeRoot);
                }
            }
            else
            {
                if (ImGuiNET.ImGui.MenuItem("新建文件夹"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestNewFolder(_selectedFolder, _treeRoot);
                }
                if (ImGuiNET.ImGui.MenuItem("新建文件"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestNewFile(_selectedFolder, _treeRoot);
                }
                if (ImGuiNET.ImGui.MenuItem("重命名文件"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestRename(target, _treeRoot);
                }
                if (ImGuiNET.ImGui.MenuItem("删除文件"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestDelete(target, _treeRoot);
                }
            }
            ImGuiNET.ImGui.Separator();

            if (ImGuiNET.ImGui.MenuItem(isDir ? "打开文件夹" : "打开所在文件夹"))
            {
                string folder = isDir ? target : Path.GetDirectoryName(target) ?? target;
                OpenFolder(folder);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            if (ImGuiNET.ImGui.MenuItem("在文件资源管理器中打开"))
            {
                RevealInExplorer(target);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            if (ImGuiNET.ImGui.MenuItem("复制路径"))
            {
                ImGuiNET.ImGui.SetClipboardText(target);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
        }

        /// <summary>文件网格空白处右键：在当前文件夹新建文件/文件夹。</summary>
        private void OnGridEmptyContextMenu()
        {
            if (ImGuiNET.ImGui.MenuItem("新建文件夹"))
            {
                ImGuiNET.ImGui.CloseCurrentPopup();
                _dialogs.RequestNewFolder(_selectedFolder, _treeRoot);
            }
            if (ImGuiNET.ImGui.MenuItem("新建文件"))
            {
                ImGuiNET.ImGui.CloseCurrentPopup();
                _dialogs.RequestNewFile(_selectedFolder, _treeRoot);
            }
            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.MenuItem("在文件资源管理器中打开"))
            {
                RevealInExplorer(_selectedFolder);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            if (ImGuiNET.ImGui.MenuItem("复制路径"))
            {
                ImGuiNET.ImGui.SetClipboardText(_selectedFolder);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
        }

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

        // ==================== 工具 ====================

        /// <summary>垂直分隔把手（面板内自用；比例不持久化）。</summary>
        private void DrawSplitter(string id, ref float ratio, float availX, float availH,
            float minRatio, float maxRatio)
        {
            const float splitterW = 6f;
            float safeX = MathF.Max(1f, availX);

            ImGuiNET.ImGui.SameLine(0f, 0f);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, System.Numerics.Vector2.Zero);
            ImGuiNET.ImGui.InvisibleButton(id, new System.Numerics.Vector2(splitterW, MathF.Max(1f, availH)));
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

        private static void OpenWithDefaultApplication(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[项目文件] 用默认程序打开失败：{path}（{ex.GetType().Name}: {ex.Message}）");
            }
        }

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
