using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using ImGuiNET;
using StoneEngine.Editor.Data;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 内容面板：仅管理工程 Content 目录下的资产（文件列表 + 详情预览，导入/删除/刷新）。
    /// 全工程目录浏览见独立面板「项目文件」（<see cref="ProjectExplorerPanel"/>）。
    /// </summary>
    public sealed class ContentPanel
    {
        private readonly EditorApp _app;
        private readonly Action<string>? _openTextureViewer;   // 打开纹理大图查看器（EditorUi 注入；支持多实例）
        private readonly Action<string>? _openAtlasSplitter;   // 打开图集分割面板（EditorUi 注入）
        private readonly Action<string>? _openAnimEditor;      // 打开动画编辑面板（.anim）
        private readonly Action<string>? _openStateMachineEditor; // 打开状态机编辑面板（.asm）
        private readonly Action<string>? _openNewAnimFromSepa; // 以 .sepa 新建动画剪辑
        private readonly Action<string>? _openGuiEditor;       // 打开 GUI 控件树（.gui；兼容旧 .gui.json）
        private readonly Action<string>? _openCompositeEditor; // 打开组合控件编辑面板（.comc）
        private readonly Action<string>? _openThemeEditor;     // 打开主题编辑器（.uith）
        private string? _selected;          // 选中资产相对路径（相对 Content）
        private nint _previewTexId;
        private string? _previewTexPath;
        private int _previewW = 16, _previewH = 16;
        private float _splitRatio = 0.58f;  // 列表 | 详情

        public ContentPanel(EditorApp app, Action<string>? openTextureViewer = null, Action<string>? openAtlasSplitter = null,
            Action<string>? openAnimEditor = null, Action<string>? openNewAnimFromSepa = null,
            Action<string>? openStateMachineEditor = null, Action<string>? openGuiEditor = null,
            Action<string>? openCompositeEditor = null, Action<string>? openThemeEditor = null)
        {
            _app = app;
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
                // ★ 必须 End()：Begin 已提交（返回 true），提前 return 不配对 End
                //   会让下一帧任何 End 触发 cimgui "Missing End()" 断言（白板工程点面板即崩，实测）。
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowContentView = false;
                return;
            }

            try
            {
                DrawToolbar();
                ImGuiNET.ImGui.Separator();

                float availX = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().X);
                float availH = MathF.Max(0f, ImGuiNET.ImGui.GetContentRegionAvail().Y);
                _splitRatio = _app.ContentSplitRatio;

                float minList = MathF.Min(140f, availX);
                float minDetail = MathF.Min(160f, availX);
                float listWidth = MathF.Max(1f, Math.Clamp(availX * _splitRatio, minList, MathF.Max(minList, availX - minDetail)));
                if (availX < 300f) listWidth = availX * 0.5f;
                listWidth = MathF.Max(1f, listWidth); // BeginChild 尺寸必须非零

                BeginChildPane("##assetlist", new System.Numerics.Vector2(listWidth, -1), DrawAssetList);
                DrawSplitter(ref _splitRatio, availX, availH);
                ImGuiNET.ImGui.SameLine();
                BeginChildPane("##assetdetail", System.Numerics.Vector2.Zero, DrawDetail);
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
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
                    _app.ImportAssets(dlg.FileNames);
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("刷新"))
                _app.RefreshCatalog();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("在资源管理器中打开") && _selected != null)
            {
                var asset = FindSelectedAsset();
                if (asset != null) RevealInExplorer(asset.Uri);
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("删除选中") && _selected != null)
                _app.DeleteAsset(_selected);

            ImGuiNET.ImGui.TextDisabled($"{_app.Project!.ContentDir}");
        }

        private void DrawAssetList()
        {
            var assets = _app.Catalog.Assets;
            if (assets.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（Content 为空）");
                return;
            }
            for (int i = 0; i < assets.Count; i++)
            {
                var asset = assets[i];
                ImGuiNET.ImGui.PushID(asset.RelativePath); // 稳定 ID，避免重复项冲突
                bool selected = asset.RelativePath == _selected;
                if (ImGuiNET.ImGui.Selectable("  " + asset.RelativePath, selected))
                    _selected = asset.RelativePath;
                // 双击：纹理 → 大图查看器；.sepa → 图集分割编辑器（直接编辑已剪辑好的分割数据）
                if (ImGuiNET.ImGui.IsItemHovered()
                    && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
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
                }
                // 纹理可拖到视口创建绑定该纹理的 Sprite 节点
                if (asset.IsTexture)
                {
                    if (ImGuiNET.ImGui.BeginDragDropSource())
                    {
                        StoneEngine.Editor.Scenes.AssetDragDrop.SetSource(asset.Name);
                        ImGuiNET.ImGui.EndDragDropSource();
                    }
                }
                // 模板资产可拖到层级面板/视口实例化
                else if (asset.Kind == AssetCatalog.AssetKind.NodeTemplate
                    && ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.NodeTemplateDragDrop.SetSource(asset.Name);
                    ImGuiNET.ImGui.EndDragDropSource();
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip($"{asset.Name} · {asset.Uri}" +
                        (asset.IsTexture ? "（双击查看大图 · 可拖到视口创建 Sprite）"
                         : IsSepa(asset) ? "（双击编辑图集分割）"
                         : IsAnim(asset) ? "（双击编辑动画）"
                         : IsStateMachine(asset) ? "（双击编辑状态机）"
                         : IsNavGrid(asset) ? "（双击在 AI 工作台中编辑导航网格）"
                         : IsAIStateMachine(asset) ? "（双击在 AI 工作台中编辑状态机）"
                         : IsGui(asset) ? "（双击编辑 GUI 控件树）"
                         : IsCompositeControl(asset) ? "（双击编辑组合控件）"
                         : IsNodeTemplate(asset) ? "（双击编辑模板 · 可拖到层级/视口实例化）" : ""));
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    _selected = asset.RelativePath;
                    _ctxPath = asset.Uri;
                }
                // 右键菜单：查看大图 / 分割纹理为图集（纹理）/ 编辑图集分割（.sepa）/ 资源管理器 / 删除
                if (ImGuiNET.ImGui.BeginPopupContextItem("content_item_ctx"))
                {
                    // ★ 反查必须用 _selected（相对路径）—— _ctxPath 是绝对路径，Catalog.Name 是相对路径，
                    //   用它反查永远 null ⇒ 「查看大图」菜单项从不出现（首轮实现的真 bug）
                    if (FindSelectedAsset() is { IsTexture: true })
                    {
                        if (ImGuiNET.ImGui.MenuItem("查看大图"))
                        {
                            _openTextureViewer?.Invoke(_ctxPath);
                            ImGuiNET.ImGui.CloseCurrentPopup();
                        }
                        if (ImGuiNET.ImGui.MenuItem("分割纹理为图集"))
                        {
                            _openAtlasSplitter?.Invoke(_ctxPath);
                            ImGuiNET.ImGui.CloseCurrentPopup();
                        }
                    }
                    else if (FindSelectedAsset() is { } themeAsset && IsTheme(themeAsset))
                    {
                        // .uith 主题资产：右键直接进主题编辑器（按使命：打开即编辑）
                        if (ImGuiNET.ImGui.MenuItem("编辑主题"))
                        {
                            _openThemeEditor?.Invoke(_ctxPath);
                            ImGuiNET.ImGui.CloseCurrentPopup();
                        }
                    }
                    else if (FindSelectedAsset() is { } navAsset && IsNavGrid(navAsset)
                        && ImGuiNET.ImGui.MenuItem("在 AI 工作台中编辑（导航网格）"))
                    {
                        _app.OpenAIWorkbench(_ctxPath, 0);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    else if (FindSelectedAsset() is { } aiFsmAsset && IsAIStateMachine(aiFsmAsset)
                        && ImGuiNET.ImGui.MenuItem("在 AI 工作台中编辑（状态机）"))
                    {
                        _app.OpenAIWorkbench(_ctxPath, 2);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    else if (FindSelectedAsset() is { } selAsset && IsSepa(selAsset))
                    {
                        // 以 .sepa 为入口：面板按 texture 字段反查原始纹理并载入既有分割
                        if (ImGuiNET.ImGui.MenuItem("编辑图集分割"))
                        {
                            _openAtlasSplitter?.Invoke(_ctxPath);
                            ImGuiNET.ImGui.CloseCurrentPopup();
                        }
                        // .sepa → 新建动画剪辑（全部 regions 顺序导入为帧，保存产出 .anim）
                        if (ImGuiNET.ImGui.MenuItem("新建动画剪辑…"))
                        {
                            _openNewAnimFromSepa?.Invoke(_ctxPath);
                            ImGuiNET.ImGui.CloseCurrentPopup();
                        }
                    }
                    else if (FindSelectedAsset() is { } animAsset && IsAnim(animAsset)
                        && ImGuiNET.ImGui.MenuItem("编辑动画"))
                    {
                        _openAnimEditor?.Invoke(_ctxPath);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    else if (FindSelectedAsset() is { } smAsset && IsStateMachine(smAsset)
                        && ImGuiNET.ImGui.MenuItem("编辑状态机"))
                    {
                        _openStateMachineEditor?.Invoke(_ctxPath);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    else if (FindSelectedAsset() is { } guiAsset && IsGui(guiAsset)
                        && ImGuiNET.ImGui.MenuItem("编辑 GUI 控件树"))
                    {
                        _openGuiEditor?.Invoke(_ctxPath);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    else if (FindSelectedAsset() is { } templateAsset && IsNodeTemplate(templateAsset)
                        && ImGuiNET.ImGui.MenuItem("编辑模板（标签页）"))
                    {
                        _app.OpenTemplateTab(_ctxPath, focus: true);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    else if (FindSelectedAsset() is { } compositeAsset && IsCompositeControl(compositeAsset)
                        && ImGuiNET.ImGui.MenuItem("编辑组合控件"))
                    {
                        _openCompositeEditor?.Invoke(_ctxPath);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    if (ImGuiNET.ImGui.MenuItem("在文件资源管理器中打开"))
                    {
                        RevealInExplorer(_ctxPath);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                    if (ImGuiNET.ImGui.MenuItem("删除文件"))
                    {
                        ImGuiNET.ImGui.CloseCurrentPopup();
                        _app.DeleteAsset(_selected!);
                        _selected = null;
                    }
                    ImGuiNET.ImGui.EndPopup();
                }
                ImGuiNET.ImGui.PopID();
            }
        }

        private string? _ctxPath;

        private AssetCatalog.AssetEntry? FindSelectedAsset()
        {
            if (string.IsNullOrEmpty(_selected)) return null;
            return _app.Catalog.Find(Path.ChangeExtension(_selected, null).Replace('\\', '/'));
        }

        /// <summary>.sepa 图集分割数据条目判定（扩展名比较，大小写不敏感）。</summary>
        /// <summary>主题资产条目判定（.uith）。</summary>
        private static bool IsTheme(AssetCatalog.AssetEntry asset)
            => string.Equals(asset.Extension, ".uith", StringComparison.OrdinalIgnoreCase);

        private static bool IsSepa(AssetCatalog.AssetEntry asset)
            => string.Equals(asset.Extension, ".sepa", StringComparison.OrdinalIgnoreCase);

        /// <summary>.anim 动画剪辑条目判定（扩展名比较，大小写不敏感）。</summary>
        /// <summary>是否动画状态机资产（.asm）。</summary>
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

        private void DrawDetail()
        {
            var asset = FindSelectedAsset();
            if (asset == null)
            {
                ImGuiNET.ImGui.TextDisabled("（未选中）");
                return;
            }

            ImGuiNET.ImGui.Text(asset.RelativePath);
            ImGuiNET.ImGui.TextDisabled($"名称：{asset.Name}");
            ImGuiNET.ImGui.TextDisabled($"类型：{AssetKind(asset.Extension)} · {SizeLabel(asset.Uri)}");
            ImGuiNET.ImGui.TextDisabled($"路径：{asset.Uri}");

            if (asset.IsTexture)
            {
                ImGuiNET.ImGui.Separator();
                DrawTexturePreview(asset);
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
                // 预览大图也可直接拖到视口创建 Sprite（列表行之外的第二拖拽源）。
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
        private void DrawSplitter(ref float ratio, float availX, float availH)
        {
            const float splitterW = 6f;
            float safeX = MathF.Max(1f, availX);

            ImGuiNET.ImGui.SameLine(0f, 0f);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, System.Numerics.Vector2.Zero);
            ImGuiNET.ImGui.InvisibleButton("##content_splitter", new System.Numerics.Vector2(splitterW, MathF.Max(1f, availH)));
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
                float minRatio = MathF.Min(140f, safeX) / safeX;
                float maxRatio = MathF.Max(minRatio, (safeX - MathF.Min(160f, safeX)) / safeX);
                ratio = Math.Clamp(ratio + io.MouseDelta.X / safeX, minRatio, maxRatio);
                _app.ContentSplitRatio = ratio; // 同步回工程状态（保存工程时持久化）
            }
        }

        /// <summary>在系统资源管理器中定位指定文件/文件夹。</summary>
        private static void RevealInExplorer(string path)
        {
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

        private static string AssetKind(string ext) => ext switch
        {
            ".png" or ".jpg" or ".jpeg" => "纹理",
            ".json" => "JSON",
            ".gui" => "GUI 控件树",
            ".comc" => "组合控件",
            ".ainav" => "AI 导航网格",
            ".aifsm" => "AI 状态机",
            ".wav" => "音频",
            ".ttf" or ".otf" => "字体",
            ".cvsh" => "矢量画布",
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
