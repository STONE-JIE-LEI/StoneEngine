using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>文件树中的一个可见条目（文件夹或文件）。</summary>
    internal sealed class FileTreeEntry
    {
        public string FullPath { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string RelativePath { get; init; } = string.Empty;
        public bool IsDirectory { get; init; }
        public int Depth { get; init; }
    }

    /// <summary>
    /// 可复用的文件树视图：懒加载目录、可展开/折叠、图标 + 名称、选择高亮、右键菜单、双击与拖拽回调。
    /// <para>
    /// Content（内容）与 ProjectExplorer（项目文件）共用本类，保证两处都是真正的资源管理器式树状结构。
    /// 目录内容按需枚举（不递归扫描全工程）；Refresh 会清空缓存，保留展开状态；Configure 切换根目录时重置。
    /// </para>
    /// </summary>
    internal sealed class FileTreeView
    {
        private readonly EditorIconRegistry? _icons;
        private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<FileTreeEntry>> _children = new(StringComparer.OrdinalIgnoreCase);

        private string _rootPath = string.Empty;
        private string _rootLabel = string.Empty;
        private bool _configured;
        private bool _autoExpanded;
        private string? _selectedPath;

        public FileTreeView(EditorIconRegistry? icons)
        {
            _icons = icons;
        }

        /// <summary>当前选中项完整路径；null = 未选中。</summary>
        public string? SelectedPath
        {
            get => _selectedPath;
            set => _selectedPath = value;
        }

        /// <summary>首次显示时自动展开的目录深度（0 = 只展开根；1 = 根的直接子目录也展开；…）。</summary>
        public int AutoExpandDepth { get; set; }

        /// <summary>
        /// 是否显示文件（默认 true）。false 时只显示文件夹层级（Unity 风格左栏目录树）。
        /// 修改后需调用 <see cref="Refresh"/> 让已经缓存的目录重新枚举。
        /// </summary>
        public bool ShowFiles { get; set; } = true;

        /// <summary>根目录（完整路径）；Configure 后有效。</summary>
        public string RootPath => _rootPath;

        /// <summary>根目录显示名。</summary>
        public string RootLabel => _rootLabel;

        /// <summary>子项过滤（返回 false 则隐藏该文件/文件夹；根始终显示）。</summary>
        public Func<FileTreeEntry, bool>? Filter { get; set; }

        /// <summary>单击选中（含右键选中与根项）。</summary>
        public Action<FileTreeEntry>? OnSelected { get; set; }

        /// <summary>双击文件（文件夹双击由树自动展开/折叠）。</summary>
        public Action<FileTreeEntry>? OnActivated { get; set; }

        /// <summary>树已打开右键弹出菜单（回调只负责添加菜单项；EndPopup 由树负责）。</summary>
        public Action<FileTreeEntry>? ContextMenuContent { get; set; }

        /// <summary>行绘制完成后调用；回调可调用 ImGui.BeginDragDropSource() 注册拖拽源。</summary>
        public Action<FileTreeEntry>? DragSource { get; set; }

        /// <summary>生成悬停提示（返回 null/空则不显示）。</summary>
        public Func<FileTreeEntry, string?>? Tooltip { get; set; }

        /// <summary>
        /// 配置根目录。重复以相同根调用是 no-op；切换根时清空缓存、选中与展开状态并重置自动展开。
        /// </summary>
        public void Configure(string rootPath, string rootLabel, int autoExpandDepth = 0)
        {
            string full;
            try
            {
                full = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                full = rootPath ?? string.Empty;
            }

            if (_configured && string.Equals(full, _rootPath, StringComparison.OrdinalIgnoreCase))
            {
                // 同一根：只更新可动态变化的属性，不重置展开/缓存。
                _rootLabel = string.IsNullOrWhiteSpace(rootLabel) ? _rootLabel : rootLabel;
                AutoExpandDepth = Math.Max(0, autoExpandDepth);
                return;
            }

            _rootPath = full;
            _rootLabel = string.IsNullOrWhiteSpace(rootLabel) ? (Path.GetFileName(full) is { Length: > 0 } n ? n : full) : rootLabel;
            AutoExpandDepth = Math.Max(0, autoExpandDepth);
            _children.Clear();
            _expanded.Clear();
            _expanded.Add(full);
            _selectedPath = null;
            _autoExpanded = false;
            _configured = true;
        }

        /// <summary>刷新缓存（保留展开状态）；clearExpansion=true 时仅根保持展开。</summary>
        public void Refresh(bool clearExpansion = false)
        {
            _children.Clear();
            _autoExpanded = false;
            if (clearExpansion)
            {
                _expanded.Clear();
                if (_rootPath.Length > 0) _expanded.Add(_rootPath);
            }
        }

        /// <summary>折叠所有目录，仅保留根展开。</summary>
        public void CollapseAll()
        {
            _expanded.Clear();
            if (_rootPath.Length > 0) _expanded.Add(_rootPath);
        }

        /// <summary>展开某目录（懒加载由绘制时完成）。</summary>
        public void Expand(string fullPath)
        {
            if (!string.IsNullOrEmpty(fullPath)) _expanded.Add(fullPath);
        }

        /// <summary>绘制整个树（应位于当前 ImGui 窗口/子窗口内）。</summary>
        public void Draw()
        {
            if (!_configured) return;
            if (!Directory.Exists(_rootPath))
            {
                ImGuiNET.ImGui.TextDisabled("（目录不存在）");
                return;
            }

            EnsureAutoExpanded();
            var root = new FileTreeEntry
            {
                FullPath = _rootPath,
                Name = _rootLabel,
                RelativePath = string.Empty,
                IsDirectory = true,
                Depth = 0,
            };
            DrawEntry(root);
        }

        private void EnsureAutoExpanded()
        {
            if (_autoExpanded) return;
            _autoExpanded = true;
            if (AutoExpandDepth <= 0) return;
            ExpandRecursive(_rootPath, 0);
        }

        private void ExpandRecursive(string directory, int depth)
        {
            if (depth >= AutoExpandDepth) return;
            foreach (FileTreeEntry child in GetChildren(directory, depth + 1))
            {
                if (!child.IsDirectory) continue;
                _expanded.Add(child.FullPath);
                ExpandRecursive(child.FullPath, depth + 1);
            }
        }

        private void DrawEntry(FileTreeEntry entry)
        {
            float rowHeight = MathF.Max(20f, ImGuiNET.ImGui.GetTextLineHeight() + 4f);
            float fontSize = ImGuiNET.ImGui.GetFontSize();
            float fontHeight = ImGuiNET.ImGui.GetTextLineHeight();
            float indent = entry.Depth * MathF.Max(10f, fontSize * 0.82f);
            float arrowWidth = MathF.Max(12f, fontSize * 0.75f);
            float iconSize = MathF.Min(rowHeight - 4f, fontSize + 4f);
            float rowWidth = MathF.Max(1f, ImGuiNET.ImGui.GetContentRegionAvail().X);
            bool selected = _selectedPath != null
                && string.Equals(_selectedPath, entry.FullPath, StringComparison.OrdinalIgnoreCase);
            bool expanded = entry.IsDirectory && _expanded.Contains(entry.FullPath);

            ImGuiNET.ImGui.PushID(entry.FullPath);
            try
            {
                var rowStart = ImGuiNET.ImGui.GetCursorScreenPos();
                bool clicked = ImGuiNET.ImGui.Selectable("##row", selected,
                    ImGuiSelectableFlags.AllowDoubleClick | ImGuiSelectableFlags.SpanAllColumns,
                    new System.Numerics.Vector2(rowWidth, rowHeight));
                bool doubleClicked = ImGuiNET.ImGui.IsItemHovered()
                    && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
                bool arrowHovered = entry.IsDirectory && ImGuiNET.ImGui.IsMouseHoveringRect(
                    new System.Numerics.Vector2(rowStart.X + indent, rowStart.Y),
                    new System.Numerics.Vector2(rowStart.X + indent + arrowWidth, rowStart.Y + rowHeight));

                if (clicked || doubleClicked)
                {
                    bool wasSelected = selected;
                    if (!wasSelected || clicked)
                    {
                        _selectedPath = entry.FullPath;
                        OnSelected?.Invoke(entry);
                    }
                    if (entry.IsDirectory)
                    {
                        if (doubleClicked || (clicked && arrowHovered))
                            ToggleExpanded(entry.FullPath);
                    }
                    else if (doubleClicked)
                    {
                        OnActivated?.Invoke(entry);
                    }
                }

                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    if (!selected)
                    {
                        _selectedPath = entry.FullPath;
                        OnSelected?.Invoke(entry);
                    }
                }

                // 图标 + 名称 + 展开三角：全部用窗口 DrawList 绘制，行背景/悬停/选中仍由 Selectable 提供。
                var drawList = ImGuiNET.ImGui.GetWindowDrawList();
                uint textColor = ImGuiNET.ImGui.GetColorU32(ImGuiCol.Text);
                uint arrowColor = ImGuiNET.ImGui.GetColorU32(ImGuiCol.TextDisabled);

                if (entry.IsDirectory)
                {
                    float cx = rowStart.X + indent + arrowWidth * 0.38f;
                    float cy = rowStart.Y + rowHeight * 0.5f;
                    float r = MathF.Max(3f, fontSize * 0.19f);
                    if (expanded)
                    {
                        drawList.AddTriangleFilled(
                            new System.Numerics.Vector2(cx - r, cy - r * 0.55f),
                            new System.Numerics.Vector2(cx + r, cy - r * 0.55f),
                            new System.Numerics.Vector2(cx, cy + r * 0.8f), arrowColor);
                    }
                    else
                    {
                        drawList.AddTriangleFilled(
                            new System.Numerics.Vector2(cx - r * 0.55f, cy - r),
                            new System.Numerics.Vector2(cx - r * 0.55f, cy + r),
                            new System.Numerics.Vector2(cx + r * 0.8f, cy), arrowColor);
                    }
                }

                float iconX = rowStart.X + indent + arrowWidth;
                float iconY = rowStart.Y + (rowHeight - iconSize) * 0.5f;
                EditorFileIconKind kind = EditorFileIconCatalog.Resolve(entry.FullPath, entry.IsDirectory);
                nint icon = _icons?.Get(kind) ?? 0;
                if (icon != 0)
                {
                    drawList.AddImage(icon,
                        new System.Numerics.Vector2(iconX, iconY),
                        new System.Numerics.Vector2(iconX + iconSize, iconY + iconSize));
                }
                else
                {
                    // 极端回退（纹理资源缺失/ImGui 未注册）：绘制一个小的中性与选中色图标占位，而不是崩溃。
                    uint fallbackColor = selected
                        ? ImGuiNET.ImGui.GetColorU32(ImGuiCol.HeaderActive)
                        : ImGuiNET.ImGui.GetColorU32(ImGuiCol.TextDisabled);
                    drawList.AddRectFilled(
                        new System.Numerics.Vector2(iconX, iconY),
                        new System.Numerics.Vector2(iconX + iconSize, iconY + iconSize),
                        fallbackColor, 3f);
                }

                // 原生文本徽标（C#/JSON/XML/FX）：不依赖低分辨率位图，在任意缩放下保持清晰。
                string? badge = EditorFileIconCatalog.BadgeFor(entry.Name, entry.IsDirectory);
                if (badge != null)
                    EditorIconBadge.Draw(drawList, badge, new System.Numerics.Vector2(iconX, iconY), iconSize);

                float textX = iconX + iconSize + MathF.Max(4f, fontSize * 0.32f);
                float textY = rowStart.Y + (rowHeight - fontHeight) * 0.5f;
                drawList.AddText(new System.Numerics.Vector2(textX, textY), textColor, entry.Name);

                if (ImGuiNET.ImGui.IsItemHovered())
                {
                    string? tip = Tooltip?.Invoke(entry);
                    if (!string.IsNullOrEmpty(tip)) ImGuiNET.ImGui.SetTooltip(tip);
                }

                DragSource?.Invoke(entry);

                if (ImGuiNET.ImGui.BeginPopupContextItem("##file_tree_ctx"))
                {
                    try { ContextMenuContent?.Invoke(entry); }
                    finally { ImGuiNET.ImGui.EndPopup(); }
                }

                if (entry.IsDirectory && _expanded.Contains(entry.FullPath))
                {
                    foreach (FileTreeEntry child in GetChildren(entry.FullPath, entry.Depth + 1))
                        DrawEntry(child);
                }
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
        }

        private void ToggleExpanded(string path)
        {
            if (!_expanded.Remove(path)) _expanded.Add(path);
        }

        private List<FileTreeEntry> GetChildren(string directory, int depth)
        {
            if (_children.TryGetValue(directory, out List<FileTreeEntry>? cached)) return cached;

            var list = new List<FileTreeEntry>();
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(directory)
                             .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        // 不跟随目录联接/符号链接，避免文件树递归到工程外的巨大目录或形成环。
                        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch { continue; }

                    var item = NewEntry(dir, isDirectory: true, depth);
                    if (Filter != null && !Filter(item)) continue;
                    list.Add(item);
                }

                foreach (string file in Directory.EnumerateFiles(directory)
                             .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    if (!ShowFiles) break;
                    var item = NewEntry(file, isDirectory: false, depth);
                    if (Filter != null && !Filter(item)) continue;
                    list.Add(item);
                }
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[文件树] 枚举目录失败：{directory}（{ex.GetType().Name}: {ex.Message}）");
            }

            _children[directory] = list;
            return list;
        }

        private FileTreeEntry NewEntry(string fullPath, bool isDirectory, int depth)
        {
            string relative;
            try
            {
                relative = Path.GetRelativePath(_rootPath, fullPath).Replace('\\', '/');
                if (relative == ".") relative = string.Empty;
            }
            catch
            {
                relative = string.Empty;
            }

            return new FileTreeEntry
            {
                FullPath = fullPath,
                Name = Path.GetFileName(fullPath),
                RelativePath = relative,
                IsDirectory = isDirectory,
                Depth = depth,
            };
        }
    }
}
