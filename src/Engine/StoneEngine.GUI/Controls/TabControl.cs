using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 选项卡控件（WinForms TabControl 风格）：一组可切换的标签页（<see cref="TabPage"/>），
    /// 支持水平/垂直排列、页条拖动、滚轮滚动、自动回卷。每个页是一个 <see cref="TabPage"/>（Panel 子类），
    /// 页内可自由放置子控件；切换页时仅选中页参与更新/绘制。
    /// </summary>
    public partial class TabControl : Control, ITextControl
    {
        /// <summary>鼠标按下瞬间指针是否位于某个 TabPage 上（拖动资格）。</summary>
        protected bool _dragPointerOnPage = false;
        /// <summary>本次按住期间是否已产生位移（用于抑制随后的点击切换）。</summary>
        protected bool _dragMoved = false;
        /// <summary>页集合。</summary>
        protected List<TabPage> _tabPages = new List<TabPage>();
        /// <summary>当前选中页索引（-1 = 未选择）。</summary>
        protected int selectedIndex = -1;

        /// <summary>是否绘制页边框线。</summary>
        public bool PageBorder { get; set; }

        private TabOrientation _orientation = TabOrientation.Horizontal;

        /// <summary>标签排版方向。运行时切换会自动：重置拖动状态、归零页条滚动偏移、
        /// 按新方向重建各页换行数据（垂直折行/水平单行）并重排回卷到至少一页可见。</summary>
        public TabOrientation Orientation
        {
            get => _orientation;
            set
            {
                if (_orientation == value) return;
                _orientation = value;
                // 切换瞬间可能正处于拖动中：旧方向的拖动资格在新方向无意义，强制复位，
                // 否则下一帧"按住+资格"分支会带着旧方向语义继续平移页条。
                _dragPointerOnPage = false;
                _dragMoved = false;
                for (int i = 0; i < _tabPages.Count; i++)
                {
                    // 旧方向的滚动偏移对新布局无意义（水平滚过的 X 会被带进垂直布局），统一归零
                    _tabPages[i].PageLocation = Point.Zero;
                    // 垂直方向需要折行数据；水平方向 Text getter 自行剥离换行
                    _tabPages[i].UpdateLines();
                }
                UpdatePageLocation();   // 按新方向重排 + ClampPagesIntoRegion 回卷
            }
        }

        /// <summary>页条区域边界（水平：UniformPageHeight；垂直：UniformPageWidth × 控件可视高度）。
        /// 使用统一尺寸，避免因标签文本差异导致的边界/裁剪不一致。
        /// <para>★ 垂直方向的高度必须是**控件的可视高度**，不能取"所有页总高"：
        /// 取总高会让区域恒等于内容、<see cref="ClampStripDelta"/> 的夹取恒为 0
        /// （页面总高超出工作区时无法滚动），绘制裁剪也裁不到控件外（页条会画到别的控件上）。</para>
        /// </summary>
        public Rectangle TabRegionBounds
        {
            get
            {
                if (Orientation == TabOrientation.Horizontal)
                {
                    return new Rectangle(AbsoluteLocation.X, AbsoluteLocation.Y, Width, UniformPageHeight);
                }
                else if (Orientation == TabOrientation.Vertical)
                {
                    return new Rectangle(AbsoluteLocation.X, AbsoluteLocation.Y,
                        UniformPageWidth, Math.Max(1, Height));
                }
                return Rectangle.Empty;
            }
        }

        /// <summary>选中页的内容区边界（未选中页时为空）。</summary>
        public Rectangle ContentBounds => SelectedObject?.Bounds ?? Rectangle.Empty;

        /// <summary>当前选中的页（无选中时为 null）。</summary>
        public TabPage SelectedTabPage
        {
            get
            {
                if (_tabPages.Count > 0)
                {
                    return _tabPages.Where(page => page.IsSelected == true).FirstOrDefault();
                }
                return null;
            }
        }

        /// <inheritdoc/>
        public override ControlType ControlType { get; } = ControlType.ContainerControl;

        /// <summary>创建选项卡控件（默认 1024×768、水平排列）。</summary>
        /// <param name="font">页标签字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public TabControl(IFont font = null)
        {
            Font = font;
            DefaultCursor = MouseCursor.Arrow;
            Size = new Point(1024, 768);
            BorderStyle = BorderStyle.Normal;
            Orientation = TabOrientation.Horizontal;
        }

        /// <summary>按页名取页（不存在时抛异常）。</summary>
        /// <param name="name">页名。</param>
        /// <exception cref="InvalidOperationException">找不到同名页时抛出。</exception>
        public TabPage this[string name]
        {
            get
            {
                var res = _tabPages.Find(page => page.Name == name);
                if (res != null)
                {
                    return res;
                }
                throw new InvalidOperationException("The corresponding key value obtained does not exist!");
            }
        }

        /// <summary>按索引取页。</summary>
        /// <param name="index">页索引。</param>
        public TabPage this[int index]
        {
            get
            {
                var list = TabPageCollection.ToList();
                var res = list.ElementAt(index);
                if (res != null)
                {
                    return res;
                }
                return null;
            }
        }

        /// <summary>选中页变化（资产事件绑定用；赋值同值不触发）。</summary>
        public event EventHandler? SelectedIndexChanged;

        /// <summary>当前选中页索引（-1 = 未选择；赋值自动切换选中/启用状态）。</summary>
        public int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                if (value >= 0 && value < _tabPages.Count && value != selectedIndex)
                {
                    if (selectedIndex != -1 && SelectedObject != null)
                    {
                        SelectedObject.IsSelected = false;
                        SelectedObject.Enabled = false;
                    }
                    selectedIndex = value;
                    if (SelectedObject != null)
                    {
                        SelectedObject.IsSelected = true;
                        SelectedObject.Enabled = true;
                    }
                    SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        private TabPage SelectedObject => selectedIndex >= 0 && selectedIndex < _tabPages.Count ? _tabPages[selectedIndex] : null;

        /// <summary>全部页的只读枚举。</summary>
        public IEnumerable<TabPage> TabPageCollection
        {
            get
            {
                for (int i = 0; i < _tabPages.Count; i++)
                {
                    yield return _tabPages[i];
                }
            }
        }

        /// <summary>页标签字体（未显式设置时，由挂载回退解析为父容器或桌面默认字体）。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        /// <summary>选中页的标签文本（赋值时同步修改选中页文本）。</summary>
        public string Text
        {
            get
            {
                if (SelectedObject != null)
                {
                    return SelectedObject.Text;
                }
                return string.Empty;
            }
            set
            {
                if (SelectedObject != null)
                {
                    SelectedObject.Text = value;
                    UpdatePageLocation();
                }
            }
        }

        /// <summary>选中页标签文本测量尺寸（像素）。</summary>
        public Point TextSize
        {
            get
            {
                if (!string.IsNullOrEmpty(Text))
                {
                    return Font.MeasureString(Text).ToPoint();
                }
                return Point.Zero;
            }
        }

        /// <summary>
        /// 当处于垂直排列时每个选项的最大宽度（像素）。
        /// </summary>
        public int MaximumPageWidth { get; set; } = 280;

        /// <summary>
        /// 横排时所有页标签的统一高度（取所有页 PageHeight 的最大值）。
        /// 保证内容区起点对所有 TabPage 一致，避免切换页时内容区高度/裁剪错乱。
        /// </summary>
        public int UniformPageHeight
        {
            get
            {
                if (_tabPages.Count == 0) return 0;
                return _tabPages.Max(p => p.PageHeight);
            }
        }

        /// <summary>
        /// 竖排时所有页标签的统一宽度（取 MaximumPageWidth 与所有页 PageWidth 最大值中的较大者，
        /// 保证内容区起点对所有 TabPage 一致）。
        /// </summary>
        public int UniformPageWidth
        {
            get
            {
                if (_tabPages.Count == 0) return MaximumPageWidth;
                int max = _tabPages.Max(p => p.PageWidth);
                return Math.Max(MaximumPageWidth, max);
            }
        }

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {

            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;
            Point mouse = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
            // ★ 悬停判定要包含"落在我自己的页内容上"：页条上的指针通常是 TabPage（子控件）
            //   吃掉 hover，只判 HoveredControl == this 会让滚轮在标签上完全失效。
            bool pointerOverStrip = PointerOverSelf(Desktop.HoveredControl);
            if (Orientation == TabOrientation.Horizontal)
            {
                // —— 滚轮滚动（健壮性：与垂直方向对齐，clamp 语义同拖动）——
                int scrollWheelValueDelta = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
                if (scrollWheelValueDelta != 0
                    && _tabPages.Count > 0
                    && TabRegionBounds.Contains(mouse)
                    && pointerOverStrip)
                {
                    int delta = ClampStripDelta((int)(scrollWheelValueDelta * 0.2f));
                    if (delta != 0)
                    {
                        OffsetPages(delta, 0);
                        // 防止滚轮穿透到外层容器
                        Desktop.WheelConsumed = true;
                    }
                }

                // —— 拖动状态机：完全由鼠标按键状态转移驱动，不依赖 OnMouseUp 事件 ——
                // 旧实现 isDragging 仅在 OnMouseUp 中重置，事件丢失（如释放在其它控件上）时
                // 状态残留，导致之后在区域外按下左键也会拖动 TabPage。
                bool pressed = CurrentMouseState.LeftButton == ButtonState.Pressed;
                bool wasPressed = PreviousMouseState.LeftButton == ButtonState.Pressed;

                if (!pressed)
                {
                    _dragPointerOnPage = false;
                    _dragMoved = false;
                }
                else if (!wasPressed)
                {
                    // 本帧刚按下：仅当指针位于某个 TabPage 的"可见区域"上才具备拖动资格。
                    // 必须用与 TabRegionBounds 裁剪后的命中区域——Page 被拖出边界后
                    // 视觉上被 Scissor 裁掉，但 PageBounds 仍延伸到区域外，未裁剪的
                    // 命中会让区域外的鼠标也能抓起拖动。
                    _dragPointerOnPage = _tabPages.Count > 0
                        && _tabPages.Any(page => GetPageHitBounds(page).Contains(mouse));
                    _dragMoved = false;
                }
                else if (_dragPointerOnPage && _tabPages.Count > 0)
                {
                    int dx = ClampStripDelta(CurrentMouseState.Position.X - PreviousMouseState.Position.X);
                    if (dx != 0)
                    {
                        OffsetPages(dx, 0);
                        _dragMoved = true;
                    }
                }
            }
            else if (Orientation == TabOrientation.Vertical)
            {
                int scrollWheelValueDelta = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
                if (scrollWheelValueDelta != 0
                    && _tabPages.Count > 0
                    && TabRegionBounds.Contains(mouse)
                    && pointerOverStrip)
                {
                    int delta = ClampStripDelta((int)(scrollWheelValueDelta * 0.2f));
                    if (delta != 0)
                    {
                        OffsetPages(0, delta);
                        // 防止滚轮穿透到外层容器
                        Desktop.WheelConsumed = true;
                    }
                }

                // —— 拖动状态机（与水平方向对称；此前垂直只有滚轮，页条溢出时完全拖不动）——
                bool pressedV = CurrentMouseState.LeftButton == ButtonState.Pressed;
                bool wasPressedV = PreviousMouseState.LeftButton == ButtonState.Pressed;
                if (!pressedV)
                {
                    _dragPointerOnPage = false;
                    _dragMoved = false;
                }
                else if (!wasPressedV)
                {
                    _dragPointerOnPage = _tabPages.Count > 0
                        && _tabPages.Any(page => GetPageHitBounds(page).Contains(mouse));
                    _dragMoved = false;
                }
                else if (_dragPointerOnPage && _tabPages.Count > 0)
                {
                    int dy = ClampStripDelta(CurrentMouseState.Position.Y - PreviousMouseState.Position.Y);
                    if (dy != 0)
                    {
                        OffsetPages(0, dy);
                        _dragMoved = true;
                    }
                }
            }
            SelectedObject?.Update(gameTime, ref input);
        }

        /// <summary>指针的 hover 目标是否为本控件或其后代（页标签/页内容都会落在子控件上）。</summary>
        private bool PointerOverSelf(StoneEngine.GUI.Control? hovered)
        {
            for (StoneEngine.GUI.Control? c = hovered; c != null; c = c.Parent)
            {
                if (ReferenceEquals(c, this)) return true;
            }
            return false;
        }

        /// <summary>把页条平移量 clamp 到合法范围：首个页起点不越过区域起点、末个页终点不越过区域终点；
        /// 内容未溢出时返回 0（不可滚动）。水平方向作用 X，垂直方向作用 Y。
        /// </summary>
        private int ClampStripDelta(int delta)
        {
            if (_tabPages.Count == 0 || delta == 0) return 0;
            Rectangle region = TabRegionBounds;
            if (Orientation == TabOrientation.Horizontal)
            {
                int firstLeft = _tabPages[0].PageAbsoluteLocation.X;
                int lastRight = _tabPages[^1].PageBounds.Right;
                if (delta > 0)
                    return Math.Min(delta, Math.Max(0, region.Left - firstLeft));
                return Math.Max(delta, Math.Min(0, region.Right - lastRight));
            }
            else
            {
                int top = _tabPages[0].PageBounds.Top;
                int bottom = _tabPages[^1].PageBounds.Bottom;
                if (delta > 0)
                    return Math.Min(delta, Math.Max(0, region.Top - top));
                return Math.Max(delta, Math.Min(0, region.Bottom - bottom));
            }
        }

        /// <summary>整体平移所有页（PageLocation 是相对 TabControl 的偏移）。</summary>
        private void OffsetPages(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return;
            for (int i = 0; i < _tabPages.Count; i++)
            {
                _tabPages[i].PageLocation += new Point(dx, dy);
            }
        }

        /// <summary>
        /// 把页条滚动回"至少有一页可见"的位置。
        /// 删除首页/尾页或页宽变化后，剩余页可能整体处于裁剪区域外——
        /// 区域外无命中，鼠标既点不到也拖不动页条，直接卡死。
        /// 溢出时 clamp 首页起点到 [区域右缘-内容宽, 区域左缘]；未溢出时贴齐区域起点。
        /// </summary>
        private void ClampPagesIntoRegion()
        {
            if (_tabPages.Count == 0) return;
            Rectangle region = TabRegionBounds;
            if (Orientation == TabOrientation.Horizontal)
            {
                int firstLeft = _tabPages[0].PageAbsoluteLocation.X;
                int lastRight = _tabPages[^1].PageBounds.Right;
                int contentWidth = lastRight - firstLeft;
                int targetLeft = contentWidth <= region.Width
                    ? region.Left
                    : Math.Clamp(firstLeft, region.Right - contentWidth, region.Left);
                OffsetPages(targetLeft - firstLeft, 0);
            }
            else
            {
                int top = _tabPages[0].PageBounds.Top;
                int bottom = _tabPages[^1].PageBounds.Bottom;
                int contentHeight = bottom - top;
                int targetTop = contentHeight <= region.Height
                    ? region.Top
                    : Math.Clamp(top, region.Bottom - contentHeight, region.Top);
                OffsetPages(0, targetTop - top);
            }
        }

        /// <summary>TabPage 的鼠标命中区域：PageBounds 与 Tab 区域的交集。
        /// Page 被拖出边界后超出部分视觉上已被 Scissor 裁剪，
        /// 命中测试必须与视觉一致，否则区域外仍可拖动/点击。</summary>
        internal Rectangle GetPageHitBounds(TabPage page)
        {
            return Rectangle.Intersect(page.PageBounds, TabRegionBounds);
        }

        public void UpdatePageLocation()
        {
            if (Orientation == TabOrientation.Horizontal)
            {
                int x = _tabPages.Count > 0 ? _tabPages[0].PageLocation.X : 0;
                foreach (TabPage page in _tabPages)
                {
                    page.PageLocation = new Point(x, 0);
                    x += page.PageWidth;
                }
            }
            else if (Orientation == TabOrientation.Vertical)
            {
                int y = _tabPages.Count > 0 ? _tabPages[0].PageLocation.Y : 0;
                foreach (TabPage page in _tabPages)
                {
                    page.PageLocation = new Point(0, y);
                    y += page.PageHeight;
                }
            }
            // 结构变更（增删页/改名）后页条可能整体处于裁剪区域外（区域外无命中 → 拖不动 → 卡死），
            // 统一回卷到至少一页可见的位置。
            ClampPagesIntoRegion();
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            // 页条：裁剪到页条范围（PushClip 自动与祖先裁剪取交集）
            using (ctx.PushClip(TabRegionBounds))
            {
                ctx.BeginBatch();
                {
                    for (int i = 0; i < _tabPages.Count; i++)
                    {
                        _tabPages[i].RenderPage(gameTime, ctx);
                    }
                }
                ctx.EndBatch();
            }

            // 选中页内容（容器，自管批次；裁剪返回到祖先裁剪区）
            SelectedTabPage?.Render(gameTime, ctx);

            // 边框（不受裁剪影响）
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                ctx.DrawRectangle(Bounds, BorderColor);
                ctx.EndBatch();
            }
        }

        /// <summary>添加一个页（首个页自动选中）。</summary>
        /// <param name="tabPage">页实例。</param>
        public void AddTabPage(TabPage tabPage)
        {
            _tabPages.Add(tabPage);
            base.AddControl(tabPage);
            if (_tabPages.Count < 2)
            {
                SelectedIndex = 0;
            }
            tabPage.UpdateLines();
            UpdatePageLocation();
        }

        /// <summary>按文本创建并添加一个页（页名即文本）。</summary>
        /// <param name="text">页标签文本。</param>
        public void AddTabPage(string text)
        {
            AddTabPage(new TabPage(this, text) { Name = text });
        }

        /// <summary>移除指定页（至少保留一个页）。</summary>
        /// <param name="tabPage">要移除的页。</param>
        /// <exception cref="InvalidOperationException">页数 ≤ 1 时抛出。</exception>
        public void RemoveTabPage(TabPage tabPage)
        {
            if (_tabPages.Count <= 1) throw new InvalidOperationException("The option bar must have at least one option.");
            int removedIndex = _tabPages.IndexOf(tabPage);
            if (removedIndex < 0) return;

            // Deselect the page being removed
            if (SelectedObject == tabPage)
            {
                tabPage.IsSelected = false;
                tabPage.Enabled = false;
            }

            _tabPages.Remove(tabPage);
            RemoveControl(tabPage);

            // Fix up selectedIndex after removal
            if (removedIndex < selectedIndex || selectedIndex >= _tabPages.Count)
            {
                selectedIndex = Math.Clamp(selectedIndex - 1, 0, _tabPages.Count - 1);
            }

            // Select the new page at selectedIndex
            if (SelectedObject != null)
            {
                SelectedObject.IsSelected = true;
                SelectedObject.Enabled = true;
            }

            UpdatePageLocation();
        }

        /// <summary>移除控件（页数 ≤ 1 时禁止移除）。</summary>
        /// <exception cref="InvalidOperationException">页数 ≤ 1 时抛出。</exception>
        public override Control RemoveControl(Control control)
        {
            if (_tabPages.Count <= 1) throw new InvalidOperationException("The option bar must have at least one option.");
            return base.RemoveControl(control);
        }

        /// <summary>向当前选中页添加子控件。</summary>
        public override void AddControl(Control control) => SelectedObject?.AddControl(control);

        /// <summary>按像素平移页条（正 dx 向右 / 正 dy 向下；内部按可视区 clamp）。</summary>
        public void ScrollPages(int dx, int dy)
        {
            int delta = ClampStripDelta(Orientation == TabOrientation.Horizontal ? dx : dy);
            if (delta == 0) return;
            OffsetPages(Orientation == TabOrientation.Horizontal ? delta : 0,
                Orientation == TabOrientation.Vertical ? delta : 0);
        }

        /// <summary>页条是否还有可滚动余量（供宿主决定滚动条/光标提示）。</summary>
        public bool CanScrollPages => ClampStripDelta(1) != 0 || ClampStripDelta(-1) != 0;

        /// <summary>按索引选中页（越界返回 false）。</summary>
        public bool SelectPageByIndex(int index)
        {
            if (index < 0 || index >= _tabPages.Count) return false;
            SelectedIndex = index;
            return true;
        }

        /// <summary>页在页条中的索引（不存在返回 -1）。</summary>
        public int IndexOfPage(TabPage page) => page == null ? -1 : _tabPages.IndexOf(page);


        protected internal override void OnClicked(object sender, ClickEventArgs e)
        {
            // 拖动产生过位移时，本次按下不触发 TabPage 切换
            if (!_dragMoved)
            {
                for (int i = 0; i < _tabPages.Count; i++)
                {
                    if (GetPageHitBounds(_tabPages[i]).Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)))
                    {
                        SelectedIndex = i;
                        break;
                    }
                }
            }
            base.OnClicked(sender, e);
        }

        protected internal override void OnGotDesktop(object sender, EventArgs e)
        {
            if (Controls.Count == 0)
            {
                AddTabPage("TabPage1");
            }
            base.OnGotDesktop(sender, e);
            // 挂载后字体已解析：按真实字体重排页条（资产构建时用的是估算尺寸）。
            UpdatePageLocation();
        }

        /// <summary>字体就地变化（挂载解析/字号缩放）后按新字重重排页条。</summary>
        protected override void OnFontChanged()
        {
            base.OnFontChanged();
            if (_tabPages.Count > 0) UpdatePageLocation();
        }
    }

    /// <summary>
    /// 选项卡页：既是页条上的一个可点标签，也是内容容器（Panel 子类，含滚动基座）。
    /// 标签文本支持水平方向自动剥离换行、垂直方向自动折行（<see cref="TextWrapping"/>）；
    /// 内容区尺寸自动填充 TabControl 剩余空间。
    /// </summary>
    public partial class TabPage : Panel
    {
        /// <summary>垂直排列时的折行文本行集合。</summary>
        protected List<string> _lines = new List<string>();

        /// <summary>原始标签文本（含换行）。</summary>
        protected string _text;

        /// <summary>选中标记条宽度（像素）。</summary>
        protected readonly int PAGE_SIZE = 5;

        /// <summary>父容器恒为所属 TabControl。</summary>
        public override Control Parent => Tab;

        /// <summary>内容区相对 TabControl 的偏移（水平排布在页条下方，垂直排布在页条右侧）。
        /// 注意：统一使用 TabControl 的 UniformPageHeight / UniformPageWidth 计算起点，
        /// 保证所有 TabPage 的内容区位置/高度一致，避免切换页时因每页标签文本高度不同导致裁剪错乱。
        /// </summary>
        public override Point Location => Tab.Orientation == TabOrientation.Horizontal ? new Point(0, Tab.UniformPageHeight) : new Point(Tab.UniformPageWidth, 0);

        /// <summary>页标签的绝对位置（TabControl 绝对位置 + 页条滚动偏移）。</summary>
        public Point PageAbsoluteLocation => Tab.AbsoluteLocation + PageLocation;

        /// <summary>页标签相对 TabControl 的偏移（由页条布局/拖动/滚动控制）。</summary>
        public Point PageLocation { get; set; }

        /// <summary>标签文本测量尺寸（垂直多行时取最长行宽 × 行数高）。
        /// 未挂载（Font 未解析）时按字符数估算，避免资产构建阶段 AddTabPage NRE。</summary>
        public Point TextSize
        {
            get
            {
                if (Font != null)
                {
                    if (Tab.Orientation == TabOrientation.Vertical && _lines.Count > 1)
                    {
                        float maxWidth = _lines.Max(s => Font.MeasureString(s).X);
                        float totalHeight = _lines.Count * Font.LineSpacing;
                        return new Point((int)maxWidth, (int)totalHeight);
                    }
                    return Font.MeasureString(Text).ToPoint();
                }
                // 未挂载兜底：等宽估算（挂载后 OnGotDesktop/OnFontChanged 会重算真实尺寸）。
                string text = Text ?? string.Empty;
                return new Point(Math.Max(24, text.Length * 9), 20);
            }
        }

        /// <summary>页标签文本（水平方向自动剥离换行；垂直方向保留并折行显示）。</summary>
        public string Text
        {
            get 
            {
                if (Tab.Orientation == TabOrientation.Horizontal)
                {
                    return _text.Replace("\n", "").Replace(Environment.NewLine, "");
                }
                return _text;
            }
            set
            {
                _text = value;
                if (Tab.Orientation == TabOrientation.Vertical)
                {
                    UpdateLines();
                }
            }
        }

        /// <summary>是否当前选中页。</summary>
        internal bool IsSelected { get; set; }

        /// <summary>页标签在绝对坐标系的统一边界（所有页尺寸一致）。
        /// 横排：高度统一为 Tab.UniformPageHeight（所有页从同一 Y 开始、底对齐一致，内容区起点 = Y + UniformPageHeight 无错位空白）；
        /// 竖排：宽度统一为 Tab.UniformPageWidth（所有页从同一 X 开始、右侧对齐一致）。</summary>
        public Rectangle PageBounds
        {
            get
            {
                if (Tab.Orientation == TabOrientation.Horizontal)
                {
                    return new Rectangle(PageAbsoluteLocation.X, PageAbsoluteLocation.Y, PageSize.X, Tab.UniformPageHeight);
                }
                else
                {
                    return new Rectangle(PageAbsoluteLocation.X, PageAbsoluteLocation.Y, Tab.UniformPageWidth, PageSize.Y);
                }
            }
        }

        /// <summary>选中标记条边界（水平：页条底部；垂直：页条左侧）。</summary>
        private Rectangle PageSelectedMarkBounds
        {
            get
            {
                
                int WIDTH = Tab.Orientation == TabOrientation.Horizontal ? PageBounds.Width : PAGE_SIZE;
                int HEIGHT = Tab.Orientation == TabOrientation.Horizontal ? (int)(PAGE_SIZE * 0.75f) : PageBounds.Height;
                return Tab.Orientation == TabOrientation.Horizontal ?
                    new Rectangle(PageBounds.X, PageBounds.Bottom - HEIGHT, WIDTH, HEIGHT) :
                    new Rectangle(PageBounds.Left, PageBounds.Y, WIDTH, HEIGHT);
            }
        }

        /// <summary>页标签尺寸（水平：文本×1.5；垂直：最大宽 × 行高×1.5 或双行高）。</summary>
        public Point PageSize
        {
            get
            {
                if (Tab.Orientation == TabOrientation.Horizontal)
                {
                    Point textSize = TextSize;
                    return new Point((int)(textSize.X * 1.5f), (int)(textSize.Y * 1.5f));
                }
                else
                {
                    float lineSpacing = Font?.LineSpacing ?? 20f;
                    if (_lines.Count > 1)
                    {
                        return new Point(Tab.MaximumPageWidth, (int)(lineSpacing * _lines.Count * 1.5f));
                    }
                    return new Point(Tab.MaximumPageWidth, (int)(lineSpacing * 2.0f));
                }
            }
        }

        /// <summary>页标签宽度。</summary>
        public int PageWidth { get { return PageSize.X; } }

        /// <summary>页标签高度。</summary>
        public int PageHeight { get { return PageSize.Y; } }

        /// <summary>内容区尺寸（自动填充 TabControl 剩余空间）。
        /// 使用统一的 UniformPageHeight / UniformPageWidth 计算，确保所有 TabPage
        /// 内容区大小一致，避免切换不同高度/宽度的 TabPage 时容器裁剪错乱。
        /// </summary>
        public override Point Size
        {
            get
            {
                if (Tab.Orientation == TabOrientation.Horizontal)
                {
                    return new Point(Tab.Width, Tab.Height - Tab.UniformPageHeight);
                }
                else
                {
                    return new Point(Tab.Width - Tab.UniformPageWidth, Tab.Height);
                }
            }
        }

        private Color? _foregroundColor;

        /// <summary>常规页标签文本颜色（null = 跟随主题 TextMuted）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.TextMuted; set => _foregroundColor = value; }

        private Color? _selectedBackgroundColor;

        /// <summary>选中页背景色（null = 跟随主题 AccentSubtle）。</summary>
        public Color SelectedBackgroundColor { get => _selectedBackgroundColor ?? Theme.AccentSubtle; set => _selectedBackgroundColor = value; }

        private Color? _selectedMarkColor;

        /// <summary>选中标记条颜色（null = 跟随主题 Accent）。</summary>
        public Color SelectedMarkColor { get => _selectedMarkColor ?? Theme.Accent; set => _selectedMarkColor = value; }

        private Color? _selectedForegroundColor;

        /// <summary>选中页文本颜色（null = 跟随主题 Text）。</summary>
        public Color SelectedForegroundColor { get => _selectedForegroundColor ?? Theme.Text; set => _selectedForegroundColor = value; }

        /// <summary>所属选项卡控件。</summary>
        public TabControl Tab { get; }

        /// <summary>创建选项卡页。</summary>
        /// <param name="tab">所属选项卡控件。</param>
        /// <param name="text">页标签文本（不可为空）。</param>
        /// <exception cref="ArgumentNullException">text 为空时抛出。</exception>
        public TabPage(TabControl tab, string text) : base(tab.Font)
        {
            Tab = tab;
            if (string.IsNullOrEmpty(text))
            {
                throw new ArgumentNullException("Invalid text cannot be added.");
            }
            Text = text;
            BorderStyle = BorderStyle.Normal;
            Enabled = false;
        }

        /// <summary>选项卡页背景色主题回退：默认表面色。</summary>
        protected override Color DefaultBackgroundColor => Theme.Surface;

        internal void RenderPage(GameTime gameTime, UIDrawContext ctx)
        {
            ctx.FillRectangle(PageBounds, BackgroundColor);
            if (Tab.PageBorder)
            {
                ctx.DrawRectangle(PageBounds, ForegroundColor);
            }
            if (IsSelected)
            {
                ctx.FillRectangle(PageBounds, SelectedBackgroundColor);
                ctx.FillRectangle(PageSelectedMarkBounds, SelectedMarkColor);
            }

            Vector2 measuredSize = Font.MeasureString(Text);
            Color textColor = IsSelected ? SelectedForegroundColor : ForegroundColor;

            if (Tab.Orientation == TabOrientation.Horizontal)
            {
                // 在统一的 PageBounds 内水平+垂直居中（PageBounds 高度为 UniformPageHeight），
                // 保证不同标签文本的文字垂直对齐一致，避免因页高差异产生垂直偏移。
                Vector2 textPosition = new Vector2(
                    PageBounds.X + (PageBounds.Width - measuredSize.X) / 2f,
                    PageBounds.Y + (PageBounds.Height - measuredSize.Y) / 2f
                );
                ctx.DrawString(Font, Text, textPosition, textColor);
            }
            else if (Tab.Orientation == TabOrientation.Vertical)
            {
                if (_lines.Count > 1)
                {
                    float lineSpacing = Font.LineSpacing;
                    float startY = PageBounds.Y + (PageBounds.Height - TextSize.Y) / 2f;
                    for (int i = 0; i < _lines.Count; i++)
                    {
                        Vector2 lineSize = Font.MeasureString(_lines[i]);
                        float x = PageBounds.X + (PageBounds.Width - lineSize.X) / 2f;
                        ctx.DrawString(
                            Font,
                            _lines[i],
                            new Vector2(x, startY + i * lineSpacing),
                            textColor
                        );
                    }
                }
                else
                {
                    // 同样以 PageBounds（宽度 = UniformPageWidth）为基准居中
                    Vector2 textPosition = new Vector2(
                        PageBounds.X + (PageBounds.Width - measuredSize.X) / 2f,
                        PageBounds.Y + (PageBounds.Height - measuredSize.Y) / 2f
                    );
                    ctx.DrawString(Font, Text, textPosition, textColor);
                }
            }
        }

        internal void UpdateLines()
        {
            if (Tab.Orientation != TabOrientation.Vertical) return;
            // 未挂载（Font 未解析）时不做折行：资产构建阶段 AddTabPage 会调用这里。
            if (Font == null)
            {
                _lines = new List<string> { _text ?? string.Empty };
                return;
            }
            // 共享换行器：按选项卡可用宽度（扣除两侧内边距）折行，保留空行，\r\n 归一化
            _lines = TextWrapping.Wrap(_text, Font, Tab.MaximumPageWidth - 8f);
        }

        /// <summary>字体解析/字号变化后按真实字体重新折行（挂载后由基类触发）。</summary>
        protected override void OnFontChanged()
        {
            base.OnFontChanged();
            UpdateLines();
        }
    }
}
