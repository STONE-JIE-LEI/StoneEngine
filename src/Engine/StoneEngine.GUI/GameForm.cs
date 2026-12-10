using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Rendering.Text;
using System;
using System.Linq;


namespace StoneEngine.GUI
{
    /// <summary>
    /// 描述窗体被关闭的来源：ESC 键 / 标题栏关闭按钮 / 代码显式调用 Hide。
    /// </summary>
    public enum FormCloseReason
    {
        /// <summary>代码显式调用 <see cref="GameForm.Hide"/>（含按钮回调内部调用）。</summary>
        ProgrammaticHide,
        /// <summary>用户点击标题栏右上角的关闭按钮。</summary>
        CloseButton,
        /// <summary>当前窗体获得焦点时，用户按下 ESC 键触发关闭。</summary>
        EscapeKey,
    }

    /// <summary>
    /// 窗体关闭事件参数：携带关闭来源 <see cref="Reason"/>。
    /// </summary>
    public class FormClosedEventArgs : EventArgs
    {
        /// <summary>本次关闭的来源。</summary>
        public FormCloseReason Reason { get; }

        public FormClosedEventArgs(FormCloseReason reason)
        {
            Reason = reason;
        }
    }

    /// <summary>
    /// 窗体控件（WinForms Form 风格）：带标题栏（可拖动、可对齐）、关闭按钮、内容区的顶层窗口。
    /// 支持普通显示（<see cref="Show"/>）与模态对话框（<see cref="ShowDialog"/>，激活期间
    /// 阻断桌面其余控件交互、消费全部输入）。
    /// 关闭来源（ESC / 关闭按钮 / 代码 Hide）统一通过 <see cref="FormClosed"/> 上报；
    /// 窗体内部可再挂子窗体（嵌套模态）。
    /// </summary>
    public partial class GameForm : Panel, ITextControl, IFormControls
    {
        /// <summary>当前窗体内部的活动嵌套对话框（IFormControls）。</summary>
        protected IFormControls dialogForm = null;

        /// <summary>鼠标按下时命中的区域快照（标题栏/内容区/关闭按钮）。</summary>
        protected Rectangle firstMouseDownLocated;

        /// <summary>是否正在拖动标题栏移动窗口。</summary>
        protected bool isDraggingWindow = false;

        /// <summary>拖动抓取偏移：按下瞬间"鼠标设计坐标 - 窗口绝对坐标"。
        /// 拖动期间窗口恒定贴住指针（目标绝对位置 = 当前鼠标 - 此偏移）。</summary>
        protected Point dragGrabOffset;

        /// <summary>内部隐藏事件（对外暴露为 <see cref="Hiding"/>）。</summary>
        protected event EventHandler hiding;

        /// <summary>内部对话框隐藏事件（对外暴露为 <see cref="DialogHiding"/>）。</summary>
        protected event EventHandler dialogHiding;

        /// <summary>内部显示事件（对外暴露为 <see cref="Showing"/>）。</summary>
        protected event EventHandler showing;

        /// <summary>内部对话框显示事件（对外暴露为 <see cref="DialogShowing"/>）。</summary>
        protected event EventHandler dialogShowing;

        /// <summary>ESC 按键触发关闭：关闭前触发（可保留，与 ClosedByEscape 并用补充时序）。</summary>
        protected event EventHandler<FormClosedEventArgs> escapeClosing;

        /// <summary>ESC 按键触发关闭：实际 Hide() 执行完成后触发（对外推荐订阅）。</summary>
        protected event EventHandler<FormClosedEventArgs> escapeClosed;

        /// <summary>每次窗体 Hide() 完成后触发：无论关闭来源，都会携带 <see cref="FormCloseReason"/>。</summary>
        protected event EventHandler<FormClosedEventArgs> formClosed;

        /// <summary>是否处于对话框（模态）模式。</summary>
        protected bool isDialog = false;

        /// <summary>标题文本对齐方式。</summary>
        public TextAlign TextAlign { get; set; } = TextAlign.Left;

        /// <summary>标题栏文本。</summary>
        public string Text { get; set; }

        /// <summary>标题文本测量尺寸（像素）。</summary>
        public Point TextSize { get { return Font.MeasureString(Text).ToPoint(); } }

