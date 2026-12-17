using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 当前文件夹内容的图标网格：只列出文件（不递归、不显示子文件夹），
    /// 每个文件以“大图标 + 图标下方名称”的格子展示。
    /// <para>
    /// 与 <see cref="FileTreeView"/> 配合：左栏只用 FileTreeView(ShowFiles=false) 展示文件夹树，
    /// 本类负责选中文件夹的文件网格；点击/双击/右键/拖拽/悬停提示沿用相同回调。
    /// </para>
    /// </summary>
    internal sealed class FileIconGridView
    {
        private readonly EditorIconRegistry? _icons;
        private readonly List<FileTreeEntry> _files = new();
        private string _rootPath = string.Empty;
        private bool _configured;
        private bool _dirty = true;
        private string? _selectedPath;

        public FileIconGridView(EditorIconRegistry? icons)
        {
            _icons = icons;
        }

        /// <summary>当前选中文件的完整路径；null = 未选中。</summary>
        public string? SelectedPath
        {
            get => _selectedPath;
            set => _selectedPath = value;
        }

        /// <summary>当前文件夹（完整路径）。</summary>
        public string RootPath => _rootPath;

        /// <summary>文件过滤（返回 false 的条目直接不显示）。</summary>
        public Func<FileTreeEntry, bool>? Filter { get; set; }

        /// <summary>单击/右键选中一个文件。</summary>
        public Action<FileTreeEntry>? OnSelected { get; set; }

        /// <summary>双击文件。</summary>
        public Action<FileTreeEntry>? OnActivated { get; set; }

        /// <summary>文件右键菜单内容（EndPopup 由本类负责）。</summary>
        public Action<FileTreeEntry>? ContextMenuContent { get; set; }

        /// <summary>在文件网格的空白处右键（或空文件夹）时的菜单内容；用于新建文件/文件夹等。</summary>
        public Action? ContextMenuEmpty { get; set; }

        /// <summary>文件格子绘制完成后调用；可注册拖拽源。</summary>
        public Action<FileTreeEntry>? DragSource { get; set; }

        /// <summary>悬停提示。</summary>
        public Func<FileTreeEntry, string?>? Tooltip { get; set; }

        /// <summary>切换当前文件夹。根相同则 no-op；根变化时清空缓存与选中。</summary>
        public void Configure(string rootPath)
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

            if (_configured && string.Equals(full, _rootPath, StringComparison.OrdinalIgnoreCase)) return;
            _rootPath = full;
            _selectedPath = null;
            _files.Clear();
            _dirty = true;
            _configured = true;
        }

        /// <summary>重新枚举当前文件夹（不改变当前文件夹与选中路径）。</summary>
        public void Refresh()
        {
            _files.Clear();
            _dirty = true;
        }

        /// <summary>绘制文件网格（应位于当前 ImGui 窗口/子窗口内）。</summary>
        public void Draw()
        {
            if (!_configured) return;
            if (!Directory.Exists(_rootPath))
            {
                ImGuiNET.ImGui.TextDisabled("（文件夹不存在）");
                return;
            }

            EnsureLoaded();
            if (_files.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（此文件夹没有文件）");
                DrawEmptyContextMenu();
                return;
            }

            float fontSize = ImGuiNET.ImGui.GetFontSize();
            float iconSize = MathF.Max(44f, fontSize * 3.1f);
            float cellW = MathF.Max(104f, fontSize * 7.0f);
            float labelH = ImGuiNET.ImGui.GetTextLineHeight();
            float cellH = iconSize + labelH + 24f;
            const float gap = 4f;

            float availW = MathF.Max(1f, ImGuiNET.ImGui.GetContentRegionAvail().X);
            float usableW = MathF.Max(1f, availW - 8f);
            int cols = Math.Max(1, (int)MathF.Floor((usableW + gap) / (cellW + gap)));
            var origin = ImGuiNET.ImGui.GetCursorScreenPos();
            var drawList = ImGuiNET.ImGui.GetWindowDrawList();
            uint textColor = ImGuiNET.ImGui.GetColorU32(ImGuiCol.Text);

            for (int i = 0; i < _files.Count; i++)
            {
                FileTreeEntry entry = _files[i];
                int col = i % cols;
                int row = i / cols;
                float x = origin.X + 4f + col * (cellW + gap);
                float y = origin.Y + row * (cellH + gap);
                ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, y));
                ImGuiNET.ImGui.PushID(entry.FullPath);
                try
                {
                    ImGuiNET.ImGui.InvisibleButton("##file_tile", new Vector2(cellW, cellH));
                    bool hovered = ImGuiNET.ImGui.IsItemHovered();
                    bool selected = _selectedPath != null
                        && string.Equals(_selectedPath, entry.FullPath, StringComparison.OrdinalIgnoreCase);
                    bool clicked = ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Left);
                    bool doubleClicked = hovered && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);

                    if (clicked || doubleClicked)
                    {
                        if (!selected || clicked)
                        {
                            _selectedPath = entry.FullPath;
                            OnSelected?.Invoke(entry);
                        }
                        if (doubleClicked) OnActivated?.Invoke(entry);
                    }

                    if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right) && !selected)
                    {
                        _selectedPath = entry.FullPath;
                        OnSelected?.Invoke(entry);
                    }

                    var min = ImGuiNET.ImGui.GetItemRectMin();
                    var max = ImGuiNET.ImGui.GetItemRectMax();
                    if (selected)
                    {
                        drawList.AddRectFilled(min, max, ImGuiNET.ImGui.GetColorU32(ImGuiCol.Header), 4f);
                    }
                    else if (hovered)
                    {
                        drawList.AddRectFilled(min, max, ImGuiNET.ImGui.GetColorU32(ImGuiCol.HeaderHovered), 4f);
                    }

                    EditorFileIconKind kind = EditorFileIconCatalog.Resolve(entry.FullPath, isDirectory: false);
                    nint icon = _icons?.Get(kind) ?? 0;
                    float iconX = min.X + (cellW - iconSize) * 0.5f;
                    float iconY = min.Y + 8f;
                    if (icon != 0)
                    {
                        drawList.AddImage(icon, new Vector2(iconX, iconY), new Vector2(iconX + iconSize, iconY + iconSize));
                    }
                    else
                    {
                        // 图标纹理不可用时的中性占位，保证格子仍可点击。
                        drawList.AddRectFilled(new Vector2(iconX, iconY),
                            new Vector2(iconX + iconSize, iconY + iconSize),
                            ImGuiNET.ImGui.GetColorU32(ImGuiCol.TextDisabled), 4f);
                    }

                    // 原生文本徽标（C#/JSON/XML/FX），右下角绘制；缩放后仍清晰。
                    string? badge = EditorFileIconCatalog.BadgeFor(entry.Name, entry.IsDirectory);
                    if (badge != null)
                        EditorIconBadge.Draw(drawList, badge, new Vector2(iconX, iconY), iconSize);

                    string label = Ellipsize(entry.Name, cellW - 8f);
                    Vector2 textSize = ImGuiNET.ImGui.CalcTextSize(label);
                    float textX = min.X + (cellW - textSize.X) * 0.5f;
                    float textY = min.Y + 8f + iconSize + 6f;
                    drawList.AddText(new Vector2(textX, textY), textColor, label);

                    if (hovered)
                    {
                        string? tip = Tooltip?.Invoke(entry);
                        if (!string.IsNullOrEmpty(tip)) ImGuiNET.ImGui.SetTooltip(tip);
                    }

                    DragSource?.Invoke(entry);

                    if (ImGuiNET.ImGui.BeginPopupContextItem("##file_grid_ctx"))
                    {
                        try { ContextMenuContent?.Invoke(entry); }
                        finally { ImGuiNET.ImGui.EndPopup(); }
                    }
                }
                finally
                {
                    ImGuiNET.ImGui.PopID();
                }
            }

            // 让滚动子窗口知道网格的完整高度（否则手动定位的格子可能无法滚到最后一行）。
            int rows = (_files.Count + cols - 1) / cols;
            float totalH = rows * (cellH + gap) + 4f;
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + totalH));
            ImGuiNET.ImGui.Dummy(new Vector2(1f, 1f));
            DrawEmptyContextMenu();
        }

        private void DrawEmptyContextMenu()
        {
            if (ContextMenuEmpty == null) return;
            if (ImGuiNET.ImGui.BeginPopupContextWindow("##file_grid_empty_ctx",
                    ImGuiPopupFlags.MouseButtonRight | ImGuiPopupFlags.NoOpenOverItems))
            {
                try { ContextMenuEmpty(); }
                finally { ImGuiNET.ImGui.EndPopup(); }
            }
        }

        private void EnsureLoaded()
        {
            if (!_dirty) return;
            _dirty = false;
            _files.Clear();
            try
            {
                foreach (string file in Directory.EnumerateFiles(_rootPath)
                             .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    var item = new FileTreeEntry
                    {
                        FullPath = file,
                        Name = Path.GetFileName(file),
                        RelativePath = Path.GetFileName(file),
                        IsDirectory = false,
                        Depth = 0,
                    };
                    if (Filter != null && !Filter(item)) continue;
                    _files.Add(item);
                }
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[文件网格] 枚举文件夹失败：{_rootPath}（{ex.GetType().Name}: {ex.Message}）");
            }

            if (_selectedPath != null && !_files.Any(f =>
                    string.Equals(f.FullPath, _selectedPath, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedPath = null;
            }
        }

        /// <summary>单行文件名超宽时截断并加省略号（完整名称由悬停提示显示）。</summary>
        private static string Ellipsize(string text, float maxWidth)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (maxWidth <= 1f) return string.Empty;
            if (ImGuiNET.ImGui.CalcTextSize(text).X <= maxWidth) return text;

            const string ellipsis = "...";
            for (int len = text.Length - 1; len > 0; len--)
            {
                string candidate = text.Substring(0, len).TrimEnd() + ellipsis;
                if (ImGuiNET.ImGui.CalcTextSize(candidate).X <= maxWidth) return candidate;
            }
            return ellipsis;
        }
    }
}
