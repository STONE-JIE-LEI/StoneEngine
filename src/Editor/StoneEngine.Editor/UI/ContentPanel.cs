using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 内容面板（Content 资源管理器）：左栏只展示文件夹层级（展开/折叠），
    /// 右栏以“大图标 + 图标下方名称”的网格展示当前文件夹中的文件（不显示子文件夹、不显示详情/预览）。
    /// 全工程目录浏览见 <see cref="ProjectExplorerPanel"/>。
    /// </summary>
    public sealed class ContentPanel
    {
        private readonly EditorApp _app;
        private readonly EditorIconRegistry? _icons;
        private readonly Action<string>? _openTextureViewer;
        private readonly Action<string>? _openAtlasSplitter;
        private readonly Action<string>? _openAnimEditor;
        private readonly Action<string>? _openStateMachineEditor;
        private readonly Action<string>? _openNewAnimFromSepa;
        private readonly Action<string>? _openGuiEditor;
        private readonly Action<string>? _openCompositeEditor;
        private readonly Action<string>? _openThemeEditor;
        private readonly Action<string>? _openSkeletonViewer;
        private readonly FileOperationDialog _dialogs;

        private FileTreeView? _folders;        // 左栏：仅文件夹层级
        private FileIconGridView? _files;       // 右栏：当前文件夹下的文件大图标网格
        private string _treeRoot = string.Empty;
        private string _selectedFolder = string.Empty; // 左栏当前选中文件夹（完整路径）
        private string? _selected;             // 当前选中文件相对 Content 路径；null = 未选中
        private float _folderRatio = 0.24f;   // 文件夹树 | 文件网格

        public ContentPanel(EditorApp app,
            Action<string>? openTextureViewer = null, Action<string>? openAtlasSplitter = null,
            Action<string>? openAnimEditor = null, Action<string>? openNewAnimFromSepa = null,
            Action<string>? openStateMachineEditor = null, Action<string>? openGuiEditor = null,
            Action<string>? openCompositeEditor = null, Action<string>? openThemeEditor = null,
            Action<string>? openSkeletonViewer = null, EditorIconRegistry? icons = null)
        {
            _app = app;
            _icons = icons;
            _openTextureViewer = openTextureViewer;
            _openAtlasSplitter = openAtlasSplitter;
            _openAnimEditor = openAnimEditor;
            _openStateMachineEditor = openStateMachineEditor;
            _openNewAnimFromSepa = openNewAnimFromSepa;
            _openGuiEditor = openGuiEditor;
            _openCompositeEditor = openCompositeEditor;
            _openThemeEditor = openThemeEditor;
            _openSkeletonViewer = openSkeletonViewer;
            _dialogs = new FileOperationDialog("content_fileop") { Completed = OnFileOperationCompleted };
            // 2026-12-22：任何来源的目录刷新（删除/导入/预览自动重载）都同步文件网格与选项，
            // 不再只有本面板按钮才刷新（外部改文件后底部按钮/列表仍是旧选项）。
            _app.CatalogRefreshed += RefreshViews;
        }

        public void Draw()
        {
            bool open = _app.Flags.ShowContentView;
            if (!ImGuiNET.ImGui.Begin("内容", ref open))
            {
                if (!open) _app.Flags.ShowContentView = false;
                ImGuiNET.ImGui.End();
                return;
            }

            if (_app.Project == null)
            {
                ImGuiNET.ImGui.TextDisabled("未打开工程");
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowContentView = false;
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

                BeginChildPane("##assetfolders", new System.Numerics.Vector2(folderWidth, -1), DrawFolderPane);
                DrawSplitter("##content_split_folder", ref _folderRatio, availX, availH,
                    0.14f, 0.38f);
                ImGuiNET.ImGui.SameLine();
                BeginChildPane("##assetfiles", System.Numerics.Vector2.Zero, DrawFilesPane);
                _dialogs.Draw();
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）。
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowContentView = false;
            }
        }

        /// <summary>子窗口异常安全包装：BeginChild 必定配对 EndChild。</summary>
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
            string contentDir = project.ContentDir;
            if (_folders == null || _files == null
                || !string.Equals(_treeRoot, contentDir, StringComparison.OrdinalIgnoreCase))
            {
                _treeRoot = contentDir;
                _selectedFolder = contentDir;
                _selected = null;
                _folders = new FileTreeView(_icons)
                {
                    ShowFiles = false,
                    AutoExpandDepth = 0,
                    OnSelected = OnFolderTreeSelected,
                    ContextMenuContent = OnTreeContextMenu,
                    Tooltip = TreeTooltip,
                };
                _folders.Configure(contentDir, "Content", 0);
                _folders.SelectedPath = contentDir;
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
                return;
            }

            // 文件夹被外部删除/重命名：回到 Content 根，避免右侧停在不存在目录。
            if (!Directory.Exists(_selectedFolder))
            {
                _selectedFolder = contentDir;
                _selected = null;
                _folders.SelectedPath = contentDir;
                ConfigureFileGridRoot();
            }
        }

        private void ConfigureFileGridRoot()
        {
            _files?.Configure(_selectedFolder);
        }

        private void DrawToolbar()
        {
            if (ImGuiNET.ImGui.Button("导入"))
            {
                using var dlg = new OpenFileDialog
                {
                    Title = "导入资源到 Content",
                    Filter = "纹理/图集/音频/字体 (*.png;*.jpg;*.json;*.wav;*.ttf;*.otf)|*.png;*.jpg;*.json;*.wav;*.ttf;*.otf|所有文件 (*.*)|*.*",
                    Multiselect = true,
                };
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    _app.ImportAssets(dlg.FileNames);
                    RefreshViews();
                }
            }
            EditorUiKit.TopTip("导入资源");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("刷新"))
            {
                _app.RefreshCatalog();
                RefreshViews();
            }
            ImGuiNET.ImGui.SameLine();
            bool hasFolder = Directory.Exists(_selectedFolder);
            if (!hasFolder) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("打开目录"))
            {
                if (_selected != null)
                {
                    string? full = GetSelectedFullPath();
                    if (!string.IsNullOrEmpty(full)) RevealInExplorer(full);
                }
                else
                {
                    OpenFolder(_selectedFolder);
                }
            }
            if (!hasFolder) ImGuiNET.ImGui.EndDisabled();
            EditorUiKit.TopTip("在资源管理器中打开");
            ImGuiNET.ImGui.SameLine();
            bool canDelete = _selected != null;
            if (!canDelete) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("删除") && canDelete)
                RequestDeleteSelected();
            if (!canDelete) ImGuiNET.ImGui.EndDisabled();
            EditorUiKit.TopTip("删除选中");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("折叠"))
                _folders?.CollapseAll();
            EditorUiKit.TopTip("折叠全部");

            ImGuiNET.ImGui.SameLine(0f, 14f);
            string contentDir = _app.Project!.ContentDir;
            string relative = Path.GetRelativePath(contentDir, _selectedFolder ?? contentDir)
                .Replace('\\', '/');
            ImGuiNET.ImGui.TextDisabled(relative == "." || relative.Length == 0 ? "Content" : relative);
            EditorUiKit.TopTip(contentDir);
        }

        private void RefreshViews()
        {
            if (_app.Project == null) return;
            string contentDir = _app.Project.ContentDir;
            if (!Directory.Exists(_selectedFolder)) _selectedFolder = contentDir;
            if (_files != null && !string.Equals(_files.RootPath, _selectedFolder, StringComparison.OrdinalIgnoreCase))
                ConfigureFileGridRoot();
            _folders?.Refresh();
            _files?.Refresh();
            string? full = _selected != null ? GetSelectedFullPath() : null;
            if (full != null && !File.Exists(full)) _selected = null;
            if (_files != null) _files.SelectedPath = _selected != null ? full : null;
            if (_folders != null) _folders.SelectedPath = _selectedFolder;
        }

        private void DrawFolderPane()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_app.Project.ContentDir))
            {
                ImGuiNET.ImGui.TextDisabled("Content 目录不存在");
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

        /// <summary>右栏文件网格选中：仅记录当前选中文件（供工具栏/删除/右键使用）。</summary>
        private void OnFileGridSelected(FileTreeEntry entry)
        {
            _selected = RelativeToContent(entry.FullPath);
            _files!.SelectedPath = entry.FullPath;
        }

        private void OnTreeActivated(FileTreeEntry entry)
        {
            if (entry.IsDirectory) return;
            AssetCatalog.AssetEntry? asset = FindAssetByFullPath(entry.FullPath);
            if (asset != null)
            {
                ActivateAsset(asset);
                return;
            }
            // 非资产文件（如 assets.json、字体/纹理以外文件）：用系统默认程序打开，保持资源管理器直觉。
            OpenWithDefaultApplication(entry.FullPath);
        }

        private void ActivateAsset(AssetCatalog.AssetEntry asset)
        {
            if (asset.IsTexture) _openTextureViewer?.Invoke(asset.Uri);
            else if (IsSepa(asset)) _openAtlasSplitter?.Invoke(asset.Uri);
            else if (IsAnim(asset)) _openAnimEditor?.Invoke(asset.Uri);
            else if (IsStateMachine(asset)) _openStateMachineEditor?.Invoke(asset.Uri);
            else if (IsNavGrid(asset)) _app.OpenAIWorkbench(asset.Uri, 0);
            else if (IsAIStateMachine(asset)) _app.OpenAIWorkbench(asset.Uri, 2);
            else if (IsGui(asset)) _openGuiEditor?.Invoke(asset.Uri);
            else if (IsCompositeControl(asset)) _openCompositeEditor?.Invoke(asset.Uri);
            else if (IsNodeTemplate(asset)) _app.OpenTemplateTab(asset.Uri, focus: true);
            else if (IsTheme(asset)) _openThemeEditor?.Invoke(asset.Uri);
            // P4：骨骼资产（.skel/.skelb / .skatlas 归 Skeleton 类）→ 只读骨骼预览（不保存关键帧）。
            else if (IsSkeleton(asset)) _openSkeletonViewer?.Invoke(asset.Uri);
            else OpenWithDefaultApplication(asset.Uri);
        }

        private void OnTreeDragSource(FileTreeEntry entry)
        {
            if (entry.IsDirectory) return;
            AssetCatalog.AssetEntry? asset = FindAssetByFullPath(entry.FullPath);
            if (asset == null) return;

            // 纹理可拖到视口创建绑定该纹理的 Sprite 节点。
            if (asset.IsTexture)
            {
                if (ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.AssetDragDrop.SetSource(asset.Name);
                    ImGuiNET.ImGui.EndDragDropSource();
                }
            }
            // 模板资产可拖到层级面板/视口实例化。
            else if (asset.Kind == AssetCatalog.AssetKind.NodeTemplate
                     && ImGuiNET.ImGui.BeginDragDropSource())
            {
                StoneEngine.Editor.Scenes.NodeTemplateDragDrop.SetSource(asset.Name);
                ImGuiNET.ImGui.EndDragDropSource();
            }
        }

        private string? TreeTooltip(FileTreeEntry entry)
        {
            if (entry.IsDirectory)
            {
                return entry.RelativePath.Length == 0
                    ? $"文件夹\n{entry.FullPath}"
                    : $"文件夹 · 双击展开/折叠\n{entry.FullPath}";
            }
            AssetCatalog.AssetEntry? asset = FindAssetByFullPath(entry.FullPath);
            string hint = asset != null ? AssetHint(asset) : "非资源资产文件（双击用系统默认程序打开）";
            return $"{entry.Name} · {AssetKind(entry.Name)}" +
                   (File.Exists(entry.FullPath) ? $" · {SizeLabel(entry.FullPath)}" : string.Empty) +
                   $"\n{entry.FullPath}" + (hint.Length > 0 ? "\n" + hint : string.Empty);
        }

        private static string AssetHint(AssetCatalog.AssetEntry asset)
        {
            if (asset.IsTexture) return "双击查看大图 · 可拖到视口创建 Sprite";
            if (IsSepa(asset)) return "双击编辑图集分割";
            if (IsAnim(asset)) return "双击编辑动画";
            if (IsStateMachine(asset)) return "双击编辑状态机";
            if (IsNavGrid(asset)) return "双击在 AI 工作台中编辑导航网格";
            if (IsAIStateMachine(asset)) return "双击在 AI 工作台中编辑状态机";
            if (IsGui(asset)) return "双击编辑 GUI 控件树";
            if (IsCompositeControl(asset)) return "双击编辑组合控件";
            if (IsNodeTemplate(asset)) return "双击编辑模板 · 可拖到层级/视口实例化";
            if (IsTheme(asset)) return "双击编辑主题";
            if (IsSkeleton(asset)) return "双击打开骨骼预览（只读：动画/皮肤/插槽/时间轴/事件标记/调试叠加）";
            return "双击用默认方式打开";
        }

        private void OnTreeContextMenu(FileTreeEntry entry)
        {
            string fullPath = entry.FullPath;
            bool isDir = entry.IsDirectory;
            AssetCatalog.AssetEntry? asset = isDir ? null : FindAssetByFullPath(fullPath);

            if (asset != null)
            {
                if (asset.IsTexture)
                {
                    if (ImGuiNET.ImGui.MenuItem("查看大图"))
                    {
                        _openTextureViewer?.Invoke(asset.Uri);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    if (ImGuiNET.ImGui.MenuItem("分割纹理为图集"))
                    {
                        _openAtlasSplitter?.Invoke(asset.Uri);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                }
                else if (IsTheme(asset) && ImGuiNET.ImGui.MenuItem("编辑主题"))
                {
                    _openThemeEditor?.Invoke(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsNavGrid(asset) && ImGuiNET.ImGui.MenuItem("在 AI 工作台中编辑（导航网格）"))
                {
                    _app.OpenAIWorkbench(asset.Uri, 0);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsAIStateMachine(asset) && ImGuiNET.ImGui.MenuItem("在 AI 工作台中编辑（状态机）"))
                {
                    _app.OpenAIWorkbench(asset.Uri, 2);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsSepa(asset))
                {
                    if (ImGuiNET.ImGui.MenuItem("编辑图集分割"))
                    {
                        _openAtlasSplitter?.Invoke(asset.Uri);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    if (ImGuiNET.ImGui.MenuItem("新建动画剪辑…"))
                    {
                        _openNewAnimFromSepa?.Invoke(asset.Uri);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                }
                else if (IsAnim(asset) && ImGuiNET.ImGui.MenuItem("编辑动画"))
                {
                    _openAnimEditor?.Invoke(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsStateMachine(asset) && ImGuiNET.ImGui.MenuItem("编辑状态机"))
                {
                    _openStateMachineEditor?.Invoke(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsGui(asset) && ImGuiNET.ImGui.MenuItem("编辑 GUI 控件树"))
                {
                    _openGuiEditor?.Invoke(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsNodeTemplate(asset) && ImGuiNET.ImGui.MenuItem("编辑模板"))
                {
                    _app.OpenTemplateTab(asset.Uri, focus: true);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsCompositeControl(asset) && ImGuiNET.ImGui.MenuItem("编辑组合控件"))
                {
                    _openCompositeEditor?.Invoke(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsSkeleton(asset) && ImGuiNET.ImGui.MenuItem("骨骼预览"))
                {
                    _openSkeletonViewer?.Invoke(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (!asset.IsTexture && !IsSepa(asset) && !IsAnim(asset)
                         && !IsStateMachine(asset) && !IsGui(asset) && !IsNodeTemplate(asset)
                         && !IsCompositeControl(asset) && !IsTheme(asset) && !IsNavGrid(asset)
                         && !IsAIStateMachine(asset) && !IsSkeleton(asset)
                         && ImGuiNET.ImGui.MenuItem("用默认应用打开"))
                {
                    OpenWithDefaultApplication(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
            }
            else if (!isDir && ImGuiNET.ImGui.MenuItem("用默认应用打开"))
            {
                OpenWithDefaultApplication(fullPath);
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
                    _dialogs.RequestNewFolder(fullPath, _treeRoot);
                }
                if (ImGuiNET.ImGui.MenuItem("新建文件"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestNewFile(fullPath, _treeRoot);
                }
                if (!isRoot && ImGuiNET.ImGui.MenuItem("重命名文件夹"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestRename(fullPath, _treeRoot);
                }
                if (!isRoot && ImGuiNET.ImGui.MenuItem("删除文件夹"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestDelete(fullPath, _treeRoot);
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
                    _dialogs.RequestRename(fullPath, _treeRoot);
                }
                if (ImGuiNET.ImGui.MenuItem("删除文件"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _dialogs.RequestDelete(fullPath, _treeRoot);
                }
            }
            ImGuiNET.ImGui.Separator();

            if (isDir && ImGuiNET.ImGui.MenuItem("打开文件夹"))
            {
                OpenFolder(fullPath);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }

            if (ImGuiNET.ImGui.MenuItem("在文件资源管理器中打开"))
            {
                RevealInExplorer(fullPath);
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

        private string? GetSelectedFullPath()
        {
            string? contentDir = _app.Project?.ContentDir;
            if (contentDir == null || _selected == null) return null;
            if (_selected.Length == 0) return contentDir;
            return Path.Combine(contentDir, _selected.Replace('/', Path.DirectorySeparatorChar));
        }

        /// <summary>完整路径 → 相对 Content 的规范路径（'/' 分隔；Content 根返回空串）。</summary>
        private string RelativeToContent(string fullPath)
        {
            string? contentDir = _app.Project?.ContentDir;
            if (string.IsNullOrEmpty(fullPath) || contentDir == null) return string.Empty;
            try
            {
                string rel = Path.GetRelativePath(Path.GetFullPath(contentDir), Path.GetFullPath(fullPath)).Replace('\\', '/');
                return rel == "." ? string.Empty : rel;
            }
            catch
            {
                return string.Empty;
            }
        }

        private AssetCatalog.AssetEntry? FindAssetByFullPath(string fullPath)
        {
            if (_app.Project == null || string.IsNullOrEmpty(fullPath)) return null;
            string contentDir = Path.GetFullPath(_app.Project.ContentDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string full;
            try { full = Path.GetFullPath(fullPath); }
            catch { return null; }
            if (!full.StartsWith(contentDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return null;

            string rel = Path.GetRelativePath(contentDir, full).Replace('\\', '/');
            string key = Path.ChangeExtension(rel, null)?.Replace('\\', '/') ?? rel;
            return _app.Catalog.Find(key)
                   ?? _app.Catalog.Assets.FirstOrDefault(a =>
                       string.Equals(a.RelativePath, rel, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>工具栏「删除选中」：走统一确认对话框 + 回收站，不直接永久删除。</summary>
        private void RequestDeleteSelected()
        {
            string? full = GetSelectedFullPath();
            if (full == null || _selected == null || _selected.Length == 0) return;
            if (File.Exists(full) || Directory.Exists(full))
                _dialogs.RequestDelete(full, _treeRoot);
        }

        /// <summary>新建/重命名/删除完成后同步左栏选中文件夹、右栏内容根与文件选中。</summary>
        private void OnFileOperationCompleted(FileOperationResult result)
        {
            if (_app.Project == null) return;
            string contentDir = _app.Project.ContentDir;
            string oldPath = result.OldPath ?? string.Empty;
            string newPath = result.NewPath ?? string.Empty;

            switch (result.Kind)
            {
                case FileOperationKind.NewFolder:
                    if (newPath.Length > 0)
                    {
                        _folders?.Expand(Path.GetDirectoryName(newPath) ?? contentDir);
                        _selectedFolder = newPath;
                        _selected = null;
                    }
                    break;
                case FileOperationKind.NewFile:
                    if (newPath.Length > 0)
                    {
                        _selectedFolder = Path.GetDirectoryName(newPath) ?? contentDir;
                        _selected = RelativeToContent(newPath);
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
                            _folders?.Expand(Path.GetDirectoryName(newPath) ?? contentDir);
                        }
                        else
                        {
                            string? selectedFull = _selected != null ? GetSelectedFullPath() : null;
                            if (selectedFull != null && string.Equals(selectedFull, oldPath, StringComparison.OrdinalIgnoreCase))
                                _selected = RelativeToContent(newPath);
                        }
                    }
                    break;
                case FileOperationKind.Delete:
                    if (result.IsDirectory)
                    {
                        if (string.Equals(_selectedFolder, oldPath, StringComparison.OrdinalIgnoreCase)
                            || _selectedFolder.StartsWith(oldPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        {
                            string parent = Path.GetDirectoryName(oldPath) ?? contentDir;
                            _selectedFolder = Directory.Exists(parent) ? parent : contentDir;
                        }
                    }
                    _selected = null;
                    break;
            }

            _app.RefreshCatalog();
            if (!Directory.Exists(_selectedFolder)) _selectedFolder = contentDir;
            if (_files != null && !string.Equals(_files.RootPath, _selectedFolder, StringComparison.OrdinalIgnoreCase))
                ConfigureFileGridRoot();
            RefreshViews();
        }

        /// <summary>.sepa 图集分割数据条目判定（扩展名比较，大小写不敏感）。</summary>
        private static bool IsTheme(AssetCatalog.AssetEntry asset)
            => string.Equals(asset.Extension, ".uith", StringComparison.OrdinalIgnoreCase);

        private static bool IsSepa(AssetCatalog.AssetEntry asset)
            => string.Equals(asset.Extension, ".sepa", StringComparison.OrdinalIgnoreCase);

        private static bool IsStateMachine(AssetCatalog.AssetEntry asset)
            => asset.Kind == AssetCatalog.AssetKind.StateMachine;

        private static bool IsAnim(AssetCatalog.AssetEntry asset)
            => string.Equals(asset.Extension, ".anim", StringComparison.OrdinalIgnoreCase);

        /// <summary>AI 导航网格资产（.ainav；双击/右键在 AI 工作台导航网格页打开）。</summary>
        private static bool IsNavGrid(AssetCatalog.AssetEntry asset)
            => string.Equals(asset.Extension, ".ainav", StringComparison.OrdinalIgnoreCase)
               || asset.Kind == AssetCatalog.AssetKind.NavGrid;

        /// <summary>AI 状态机资产（.aifsm；与动画状态机 .asm / AssetKind.StateMachine 独立）。</summary>
        private static bool IsAIStateMachine(AssetCatalog.AssetEntry asset)
            => string.Equals(asset.Extension, ".aifsm", StringComparison.OrdinalIgnoreCase)
               || asset.Kind == AssetCatalog.AssetKind.AIStateMachine;

        /// <summary>GUI 控件树资产（.gui；旧版 .gui.json 兼容）。</summary>
        private static bool IsGui(AssetCatalog.AssetEntry asset)
            => asset.RelativePath.EndsWith(".gui", StringComparison.OrdinalIgnoreCase)
               || asset.RelativePath.EndsWith(".gui.json", StringComparison.OrdinalIgnoreCase);

        /// <summary>组合控件资产（.comc）。</summary>
        private static bool IsCompositeControl(AssetCatalog.AssetEntry asset)
            => asset.Kind == AssetCatalog.AssetKind.CompositeControl;

        private static bool IsNodeTemplate(AssetCatalog.AssetEntry asset)
            => asset.Kind == AssetCatalog.AssetKind.NodeTemplate;

        /// <summary>骨骼资产（.skel JSON / .skelb 二进制容器；双击→只读骨骼预览）。</summary>
        private static bool IsSkeleton(AssetCatalog.AssetEntry asset)
            => asset.Kind == AssetCatalog.AssetKind.Skeleton
               || string.Equals(asset.Extension, ".skel", StringComparison.OrdinalIgnoreCase)
               || string.Equals(asset.Extension, ".skelb", StringComparison.OrdinalIgnoreCase);

        /// <summary>垂直分隔把手：拖拽调整分栏比例，悬停/拖动高亮 + 水平缩放光标。</summary>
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
                DebugLog.Error("[资源] 打开资源管理器失败", ex);
            }
        }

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
                DebugLog.Error("[资源] 打开文件夹失败", ex);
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
                DebugLog.Warn($"[资源] 用默认程序打开失败：{path}（{ex.GetType().Name}: {ex.Message}）");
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
                ".gui" => "GUI 控件树",
                ".comc" => "组合控件",
                ".ainav" => "AI 导航网格",
                ".aifsm" => "AI 状态机",
                ".asm" => "动画状态机",
                ".anim" => "动画剪辑",
                ".sepa" => "图集分割",
                ".setmx" => "瓦片地图",
                ".wav" or ".ogg" or ".mp3" or ".flac" => "音频",
                ".mp4" or ".m4v" or ".mov" or ".webm" or ".mkv" or ".avi" or ".wmv" or ".flv"
                    or ".mpg" or ".mpeg" or ".ts" or ".m2ts" or ".ogv" or ".3gp" => "视频",
                ".ttf" or ".otf" => "字体",
                ".cvsh" => "矢量画布",
                ".cs" => "C# 脚本",
                ".fx" => "MonoGame 着色器",
                ".mgfxo" => "已编译着色器",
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