        private Color? _foregroundColor;

        /// <summary>标题文本颜色（null = 跟随主题 Text）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        private Color? _titleBackgroundColor;

        /// <summary>标题栏背景色（null = 跟随主题 TitleBar）。</summary>
        public Color TitleBackgroundColor { get => _titleBackgroundColor ?? Theme.TitleBar; set => _titleBackgroundColor = value; }

        /// <summary>窗体背景色主题回退：窗体主体表面色。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceWindow;

        /// <summary>关闭按钮基础宽度（像素）。</summary>
        public const int CloseButtonBaseWidth = 40;

        /// <summary>关闭按钮基础高度（像素）。高度策略"只增不减"：小字体不缩水，标题栏更高时随字体增高。</summary>
        public const int CloseButtonBaseHeight = 24;

        /// <summary>
        /// 右上角关闭按钮区域。
        /// </summary>
        /// <remarks>
        /// 高度策略（只增不减）：默认取基础高度 <see cref="CloseButtonBaseHeight"/>，
        /// 字体行高更高时随之增高（TitleBounds.Height - 10），但永不小于基础高度——
        /// 避免小字体下按钮被压成扁条。按钮在标题栏内垂直居中；
        /// 空间不足（标题栏矮于基础高度）时从标题栏顶部起、向下少量溢入内容区（内容子控件后绘制会覆盖其上）。
        /// </remarks>
        private Rectangle CloseBounds
        {
            get
            {
                int width = CloseButtonBaseWidth;
                // 恢复原生几何（贴右、满高）。上一版按圆角半径内缩 + 减高是错的：
                // 那会让按钮明显左移、变矮，与引擎里实际渲染不一致。
                // 唯一的调整：右边缘内收 1px，避免 1px 描边正好压在窗体边框线上。
                int height = Math.Max(CloseButtonBaseHeight, TitleBounds.Height);
                int y = TitleBounds.Top + Math.Max(0, (TitleBounds.Height - height) / 2);
                return new Rectangle(TitleBounds.Right - width - 1, y, width, height);
            }
        }

        /// <summary>
        /// 尺寸语义开关（默认 false = 旧语义）。
        /// <list type="bullet">
        /// <item>false：<see cref="Control.Size"/> = **内容区**，<see cref="Bounds"/> 额外加一个标题栏高度
        /// （程序化用窗体时的老行为）；</item>
        /// <item>true：<see cref="Control.Size"/> = **整窗**（含标题栏），标题栏画在设计矩形内部 —— 资产
        /// （<c>.comc</c>/<c>.gui</c>）里摆好的矩形就是屏幕上看到的矩形，编辑器叠加层不会偏移一个标题栏。</item>
        /// </list>
        /// </summary>
        public bool SizeIncludesTitleBar { get; set; }

        /// <summary>标题栏区域（顶部一行，高度 = 字体行高；未挂载字体时回退 24px）。</summary>
        public Rectangle TitleBounds
        {
            get
            {
                // ★ Font 在挂载前为 null（构建期就会访问这里）⇒ 必须有兜底，否则 NRE。
                int titleHeight = Math.Max(1, (int)(Font?.LineSpacing ?? 24f));
                return new Rectangle(AbsoluteLocation.X, AbsoluteLocation.Y, Size.X, titleHeight);
            }
        }

        /// <summary>内容区（标题栏下方，子控件/滚动条所在区域）。</summary>
        public Rectangle ContentBounds { get { return new Rectangle(Bounds.X, TitleBounds.Y + TitleBounds.Height, Bounds.Width, Bounds.Height - TitleBounds.Height); } }

        /// <summary>滚动工作区 = 内容区（扣除标题栏）：内容溢出时滚动条出现在内容区边缘，
        /// 标题栏/关闭按钮不参与滚动。继承自 Panel 的自动滚动逻辑。</summary>
        protected override Rectangle GetScrollViewport() => ContentBounds;

        /// <summary>工作区本地顶部 = 标题栏高度；子控件不得向上穿过这里。</summary>
        protected override int ContentTopLocal => TitleBounds.Height;

