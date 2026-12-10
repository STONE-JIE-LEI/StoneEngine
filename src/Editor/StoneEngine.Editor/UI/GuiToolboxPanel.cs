using System;
using System.Collections.Generic;
using ImGuiNET;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 控件列表（Toolbox，参照 VS 工具箱）：常驻窗口列出可添加控件；
    /// <b>拖到视口</b>按落点添加（容器内加子控件 / TabControl 加当前页 / 空白加根面板），
    /// 双击则添加到视口中心。GUI 编辑模式或独立组合控件编辑器打开时显示。
    /// </summary>
    public sealed class GuiToolboxPanel
    {
        private readonly EditorApp _app;
        private bool _open = true;
        /// <summary>控件名搜索（大小写不敏感子串；空 = 不过滤）。</summary>
        private string _search = string.Empty;

        public GuiToolboxPanel(EditorApp app) => _app = app;

        /// <summary>窗口是否打开（视图菜单开关）。</summary>
        public bool IsOpen => _open;

        public void Open() => _open = true;

        public void Draw()
        {
            if (!_open) return;
            bool open = _open;
            ImGuiNET.ImGui.SetNextWindowSizeConstraints(
                new System.Numerics.Vector2(180f, 220f),
                new System.Numerics.Vector2(360f, float.MaxValue));
            if (!ImGuiNET.ImGui.Begin("控件列表###gui_toolbox", ref open))
            {
                _open = open;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                _open = open;
                ImGuiNET.ImGui.TextDisabled("拖到视口添加（双击 = 视口中心）");
                if (ImGuiNET.ImGui.Button("创建组合控件…", new System.Numerics.Vector2(-1f, 0f)))
                    _app.RequestCreateCompositeControl();
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                ImGuiNET.ImGui.InputTextWithHint("##toolbox_search", "按控件名搜索…", ref _search, 64);
                ImGuiNET.ImGui.Separator();
                // 按控件自己声明的 ControlType 分组（位组合取第一个命中项）；搜索命中时强制展开。
                List<(GuiToolboxGroups.Category Category, List<string> Types)> groups =
                    GuiToolboxGroups.Build(_search);
                bool searching = _search.Trim().Length > 0;
                if (groups.Count == 0)
                    ImGuiNET.ImGui.TextDisabled("没有匹配的控件名。");
                foreach ((GuiToolboxGroups.Category category, List<string> types) in groups)
                {
                    if (searching) ImGuiNET.ImGui.SetNextItemOpen(true, ImGuiNET.ImGuiCond.Always);
                    string header = category.Label + " (" + types.Count + ")##toolbox_cat_" + category.Type;
                    bool openGroup = ImGuiNET.ImGui.CollapsingHeader(header,
                        ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen);
                    if (ImGuiNET.ImGui.IsItemHovered() && category.Hint.Length > 0)
                        ImGuiNET.ImGui.SetTooltip(category.Hint);
                    if (!openGroup) continue;
                    foreach (string type in types) DrawTypeRow(type);
                }

                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled("组合控件（.comc）");
                IReadOnlyList<CompositeControlInfo> controls = _app.CompositeControls;
                if (controls.Count == 0)
                {
                    ImGuiNET.ImGui.TextWrapped("Content 下还没有组合控件。点上方「创建组合控件…」新建 .comc。");
                }
                foreach (CompositeControlInfo control in controls)
                {
                    // 编辑组合控件时不允许把当前控件拖进自己（A→A）；其它环由运行时检测。
                    if (_app.ActiveCompositeControlName != null
                        && string.Equals(control.Name, _app.ActiveCompositeControlName,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    string label = control.Name + "  " + control.DesignWidth + "×" + control.DesignHeight;
                    ImGuiNET.ImGui.Selectable(label + "##toolbox_composite_" + control.Name);
                    // ★ 列表里不放缩略图（几十像素人眼读不出内容），只做悬停预览；
                    //   缩略图也在悬停时才惰性渲染，平时不占 GPU。
                    if (ImGuiNET.ImGui.IsItemHovered())
                    {
                        CompositeThumbnailCache.DrawHoverPreview(
                            _app.GetCompositeThumbnail(control.Name), label);
                    }
                    if (ImGuiNET.ImGui.IsItemActive() && ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left))
                    {
                        _app.GuiToolboxDragTemplate = control.Name;
                        _app.GuiToolboxDragType = null;
                        ImGuiNET.ImGui.SetTooltip("拖到视口添加组合控件：" + control.Name);
                    }
                    if (ImGuiNET.ImGui.IsItemHovered()
                        && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        AddCompositeAtCenter(control.Name);
                    }
                }

                // 在视口/组合控件预览外松开 → 取消拖拽（消费方会在自己的图像上清理）。
                if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left)
                    && (_app.GuiToolboxDragType != null || _app.GuiToolboxDragTemplate != null)
                    && !_app.IsCompositeControlEditorOpen)
                {
                    var rect = _app.ViewportScreenRect;
                    var mouse = ImGuiNET.ImGui.GetMousePos();
                    bool insideViewport = rect.Width > 0 && rect.Height > 0
                                          && rect.Contains((int)mouse.X, (int)mouse.Y);
                    if (!insideViewport) _app.ClearGuiToolboxDrag();
                }
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled("TabPage 只能由 TabControl 派生（右键 TabControl → 添加页）。");
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }
        }

        private void AddAtViewportCenter(string type)
        {
            // 独立组合控件编辑器打开时，双击优先加到它的根面板中心。
            if (_app.TryAddControlToActiveCompositeEditor(type)) return;
            Microsoft.Xna.Framework.Vector2? design = ViewportCenterDesign();
            if (!design.HasValue) return;
            _app.AddGuiControlAt(type, design.Value);
        }

        /// <summary>一行控件类型：拖到视口添加 / 双击加到视口中心。</summary>
        private void DrawTypeRow(string type)
        {
            ImGuiNET.ImGui.Selectable(type + "##toolbox_" + type);
            if (ImGuiNET.ImGui.IsItemActive() && ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                _app.GuiToolboxDragType = type;
                _app.GuiToolboxDragTemplate = null;
                ImGuiNET.ImGui.SetTooltip("拖到视口添加：" + type);
            }
            if (ImGuiNET.ImGui.IsItemHovered()
                && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                AddAtViewportCenter(type);
            }
        }

        private void AddCompositeAtCenter(string controlName)
        {
            if (_app.TryAddCompositeToActiveCompositeEditor(controlName)) return;
            Microsoft.Xna.Framework.Vector2? design = ViewportCenterDesign();
            if (!design.HasValue) return;
            _app.AddGuiCompositeAt(controlName, design.Value);
        }

        private Microsoft.Xna.Framework.Vector2? ViewportCenterDesign()
        {
            int width = _app.ViewportTarget?.Width ?? 0;
            int height = _app.ViewportTarget?.Height ?? 0;
            if (width <= 0 || height <= 0) return null;
            return _app.GuiViewTransform.ToDesign(
                new Microsoft.Xna.Framework.Vector2(width / 2f, height / 2f));
        }
    }
}
