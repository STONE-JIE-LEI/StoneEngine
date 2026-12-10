using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;
using System.Linq;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 自动布局标志：<see cref="Panel.AddControl(Control, LayoutsFlags, int)"/> 添加子控件时的排布方式。
    /// </summary>
    public enum LayoutsFlags
    {
        /// <summary>换行排布：新控件放到当前布局最底行的下一行。</summary>
        NextLine,
        /// <summary>紧邻排布：新控件放到最后一个控件的右侧同行。</summary>
        NextOne
    }

    /// <summary>
    /// 容器面板（所有容器控件的滚动基座）。
    ///
    /// 自动滚动：默认不渲染滚动条也没有滚动行为；一旦内容子控件的布局范围超出
    /// 容器工作区（<see cref="GetScrollViewport"/>），自动出现边缘滚动条并开启滚动——
    /// 滚动条占用容器自身的边缘（固定粗细），不扩大容器边界。
    /// 内容平移采用"直接改写子控件 Location"方案（与 TabControl 页条一致），
    /// 命中测试/悬停/点击随滚动自动跟随，视觉超出部分由 Scissor 裁剪。
    ///
    /// 滚动条在首次检测到溢出时才懒创建，未溢出的容器零额外开销。
    /// 支持鼠标滚轮（悬停在容器或其任意后代上时滚动；Shift+滚轮滚动水平）。
    /// GameForm 通过重写 GetScrollViewport 把滚动限定在内容区（扣除标题栏）。
    /// </summary>
    public class Panel : Control
    {

        private ScrollBar _vScrollBar;
        private ScrollBar _hScrollBar;

        /// <summary>当前滚动位置（布局空间）：子控件显示位置 = 布局位置 - 滚动位置。</summary>
        protected Point _scrollPosition = Point.Zero;

        /// <summary>标题/内容文本字体（供 GroupBox 标题等子类使用）。未显式设置时，由挂载回退解析为父容器或桌面默认字体。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        /// <inheritdoc/>
        public override ControlType ControlType { get; } = ControlType.ContainerControl;

        /// <summary>内容超出工作区时是否自动显示滚动条并开启滚动（false 时永不滚动，溢出仅被裁剪）。</summary>
        public bool AutoScroll { get; set; } = true;

        /// <summary>滚动条粗细（像素）。滚动条占容器边缘，不扩大容器边界。</summary>
        public int ScrollBarThickness { get; set; } = ScrollBar.DefaultThickness;

        /// <summary>滚轮单格滚动量（像素，每 120 滚轮增量记为一格）。</summary>
        public int WheelScrollAmount { get; set; } = 60;

        /// <summary>创建面板（默认 480×270、主题配色、开启自动滚动）。</summary>
        /// <param name="font">字体（可为 null，挂载时回退父容器或桌面默认字体；仅子类使用）。</param>
        public Panel(IFont font = null)
        {
            Size = new Point(480, 270);
            Font = font;
        }

        /// <summary>面板背景色主题回退：凸起表面色。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceElevated;

        /// <summary>滚动工作区（设计坐标，绝对位置）：容器可视内容区域，滚动条占其边缘。
        /// 默认为整个 Bounds；GameForm 重写为 ContentBounds（扣除标题栏）。</summary>
        protected virtual Rectangle GetScrollViewport() => Bounds;

        /// <summary>工作区扣除可见滚动条后的实际可视区域（设计坐标，绝对位置）。</summary>
        protected Rectangle ClientBounds
        {
            get
            {
                var v = GetScrollViewport();
                int w = v.Width - (IsScrollBarVisible(true) ? ScrollBarThickness : 0);
                int h = v.Height - (IsScrollBarVisible(false) ? ScrollBarThickness : 0);
                return new Rectangle(v.X, v.Y, w, h);
            }
        }

        protected bool IsScrollBarVisible(bool vertical)
            => vertical ? _vScrollBar?.Visible == true : _hScrollBar?.Visible == true;

        /// <summary>诊断：垂直滚动条当前是否可见（滚动范围误判回归用）。</summary>
        public bool VerticalScrollBarVisible => _vScrollBar?.Visible == true;

        /// <summary>诊断：水平滚动条当前是否可见。</summary>
        public bool HorizontalScrollBarVisible => _hScrollBar?.Visible == true;

        /// <summary>绘制当前可见的滚动条（宿主容器须已开启批次并把裁剪预设为工作区）。</summary>
        protected void DrawScrollBars(GameTime gameTime, UIDrawContext ctx)
        {
            if (_vScrollBar?.Visible == true) _vScrollBar.Render(gameTime, ctx);
            if (_hScrollBar?.Visible == true) _hScrollBar.Render(gameTime, ctx);
        }

        /// <summary>该子控件是否参与滚动内容（范围计算/平移/裁剪绘制）。
        /// 内部滚动条不算内容；GameForm 重写以排除模态对话框。</summary>
        protected virtual bool IsScrollContent(Control control)
            => control != _vScrollBar && control != _hScrollBar;

        /// <summary>内容子控件（排除内部滚动条）。</summary>
        protected System.Collections.Generic.IEnumerable<Control> ContentControls
            => Controls.Where(IsScrollContent);

        /// <summary>
        /// 工作区在容器本地坐标中的顶部。普通容器 = 0；GameForm 覆盖为标题栏高度。
        /// 位置限制只使用这个上边界，允许内容向右/下/左溢出以触发滚动。
        /// </summary>
        protected virtual int ContentTopLocal => 0;

        /// <summary>统一位置限制：仅禁止内容子控件穿过工作区顶部；不钳制左/右/下边界。</summary>
        protected void ConstrainContentChildrenToWorkArea()
        {
            int top = ContentTopLocal;
            foreach (Control child in Controls)
            {
                if (!IsScrollContent(child) || !child.Visible) continue;
                if (child.Location.Y >= top) continue;
                child.Location = new Point(child.Location.X, top);
            }
        }

        /// <summary>
        /// 滚动容器：为内容子控件提供显示层偏移（不改变子控件 Layout Location）。
        /// 显示偏移 = -_scrollPosition：滚动向下/向右时，子控件视觉上向上/向左平移。
        /// 内部滚动条自身不参与滚动偏移。
        /// </summary>
        protected internal override Point GetChildScrollOffset(Control child)
        {
            if (IsScrollContent(child)) return new Point(-_scrollPosition.X, -_scrollPosition.Y);
            return Point.Zero;
        }

        /// <summary>
        /// 内容坐标原点相对容器自身原点的偏移。普通 Panel = (0,0)；
        /// GameForm 的滚动工作区从标题栏下方开始，子控件坐标包含标题栏高度，必须扣掉。
        /// </summary>
        protected virtual Point ScrollContentOrigin => Point.Zero;

        /// <summary>
        /// 内容布局空间相对工作区起点的总尺寸：max(子控件布局右/下缘)。
        /// 子控件 Location 现在是纯布局位置（不再被滚动平移改写），
        /// 因此无需再反向加回 _scrollPosition。
        /// 以相对容器自身起点（Location.X/Y = 0 的布局空间）计算。
        /// </summary>
        protected Point ContentExtent
        {
            get
            {
                int w = 0, h = 0;
                Point origin = ScrollContentOrigin;
                foreach (var c in ContentControls)
                {
                    if (!c.Visible) continue;
                    w = Math.Max(w, c.Location.X - origin.X + c.Width);
                    h = Math.Max(h, c.Location.Y - origin.Y + c.Height);
                }
                return new Point(w, h);
            }
        }

        /// <summary>当前滚动位置（只读视图，外部改动请用 <see cref="ScrollTo"/>）。</summary>
        public Point ScrollPosition => _scrollPosition;

        /// <summary>滚动到指定布局位置（自动钳制到内容范围，下一帧同步滚动条滑块）。</summary>
        public void ScrollTo(int x, int y) => SetScrollPosition(new Point(x, y));

        /// <summary>
        /// 设置滚动位置（自动钳制到内容范围）。
        /// 新实现：只更新 _scrollPosition，不改动子控件 Location。
        /// 视觉偏移由 AbsoluteLocation 的 GetChildScrollOffset 叠加机制自动处理，
        /// 与锚点布局系统完全解耦——锚点布局用 Layout Location，滚动走显示层叠加。
        /// </summary>
        protected void SetScrollPosition(Point position)
        {
            var extent = ContentExtent;
            var client = ClientBounds.Size;
            int maxX = Math.Max(0, extent.X - client.X);
            int maxY = Math.Max(0, extent.Y - client.Y);
            Point clamped = new Point(Math.Clamp(position.X, 0, maxX), Math.Clamp(position.Y, 0, maxY));
            _scrollPosition = clamped;
        }

        /// <summary>懒创建滚动条（首次检测到溢出时才创建，未溢出容器零额外开销）。</summary>
        private void EnsureScrollBars()
        {
            if (_vScrollBar == null)
            {
                _vScrollBar = new ScrollBar(ScrollBarDirection.Vertical) { Name = "VScrollBar", Visible = false };
                _vScrollBar.ValueChanged += (s, e) => SetScrollPosition(new Point(_scrollPosition.X, _vScrollBar.Value));
                base.AddControl(_vScrollBar);
            }
            if (_hScrollBar == null)
            {
                _hScrollBar = new ScrollBar(ScrollBarDirection.Horizontal) { Name = "HScrollBar", Visible = false };
                _hScrollBar.ValueChanged += (s, e) => SetScrollPosition(new Point(_hScrollBar.Value, _scrollPosition.Y));
                base.AddControl(_hScrollBar);
            }
        }

        /// <summary>
        /// 每帧刷新滚动条：内容范围 → 两轴可见性（一侧出现会压缩另一侧工作区，迭代两轮收敛）
        /// → 几何/Max/Viewport → 回卷钳制 → ZOrder 置顶。
        /// </summary>
        protected virtual void UpdateScrollBars()
        {
            var viewport = GetScrollViewport();
            var extent = ContentExtent;
            bool needV = false, needH = false;
            if (AutoScroll)
            {
                int viewW = viewport.Width, viewH = viewport.Height;
                for (int i = 0; i < 2; i++)
                {
                    needV = extent.Y > viewH;
                    needH = extent.X > viewW;
                    viewW = viewport.Width - (needV ? ScrollBarThickness : 0);
                    viewH = viewport.Height - (needH ? ScrollBarThickness : 0);
                }
            }

            if ((needV || needH) && (_vScrollBar == null || _hScrollBar == null))
            {
                EnsureScrollBars();
            }
            if (_vScrollBar == null) return;   // 从未溢出：零开销直通

            _vScrollBar.Visible = needV;
            _hScrollBar.Visible = needH;

            // 滚动条位置基于工作区（工作区可能不从容器原点开始，如 GameForm 标题栏下方）
            Point rel = viewport.Location - AbsoluteLocation;
            int viewHeight = viewport.Height - (needH ? ScrollBarThickness : 0);
            int viewWidth = viewport.Width - (needV ? ScrollBarThickness : 0);
            if (needV)
            {
                _vScrollBar.Location = new Point(rel.X + viewport.Width - ScrollBarThickness, rel.Y);
                _vScrollBar.Size = new Point(ScrollBarThickness, viewHeight);
                _vScrollBar.Maximum = Math.Max(extent.Y, viewHeight);
                _vScrollBar.Viewport = viewHeight;
            }
            if (needH)
            {
                _hScrollBar.Location = new Point(rel.X, rel.Y + viewport.Height - ScrollBarThickness);
                _hScrollBar.Size = new Point(viewWidth, ScrollBarThickness);
                _hScrollBar.Maximum = Math.Max(extent.X, viewWidth);
                _hScrollBar.Viewport = viewWidth;
            }

            // 内容可能收缩（删控件/改尺寸）：回卷钳制当前滚动位置并同步滚动条值
            SetScrollPosition(_scrollPosition);
            _vScrollBar.Value = _scrollPosition.Y;
            _hScrollBar.Value = _scrollPosition.X;

            // 滚动条 ZOrder 置顶：内容控件可以延伸到滚动条下方（内容溢出是常态），
            // 若内容控件 ZOrder 更高会"穿透"滚动条抢走 hover/点击。
            int maxZ = -1;
            foreach (var c in Controls)
            {
                if (IsScrollContent(c)) maxZ = Math.Max(maxZ, c.ZOrder);
            }
            _vScrollBar.ZOrder = maxZ + 1;
            _hScrollBar.ZOrder = maxZ + 2;
        }

        /// <summary>悬停控件是否为本容器或其任意后代（滚轮作用域判定）。</summary>
        private bool IsPointerOverContent()
        {
            var hovered = Desktop?.HoveredControl;
            while (hovered != null)
            {
                if (hovered == this) return true;
                hovered = hovered.Parent;
            }
            return false;
        }

        /// <summary>添加子控件并按标志自动排布（换行或紧邻）。</summary>
        /// <param name="control">要添加的子控件。</param>
        /// <param name="flags">排布方式。</param>
        /// <param name="interval">排布间距（像素）。</param>
        /// <exception cref="InvalidOperationException">控件已属于其他 Desktop 时抛出。</exception>
        public virtual void AddControl(Control control, LayoutsFlags flags, int interval = 10)
        {
            if (control.Desktop != null) throw new InvalidOperationException("Cannot add controls that already exist in another desktop.");
            // 注意：不能在进入 base.AddControl 之前设置 control.Parent——
            // 基类 AddControl 会校验"控件已有父容器"并抛出（含重入排布需求），
            // 统一交由基类在布局计算完成后设置 Parent 并入列。
            // 布局参考对象排除内部滚动条（懒创建后它们混在 Controls 尾部，
            // 会污染 MaxBy/Last 的布局推导）
            var layoutChildren = Controls.Where(IsScrollContent).ToList();
            if (layoutChildren.Any())
            {
                switch (flags)
                {
                    case LayoutsFlags.NextLine:
                        var maximumStationControl = layoutChildren.MaxBy(c => c.Location.Y + c.Height);
                        control.Location = new Point(control.Location.X, maximumStationControl.Location.Y + maximumStationControl.Height + interval);
                        break;
                    case LayoutsFlags.NextOne:
                        var last = layoutChildren.Last();
                        control.Location = new Point(last.Location.X + last.Width + interval, last.Location.Y);
                        break;
                }
            }
            base.AddControl(control);
        }

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;
            for (int i = 0; i < Controls.Count; i++)
            {
                Controls[i].Update(gameTime, ref input);
            }
            ConstrainContentChildrenToWorkArea();

            // 滚轮：悬停在容器或任意后代上时滚动（滚动条自身不消费滚轮，统一由此转发）；
            // 后代自滚动控件（ListBox/TextArea 等）已消费本帧滚轮时不再滚动，避免双滚；
            // 本容器一旦消费滚轮（进入本 if 即认为用户意图是滚动本容器，哪怕滚到边界无位移）
            // 都立即置 Desktop.WheelConsumed = true，阻止外层祖先容器继续消费，避免滚轮穿透。
            int wheel = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
            if (wheel != 0 && AutoScroll && Enabled && _vScrollBar != null
                && !Desktop.WheelConsumed && IsPointerOverContent())
            {
                int amount = (int)Math.Round(wheel / 120f * WheelScrollAmount);
                bool shift = CurrentKeyboardState.IsKeyDown(Keys.LeftShift) || CurrentKeyboardState.IsKeyDown(Keys.RightShift);
                if (shift && _hScrollBar.Visible)
                {
                    _hScrollBar.Value -= amount;
                }
                else if (_vScrollBar.Visible)
                {
                    _vScrollBar.Value -= amount;
                }
                else if (_hScrollBar.Visible)
                {
                    // 无垂直滚动需求时滚轮转投水平（常见交互习惯）
                    _hScrollBar.Value -= amount;
                }
                // 防止滚轮事件穿透到父容器
                Desktop.WheelConsumed = true;
            }

            UpdateScrollBars();
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            ConstrainContentChildrenToWorkArea();
            // 裁剪栈模型：入口时的 ctx.Clip 即祖先裁剪区；每段绘制用 PushClip 压入自身范围
            // （自动与祖先裁剪取交集），离开 using 作用域自动恢复——不再手工保存/恢复设备 scissor。

            // 1. 背景（裁剪到整个容器范围）
            using (ctx.PushClip(Bounds))
            {
                ctx.BeginBatch();
                // 统一背景绘制入口：先填 BackgroundColor 底色，再按 BackgroundImageLayout 画 BackgroundImage 纹理
                DrawBackground(ctx.SpriteBatch, Bounds);
                ctx.EndBatch();
            }

            // 2. 内容子控件：裁剪到工作区（扣除滚动条后的可视区域，滚动条区域外的内容不可见）
            var contentChildren = Controls
                .Where(IsScrollContent)
                .OrderBy(c => c.ZOrder)
                .ToList();
            using (ctx.PushClip(ClientBounds))
            {
                ctx.BeginBatch();
                {
                    foreach (var child in contentChildren.Where(c => !IsSelfManagedControl(c)))
                    {
                        child.Render(gameTime, ctx);
                    }
                }
                ctx.EndBatch();

                // 3. 自管理子控件（容器/窗口/自渲染）管理自己的批次；
                //    ctx.Clip 已预设为工作区∩祖先裁剪区（子控件经 PushClip 进一步与自身 Bounds 取交集）
                foreach (var child in contentChildren.Where(c => IsSelfManagedControl(c)))
                {
                    child.Render(gameTime, ctx);
                }
            }

            // 4. 滚动条最后绘制（裁剪到工作区），保证覆盖在溢出内容之上
            if (IsScrollBarVisible(true) || IsScrollBarVisible(false))
            {
                using (ctx.PushClip(GetScrollViewport()))
                {
                    ctx.BeginBatch();
                    DrawScrollBars(gameTime, ctx);
                    ctx.EndBatch();
                }
            }

            // 边框（不受裁剪影响）
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                ctx.DrawRectangle(Bounds, BorderColor, 1);
                ctx.EndBatch();
            }
        }
    }
}