        /// <summary>
        /// 子控件坐标包含标题栏高度（旧语义 AddControl 还会额外下移），
        /// 而滚动工作区从 ContentBounds.Top 开始；内容范围必须扣掉该偏移，
        /// 否则“控件刚好放进内容区”会被误判为溢出并出现滚动条。
        /// </summary>
        protected override Point ScrollContentOrigin => new(0, TitleBounds.Height);

        /// <summary>模态对话框不参与宿主窗体的滚动内容（范围计算/平移/裁剪）。</summary>
        protected override bool IsScrollContent(Control control)
            => base.IsScrollContent(control) && !ReferenceEquals(control, dialogForm as Control);

        /// <summary>窗体总边界（含标题栏高度）。</summary>
        public override Rectangle Bounds
        {
            get
            {
                // SizeIncludesTitleBar = 资产模式：Size 就是整窗，Bounds 不再额外加标题栏高度。
                var boundsSize = SizeIncludesTitleBar
                    ? Size
                    : new Point(Size.X, Size.Y + TitleBounds.Height);
                return new Rectangle(AbsoluteLocation, boundsSize);
            }
        }

        /// <summary>窗体为窗口类型控件（自管理批次）。</summary>
        public override ControlType ControlType => ControlType.WindowControl;

        /// <summary>是否允许通过标题栏拖动窗口。</summary>
        public bool IsDraggable { get; set; } = true;

        /// <summary>是否处于对话框（模态）模式。</summary>
        public bool IsDialog { get { return isDialog; } }

        /// <summary>
        /// 是否允许使用Escape键关闭窗口
        /// </summary>
        public bool IsAllowUseEscapeKeyClose { get; set; } = true;

        /// <summary>当前窗体内部是否持有活动嵌套对话框（供 Desktop 焦点陷阱解析模态根）。</summary>
        internal GameForm ActiveNestedDialog => dialogForm as GameForm;

        public event EventHandler Hiding
        {
            add { hiding += value; }
            remove { hiding -= value; }
        }

        public event EventHandler DialogHiding
        {
            add { dialogHiding += value; }
            remove { dialogHiding -= value; }
        }

        public event EventHandler Showing
        {
            add { showing += value; }
            remove { showing -= value; }
        }

        public event EventHandler DialogShowing
        {
            add { dialogShowing += value; }
            remove { dialogShowing -= value; }
        }

        /// <summary>
        /// 当前获得焦点的窗体按下 ESC 键、真正执行 Hide() 之前触发。
        /// 订阅者可读取 <see cref="FormClosedEventArgs.Reason"/>，永远为
        /// <see cref="FormCloseReason.EscapeKey"/>。
        /// </summary>
        public event EventHandler<FormClosedEventArgs> EscapeClosing
        {
            add { escapeClosing += value; }
            remove { escapeClosing -= value; }
        }

        /// <summary>
        /// 当前获得焦点的窗体按下 ESC 键、实际 Hide() 执行完成后触发（对外推荐订阅）。
        /// <see cref="FormClosedEventArgs.Reason"/> 恒为 <see cref="FormCloseReason.EscapeKey"/>。
        /// </summary>
        public event EventHandler<FormClosedEventArgs> EscapeClosed
        {
            add { escapeClosed += value; }
            remove { escapeClosed -= value; }
        }

        /// <summary>
        /// 每当窗体 Hide() 实际执行完成后触发，无论关闭来源：ESC / 右上角按钮 / 代码显式 Hide。
        /// 可从此事件的 <see cref="FormClosedEventArgs.Reason"/> 得到具体关闭原因。
        /// </summary>
        public event EventHandler<FormClosedEventArgs> FormClosed
        {
            add { formClosed += value; }
            remove { formClosed -= value; }
        }

        /// <summary>创建窗体（默认 650×650，初始隐藏）。</summary>
        /// <param name="font">标题栏字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        /// <param name="title">标题文本（null 时为空）。</param>
        public GameForm(IFont font = null, string title = null) : base(font)
        {
            Enabled = false;
            Visible = false;
            Text = title ?? string.Empty;
            Font = font;
            BorderStyle = BorderStyle.Normal;
            Size = new Point(650, 650);
        }

