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
    /// 内容面板（Content 资源管理器）：用真正的树状文件资源管理器展示 Content 下的目录与全部文件，
    /// 文件夹/文件带图标，可展开/折叠、选择、双击打开资产编辑器、拖拽纹理/模板、右键操作；
    /// 右侧保留选中项详情与纹理预览。全工程目录浏览见 <see cref="ProjectExplorerPanel"/>。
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

        private FileTreeView? _folders;        // 左栏：仅文件夹层级（Unity 风格）
        private FileTreeView? _contents;       // 右栏：当前选中文件夹的内容树（文件夹 + 文件）
        private string _treeRoot = string.Empty;
        private string _selectedFolder = string.Empty; // 左栏当前选中文件夹（完整路径）；右栏以它为根
        private string? _selected;             // 当前选中项相对 Content 路径（根为 ""；null = 未选中）
        private bool _selectedIsDirectory;
        private nint _previewTexId;
        private string? _previewTexPath;
        private int _previewW = 16, _previewH = 16;
        private float _folderRatio = 0.24f;   // 文件夹树 | 其余两栏
        private float _contentRatio = 0.58f;  // 内容树 | 详情（占左侧文件夹树之后剩余宽度）

        public ContentPanel(EditorApp app,
            Action<string>? openTextureViewer = null, Action<string>? openAtlasSplitter = null,
            Action<string>? openAnimEditor = null, Action<string>? openNewAnimFromSepa = null,
            Action<string>? openStateMachineEditor = null, Action<string>? openGuiEditor = null,
            Action<string>? openCompositeEditor = null, Action<string>? openThemeEditor = null,
            EditorIconRegistry? icons = null)
        {
            _app = app;
            _icons = icons;
            _contentRatio = Math.Clamp(app.ContentSplitRatio, 0.35f, 0.75f);
            _openTextureViewer = openTextureViewer;
            _openAtlasSplitter = openAtlasSplitter;
            _openAnimEditor = openAnimEditor;
            _openStateMachineEditor = openStateMachineEditor;
            _openNewAnimFromSepa = openNewAnimFromSepa;
            _openGuiEditor = openGuiEditor;
            _openCompositeEditor = openCompositeEditor;
            _openThemeEditor = openThemeEditor;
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
                ImGuiNET.ImGui.TextDisabled("（未打开工程）");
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
                _contentRatio = Math.Clamp(_app.ContentSplitRatio, 0.35f, 0.75f);

                // Unity 风格三栏：文件夹树 | 当前文件夹内容树 | 详情/预览
                float folderWidth = MathF.Max(1f, availX * _folderRatio);
                float remaining = MathF.Max(1f, availX - folderWidth);
                float contentWidth = MathF.Max(1f, remaining * _contentRatio);

                BeginChildPane("##assetfolders", new System.Numerics.Vector2(folderWidth, -1), DrawFolderPane);
                DrawSplitter("##content_split_folder", ref _folderRatio, availX, availH,
                    0.14f, 0.38f, persistContentRatio: false);
                ImGuiNET.ImGui.SameLine();
                BeginChildPane("##assetcontents", new System.Numerics.Vector2(contentWidth, -1), DrawContentPane);
                DrawSplitter("##content_split_content", ref _contentRatio, remaining, availH,
                    0.35f, 0.75f, persistContentRatio: true);
                ImGuiNET.ImGui.SameLine();
                BeginChildPane("##assetdetail", System.Numerics.Vector2.Zero, DrawDetail);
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
            if (_folders == null || _contents == null
                || !string.Equals(_treeRoot, contentDir, StringComparison.OrdinalIgnoreCase))
            {
                _treeRoot = contentDir;
                _selectedFolder = contentDir;
                _selected = null;
                _selectedIsDirectory = false;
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
                return;
            }

            // 文件夹被外部删除/重命名：回到 Content 根，避免右侧停在不存在目录。
            if (!Directory.Exists(_selectedFolder))
            {
                _selectedFolder = contentDir;
                _folders.SelectedPath = contentDir;
                ConfigureContentsRoot();
            }
        }

        private void ConfigureContentsRoot()
        {
            if (_contents == null) return;
            string label = string.IsNullOrEmpty(_selectedFolder)
                ? "Content"
                : Path.GetFileName(_selectedFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(label)) label = "Content";
            _contents.ShowFiles = true;
            _contents.Configure(_selectedFolder, label, 0);
            _contents.SelectedPath = _selectedFolder;
            _selected = RelativeToContent(_selectedFolder);
            _selectedIsDirectory = true;
        }

        private void DrawToolbar()
        {
            if (ImGuiNET.ImGui.Button("导入资源..."))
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
                    RefreshTrees();
                }
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("刷新"))
            {
                _app.RefreshCatalog();
                RefreshTrees();
            }
            ImGuiNET.ImGui.SameLine();
            bool hasSelection = _selected != null;
            if (!hasSelection) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("在资源管理器中打开"))
            {
                string? full = GetSelectedFullPath();
                if (!string.IsNullOrEmpty(full))
                {
                    if (Directory.Exists(full)) OpenFolder(full);
                    else RevealInExplorer(full);
                }
            }
            if (!hasSelection) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            bool canDelete = hasSelection && !_selectedIsDirectory;
            if (!canDelete) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("删除选中") && canDelete)
                DeleteSelected();
            if (!canDelete) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("折叠全部"))
            {
                _folders?.CollapseAll();
                _contents?.CollapseAll();
            }

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled(_app.Project!.ContentDir);
        }

        private void RefreshTrees()
        {
            if (_app.Project == null) return;
            string contentDir = _app.Project.ContentDir;
            if (!Directory.Exists(_selectedFolder)) _selectedFolder = contentDir;
            _folders?.Refresh();
            _contents?.Refresh();
            ConfigureContentsRoot();
            _folders!.SelectedPath = _selectedFolder;
        }

        private void DrawFolderPane()
        {
            if (_app.Project == null) return;
            if (!Directory.Exists(_app.Project.ContentDir))
            {
                ImGuiNET.ImGui.TextDisabled("（Content 目录不存在）");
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

        /// <summary>左栏文件夹选中：右侧内容树切换到该文件夹并重新以它为根。</summary>
        private void OnFolderTreeSelected(FileTreeEntry entry)
        {
            if (!entry.IsDirectory) return;
            _selectedFolder = entry.FullPath;
            if (_contents != null)
            {
                string label = Path.GetFileName(_selectedFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(label)) label = "Content";
                _contents.Configure(_selectedFolder, label, 0);
                _contents.SelectedPath = _selectedFolder;
            }
            _selected = RelativeToContent(entry.FullPath);
            _selectedIsDirectory = true;
        }

        /// <summary>右栏内容树选中：文件/文件夹都在此更新详情与预览目标。</summary>
        private void OnContentTreeSelected(FileTreeEntry entry)
        {
            _selected = RelativeToContent(entry.FullPath);
            _selectedIsDirectory = entry.IsDirectory;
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
                else if (IsNodeTemplate(asset) && ImGuiNET.ImGui.MenuItem("编辑模板（标签页）"))
                {
                    _app.OpenTemplateTab(asset.Uri, focus: true);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (IsCompositeControl(asset) && ImGuiNET.ImGui.MenuItem("编辑组合控件"))
                {
                    _openCompositeEditor?.Invoke(asset.Uri);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
                else if (!asset.IsTexture && !IsSepa(asset) && !IsAnim(asset)
                         && !IsStateMachine(asset) && !IsGui(asset) && !IsNodeTemplate(asset)
                         && !IsCompositeControl(asset) && !IsTheme(asset) && !IsNavGrid(asset)
                         && !IsAIStateMachine(asset)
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

            if (!isDir && ImGuiNET.ImGui.MenuItem("删除文件"))
            {
                ImGuiNET.ImGui.CloseCurrentPopup();
                DeleteSelected();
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

        private void DeleteSelected()
        {
            if (_selected == null || _selectedIsDirectory || _selected.Length == 0) return;
            string relative = _selected;
            _app.DeleteAsset(relative);
            _selected = null;
            _selectedIsDirectory = false;
            _previewTexPath = null;
            RefreshTrees();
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

        // ==================== 详情 ====================

        private void DrawDetail()
        {
            string? full = GetSelectedFullPath();
            if (full == null)
            {
                ImGuiNET.ImGui.TextDisabled("（未选中）");
                return;
            }

            bool isDir = _selectedIsDirectory && Directory.Exists(full);
            if (!isDir && !File.Exists(full))
            {
                ImGuiNET.ImGui.TextDisabled("（文件不存在）");
                return;
            }

            EditorFileIconKind kind = EditorFileIconCatalog.Resolve(full, isDir);
            nint icon = _icons?.Get(kind) ?? 0;
            if (icon != 0)
            {
                ImGuiNET.ImGui.Image(icon, new System.Numerics.Vector2(40f, 40f));
                ImGuiNET.ImGui.SameLine();
            }

            ImGuiNET.ImGui.BeginGroup();
            string displayName = Path.GetFileName(full);
            if (string.IsNullOrEmpty(displayName)) displayName = isDir ? "Content" : full;
            ImGuiNET.ImGui.Text(displayName);
            if (isDir)
            {
                ImGuiNET.ImGui.TextDisabled("文件夹");
                ImGuiNET.ImGui.TextDisabled($"路径：{full}");
                try
                {
                    ImGuiNET.ImGui.TextDisabled($"修改：{Directory.GetLastWriteTime(full):yyyy-MM-dd HH:mm}");
                }
                catch { /* 权限/瞬时错误不影响显示 */ }
                ImGuiNET.ImGui.EndGroup();
                ImGuiNET.ImGui.TextDisabled("双击文件夹展开/折叠；右键可打开文件夹。");
                return;
            }

            AssetCatalog.AssetEntry? asset = FindAssetByFullPath(full);
            ImGuiNET.ImGui.TextDisabled($"类型：{AssetKind(Path.GetFileName(full))} · {SizeLabel(full)}");
            ImGuiNET.ImGui.TextDisabled($"路径：{full}");
            if (asset != null)
            {
                ImGuiNET.ImGui.TextDisabled($"资源键：{asset.Name}");
                ImGuiNET.ImGui.EndGroup();
                ImGuiNET.ImGui.Separator();
                if (asset.IsTexture) DrawTexturePreview(asset);
                else ImGuiNET.ImGui.TextDisabled("双击该文件可在对应编辑器中打开。");
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("（未登记为资源资产：仅文件浏览；双击用系统默认程序打开）");
                ImGuiNET.ImGui.EndGroup();
            }
        }

        private void DrawTexturePreview(AssetCatalog.AssetEntry asset)
        {
            var imgui = _app.ImGui;
            if (imgui == null)
            {
                ImGuiNET.ImGui.TextDisabled("（ImGui 未启用）");
                return;
            }

            if (_previewTexPath != asset.Name)
            {
                if (_previewTexId != 0) imgui.UnregisterTexture(_previewTexId);
                _previewTexId = 0;
                _previewTexPath = asset.Name;
                try
                {
                    var rm = _app.GetService<IResourceManager>();
                    if (rm != null)
                    {
                        var tex = rm.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(asset.Name);
                        if (tex != null)
                        {
                            _previewTexId = imgui.RegisterTexture(tex);
                            _previewW = Math.Max(1, tex.Width);
                            _previewH = Math.Max(1, tex.Height);
                        }
                    }
                }
                catch { /* 加载失败预览留空 */ }
            }

            if (_previewTexId != 0)
            {
                float max = Math.Max(1f, Math.Max(_previewW, _previewH));
                float scale = Math.Min(1f, 192f / max);
                float w = Math.Max(1f, _previewW * scale), h = Math.Max(1f, _previewH * scale);
                ImGuiNET.ImGui.Image(_previewTexId, new System.Numerics.Vector2(w, h));
                // 预览大图也可直接拖到视口创建 Sprite（树行之外的第二拖拽源）。
                if (ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.AssetDragDrop.SetSource(asset.Name);
                    ImGuiNET.ImGui.EndDragDropSource();
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("拖到视口创建绑定此纹理的 Sprite 节点");
                ImGuiNET.ImGui.TextDisabled($"{_previewW} × {_previewH}");
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("（无法加载预览）");
            }
        }

        /// <summary>垂直分隔把手：拖拽调整分栏比例，悬停/拖动高亮 + 水平缩放光标。</summary>
        private void DrawSplitter(string id, ref float ratio, float availX, float availH,
            float minRatio, float maxRatio, bool persistContentRatio)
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
                if (persistContentRatio) _app.ContentSplitRatio = ratio; // 同步回工程状态（保存工程时持久化）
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
