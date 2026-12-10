using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using Keys = Microsoft.Xna.Framework.Input.Keys;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// GUI 控件编辑模式的视口交互：命中选中、拖动改 X/Y、手柄改宽高、空白拖框多选。
    /// <para>
    /// 与场景拾取的分工：<see cref="EditorApp.GuiEditMode"/> 为真时左键<b>归控件编辑</b>
    /// （<c>EditorViewportController.PickRequested</c> 直接返回），相机平移/缩放仍然可用。
    /// </para>
    /// <para>
    /// 设计坐标 = 视口 RT 像素坐标（UI 层 1:1 铺满 RT）：屏幕 → 设计只做视口原点平移，
    /// 不做缩放，因此命中矩形与叠加层绘制的矩形天然一致。
    /// </para>
    /// </summary>
    public sealed class GuiViewportController
    {
        private enum DragMode
        {
            None,
            Move,
            Resize,
            Marquee,
            PageTab,
            /// <summary>拖动 TrackBar 滑块调值（编辑态下桌面输入被禁用，必须由编辑器接管）。</summary>
            TrackValue,
        }

        private readonly EditorApp _app;
        private readonly List<(GuiNodeData Node, GuiLayoutState Before, Rectangle StartAbs)> _items = new();
        private readonly List<GuiGuide> _guides = new();

        private DragMode _mode;
        private GuiHandleKind _handle;
        private Vector2 _startDesign;
        private Rectangle _startUnion;
        private Rectangle _marquee;
        private bool _leftPrev;
        private GuiNodeData? _hover;

        // 页条拖拽排序（TabControl 页标签）
        private GuiNodeData? _pageTabControl;
        /// <summary>页签拖拽模式：true = 滚动页条（Ctrl+拖），false = 换位重排。</summary>
        private bool _pageTabScrollMode;
        /// <summary>滚动模式下上一帧的设计坐标（增量锚点）。</summary>
        private Microsoft.Xna.Framework.Vector2 _pageScrollAnchor;

        /// <summary>正在拖值的 TrackBar（数据节点 + 运行时控件 + 起始值，收尾时入撤销栈）。</summary>
        private GuiNodeData? _trackValueNode;
        private StoneEngine.GUI.Control? _trackValueControl;
        private int _trackValueBefore;

        /// <summary>最近一帧的指针设计坐标（拖拽落点判定用）。</summary>
        private Microsoft.Xna.Framework.Vector2 _lastDesign;
        /// <summary>拖拽时命中到的目标容器（null = 不换父）。</summary>
        private GuiNodeData? _dropParent;
        /// <summary>目标容器的高亮框（叠加层绘制）。</summary>
        private Rectangle _dropFrame;
        /// <summary>本帧是否构成"换父"（目标容器 ≠ 当前父）。</summary>
        private bool _dropIsReparent;

        /// <summary>拖拽时的目标容器高亮框（空 = 不在换父）。</summary>
        public Rectangle DropTargetFrame => _dropIsReparent ? _dropFrame : Rectangle.Empty;

        /// <summary>拖拽时的目标容器名（叠加层提示用；null = 不在换父）。</summary>
        public string? DropTargetName => _dropIsReparent ? _dropParent?.Name : null;

        /// <summary>诊断：当前拖拽项数量（>1 时不换父）。</summary>
        public int DragItemCount => _items.Count;

        /// <summary>诊断：当前解析出的落点容器名（不论是否与当前父相同）。</summary>
        public string? DropResolvedName { get; private set; }
        private GuiNodeData? _pageTabPage;
        private int _pageTabUndoFrom;
        private int _pageTabTarget = -1;

        /// <summary>创建视口控制器。</summary>
        public GuiViewportController(EditorApp app) => _app = app;

        /// <summary>手柄边长（屏幕像素；设计空间里按缩放换算）。</summary>
        public const int HandleSize = GuiTreeLayout.DefaultHandleSize;

        /// <summary>手柄在设计坐标里的边长（屏幕 8px 换算回去，缩放后手感一致）。</summary>
        public int HandleSizeDesign => _app.GuiViewTransform.ToDesignLength(HandleSize);

        /// <summary>当前是否处于拖拽（移动/缩放/框选）。</summary>
        public bool IsDragging => _mode != DragMode.None;

        /// <summary>是否正在拖拽页条（TabControl 页标签排序）。</summary>
        public bool IsPageTabDragging => _mode == DragMode.PageTab;

        /// <summary>页条拖拽所属的 TabControl 节点（非拖拽时为 null）。</summary>
        public GuiNodeData? PageTabDragControl => _mode == DragMode.PageTab ? _pageTabControl : null;

        /// <summary>页条拖拽当前落点页序号（设计期页序）。</summary>
        public int PageTabTargetIndex => _pageTabTarget;

        /// <summary>当前拖拽模式名（状态栏/自检）。</summary>
        public string DragModeName => _mode switch
        {
            DragMode.Move => "移动",
            DragMode.Resize => "缩放",
            DragMode.Marquee => "框选",
            _ => "无",
        };

        /// <summary>本帧对齐参考线（吸附时非空）。</summary>
        public IReadOnlyList<GuiGuide> Guides => _guides;

        /// <summary>框选矩形（非框选时为空）。</summary>
        public Rectangle Marquee => _mode == DragMode.Marquee ? _marquee : Rectangle.Empty;

        /// <summary>鼠标悬停的控件（未拖拽时）。</summary>
        public GuiNodeData? Hover => _hover;

        /// <summary>
        /// 自检专用：暂停“按真实鼠标驱动”，由自检代码手动 Begin/Update/End。
        /// 叠加层/活预览照常绘制，用于真帧冒烟（拖动中的手柄/参考线/框选）。
        /// </summary>
        public bool SelfCheckManualInput { get; set; }

        /// <summary>当前会话（由 EditorApp 提供）。</summary>
        public GuiEditSession? Session => _app.ActiveGuiSession;

        /// <summary>每帧更新（Ticking；与相机控制器同帧，GUI 模式才真正处理）。</summary>
        public void Update()
        {
            if (SelfCheckManualInput) return;
            GuiEditSession? session = Session;
            if (session?.Root == null || _app.IsPlaying || !_app.GuiEditMode)
            {
                Reset();
                return;
            }
            if (!_app.IsInputFocused)
            {
                Cancel();
                return;
            }

            MouseState mouse = Mouse.GetState();
            var screen = new Vector2(mouse.X, mouse.Y);
            bool left = mouse.LeftButton == ButtonState.Pressed;

            if (_mode == DragMode.None)
            {
                bool overViewport = _app.IsMouseOverViewport;
                Vector2? design = overViewport ? DesignAtScreen(screen) : null;
                _hover = design.HasValue
                    ? GuiTreeLayout.HitTest(session.Root, design.Value, session.RectOverride, session.VisibleOverride)
                    : null;
                if (_hover != null && StoneEngine.GUI.GuiControlFactory.IsNonVisual(_hover.Type)) _hover = null;
                if (left && !_leftPrev && design.HasValue)
                    BeginInteraction(design.Value, CtrlDown());
            }
            else
            {
                Vector2 current = DesignAtScreen(screen) ?? DesignAtScreenUnclamped(screen);
                UpdateInteraction(current);
                if (!left) EndInteraction(current);
            }

            _leftPrev = left;
        }

        /// <summary>屏幕（窗口）坐标 → 设计坐标；在视口外返回 null。</summary>
        private Vector2? DesignAtScreen(Vector2 screen)
        {
            Vector2? local = _app.ScreenToViewportLocal(screen);
            return local.HasValue ? _app.GuiViewTransform.ToDesign(local.Value) : null;
        }

        /// <summary>屏幕 → 设计坐标（不裁剪：拖拽中鼠标移出视口仍外插）。</summary>
        private Vector2 DesignAtScreenUnclamped(Vector2 screen)
            => _app.GuiViewTransform.ToDesign(_app.ScreenToViewportLocalUnclamped(screen));

        /// <summary>左键按下：手柄 → 缩放；控件 → 选中并移动；空白 → 框选。</summary>
        public bool BeginInteraction(Vector2 design, bool ctrl = false)
        {
            GuiEditSession? session = Session;
            if (session?.Root == null || !session.IsLoaded) return false;

            // ⓪ 页条：在 TabControl 的页标签上按下 → 选中该页并进入页条拖拽排序
            if (TryBeginPageTab(session, design, ctrl)) return true;

            // ① 先看手柄：单选 = 控件自己的框；多选 = 选中集外接框（整体缩放）
            //    TabPage 的位置/尺寸由 TabControl 决定，不提供手柄。
            GuiNodeData? primary = session.Primary;
            if (primary != null && session.Selection.Count >= 1
                && !StoneEngine.GUI.GuiControlFactory.IsNonVisual(primary.Type)
                && !StoneEngine.GUI.GuiControlFactory.IsTabPage(primary.Type)
                && !session.Selection.Any(n => session.IsRoot(n))
                && !(session.Selection.Count == 1 && StoneEngine.GUI.GuiControlFactory.IsAutoSized(primary.Type)))
            {
                Rectangle rect = session.Selection.Count == 1
                    ? session.AbsoluteRectOf(primary)
                    : UnionRects(session, session.Selection);
                GuiHandleKind handle = GuiTreeLayout.HandleAt(rect, design, HandleSizeDesign);
                if (handle != GuiHandleKind.None)
                {
                    _mode = DragMode.Resize;
                    _handle = handle;
                    _startDesign = design;
                    _startUnion = rect;
                    _items.Clear();
                    foreach (GuiNodeData node in session.Selection)
                    {
                        if (StoneEngine.GUI.GuiControlFactory.IsTabPage(node.Type)) continue;
                        _items.Add((node, new GuiLayoutState(node), session.AbsoluteRectOf(node)));
                    }
                    _guides.Clear();
                    return true;
                }
            }

            // ①' ComboBox 下拉优先：展开的下拉列表覆盖其它控件，点条目/点空白都要先走它
            if (TryHandleComboBoxDropDown(session, design)) return true;

            // ② 命中控件（TabControl 的页内容按运行时页面区域命中）
            GuiNodeData? hit = GuiTreeLayout.HitTest(session.Root, design, session.RectOverride, session.VisibleOverride);
            if (hit != null && StoneEngine.GUI.GuiControlFactory.IsNonVisual(hit.Type)) hit = null;
            if (ctrl && hit != null)
            {
                session.Select(hit, additive: true);
                return true;
            }
            if (hit != null)
            {
                if (!session.IsSelected(hit)) session.Select(hit);
                // TabPage 自身不可拖动（位置由 TabControl 决定），点选中即可。
                if (StoneEngine.GUI.GuiControlFactory.IsTabPage(hit.Type)) return true;
                // 根面板固定：可选中（属性面板显示固定语义），但不可拖动/缩放。
                if (session.IsRoot(hit)) return true;
                // ComboBox：只有**右侧下拉按钮**才展开；点主体只是选中（与原生控件一致）。
                if (_app.GuiPreview.TryGetControl(hit, out StoneEngine.GUI.Control? comboLive)
                    && comboLive is StoneEngine.GUI.Controls.ComboBox comboBox)
                {
                    session.Select(hit);
                    bool onDropButton = comboBox.DropButtonContains(ToTargetPoint(design));
                    if (onDropButton)
                    {
                        comboBox.SetDropDownOpen(true);
                        session.Notify(GuiChangeKind.Properties, markDirty: false, "展开下拉列表");
                    }
                    else
                    {
                        comboBox.SetDropDownOpen(false);
                        session.Notify(GuiChangeKind.Properties, markDirty: false, "已选中下拉框");
                    }
                    return true;
                }
                // TrackBar 共存方案：**Alt + 拖 = 调值**，普通拖 = 移动控件。
                // （直接抢占左键拖会让控件完全没法移动；Alt 是绘图/设计软件里"改值"的通用修饰键。）
                if (_app.GuiPreview.TryGetControl(hit, out StoneEngine.GUI.Control? liveHit)
                    && liveHit is StoneEngine.GUI.Controls.TrackBar trackBar
                    && AltDown()
                    && trackBar.HitTestValueArea(ToTargetPoint(design)))
                {
                    _trackValueNode = hit;
                    _trackValueControl = trackBar;
                    _trackValueBefore = trackBar.Value;
                    _startDesign = design;
                    _mode = DragMode.TrackValue;
                    ApplyTrackValue(design);
                    return true;
                }
                BeginMove(design);
                return true;
            }

            // ③ 空白处：框选（Ctrl 按住时追加到已有选中，松手那一帧再判定）
            if (!ctrl) session.ClearSelection();
            _mode = DragMode.Marquee;
            _startDesign = design;
            _marquee = new Rectangle((int)design.X, (int)design.Y, 0, 0);
            return true;
        }

        private void BeginMove(Vector2 design)
        {
            GuiEditSession? session = Session;
            if (session?.Root == null) return;
            _mode = DragMode.Move;
            _startDesign = design;
            _guides.Clear();
            _items.Clear();
            foreach (GuiNodeData node in session.Selection)
            {
                if (StoneEngine.GUI.GuiControlFactory.IsNonVisual(node.Type)) continue; // 提示层不参与工作区拖拽
                if (StoneEngine.GUI.GuiControlFactory.IsTabPage(node.Type)) continue; // 页面不可拖动
                if (session.IsRoot(node)) continue;                                    // 根面板固定
                _items.Add((node, new GuiLayoutState(node), session.AbsoluteRectOf(node)));
            }
            if (_items.Count == 0)
            {
                _mode = DragMode.None;
                return;
            }
            _startUnion = UnionRects(session, _items.Select(i => i.Node));
        }

        /// <summary>拖拽中：移动/缩放/框选（带吸附与参考线）。</summary>
        public void UpdateInteraction(Vector2 design)
        {
            GuiEditSession? session = Session;
            if (session?.Root == null) return;
            Vector2 delta = design - _startDesign;

            switch (_mode)
            {
                case DragMode.Move:
                    _lastDesign = design;
                    UpdateMove(session, delta);
                    UpdateDropTarget(session);
                    break;
                case DragMode.Resize:
                    UpdateResize(session, delta);
                    break;
                case DragMode.Marquee:
                    _marquee = GuiTreeLayout.Normalize(_startDesign, design);
                    break;
                case DragMode.PageTab:
                    UpdatePageTab(session, design);
                    break;
                case DragMode.TrackValue:
                    ApplyTrackValue(design);
                    break;
            }
        }

        /// <summary>页条拖拽：按落点页标签换位（数据层实时重排，松手时入一条撤销命令）。</summary>
        private void UpdatePageTab(GuiEditSession session, Vector2 design)
        {
            if (_pageTabControl == null || _pageTabPage == null) return;
            // ★ 滚动模式（Ctrl + 拖页签）：只平移页条、不改页顺序。
            //   页数多到超出工作区时，这是编辑态"翻到后面的页去调内容"的唯一手段。
            if (_pageTabScrollMode)
            {
                if (_app.GuiPreview.TryGetControl(_pageTabControl, out StoneEngine.GUI.Control? scrollControl)
                    && scrollControl is StoneEngine.GUI.Controls.TabControl scrollTab)
                {
                    scrollTab.ScrollPages(
                        (int)(design.X - _pageScrollAnchor.X),
                        (int)(design.Y - _pageScrollAnchor.Y));
                }
                _pageScrollAnchor = design;
                return;
            }
            // ★ 拖动阈值：按下时的 1~2px 抖动不应重排页顺序（否则"点一下页签"就变成换位）。
            if (Microsoft.Xna.Framework.Vector2.Distance(design, _startDesign) < 4f) return;
            IReadOnlyList<Rectangle> tabRects = GuiPageLayout.TryGetPageTabRects(_app, _pageTabControl);
            if (tabRects.Count == 0) return;
            // ★ 按页条方向取轴：垂直页签只有 Y 不同，用 X 判定会让目标恒为第 0 页
            //   （用户报障"选任何页都和首页交换"就是这么来的）。
            bool vertical = _app.GuiPreview.TryGetControl(_pageTabControl, out StoneEngine.GUI.Control? tabControl)
                            && tabControl is StoneEngine.GUI.Controls.TabControl tc
                            && tc.Orientation == StoneEngine.GUI.TabOrientation.Vertical;
            int pos = (int)(vertical ? design.Y : design.X);
            int target = -1;
            for (int i = 0; i < tabRects.Count; i++)
            {
                int lo = vertical ? tabRects[i].Top : tabRects[i].Left;
                int hi = vertical ? tabRects[i].Bottom : tabRects[i].Right;
                if (pos >= lo && pos <= hi)
                {
                    target = i;
                    break;
                }
            }
            if (target < 0)
            {
                int first = vertical ? tabRects[0].Top : tabRects[0].Left;
                target = pos < first ? 0 : tabRects.Count - 1;
            }
            _pageTabTarget = target;
            int current = _pageTabControl.Children.IndexOf(_pageTabPage);
            if (current < 0 || target == current) return;
            _pageTabControl.Children.RemoveAt(current);
            _pageTabControl.Children.Insert(target, _pageTabPage);
            // 让预览停留在被拖的那一页
            GuiPropertyDef? selectedDef = GuiPropertySchema.Find("TabControl", "selectedIndex");
            if (selectedDef != null)
                GuiPropertySchema.SetValue(_pageTabControl, selectedDef, target.ToString());
            session.Notify(GuiChangeKind.Structure, true, $"页顺序：{target + 1}/{tabRects.Count}");
        }

        /// <summary>页条按下：选中页 + 记住拖拽起点；返回是否已进入页条拖拽。</summary>
        private bool TryBeginPageTab(GuiEditSession session, Vector2 design, bool scrollMode = false)
        {
            var point = new Microsoft.Xna.Framework.Point((int)design.X, (int)design.Y);
            foreach (GuiLayoutEntry entry in session.FlattenEntries())
            {
                if (!entry.Visible || !string.Equals(entry.Node.Type, "TabControl", StringComparison.Ordinal))
                    continue;
                if (!entry.Rect.Contains(point)) continue;
                IReadOnlyList<Rectangle> tabRects = GuiPageLayout.TryGetPageTabRects(_app, entry.Node);
                for (int i = 0; i < tabRects.Count; i++)
                {
                    if (!tabRects[i].Contains(point)) continue;
                    GuiNodeData? page = entry.Node.Children
                        .Where(c => GuiControlFactory.IsTabPage(c.Type)).ElementAtOrDefault(i);
                    if (page == null) return false;
                    session.Select(page);
                    SelectTabPage(entry.Node, i);
                    _pageTabControl = entry.Node;
                    _pageTabPage = page;
                    _pageTabUndoFrom = i;
                    _pageTabTarget = i;
                    _pageTabScrollMode = scrollMode;
                    _pageScrollAnchor = design;
                    _startDesign = design;
                    _mode = DragMode.PageTab;
                    _guides.Clear();
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 滚轮：指针在页条上时滚动页条（页少/不可滚时直接切页）。
        /// 由编辑器视口在 GUI 编辑模式下优先调用；返回 true 表示已消费（不应再缩放视口）。
        /// </summary>
        public bool HandleWheel(Microsoft.Xna.Framework.Vector2 design, int wheel)
        {
            GuiEditSession? session = Session;
            if (session?.Root == null || wheel == 0) return false;
            var point = new Microsoft.Xna.Framework.Point((int)design.X, (int)design.Y);
            foreach (GuiLayoutEntry entry in session.FlattenEntries())
            {
                if (!entry.Visible) continue;
                if (!string.Equals(entry.Node.Type, "TabControl", StringComparison.Ordinal)) continue;
                if (!entry.Rect.Contains(point)) continue;
                IReadOnlyList<Rectangle> tabRects = GuiPageLayout.TryGetPageTabRects(_app, entry.Node);
                bool onStrip = false;
                for (int i = 0; i < tabRects.Count; i++)
                {
                    if (!tabRects[i].Contains(point)) continue;
                    onStrip = true;
                    break;
                }
                if (!onStrip) continue;
                if (!_app.GuiPreview.TryGetControl(entry.Node, out StoneEngine.GUI.Control? control)
                    || control is not StoneEngine.GUI.Controls.TabControl tab)
                    return false;
                bool vertical = tab.Orientation == StoneEngine.GUI.TabOrientation.Vertical;
                // 原生语义：滚轮向上 ⇒ 内容向下走、露出**前面**的页（PageLocation 增大）；
                // 向下 ⇒ 看后面的页。此前写成反向，用户实测"和原生控件相反"。
                int step = wheel > 0 ? 40 : -40;
                if (tab.CanScrollPages)
                {
                    tab.ScrollPages(vertical ? 0 : step, vertical ? step : 0);
                    return true;
                }
                // 页太少（页条装得下）→ 滚轮直接翻页，省得去找页签
                int pageCount = entry.Node.Children?.Count(c => GuiControlFactory.IsTabPage(c.Type)) ?? 0;
                if (pageCount <= 1) return true;
                int current = tab.SelectedIndex;
                int next = Math.Clamp(current + (wheel > 0 ? -1 : 1), 0, pageCount - 1);
                if (next != current) SelectTabPage(entry.Node, next);
                return true;
            }
            return false;
        }

        /// <summary>切换 TabControl 的当前页（资产属性 selectedIndex，可撤销）。</summary>
        private void SelectTabPage(GuiNodeData tab, int index)
        {
            GuiPropertyDef? def = GuiPropertySchema.Find("TabControl", "selectedIndex");
            if (def == null) return;
            string next = index.ToString();
            string before = GuiPropertySchema.GetValue(tab, def);
            if (string.Equals(before, next, StringComparison.Ordinal)) return;
            GuiPropertySchema.SetValue(tab, def, next);
            Session?.Commands.Push(new GuiValueCommand<string>("切换页", before, next,
                v => GuiPropertySchema.SetValue(tab, def, v)));
            Session?.Notify(GuiChangeKind.Properties, true, "当前页：" + (index + 1));
        }

        private void UpdateMove(GuiEditSession session, Vector2 delta)
        {
            if (_items.Count == 0) return;
            Rectangle proposed = GuiTreeLayout.ApplyMove(_startUnion, delta);
            // 不按父容器四边钳制：允许向右/下/左溢出，才能测试 AutoScroll/裁剪。
            Rectangle snapped = GuiTreeLayout.SnapRect(proposed, SnapTargets(session, _items.Select(i => i.Node)),
                Rectangle.Empty, _app.Flags.GuiSnapStep, _app.Flags.GuiSnapEnabled,
                GuiTreeLayout.DefaultSnapThreshold, out List<GuiGuide> guides);
            _guides.Clear();
            _guides.AddRange(guides);

            int dx = snapped.X - _startUnion.X;
            int dy = snapped.Y - _startUnion.Y;
            int minTop = ParentWorkAreaTop(session, _items[0].Node);
            if (minTop != int.MinValue && _startUnion.Y + dy < minTop)
                dy += minTop - (_startUnion.Y + dy);
            bool changed = false;
            foreach (var item in _items)
            {
                int x = item.Before.X + dx;
                int y = item.Before.Y + dy;
                if (item.Node.X == x && item.Node.Y == y) continue;
                item.Node.X = x;
                item.Node.Y = y;
                changed = true;
            }
            if (changed) session.NotifyLayout("移动控件…");
        }

        private void UpdateResize(GuiEditSession session, Vector2 delta)
        {
            if (_items.Count == 0) return;
            Rectangle proposed = GuiTreeLayout.ApplyResize(_startUnion, _handle, delta);
            // 单选：对齐吸附（兄弟/父容器边）；多选：只吸附网格（整体缩放的锚点没有唯一参考）
            Rectangle snapped = GuiTreeLayout.SnapResize(proposed, _handle,
                _items.Count == 1 ? SnapTargets(session, new[] { _items[0].Node }) : Array.Empty<Rectangle>(),
                _app.Flags.GuiSnapStep, _app.Flags.GuiSnapEnabled,
                GuiTreeLayout.DefaultSnapThreshold, out List<GuiGuide> guides);
            _guides.Clear();
            _guides.AddRange(guides);

            bool changed = false;
            foreach (var item in _items)
            {
                Rectangle newAbs = GuiTreeLayout.ScaleRect(item.StartAbs, _startUnion, snapped);
                Rectangle parentAbs = ParentBounds(session, item.Node);
                Rectangle local = GuiTreeLayout.ToLocal(newAbs, parentAbs);
                // 自动尺寸控件（Label/CheckBox）：只随整体缩放移动，宽高保持（运行时由文本度量决定）。
                bool autoSized = StoneEngine.GUI.GuiControlFactory.IsAutoSized(item.Node.Type);
                int width = autoSized ? item.Node.Width : Math.Max(GuiTreeLayout.MinSize, local.Width);
                int height = autoSized ? item.Node.Height : Math.Max(GuiTreeLayout.MinSize, local.Height);
                if (item.Node.X == local.X && item.Node.Y == local.Y
                    && item.Node.Width == width && item.Node.Height == height)
                    continue;
                item.Node.X = local.X;
                item.Node.Y = local.Y;
                item.Node.Width = width;
                item.Node.Height = height;
                changed = true;
            }
            if (changed) session.NotifyLayout(_items.Count > 1 ? "缩放选中控件…" : "缩放控件…");
        }

        /// <summary>左键松开：提交撤销命令 / 完成框选。</summary>
        public void EndInteraction(Vector2 design)
        {
            GuiEditSession? session = Session;
            if (session?.Root == null)
            {
                Reset();
                return;
            }
            switch (_mode)
            {
                case DragMode.Move:
                case DragMode.Resize:
                {
                    // 拖拽越过了容器边界 → 换父（移入/移出），不再走"只改坐标"的提交。
                    if (_mode == DragMode.Move && TryCommitReparent(session)) break;
                    var changes = new List<(GuiLayoutState Before, GuiLayoutState After)>();
                    foreach (var item in _items)
                    {
                        var after = new GuiLayoutState(item.Node);
                        if (after.X == item.Before.X && after.Y == item.Before.Y
                            && after.Width == item.Before.Width && after.Height == item.Before.Height)
                            continue;
                        changes.Add((item.Before, after));
                    }
                    if (changes.Count > 0)
                    {
                        string label = _mode == DragMode.Resize
                            ? changes.Count > 1 ? $"缩放 {changes.Count} 个控件" : "缩放控件"
                            : changes.Count > 1 ? $"移动 {changes.Count} 个控件" : "移动控件";
                        session.Commands.Push(new GuiLayoutCommand(label, changes));
                        session.NotifyProperties(label);
                    }
                    break;
                }
                case DragMode.PageTab:
                {
                    if (_pageTabControl != null && _pageTabPage != null && _pageTabTarget >= 0
                        && _pageTabTarget != _pageTabUndoFrom)
                    {
                        session.Commands.Push(new GuiReorderNodeCommand("调整页顺序",
                            _pageTabControl, _pageTabPage, _pageTabUndoFrom, _pageTabTarget));
                        session.NotifyProperties($"已调整页顺序：{_pageTabTarget + 1}");
                    }
                    break;
                }
                case DragMode.TrackValue:
                {
                    if (_trackValueNode != null && _trackValueControl is StoneEngine.GUI.Controls.TrackBar trackBar
                        && trackBar.Value != _trackValueBefore)
                    {
                        StoneEngine.GUI.GuiPropertyDef? valueDef =
                            StoneEngine.GUI.GuiPropertySchema.Find("TrackBar", "value");
                        if (valueDef != null)
                        {
                            string before = _trackValueBefore.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            string after = trackBar.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            GuiNodeData node = _trackValueNode;
                            session.Commands.Push(new GuiValueCommand<string>("调整数值", before, after,
                                v => StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(
                                    node, valueDef, v, LiveControlOf(node))));
                            session.NotifyProperties($"数值：{after}");
                        }
                    }
                    break;
                }
                case DragMode.Marquee:
                {
                    Rectangle area = GuiTreeLayout.Normalize(_startDesign, design);
                    _marquee = area;
                    bool ctrl = CtrlDown();
                    var selected = ctrl ? new List<GuiNodeData>(session.Selection) : new List<GuiNodeData>();
                    if (area.Width > 0 && area.Height > 0)
                    {
                        foreach (GuiLayoutEntry entry in GuiTreeLayout.Flatten(session.Root,
                                     session.RectOverride, session.VisibleOverride))
                        {
                            if (entry.Depth == 0 || !entry.Visible) continue;
                            if (StoneEngine.GUI.GuiControlFactory.IsNonVisual(entry.Node.Type)) continue;
                            if (!GuiTreeLayout.Intersects(entry.Rect, area)) continue;
                            if (!selected.Any(n => ReferenceEquals(n, entry.Node))) selected.Add(entry.Node);
                        }
                    }
                    if (selected.Count > 0 || !ctrl) session.SetSelection(selected);
                    break;
                }
            }
            Reset();
        }

        /// <summary>
        /// 松手时提交"换父"：把控件从旧容器移到目标容器，并换算成新容器的局部坐标（视觉位置不变）。
        /// 目标容器为空/与当前父相同则返回 false，交回原来的"只改坐标"提交。
        /// </summary>
        private bool TryCommitReparent(GuiEditSession session)
        {
            if (!_dropIsReparent || _dropParent == null || _items.Count != 1)
                return false;
            GuiNodeData node = _items[0].Node;
            GuiNodeData? fromParent = session.ParentOf(node);
            if (fromParent == null || ReferenceEquals(fromParent, _dropParent))
                return false;
            if (fromParent.Children == null) return false;
            int fromIndex = fromParent.Children.IndexOf(node);
            if (fromIndex < 0) return false;

            GuiNodeData toParent = _dropParent;
            Rectangle nodeAbs = session.AbsoluteRectOf(node);
            Microsoft.Xna.Framework.Point origin = ParentContentOrigin(session, toParent);
            var newPos = new Microsoft.Xna.Framework.Point(nodeAbs.X - origin.X, nodeAbs.Y - origin.Y);
            int toIndex = toParent.Children?.Count ?? 0;
            var beforePos = new Microsoft.Xna.Framework.Point(_items[0].Before.X, _items[0].Before.Y);

            // ★ 必须用 Execute（先 Do 再入栈）：Push 只入栈、不重放 Do。
            //   换父这种"命令本身是唯一执行入口"的场景用 Push 等于什么都没做（用户报障的根因）。
            session.Commands.Execute(new GuiReparentNodeCommand(
                $"移动到「{toParent.Name}」", node, fromParent, fromIndex, beforePos,
                toParent, toIndex, newPos));
            session.Notify(GuiChangeKind.Structure, true,
                $"已移入「{toParent.Name}」：({newPos.X},{newPos.Y})");
            return true;
        }

        /// <summary>放弃当前拖拽（失焦/切模式/退出 GUI 模式）。</summary>
        public void Cancel()
        {
            if (_mode is DragMode.Move or DragMode.Resize) RevertDrag();
            Reset();
        }

        private void RevertDrag()
        {
            foreach (var item in _items) item.Before.Apply();
            Session?.Notify(GuiChangeKind.Properties, markDirty: false);
        }

        /// <summary>清空交互状态（不还原已改的布局）。</summary>
        public void Reset()
        {
            _mode = DragMode.None;
            _handle = GuiHandleKind.None;
            _items.Clear();
            _guides.Clear();
            _marquee = Rectangle.Empty;
            _hover = null;
            _leftPrev = false;
            _pageTabControl = null;
            _pageTabPage = null;
            _pageTabTarget = -1;
            _pageTabUndoFrom = 0;
            _pageTabScrollMode = false;
            _dropParent = null;
            _dropFrame = Rectangle.Empty;
            _dropIsReparent = false;
            _trackValueNode = null;
            _trackValueControl = null;
        }

        /// <summary>选中集的外接矩形（绝对设计坐标）。</summary>
        private static Rectangle UnionRects(GuiEditSession session, IEnumerable<GuiNodeData> nodes)
        {
            bool first = true;
            int left = 0, top = 0, right = 0, bottom = 0;
            foreach (GuiNodeData node in nodes)
            {
                Rectangle rect = session.AbsoluteRectOf(node);
                if (first)
                {
                    left = rect.Left; top = rect.Top; right = rect.Right; bottom = rect.Bottom;
                    first = false;
                    continue;
                }
                left = Math.Min(left, rect.Left);
                top = Math.Min(top, rect.Top);
                right = Math.Max(right, rect.Right);
                bottom = Math.Max(bottom, rect.Bottom);
            }
            return first ? Rectangle.Empty : new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        /// <summary>吸附参考：被拖控件同级的兄弟 + 父容器矩形。</summary>
        private static List<Rectangle> SnapTargets(GuiEditSession session, IEnumerable<GuiNodeData> moving)
        {
            var targets = new List<Rectangle>();
            if (session.Root == null) return targets;
            var movingSet = new HashSet<GuiNodeData>(moving);
            var parents = new HashSet<GuiNodeData>();
            foreach (GuiNodeData node in movingSet)
            {
                GuiNodeData? parent = session.ParentOf(node);
                if (parent != null) parents.Add(parent);
            }
            if (parents.Count == 0) return targets;

            var seen = new HashSet<GuiNodeData>();
            foreach (GuiNodeData parent in parents)
            {
                Rectangle parentRect = session.AbsoluteRectOf(parent);
                targets.Add(parentRect);
                foreach (GuiNodeData sibling in parent.Children)
                {
                    if (StoneEngine.GUI.GuiControlFactory.IsNonVisual(sibling.Type)) continue;
                    if (movingSet.Contains(sibling) || !seen.Add(sibling)) continue;
                    targets.Add(session.AbsoluteRectOf(sibling));
                }
            }
            return targets;
        }

        /// <summary>
        /// ComboBox 下拉优先处理：点条目 = 选中并收起（入撤销栈）；点下拉外 = 收起；
        /// 下拉内的其它位置消费掉，避免穿透到下面的控件（下拉列表视觉上在最上层）。
        /// </summary>
        private bool TryHandleComboBoxDropDown(GuiEditSession session, Microsoft.Xna.Framework.Vector2 design)
        {
            if (session.Root == null) return false;
            Microsoft.Xna.Framework.Point point = ToTargetPoint(design);
            foreach (StoneEngine.GUI.GuiLayoutEntry entry in session.FlattenEntries())
            {
                if (!string.Equals(entry.Node.Type, "ComboBox", StringComparison.Ordinal)) continue;
                if (!_app.GuiPreview.TryGetControl(entry.Node, out StoneEngine.GUI.Control? control)
                    || control is not StoneEngine.GUI.Controls.ComboBox combo) continue;
                if (!combo.IsDropDownOpen) continue;
                bool inBody = combo.Bounds.Contains(point);
                bool inList = combo.DropDownArea.Contains(point);
                if (!inBody && !inList)
                {
                    // 点在下拉之外：收起，但**不消费**——落点继续参与选中/框选
                    combo.SetDropDownOpen(false);
                    session.Notify(GuiChangeKind.Properties, markDirty: false);
                    continue;
                }
                int index = combo.HitTestDropDownItem(point);
                if (index >= 0)
                {
                    int before = combo.SelectedIndex;
                    StoneEngine.GUI.GuiPropertyDef? selectedDef =
                        StoneEngine.GUI.GuiPropertySchema.Find("ComboBox", "selectedIndex");
                    combo.CommitDropDownSelection(index);
                    if (selectedDef != null)
                    {
                        StoneEngine.GUI.GuiPropertySchema.SetValue(entry.Node, selectedDef,
                            index.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (before != index)
                        {
                            GuiNodeData node = entry.Node;
                            session.Commands.Push(new GuiValueCommand<string>("选择列表项",
                                before.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                v => StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(
                                    node, selectedDef, v, LiveControlOf(node))));
                        }
                    }
                    session.Select(entry.Node);
                    session.NotifyProperties($"选中第 {index + 1} 项");
                    return true;
                }
                if (inBody)
                {
                    combo.SetDropDownOpen(false);
                    session.Notify(GuiChangeKind.Properties, markDirty: false, "收起下拉列表");
                    return true;
                }
                return true;   // 下拉区域内但没命中项：消费，避免穿透
            }
            return false;
        }

        /// <summary>
        /// 设计坐标 → 视口目标像素坐标。
        /// **所有与运行时控件矩形（Bounds/DropBounds/轨道）的比较都必须先过这一层**：
        /// 控件按 GuiDesignTransform 缩放到目标像素，而编辑器交互拿到的是设计坐标，
        /// 直接比较会永远不命中（悬停色不亮、下拉项点不中）。
        /// </summary>
        private Microsoft.Xna.Framework.Point ToTargetPoint(Microsoft.Xna.Framework.Vector2 design)
        {
            Microsoft.Xna.Framework.Vector2 target = _app.GuiViewTransform.ToTarget(design);
            return new Microsoft.Xna.Framework.Point((int)target.X, (int)target.Y);
        }

        /// <summary>取节点对应的运行时控件（属性写回用）。</summary>
        private StoneEngine.GUI.Control? LiveControlOf(GuiNodeData node)
            => _app.GuiPreview.TryGetControl(node, out StoneEngine.GUI.Control? control) ? control : null;

        /// <summary>按指针位置把 TrackBar 拨到对应数值，并同步资产里的 value。</summary>
        private void ApplyTrackValue(Microsoft.Xna.Framework.Vector2 design)
        {
            if (_trackValueNode == null || _trackValueControl is not StoneEngine.GUI.Controls.TrackBar trackBar) return;
            if (!trackBar.TrySetValueFromAbsolutePoint(ToTargetPoint(design), out int value)) return;
            if (value == trackBar.Value) return;
            trackBar.Value = value;   // setter 内部做 clamp + 刻度吸附
            StoneEngine.GUI.GuiPropertyDef? valueDef = StoneEngine.GUI.GuiPropertySchema.Find("TrackBar", "value");
            if (valueDef != null)
                StoneEngine.GUI.GuiPropertySchema.SetValue(_trackValueNode, valueDef,
                    trackBar.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Session?.NotifyLayout("调整数值…");
        }

        /// <summary>父容器工作区顶部的设计坐标；GameForm 为标题栏底部，普通容器为父矩形顶部。</summary>
        private int ParentWorkAreaTop(GuiEditSession session, GuiNodeData node)
        {
            GuiNodeData? parent = session.ParentOf(node);
            if (parent == null) return int.MinValue;
            if (_app.GuiPreview.TryGetControl(parent, out StoneEngine.GUI.Control? live)
                && live is StoneEngine.GUI.GameForm form)
            {
                // live 控件在视口目标像素空间；转回设计坐标，避免缩放/居中偏移。
                Microsoft.Xna.Framework.Vector2 design = _app.GuiViewTransform.ToDesign(
                    new Microsoft.Xna.Framework.Vector2(0f, form.ContentBounds.Top));
                return (int)MathF.Round(design.Y);
            }
            return session.AbsoluteRectOf(parent).Top;
        }

        /// <summary>
        /// 拖拽落点 → 目标容器。判定顺序与绘制顺序严格相反（最上层优先），因此天然满足
        /// "容器被前序控件遮挡时不能落入"：落点若被更上层的控件/其子控件盖住，命中的就是那一层，
        /// 目标容器取它的容器祖先，而不是被盖住的那个容器。
        /// </summary>
        private void UpdateDropTarget(GuiEditSession session)
        {
            _dropParent = null;
            _dropFrame = Rectangle.Empty;
            _dropIsReparent = false;
            if (_items.Count != 1 || session.Root == null) return;   // 多选不换父（保持原有整体移动）
            GuiNodeData node = _items[0].Node;
            GuiNodeData? currentParent = session.ParentOf(node);
            GuiNodeData? target = ResolveDropContainer(session, node);
            DropResolvedName = target?.Name;
            if (target == null || ReferenceEquals(target, currentParent)) return;
            if (ReferenceEquals(target, node) || IsDescendantOf(session, target, node)) return;
            _dropParent = target;
            _dropFrame = session.AbsoluteRectOf(target);
            _dropIsReparent = true;
        }

        /// <summary>按当前指针位置解析目标容器；空白处返回根容器。</summary>
        private GuiNodeData? ResolveDropContainer(GuiEditSession session, GuiNodeData dragging)
        {
            if (session.Root == null) return null;
            var point = new Microsoft.Xna.Framework.Point(
                (int)MathF.Floor(_lastDesign.X), (int)MathF.Floor(_lastDesign.Y));
            return ResolveDropContainerCore(session.FlattenEntries(), point,
                session.ParentOf, session.Root, dragging);
        }

        /// <summary>
        /// 换父目标解析的**纯函数核心**（自检可直接调用）：按绘制顺序倒序命中，
        /// 再沿父链找可承载的容器；被拖节点自身/其子树不算（防环），TabControl 落到当前页。
        /// </summary>
        internal static GuiNodeData? ResolveDropContainerCore(
            IReadOnlyList<GuiLayoutEntry> entries, Microsoft.Xna.Framework.Point point,
            Func<GuiNodeData, GuiNodeData?> parentOf, GuiNodeData? root, GuiNodeData? dragging)
        {
            List<GuiNodeData> draggingSet = dragging == null
                ? new List<GuiNodeData>()
                : new List<GuiNodeData> { dragging };
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                GuiLayoutEntry entry = entries[i];
                if (!entry.Visible) continue;
                if (StoneEngine.GUI.GuiControlFactory.IsNonVisual(entry.Node.Type)) continue;
                if (!entry.Rect.Contains(point)) continue;
                // 命中正在拖的控件（或它的子控件）⇒ 这一层不参与，继续找下层
                if (dragging != null && (ReferenceEquals(entry.Node, dragging)
                                         || IsUnder(entry.Node, draggingSet, parentOf))) continue;
                for (GuiNodeData? ancestor = entry.Node; ancestor != null; ancestor = parentOf(ancestor))
                {
                    if (ReferenceEquals(ancestor, root)) break;
                    if (dragging != null
                        && (ReferenceEquals(ancestor, dragging) || IsUnder(ancestor, draggingSet, parentOf))) break;
                    if (StoneEngine.GUI.GuiControlFactory.IsContainer(ancestor.Type)) return ancestor;
                    // TabControl 本身不能挂普通控件：落到它当前页
                    if (string.Equals(ancestor.Type, "TabControl", StringComparison.Ordinal))
                        return CurrentTabPage(ancestor);
                }
                // 命中的是根的直接子控件但其祖先链没找到容器 ⇒ 归根
                return root;
            }
            return root;
        }

        /// <summary>node 是否挂在 pinned 集合的任何成员之下（含成员本身）。</summary>
        private static bool IsUnder(GuiNodeData node, List<GuiNodeData> pinned,
            Func<GuiNodeData, GuiNodeData?> parentOf)
        {
            for (GuiNodeData? p = node; p != null; p = parentOf(p))
            {
                foreach (GuiNodeData pin in pinned)
                {
                    if (ReferenceEquals(p, pin)) return true;
                }
            }
            return false;
        }

        /// <summary>TabControl 的当前页（没有页返回 null）。</summary>
        private static GuiNodeData? CurrentTabPage(GuiNodeData tabControl)
        {
            if (tabControl.Children == null) return null;
            List<GuiNodeData> pages = tabControl.Children
                .Where(c => StoneEngine.GUI.GuiControlFactory.IsTabPage(c.Type)).ToList();
            if (pages.Count == 0) return null;
            StoneEngine.GUI.GuiPropertyDef? def = StoneEngine.GUI.GuiPropertySchema.Find("TabControl", "selectedIndex");
            int index = def == null ? 0 : StoneEngine.GUI.GuiPropertySchema.ParseInt(
                StoneEngine.GUI.GuiPropertySchema.GetValue(tabControl, def));
            return pages[Math.Clamp(index, 0, pages.Count - 1)];
        }

        /// <summary>node 是否是 candidate 的后代（含多重嵌套）。</summary>
        private static bool IsDescendantOf(GuiEditSession session, GuiNodeData node, GuiNodeData candidate)
        {
            for (GuiNodeData? p = session.ParentOf(node); p != null; p = session.ParentOf(p))
            {
                if (ReferenceEquals(p, candidate)) return true;
            }
            return false;
        }

        /// <summary>目标容器的内容区左上（GameForm 要跳过标题栏，其余 = 绝对左上）。</summary>
        private Microsoft.Xna.Framework.Point ParentContentOrigin(GuiEditSession session, GuiNodeData parent)
        {
            if (_app.GuiPreview.TryGetControl(parent, out StoneEngine.GUI.Control? live)
                && live is StoneEngine.GUI.GameForm form)
            {
                Microsoft.Xna.Framework.Vector2 design = _app.GuiViewTransform.ToDesign(
                    new Microsoft.Xna.Framework.Vector2(0f, form.ContentBounds.Top));
                return new Microsoft.Xna.Framework.Point(
                    session.AbsoluteRectOf(parent).X, (int)MathF.Round(design.Y));
            }
            return session.AbsoluteRectOf(parent).Location;
        }

        /// <summary>控件的可落点区域（父容器绝对矩形；根用设计框）。</summary>
        private static Rectangle ParentBounds(GuiEditSession session, GuiNodeData node)
        {
            if (ReferenceEquals(node, session.Root)) return GuiTreeLayout.DesignFrame(session.Asset);
            GuiNodeData? parent = session.ParentOf(node);
            return parent == null ? Rectangle.Empty : session.AbsoluteRectOf(parent);
        }

        private static bool CtrlDown()
        {
            KeyboardState state = Keyboard.GetState();
            return state.IsKeyDown(Keys.LeftControl) || state.IsKeyDown(Keys.RightControl);
        }

        /// <summary>Alt 是否按下（TrackBar 的"改值"修饰键）。</summary>
        private static bool AltDown()
        {
            KeyboardState state = Keyboard.GetState();
            return state.IsKeyDown(Keys.LeftAlt) || state.IsKeyDown(Keys.RightAlt);
        }
    }
}