        /// <summary>创建带标题的窗体（默认 650×650，初始隐藏）。等价于 <see cref="GameForm(IFont, string)"/> 但省略字体参数。</summary>
        /// <param name="title">标题文本。</param>
        public GameForm(string title) : this(null, title)
        {
        }

        /// <summary>以普通（非模态）方式显示窗体并获得焦点。</summary>
        public void Show()
        {
            Enabled = true;
            Visible = true;
            isDialog = false;
            Desktop?.SetFocus(this);
            OnShowing(this, EventArgs.Empty);
        }

        /// <summary>移动窗体到指定位置后显示（普通模式）。</summary>
        /// <param name="location">窗体位置（父容器坐标系）。</param>
        public void Show(Point location)
        {
            Location = location;
            Show();
        }

        /// <summary>创建并显示一个普通窗体的便捷静态入口。</summary>
        public static GameForm NewShow(IFont font = null)
        {
            var win = new GameForm(font);
            win.Show();
            return win;
        }

        /// <summary>创建并显示一个带标题的普通窗体的便捷静态入口。</summary>
        public static GameForm NewShow(IFont font, string title)
        {
            var win = new GameForm(font, title);
            win.Show();
            return win;
        }

        /// <summary>创建并显示一个带标题的普通窗体的便捷静态入口（省略字体参数，回退桌面默认字体）。</summary>
        public static GameForm NewShow(string title) => NewShow(null, title);

        /// <summary>以对话框（模态）方式显示窗体：阻断其余控件交互并消费全部输入。</summary>
        public void ShowDialog()
        {
            Show();
            isDialog = true;
            OnDialogShowing(this, EventArgs.Empty);
        }

        /// <summary>移动窗体到指定位置后以对话框（模态）方式显示。</summary>
        public void ShowDialog(Point location)
        {
            Location = location;
            ShowDialog();
        }

        /// <summary>创建并以对话框方式显示一个窗体的便捷静态入口。</summary>
        public static GameForm NewShowDialog(IFont font = null)
        {
            var win = new GameForm(font);
            win.ShowDialog();
            return win;
        }

        /// <summary>创建并以对话框方式显示一个带标题窗体的便捷静态入口。</summary>
        public static GameForm NewShowDialog(IFont font, string title)
        {
            var win = new GameForm(font, title);
            win.ShowDialog();
            return win;
        }

        /// <summary>创建并以对话框方式显示一个带标题窗体的便捷静态入口（省略字体参数，回退桌面默认字体）。</summary>
        public static GameForm NewShowDialog(string title) => NewShowDialog(null, title);

        /// <summary>以"代码显式隐藏"的原因关闭窗体（等价 <see cref="Hide(FormCloseReason)"/>）。</summary>
        public void Hide() => Hide(FormCloseReason.ProgrammaticHide);

