using System.Collections.Generic;
using StoneEngine.GUI;
using Control = StoneEngine.GUI.Control;
using TabControl = StoneEngine.GUI.Controls.TabControl;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.Gui
{
    /// <summary>
    /// TabPage 在编辑器里的“实际页面区域 / 可见性”解析。
    /// <para>
    /// 页面区域由运行时 <see cref="TabControl"/> 的页条高度决定（资产里的 x/y/w/h 只是占位），
    /// 所以叠加层/命中/对齐都要用运行时的页面矩形换算回设计坐标；未选中的页不参与绘制与拾取。
    /// </para>
    /// <para>由 <see cref="EditorApp"/> 在绑定会话时注入到 <see cref="GuiEditSession.RectOverride"/> /
    /// <see cref="GuiEditSession.VisibleOverride"/>。</para>
    /// </summary>
    public static class GuiPageLayout
    {
        /// <summary>把页面覆盖注入会话（进入 GUI 模式时）。</summary>
        public static void Bind(GuiEditSession session, EditorApp app)
        {
            session.RectOverride = node => TryGetPageRect(app, node) ?? TryGetAutoSizeRect(app, node);
            session.VisibleOverride = node => IsPageVisible(app, node);
        }

        /// <summary>
        /// 自动尺寸控件（Label/CheckBox）的真实矩形（设计坐标）：运行时按文本/字体度量，
        /// 资产宽高不参与布局；叠加层/命中/对齐都用运行时矩形，避免框与画面不一致。
        /// </summary>
        public static Rectangle? TryGetAutoSizeRect(EditorApp app, GuiNodeData node)
        {
            if (node == null || !GuiControlFactory.IsAutoSized(node.Type)) return null;
            if (!app.GuiPreview.TryGetControl(node, out Control? control) || control == null)
                return null;
            return app.GuiViewTransform.ToDesign(new Rectangle(control.AbsoluteLocation, control.Size));
        }

        /// <summary>移除页面覆盖（离开 GUI 模式时，避免闭包留住旧会话）。</summary>
        public static void Unbind(GuiEditSession session)
        {
            session.RectOverride = null;
            session.VisibleOverride = null;
        }

        /// <summary>TabPage 的实际页面矩形（设计坐标）；非 TabPage 或无运行时控件返回 null。</summary>
        public static Rectangle? TryGetPageRect(EditorApp app, GuiNodeData node)
        {
            if (node == null || !GuiControlFactory.IsTabPage(node.Type)) return null;
            if (!app.GuiPreview.TryGetControl(node, out Control? control) || control == null)
                return null;
            // 页面内容区 = TabPage 的 AbsoluteLocation + Size（运行时已含页条偏移）。
            var bounds = new Rectangle(control.AbsoluteLocation, control.Size);
            return app.GuiViewTransform.ToDesign(bounds);
        }

        /// <summary>页面是否可见（TabControl 只显示当前选中页）。</summary>
        public static bool IsPageVisible(EditorApp app, GuiNodeData node)
        {
            if (node == null || !GuiControlFactory.IsTabPage(node.Type)) return true;
            GuiEditSession? session = app.ActiveGuiSession;
            if (session?.Root == null) return true;
            GuiNodeData? tab = session.ParentOf(node);
            if (tab == null) return true;
            int pageIndex = PageIndex(tab, node);
            if (pageIndex < 0) return true;
            if (!app.GuiPreview.TryGetControl(tab, out Control? tabControl)
                || tabControl is not TabControl control)
            {
                return pageIndex == 0;
            }
            return control.SelectedIndex == pageIndex;
        }

        /// <summary>页在 TabControl 的页序列里的序号（0 基；找不到 -1）。</summary>
        public static int PageIndex(GuiNodeData tab, GuiNodeData page)
        {
            int index = 0;
            foreach (GuiNodeData child in tab.Children ?? new System.Collections.Generic.List<GuiNodeData>())
            {
                if (!GuiControlFactory.IsTabPage(child.Type)) continue;
                if (ReferenceEquals(child, page)) return index;
                index++;
            }
            return -1;
        }

        /// <summary>
        /// 页条（页标签）在设计坐标下的矩形列表（按页序）；用于视口拖拽排序与高亮。
        /// 非 TabControl / 无运行时控件返回空表。
        /// </summary>
        public static IReadOnlyList<Rectangle> TryGetPageTabRects(EditorApp app, GuiNodeData tabNode)
        {
            if (tabNode == null || !string.Equals(tabNode.Type, "TabControl", System.StringComparison.Ordinal))
                return System.Array.Empty<Rectangle>();
            if (!app.GuiPreview.TryGetControl(tabNode, out Control? control)
                || control is not TabControl tab)
            {
                return System.Array.Empty<Rectangle>();
            }
            var rects = new List<Rectangle>();
            foreach (StoneEngine.GUI.Controls.TabPage page in tab.TabPageCollection)
                rects.Add(app.GuiViewTransform.ToDesign(page.PageBounds));
            return rects;
        }
    }
}
