using System;
using System.IO;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 项目文件面板：真正的资源管理器式单树视图，浏览工程根目录下的全部文件夹与文件。
    /// 树中每个条目显示“展开三角 + 图标 + 名称”；懒加载目录、可折叠、右键菜单、拖拽场景/纹理、详情窗格。
    /// 与「内容」面板（Content 专用资源管理器）互补；两者共享 <see cref="FileTreeView"/> 与图标系统。
    /// </summary>
    public sealed class ProjectExplorerPanel
    {
        private readonly EditorApp _app;
        private readonly EditorIconRegistry? _icons;
        private FileTreeView? _folders;        // 左栏：仅文件夹层级
        private FileTreeView? _contents;       // 右栏：当前选中文件夹的内容树
        private string _treeRoot = string.Empty;
        private string _selectedFolder = string.Empty; // 左栏选中文件夹
        private string? _selected;      // 当前选中项完整路径（右栏文件/文件夹，或左栏文件夹）
        private bool _showHidden;
        private float _folderRatio = 0.24f;
        private float _contentRatio = 0.58f;

        public ProjectExplorerPanel(EditorApp app, EditorIconRegistry? icons = null)
        {
            _app = app;
            _icons = icons;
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
                EnsureTrees();
                DrawToolbar();
                ImGuiNET.ImGui.Separator();

                float availX = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().X);
                float availH = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().Y);

                // Unity 风格三栏：文件夹树 | 当前文件夹内容树 | 详情
                float folderWidth = MathF.Max(1f, availX * _folderRatio);
                float remaining = MathF.Max(1f, availX - folderWidth);
                float contentWidth = MathF.Max(1f, remaining * _contentRatio);
                BeginChildPane("##proj_folders", new System.Numerics.Vector2(folderWidth, -1), DrawFolderPane);
                DrawSplitter("##proj_split_folder", ref _folderRatio, availX, availH, 0.14f, 0.38f);
                ImGuiNET.ImGui.SameLine();
                BeginChildPane("##proj_contents", new System.Numerics.Vector2(contentWidth, -1), DrawContentPane);
                DrawSplitter("##proj_split_content", ref _contentRatio, remaining, availH, 0.35f, 0.75f);
                ImGuiNET.ImGui.SameLine();
                BeginChildPane("##proj_detail", System.Numerics.Vector2.Zero, DrawDetail);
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
            if (_folders == null || _contents == null
                || !string.Equals(_treeRoot, root, StringComparison.OrdinalIgnoreCase))
            {
                _treeRoot = root;
                _selectedFolder = root;
                _selected = root;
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
                _contents = new FileTreeView(_icons)
                {
                    ShowFiles = true,
                    AutoExpandDepth = 0,
                    OnSelected = OnContentTreeSelected,
                    OnActivated = OnTreeActivated,
                    ContextMenuContent = OnTreeContextMenu,
                    DragSource = OnTreeDragSource,
                    Tooltip = TreeTooltip,
                };
                ConfigureContentsRoot();
            }
            _folders!.Filter = IsVisible;
            _contents!.Filter = IsVisible;

            if (!Directory.Exists(_selectedFolder))
            {
                _selectedFolder = root;
                _folders.SelectedPath = root;
                ConfigureContentsRoot();
            }
        }

        private void ConfigureContentsRoot()
        {
            if (_contents == null) return;
            string label = _selectedFolder == _app.Project?.RootPath
                ? (_app.Project?.Name ?? "Project")
                : Path.GetFileName(_selectedFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(label)) label = "工程";
            _contents.ShowFiles = true;
            _contents.Configure(_selectedFolder, label, 0);
            _contents.SelectedPath = _selectedFolder;
            _selected = _selectedFolder;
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
                RefreshTrees();
            ImGuiNET.ImGui.SameLine();
            bool hasSelection = _selected != null && (Directory.Exists(_selected) || File.Exists(_selected));
            if (!hasSelection) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("在资源管理器中打开") && hasSelection)
            {
                if (Directory.Exists(_selected!)) OpenFolder(_selected!);
                else RevealInExplorer(_selected!);
            }
            if (!hasSelection) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            bool showHidden = _showHidden;
            if (ImGuiNET.ImGui.Checkbox("显示隐藏/生成目录", ref showHidden))
            {
                _showHidden = showHidden;
                // 隐藏目录可能包含当前选中的文件夹：切回隐藏时回到工程根，避免右侧根被过滤器隐藏。
                if (!_showHidden && _app.Project != null)
                {
                    _selectedFolder = _app.Project.RootPath;
                    _folders!.SelectedPath = _selectedFolder;
                    ConfigureContentsRoot();
                }
                RefreshTrees();   // 过滤条件变化：清缓存，保留已有展开状态
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("折叠全部"))
            {
                _folders?.CollapseAll();
                _contents?.CollapseAll();
            }

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled(_app.Project!.RootPath);
        }

        private void RefreshTrees()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_selectedFolder)) _selectedFolder = _app.Project.RootPath;
            _folders?.Refresh();
            _contents?.Refresh();
            ConfigureContentsRoot();
            _folders!.SelectedPath = _selectedFolder;
        }

        private void DrawFolderPane()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_app.Project.RootPath))
            {
                ImGuiNET.ImGui.TextDisabled("（工程目录不存在）");
                return;
            }
            _folders?.Draw();
        }

        private void DrawContentPane()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_selectedFolder))
            {
                ImGuiNET.ImGui.TextDisabled("（文件夹不存在）");
                return;
            }
            _contents?.Draw();
        }

        // ==================== 树事件 ====================

        /// <summary>左栏文件夹选中：右栏内容树切换根到该文件夹。</summary>
        private void OnFolderTreeSelected(FileTreeEntry entry)
        {
            if (!entry.IsDirectory) return;
            _selectedFolder = entry.FullPath;
            ConfigureContentsRoot();
            _folders!.SelectedPath = entry.FullPath;
        }

        /// <summary>右栏内容树选中：更新详情目标（文件或子文件夹）。</summary>
        private void OnContentTreeSelected(FileTreeEntry entry)
        {
            _selected = entry.FullPath;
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
                DrawDetailIcon(_selected, true);
                ImGuiNET.ImGui.Text(Path.GetFileName(_selected));
                ImGuiNET.ImGui.TextDisabled("文件夹");
                ImGuiNET.ImGui.TextDisabled($"路径：{_selected}");
                try
                {
                    int dirs = Directory.GetDirectories(_selected).Length;
                    int files = Directory.GetFiles(_selected).Length;
                    ImGuiNET.ImGui.TextDisabled($"包含：{dirs} 个子目录 · {files} 个文件");
                }
                catch { }
                ImGuiNET.ImGui.TextDisabled($"修改：{Directory.GetLastWriteTime(_selected):yyyy-MM-dd HH:mm}");
                return;
            }
            if (!File.Exists(_selected))
            {
                ImGuiNET.ImGui.TextDisabled("（文件不存在）");
                return;
            }

            DrawDetailIcon(_selected, false);
            ImGuiNET.ImGui.Text(Path.GetFileName(_selected));
            ImGuiNET.ImGui.TextDisabled($"类型：{AssetKind(Path.GetFileName(_selected))} · {SizeLabel(_selected)}");
            ImGuiNET.ImGui.TextDisabled($"路径：{_selected}");
            ImGuiNET.ImGui.TextDisabled($"修改：{File.GetLastWriteTime(_selected):yyyy-MM-dd HH:mm}");
            if (Path.GetFileName(_selected).EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase)
                && ImGuiNET.ImGui.Button("在标签页打开"))
            {
                _app.OpenSceneTab(_selected, focus: true);
            }
        }

        private void DrawDetailIcon(string path, bool isDir)
        {
            nint icon = _icons?.Get(EditorFileIconCatalog.Resolve(path, isDir)) ?? 0;
            if (icon == 0) return;
            ImGuiNET.ImGui.Image(icon, new System.Numerics.Vector2(32f, 32f));
            ImGuiNET.ImGui.SameLine();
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

        private static string AssetKind(string fileName)
        {
            string lower = (fileName ?? string.Empty).ToLowerInvariant();
            if (lower.EndsWith(".scene.json", StringComparison.Ordinal)) return "场景";
            if (lower.EndsWith(".gui.json", StringComparison.Ordinal)) return "GUI 控件树";
            return Path.GetExtension(lower) switch
            {
                ".png" or ".jpg" or ".jpeg" => "纹理",
                ".json" => "JSON",
                ".xml" => "XML",
                ".uith" => "主题 XML",
                ".wav" or ".ogg" or ".mp3" or ".flac" => "音频",
                ".ttf" or ".otf" => "字体",
                ".cs" => "C# 脚本",
                ".fx" => "MonoGame 着色器",
                ".smgproj" => "工程文件",
                ".asm" or ".aifsm" => "状态机",
                ".anim" => "动画剪辑",
                ".sepa" => "图集分割",
                ".setmx" => "瓦片地图",
                ".comc" => "组合控件",
                ".ainav" => "AI 导航网格",
                ".cvsh" => "矢量画布",
                ".txt" or ".md" or ".log" => "文本",
                _ => "文件",
            };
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