        /// <summary>
        /// 以指定的关闭原因隐藏窗体，并在结束后触发 <see cref="FormClosed"/>。
        /// 当 <paramref name="reason"/> == <see cref="FormCloseReason.EscapeKey"/> 时，
        /// 还会额外触发 <see cref="EscapeClosing"/>（Hide 执行前）和 <see cref="ClosedByEscape"/>（Hide 执行后）。
        /// </summary>
        /// <param name="reason">本次关闭的来源。</param>
        public void Hide(FormCloseReason reason)
        {
            // ESC：Hide 前触发 EscapeClosing（给订阅者"即将因 ESC 关闭"的时机）
            if (reason == FormCloseReason.EscapeKey)
            {
                var escArgs = new FormClosedEventArgs(FormCloseReason.EscapeKey);
                OnEscapeClosing(this, escArgs);
            }

            Enabled = false;
            Visible = false;
            // ★ 只有挂在桌面上的窗体才有光标状态要复位；构建期/无窗口（如自检）时
            //   Mouse.SetCursor 会 NRE（MonoGame 需要真实窗口）。
            if (Desktop != null) Mouse.SetCursor(MouseCursor.Arrow);
            if (isDialog)
            {
                isDialog = false;
                OnDialogHiding(this, EventArgs.Empty);
            }
            else
            {
                OnHiding(this, EventArgs.Empty);
            }

            // Hide 结束后：
            // 1) ESC 场景：触发 ClosedByEscape
            // 2) 所有场景：触发 FormClosed（统一关闭原因）
            var closeArgs = new FormClosedEventArgs(reason);
            if (reason == FormCloseReason.EscapeKey)
            {
                OnEscapeClosed(this, closeArgs);
            }
            OnFormClosed(this, closeArgs);

            // 窗体已隐藏，不再可交互：若焦点仍停留在本窗体或其子控件上，
            // 必须释放焦点，否则 UIInputLayer 会持续吞掉全部键盘输入，
            // 导致关闭窗体后游戏层键盘失灵（直到下次左键点击才恢复）。
            Desktop?.ReleaseFocusIfContained(this);
        }

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;
            if (dialogForm != null) return;
            if (HasFocus && isDraggingWindow)
            {
                // —— 锚点拖动状态机：完全由鼠标按键状态驱动 ——
                // 旧实现每帧累加鼠标偏移量，且要求指针始终位于 TitleBounds 内：
                // 快速移动一帧跨出标题栏（或窗口被边界挡住而指针继续移动）时
                // 拖动立即中断，表现为标题栏跟不上鼠标、一顿一顿地"脱离"。
                // 现改为按下瞬间记录抓取偏移，拖动期间窗口恒定贴住指针，
                // 只有松开左键才结束拖动。
                if (CurrentMouseState.LeftButton != ButtonState.Pressed)
                {
                    isDraggingWindow = false;
                    firstMouseDownLocated = default;
                    if (IsDraggable)
                    {
                        Mouse.SetCursor(DefaultCursor);
                    }
                    return;
                }

                Point mouse = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
                Point targetAbsolute = mouse - dragGrabOffset;

                if (Parent == null)
                {
                    // 顶层窗口：整窗 clamp 在桌面范围内。
                    // 被边界挡住时指针可以暂时离开标题栏，移回后窗口继续跟随，
                    // 不会因为 clamp 导致拖动资格丢失。
                    targetAbsolute.X = Math.Clamp(targetAbsolute.X, 0, Math.Max(0, Desktop.Width - Bounds.Width));
                    targetAbsolute.Y = Math.Clamp(targetAbsolute.Y, 0, Math.Max(0, Desktop.Height - Bounds.Height));
                }

                // Location 是相对父控件的坐标：目标绝对位置减去父控件的绝对偏移
                Point parentOffset = AbsoluteLocation - Location;
                Location = targetAbsolute - parentOffset;
            }
        }

        /// <summary>
        /// 计算标题文本位置：文本区域排除关闭按钮并保留 gap；右对齐不会压到按钮。
        /// 纯函数供编辑器/回归断言复用。
        /// </summary>
        public static Vector2 ComputeTitleTextPosition(Rectangle titleBounds, int closeButtonWidth,
            Vector2 textSize, TextAlign align, float lineSpacing, int padding = 10, int gap = 8)
        {
            float textLeft = titleBounds.X + padding;
            float textRight = titleBounds.Right - Math.Max(0, closeButtonWidth) - gap;
            float centerX = (textLeft + textRight) * 0.5f;
            float x = align switch
            {
                TextAlign.Left => textLeft,
                TextAlign.Center => centerX - textSize.X / 2f,
                _ => Math.Max(textLeft, textRight - textSize.X),
            };
            return new Vector2(x, titleBounds.Y + (titleBounds.Height - lineSpacing) / 2f);
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (Visible == false) return;
            ConstrainContentChildrenToWorkArea();

            // 1. 窗体框架：整个窗口是一张圆角遮罩；标题栏/关闭按钮只是遮罩内的内容。
            ctx.BeginBatch();
            {
                // 统一背景绘制入口（底色 + BackgroundImage）
                DrawBackground(ctx.SpriteBatch, Bounds);
                ctx.FillRectangle(TitleBounds, TitleBackgroundColor, layerDepth: 0);

                Vector2 titlePosition = ComputeTitleTextPosition(TitleBounds, CloseBounds.Width,
                    TextSize.ToVector2(), TextAlign, Font.LineSpacing);
                // 文本再夹一层矩形裁剪，长标题不越过关闭按钮区域。
                using (ctx.PushClip(new Rectangle(TitleBounds.X, TitleBounds.Y,
                           Math.Max(0, TitleBounds.Width - CloseBounds.Width - 8), TitleBounds.Height)))
                {
                    ctx.DrawString(Font, Text, titlePosition, ForegroundColor);
                }

                bool closeHover = IsMouseHoverCloseBounds();
                if (closeHover)
                    ctx.FillRectangle(CloseBounds, Theme.Danger);
                ctx.DrawLine(new Vector2(CloseBounds.Left + CloseBounds.Width / 4, CloseBounds.Center.Y),
                    new Vector2(CloseBounds.Right - CloseBounds.Width / 4, CloseBounds.Center.Y),
                    closeHover ? Theme.Text : ForegroundColor, thickness: 1.5f);
                if (!closeHover)
                    ctx.DrawRectangle(CloseBounds, BorderColor);
            }
            ctx.EndBatch();

            // 2/3. 内容子控件：裁剪到工作区（ContentBounds 扣除可见滚动条），由 Panel 基类的自动滚动逻辑维护
            //      PushClip 自动与祖先裁剪区取交集，避免覆盖外层容器的裁剪
            var nonContainerControls = Controls
                .Where(c => !IsSelfManagedControl(c) && IsScrollContent(c))
                .OrderBy(c => c.ZOrder)
                .ToList();
            var containerControls = Controls
                .Where(c => IsSelfManagedControl(c) && IsScrollContent(c))
                .OrderBy(c => c.ZOrder)
                .ToList();
            using (ctx.PushClip(ClientBounds))
            {
                ctx.BeginBatch();
                {
                    foreach (var child in nonContainerControls)
                    {
                        child.Render(gameTime, ctx);
                    }
                }
                ctx.EndBatch();

                foreach (var child in containerControls)
                {
                    if (dialogForm == child) continue;
                    child.Render(gameTime, ctx);
                }
            }

            // 4. 滚动条最后绘制（裁剪到内容区），保证覆盖在溢出内容之上
            if (IsScrollBarVisible(true) || IsScrollBarVisible(false))
            {
                using (ctx.PushClip(ContentBounds))
                {
                    ctx.BeginBatch();
                    DrawScrollBars(gameTime, ctx);
                    ctx.EndBatch();
                }
            }

            // 5. 内容区边框 + 窗体总边框：最终由控件 RT 的整窗圆角遮罩裁剪。
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                ctx.DrawRectangle(ContentBounds, BorderColor);
                ctx.EndBatch();

                ctx.BeginBatch();
                ctx.DrawRectangle(Bounds, BorderColor, thickness: Math.Max(1, Theme.BorderThickness));
                ctx.EndBatch();
            }

            // 6. 模态对话框遮罩 + 对话框（遮罩受祖先裁剪链约束）
            if (dialogForm != null)
            {
                ctx.BeginBatch();
                ctx.FillRectangle(Bounds, new Color(0, 0, 0, 255 / 2));
                ctx.EndBatch();
                ((Control)dialogForm).Draw(gameTime, ctx);
            }
        }

        protected internal override void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (ContentBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)))
            {
                firstMouseDownLocated = ContentBounds;
            }
            else if (IsDraggable && TitleBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && !CloseBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && Desktop.HoveredControl == this)
            {
                firstMouseDownLocated = TitleBounds;
                // 记录抓取偏移，进入锚点拖动（见 Update 中的状态机）
                dragGrabOffset = Desktop.ScreenLocationToDesign(CurrentMouseState.Position) - AbsoluteLocation;
                isDraggingWindow = true;
                Mouse.SetCursor(MouseCursor.SizeAll);
            }
            else if (TitleBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && CloseBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)))
            {
                firstMouseDownLocated = CloseBounds;
            }
            base.OnMouseDown(sender, e);
        }

        protected internal override void OnMouseUp(object sender, MouseEventArgs e)
        {
            isDraggingWindow = false;
            if (IsDraggable)
            {
                Mouse.SetCursor(DefaultCursor);
            }
            base.OnMouseUp(sender, e);
        }

        protected internal override void OnEnter(object sender, EventArgs e)
        {
            base.OnEnter(sender, e);
        }

        protected internal override void OnLeave(object sender, EventArgs e)
        {
            foreach (Control control in Controls.Where(c => c.HasFocus))
            {
                control.LoseFocus();
            }
            base.OnLeave(sender, e);
        }

        protected internal override void OnClicked(object sender, ClickEventArgs e)
        {
            if (IsMouseHoverCloseBounds())
            {
                Hide(FormCloseReason.CloseButton);
            }
            base.OnClicked(sender, e);
        }

        protected internal override void OnKeyPress(object sender, GuiTextInputEventArgs e)
        {
            if (e.Key == Keys.Escape && IsAllowUseEscapeKeyClose)
            {
                Hide(FormCloseReason.EscapeKey);
            }
            base.OnKeyPress(sender, e);
        }

        protected internal virtual void OnHiding(object sender, EventArgs e)
        {
            hiding?.Invoke(sender, e);
        }

        protected internal virtual void OnDialogHiding(object sender, EventArgs e)
        {
            dialogHiding?.Invoke(sender, e);
        }

        protected internal virtual void OnShowing(object sender, EventArgs e)
        {
            showing?.Invoke(sender, e);
        }

        protected internal virtual void OnDialogShowing(object sender, EventArgs e)
        {
            dialogShowing?.Invoke(sender, e);
        }

        /// <summary>ESC 键即将关闭窗体时触发（Hide 执行之前）。子类可覆写自定义 ESC 关闭前后处理。</summary>
        protected internal virtual void OnEscapeClosing(object sender, FormClosedEventArgs e)
        {
            escapeClosing?.Invoke(sender, e);
        }

        /// <summary>ESC 键完成关闭后触发（Hide 执行之后）。</summary>
        protected internal virtual void OnEscapeClosed(object sender, FormClosedEventArgs e)
        {
            escapeClosed?.Invoke(sender, e);
        }

        /// <summary>窗体每次完成 Hide 后触发（无论关闭原因）。</summary>
        protected internal virtual void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            formClosed?.Invoke(sender, e);
        }

        /// <summary>添加子控件：自动下移标题栏高度，并订阅子窗体的对话框事件。</summary>
        public override void AddControl(Control control)
        {
            // 旧语义：Size=内容区 ⇒ 子控件坐标要避开标题栏；资产模式（整窗尺寸）里坐标就是最终位置。
            if (!SizeIncludesTitleBar) control.Location += new Point(0, TitleBounds.Height);
            base.AddControl(control);
            ConstrainContentChildrenToWorkArea();
            if (control is IFormControls win)
            {
                win.DialogShowing += ProcessingShowDialog;
                win.DialogHiding += ProcessingDialogHide;
            }
        }

        /// <summary>添加子控件并按标志自动排布：自动下移标题栏高度，并订阅子窗体的对话框事件。</summary>
        public override void AddControl(Control control, LayoutsFlags flags, int interval = 10)
        {
            if (!SizeIncludesTitleBar) control.Location += new Point(0, TitleBounds.Height);
            base.AddControl(control, flags, interval);
            ConstrainContentChildrenToWorkArea();
            if (control is IFormControls win)
            {
                win.DialogShowing += ProcessingShowDialog;
                win.DialogHiding += ProcessingDialogHide;
            }
        }

        /// <summary>移除子控件：退订其对话框事件。</summary>
        public override Control RemoveControl(Control control)
        {
            if (control is IFormControls win)
            {
                win.DialogShowing -= ProcessingShowDialog;
                win.DialogHiding -= ProcessingDialogHide;
            }
            return base.RemoveControl(control);
        }

        protected void ProcessingShowDialog(object sender, EventArgs e)
        {
            dialogForm = sender as IFormControls;
            foreach (Control c in Controls.Where(c => c != sender)) c.Enabled = false;
        }

        protected void ProcessingDialogHide(object sender, EventArgs e)
        {
            dialogForm = null;
            foreach (Control c in Controls.Where(c => c != sender)) c.Enabled = true;
            Desktop.SetFocus(this);
        }

        /// <summary>鼠标是否悬停在关闭按钮上（无模态子窗体且指针命中关闭区且本窗体为悬停目标时）。</summary>
        public bool IsMouseHoverCloseBounds() => dialogForm == null && CloseBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && Desktop.HoveredControl == this;
    }
}
