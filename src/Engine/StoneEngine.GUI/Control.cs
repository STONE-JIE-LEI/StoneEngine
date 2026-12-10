using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.GUI
{
    /// <summary>文本对齐方式。</summary>
    public enum TextAlign
    {
        /// <summary>左对齐。</summary>
        Left,
        /// <summary>居中对齐。</summary>
        Center,
        /// <summary>右对齐。</summary>
        Right
    }

    /// <summary>标签/页条排版方向。</summary>
    public enum TabOrientation
    {
        /// <summary>水平方向（标签横向排列）。</summary>
        Horizontal,
        /// <summary>垂直方向（标签纵向排列）。</summary>
        Vertical
    }

    /// <summary>
    /// 控件类型标志（位组合）：决定 Desktop/容器的绘制与命中处理方式。
    /// </summary>
    [Flags]
    public enum ControlType
    {
        /// <summary>无特殊类型（普通控件，由容器统一批次绘制）。</summary>
        None = 0,
        /// <summary>容器控件（可包含子控件，如 Panel/GroupBox）。</summary>
        ContainerControl = 1 << 0,
        /// <summary>窗口控件（自管理批次，如 GameForm）。</summary>
        WindowControl = 1 << 1,
        /// <summary>文本控件（需要 TextRenderer 渲染）。</summary>
        TextControl = 1 << 2,
        /// <summary>选择控件（如 ListBox/ComboBox）。</summary>
        SelectionControl = 1 << 3,
        /// <summary>裁剪控件（自身内容超出 Bounds 时裁剪，如 TextBox/TextArea）。</summary>
        ClippingControl = 1 << 4,
        /// <summary>
        /// 自渲染控件：控件自己管理全部 SpriteBatch Begin/End，
        /// Desktop 和容器控件不会为其包裹外部批次。
        /// 用于需要直接调用 TextRenderer.Render() 等渲染器 API 的文本控件
        /// （TextRenderer 内部管理自己的 Begin/End，不能嵌套在外部批次中）。
        /// </summary>
        SelfRenderControl = 1 << 5
    }

    /// <summary>控件边框样式。</summary>
    public enum BorderStyle
    {
        /// <summary>无边框。</summary>
        None,
        /// <summary>绘制普通边框。</summary>
        Normal
    }

    /// <summary>
    /// 锚定标志（位组合）：控件挂载到容器后，按指定的边距基准随容器尺寸变化自动调整位置/尺寸。
    /// </summary>
    [Flags]
    public enum AnchorStyles
    {
        /// <summary>不锚定（保持初始位置）。</summary>
        None = 0,
        /// <summary>锚定左边（保持左距，宽不随容器变化）。</summary>
        Left = 1 << 0,
        /// <summary>锚定上边（保持上距，高不随容器变化）。</summary>
        Top = 1 << 1,
        /// <summary>锚定右边（宽随容器拉伸）。</summary>
        Right = 1 << 2,
        /// <summary>锚定下边（高随容器拉伸）。</summary>
        Bottom = 1 << 3,
        /// <summary>锚定左上角（默认，位置固定）。</summary>
        TopLeft = Top | Left,
        /// <summary>锚定四边（随容器等比拉伸）。</summary>
        All = Left | Top | Right | Bottom,
        /// <summary>在父容器中保持水平和垂直居中（父容器尺寸变化时自动重新居中）。</summary>
        Center = 1 << 4,
        /// <summary>仅水平居中（X 轴随父容器尺寸自动重新居中），垂直轴仍按 Top/Bottom 锚定。
        /// 与 Left/Right 同用时既水平居中又按边距拉伸宽度，居中优先。</summary>
        CenterHorizontal = 1 << 5,
        /// <summary>仅垂直居中（Y 轴随父容器尺寸自动重新居中），水平轴仍按 Left/Right 锚定。
        /// 与 Top/Bottom 同用时既垂直居中又按边距拉伸高度，居中优先。</summary>
        CenterVertical = 1 << 6
    }

    /// <summary>
    /// 控件背景纹理的布局绘制模式。
    /// 与 WinForms 经典定义保持语义一致，覆盖 99% 使用场景。
    /// </summary>
    public enum BackgroundImageLayout
    {
        /// <summary>拉伸填满整个控件区域（X/Y 各自独立，可能不等比变形）。默认值。</summary>
        Stretch,
        /// <summary>平铺：纹理以 1:1 像素在控件范围内 XY 重复铺排。适合斜纹 / 网点 / 格子图案。</summary>
        Tile,
        /// <summary>居中不缩放：保留纹理原始大小，居中显示，超出部分被 Scissor 自然裁掉。</summary>
        Center,
        /// <summary>等比缩放直到一条边贴边，另一条方向居中留白（不变形、完整可见）。适合 LOGO / 插画。</summary>
        Zoom,
        /// <summary>不做任何布局变换，按纹理原始大小从控件左上角(0,0)绘制，超出部分被 Scissor 裁掉。</summary>
        None,
        /// <summary>
        /// 九宫格：四角保持原像素、四边单轴拉伸、中央按 <see cref="BackgroundImageCenterMode"/> 填充。
        /// 边宽见 <see cref="BackgroundImageBorder"/>（<b>源纹理像素</b>）。
        /// <para>用于"圆角面板/窗框/按钮底"这类必须保持边角不变形的背景；边框为 0 时自动退化为 Stretch。</para>
        /// </summary>
        NineSlice,
    }

    /// <summary>
    /// 所有 GUI 控件的基类：提供布局（Location/Size/Bounds/锚定 Anchor）、
    /// 父子层级（<see cref="Controls"/>/<see cref="Parent"/>）、外观（背景/边框/光标）、
    /// 焦点/悬停/事件派发（鼠标/键盘/点击/焦点）、可绑定属性通知与绘制入口。
    /// 具体控件继承本类并覆写 <see cref="ControlType"/>、<see cref="Update"/>、<see cref="Draw"/> 等。
    /// </summary>
    public abstract class Control : IControl, IBindableControl
    {
        private int _zOrder = 0;

        private Point _size;

        private readonly ControlCollection _controls;

        /// <summary>
        /// 构造控件：把自身绑定为 <see cref="ControlCollection"/> 的宿主。
        /// <para>集合钩子需要 owner 才能设置子控件的 <c>Parent</c>、分配 ZOrder、递归传播 Desktop。</para>
        /// </summary>
        protected Control() => _controls = new ControlCollection(this);

        // ==================== 锚点系统字段 ====================
        private AnchorStyles _anchor = AnchorStyles.TopLeft;
        // 到父容器右/下边缘的基准距离（挂载或改 Anchor 时捕获，锚定计算的不变量）
        private int? _anchorRightDist;
        private int? _anchorBottomDist;
        private Control _parent;

        private Desktop desktop = null;

        protected ref readonly MouseState PreviousMouseState => ref _input.PreviousMouse;

        protected ref readonly MouseState CurrentMouseState => ref _input.CurrentMouse;

        protected ref readonly KeyboardState PreviousKeyboardState => ref _input.PreviousKeyboard;

        protected ref readonly KeyboardState CurrentKeyboardState => ref _input.CurrentKeyboard;

        /// <summary>当前指针位置（设计坐标系，绝对坐标）。未挂载时返回 <see cref="Point.Zero"/>。</summary>
        protected Point MouseDesignPosition
            => Desktop?.ScreenLocationToDesign(CurrentMouseState.Position) ?? Point.Zero;

        /// <summary>本控件是否为桌面当前命中的最深控件（悬停目标）。</summary>
        protected bool IsHovered => Desktop?.HoveredControl == this;

        private InputState _input;

        private bool _hasFocus;

        /// <summary>控件显示名（默认 "Control"）。</summary>
        public string Name { get; set; } = "Control";

        /// <summary>控件唯一 Id（可由开发者分配，用于查找）。</summary>
        public long Id { get; set; }

        /// <summary>任意附加标签（业务用）。</summary>
        public object Tag { get; set; }

        /// <summary>
        /// 悬停提示文本：非空时由 <see cref="ToolTip"/> 服务控件在悬停一段时间后显示。
        /// </summary>
        public string ToolTipText { get; set; }

        /// <summary>
        /// 控件级外观行为效果（第一版：圆角）。由 .gui 的 <c>properties.appearanceEffect</c>
        /// 与 <c>properties.cornerRadius</c> 写入；渲染层只读取该对象，不反向修改资产。
        /// </summary>
        public GuiAppearanceEffect AppearanceEffect { get; } = new();

        /// <summary>圆角弧度快捷入口（等价于 <see cref="GuiAppearanceEffect.CornerRadius"/>）。</summary>
        public int CornerRadius
        {
            get => AppearanceEffect.CornerRadius;
            set => AppearanceEffect.CornerRadius = Math.Max(0, value);
        }

        /// <summary>当前是否启用圆角外轮廓。</summary>
        public bool HasRoundedCorners => AppearanceEffect.IsRounded;

        /// <summary>是否为自管理绘制批次的控件（容器/窗口/裁剪/自渲染）。</summary>
        internal bool IsSelfManaged => IsSelfManagedControl(this);

        /// <summary>
        /// 是否参与鼠标命中测试（悬停/点击/焦点）。
        /// 覆盖层控件（如 <see cref="ToolTip"/>）重写为 false，鼠标事件穿透到下方控件。
        /// </summary>
        public virtual bool HitTestVisible => !InputTransparent;

        /// <summary>
        /// 输入穿透：为 true 时本控件不接收鼠标命中/焦点，但容器仍会把命中测试下钻到子控件。
        /// 根布局 Panel 默认穿透，避免全屏空白容器吞掉游戏输入。
        /// </summary>
        public bool InputTransparent { get; set; }

        /// <summary>
        /// 是否为覆盖层控件（如 <see cref="ToolTip"/>）。
        /// 覆盖层不参与普通 ZOrder 绘制排序，由 <see cref="Desktop"/> 按
        /// <see cref="GetOverlayDrawAnchor"/> 返回的锚点插入绘制；
        /// 锚点为 null 表示绘制在所有控件之后（全局最顶层）。
        /// 覆盖层必须是顶层控件（不挂到容器下），因此不会被任何容器裁剪。
        /// </summary>
        public virtual bool IsOverlay => false;

        /// <summary>
        /// 覆盖层控件的绘制锚点：返回一个顶层控件时，本覆盖层紧随其后绘制
        /// （覆盖该控件及其内容，但会被更高层的控件覆盖）；返回 null 表示全局最顶层。
        /// 仅在 <see cref="IsOverlay"/> 为 true 时由 Desktop.Draw 调用。
        /// </summary>
        internal virtual Control GetOverlayDrawAnchor() => null;

        /// <summary>
        /// 容器返回指定子控件的"显示层滚动偏移"（布局坐标 → 屏幕坐标的叠加量）。
        /// 滚动容器（Panel、TabPage 等）通过 override 本方法，
        /// 在不修改子控件 Location（= 纯布局位置）的前提下，
        /// 让 AbsoluteLocation / Bounds / 命中测试自动跟随滚动偏移。
        /// 方向：子控件显示位置 = 布局位置 + 本偏移；滚动向下/向右时本偏移为负。
        /// 默认返回 Point.Zero。
        /// </summary>
        protected internal virtual Point GetChildScrollOffset(Control child) => Point.Zero;

        /// <summary>子控件集合（仅容器类控件使用）。</summary>
        public ControlCollection Controls { get { return _controls; } }

        /// <summary>控件类型标志（决定绘制/命中处理方式，子类覆写）。</summary>
        public virtual ControlType ControlType { get; } = ControlType.None;

        /// <summary>相对父容器的布局位置。</summary>
        public virtual Point Location { get; set; }

        /// <summary>控件在世界（桌面）坐标系的绝对位置（含父链偏移与滚动偏移叠加）。</summary>
        public virtual Point AbsoluteLocation
        {
            get
            {
                var baseLocation = Parent?.AbsoluteLocation ?? Point.Zero;
                // 父容器可能是滚动容器，叠加其提供的显示偏移
                var scrollOffset = Parent?.GetChildScrollOffset(this) ?? Point.Zero;
                return baseLocation + Location + scrollOffset;
            }
        }

        /// <summary>是否可以获取焦点（启用且可见）。</summary>
        public bool CanFocus { get { return Enabled && Visible; } }

        /// <summary>当前是否拥有焦点。</summary>
        public bool HasFocus { get { return _hasFocus; } }

        private bool _enabled = true;

        /// <summary>
        /// 是否启用（false 时控件不响应输入/不参与命中）。
        /// 变更触发 <see cref="OnEnabledChanged"/> 与 <see cref="OnPropertyChanged"/>。
        /// </summary>
        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                OnEnabledChanged();
                OnPropertyChanged(nameof(Enabled));
            }
        }

        private bool _visible = true;

        /// <summary>
        /// 是否可见（false 时不绘制且不参与命中）。
        /// 变更触发 <see cref="OnVisibleChanged"/> 与 <see cref="OnPropertyChanged"/>。
        /// </summary>
        public bool Visible
        {
            get => _visible;
            set
            {
                if (_visible == value) return;
                _visible = value;
                OnVisibleChanged();
                OnPropertyChanged(nameof(Visible));
            }
        }

        private UIThemeData _themeOverride;

        /// <summary>
        /// 主题覆盖（null = 继承父容器/桌面/全局主题）。
        /// 设置后本控件及其子树按该主题渲染；Draw 时逐帧解析，运行时替换即时换肤、无需重建控件。
        /// </summary>
        public UIThemeData ThemeOverride
        {
            get => _themeOverride;
            set => _themeOverride = value;
        }

        /// <summary>
        /// 当前生效主题（解析链：ThemeOverride → Parent.Theme → Desktop.Theme → UITheme.Current）。
        /// 每次访问即时解析——任何一层切换主题（UITheme.Apply / Desktop.Theme / ThemeOverride）
        /// 均无需重建控件、无需失效缓存，下一帧绘制即生效。
        /// </summary>
        public UIThemeData Theme => _themeOverride ?? _parent?.Theme ?? Desktop?.Theme ?? UITheme.Current;

        private Color? _backgroundColor;

        /// <summary>背景色的主题回退值（颜色未显式设置时使用）。基类默认透明（不绘制背景）；需要主题底色的子类重写本属性（如 GameForm → Theme.SurfaceWindow）。</summary>
        protected virtual Color DefaultBackgroundColor => default;

        /// <summary>
        /// 背景色（null 槽位 = 跟随主题回退值；透明则不绘制背景）。
        /// 变更触发 <see cref="OnPropertyChanged"/>；显式赋值即为本地覆盖，主题切换不影响已赋值的控件。
        /// </summary>
        public Color BackgroundColor
        {
            get => _backgroundColor ?? DefaultBackgroundColor;
            set
            {
                if (_backgroundColor == value) return;
                _backgroundColor = value;
                OnPropertyChanged(nameof(BackgroundColor));
            }
        }

        /// <summary>
        /// 清除显式背景色，回到主题默认（<see cref="DefaultBackgroundColor"/>）。
        /// <para>
        /// 与编辑器的「使用默认」开关配套：清空资产值时必须真正把控件槽位置回 null，
        /// 否则 getter 仍返回旧颜色，看起来"恢复默认没反应"（实测反馈）。
        /// </para>
        /// </summary>
        public void ClearBackgroundColor()
        {
            if (_backgroundColor == null) return;
            _backgroundColor = null;
            OnPropertyChanged(nameof(BackgroundColor));
        }

        /// <summary>边框颜色的主题回退值。基类默认主题边框色；特殊子类可重写（如 ToolTip → Theme.Accent）。</summary>
        protected virtual Color DefaultBorderColor => Theme.Border;

        private Color? _borderColor;

        /// <summary>边框颜色（null 槽位 = 跟随主题回退值）。变更触发 <see cref="OnPropertyChanged"/>。</summary>
        public Color BorderColor
        {
            get => _borderColor ?? DefaultBorderColor;
            set
            {
                if (_borderColor == value) return;
                _borderColor = value;
                OnPropertyChanged(nameof(BorderColor));
            }
        }

        /// <summary>
        /// 清空一个「null = 跟随主题」的颜色槽位并通知变更（派生类的 <c>ClearXxxColor()</c> 复用）。
        /// <para>★ 属性框删键只影响资产；控件里的 <c>Color?</c> 槽位必须显式置 null 才会回到主题色，
        /// 否则「恢复默认」看起来没反应。</para>
        /// </summary>
        protected void ClearColorSlot(ref Color? slot, string propertyName)
        {
            if (slot == null) return;
            slot = null;
            OnPropertyChanged(propertyName);
        }

        /// <summary>
        /// 清除本地边框色（回到 <see cref="DefaultBorderColor"/> 的主题回退值）。
        /// <para>★ 属性框删键只影响资产；活控件的 <c>_borderColor</c> 槽位必须显式置 null 才会跟随主题，
        /// 否则「恢复默认」看起来没反应。</para>
        /// </summary>
        public void ClearBorderColor()
        {
            if (_borderColor == null) return;
            _borderColor = null;
            OnPropertyChanged(nameof(BorderColor));
        }

        /// <summary>任意属性变更后的统一通知钩子（propertyName 为 CLR 属性名）。派生类可 override 响应变更。</summary>
        protected virtual void OnPropertyChanged(string propertyName) { }

        /// <summary>启用状态变更钩子（Enabled 刚发生变化后调用）。派生类可 override。</summary>
        protected virtual void OnEnabledChanged() { }

        /// <summary>可见状态变更钩子（Visible 刚发生变化后调用）。派生类可 override。</summary>
        protected virtual void OnVisibleChanged() { }

        /// <summary>控件在绝对坐标系的边界。</summary>
        public virtual Rectangle Bounds
        {
            get
            {
                return new Rectangle(AbsoluteLocation, Size);
            }
        }

        /// <summary>相对父容器的边界（位置为 <see cref="Location"/>）。</summary>
        public virtual Rectangle RelativeBounds { get { return new Rectangle(Location, Bounds.Size); } }

        /// <summary>控件尺寸（赋值触发 <see cref="IControl.Resize"/> 事件）。</summary>
        public virtual Point Size
        {
            get 
            {
                return _size; 
            }
            set
            {
                _size = value;
                OnResize(this, EventArgs.Empty);
            }
        }

        /// <summary>控件宽度（像素）。</summary>
        public virtual int Width
        {
            get { return Size.X; }
            set { Size = new Point(value, Size.Y); }
        }

        /// <summary>控件高度（像素）。</summary>
        public virtual int Height
        {
            get { return Size.Y; }
            set { Size = new Point(Size.X, value); }
        }

        /// <summary>默认鼠标光标（悬停/点击时应用）。</summary>
        public MouseCursor DefaultCursor { get; set; } = MouseCursor.Arrow;

        /// <summary>
        /// 背景纹理（可为 null）。当不为 null 时按 <see cref="BackgroundImageLayout"/> 规则绘制在 <see cref="BackgroundColor"/> 之上，
        /// 支持透明叠加（纹理 Alpha 通道透出底色）。资源生命周期由外部管理，控件不负责 Dispose。
        /// </summary>
        public Texture2D BackgroundImage { get; set; }

        /// <summary>背景纹理布局绘制模式。默认 Stretch（拉伸填满）。</summary>
        public BackgroundImageLayout BackgroundImageLayout { get; set; } = BackgroundImageLayout.Stretch;

        /// <summary>
        /// 九宫格边宽（<b>源纹理像素</b>）：仅 <see cref="BackgroundImageLayout.NineSlice"/> 生效。
        /// 全 0 = 未设置，布局自动退化为 Stretch（旧资产零影响）。
        /// </summary>
        public NineSliceBorder BackgroundImageBorder { get; set; } = NineSliceBorder.Zero;

        /// <summary>九宫格中央填充方式（默认拉伸）。</summary>
        public NineSliceCenterMode BackgroundImageCenterMode { get; set; } = NineSliceCenterMode.Stretch;

        /// <summary>
        /// 控件字体（默认 null）。文本控件在挂载到桌面时若仍为空，
        /// 会由 <see cref="Desktop"/> setter 自动回退为父容器字体或桌面默认字体
        /// （<see cref="Desktop.DefaultFont"/>）。子类（Label/Button/Panel 等）通常
        /// <c>override</c> 本属性以把字体路由到内部渲染对象。
        /// <para>
        /// 已挂载到桌面（<see cref="Desktop"/> != null）后若运行时显式赋值，会触发
        /// <see cref="OnFontChanged"/>，使子类按新字体重建布局（折行、最小高度、富文本重排等）。
        /// 构造期与挂载前 <see cref="Desktop"/> 尚为 null，此时赋值不触发该钩子，避免内部状态未就绪时报错；
        /// 挂载时刻由 <see cref="Desktop"/> setter 统一触发一次。
        /// </para>
        /// </summary>
        private IFont _font;

        public virtual IFont Font
        {
            get => _font;
            set
            {
                if (ReferenceEquals(_font, value)) return;
                // 退订旧字体的重载事件，订阅新字体——字体就地改字号（FontSize）时即时重排。
                if (_font != null) _font.FontChanged -= OnFontReloaded;
                _font = value;
                if (_font != null) _font.FontChanged += OnFontReloaded;
                // 仅已挂载时触发：构造/挂载前 Desktop 为 null，避免提前重建；
                // 挂载时刻由 Desktop setter 显式触发一次，覆盖显式字体场景。
                if (desktop != null)
                    OnFontChanged();
            }
        }

        /// <summary>字体就地重载（FontSize 改变）后的回调，触发布局重建。</summary>
        private void OnFontReloaded() => OnFontChanged();

        /// <summary>
        /// 字体在挂载时经回退解析被赋值后触发的钩子。需要按字体重建布局的控件
        /// （如 <see cref="RichTextBox"/>/<see cref="TextArea"/>/<see cref="TextBox"/>）应 override 本方法。
        /// 基类默认为空实现。
        /// </summary>
        protected virtual void OnFontChanged() { }

        // ==================== 字体重载（运行时改字号立即生效） ====================
        // 字体本身已内置重载能力：FontStashSharpFont 在构造时自动获得默认 FontFactory，
        // 写 FontSize 会就地按新字号从同一 FontSystem 重新解析并触发 FontChanged，
        // 控件订阅该事件即时重排。无需在 Control 上单独维护工厂或注册步骤。

        private float _desiredFontSize = 16f;
        private bool _desiredFontSizeSet;

        /// <summary>
        /// 当前字号（像素）。读操作返回当前字体字号；写操作直接转发到 <see cref="Font"/>.<c>FontSize</c>，
        /// 字体据此就地按新字号重载（复用同一 FontSystem/图集，不改变字体资源本身）并触发
        /// <see cref="IFont.FontChanged"/>，使控件立即按新字号重建布局（折行、最小高度、富文本重排等）。
        /// <para>
        /// 字体来自 FontLoader 时已在构造时自动附带默认 <see cref="IFont.FontFactory"/>，因此无需任何注册即可生效；
        /// 例如 <c>myButton.FontSize = 28;</c> 即可让按钮立即以 28px 重排。
        /// </para>
        /// <para>
        /// 若控件尚未挂载（<see cref="Font"/> 为 null）时设置本属性，期望值会被缓存，
        /// 挂载回退解析字体后优先应用该期望值（覆盖继承来的父容器字号）。
        /// 未显式设置过本属性的子控件挂载时，会完整继承父容器当前字号，而不是被默认 16px 覆盖。
        /// </para>
        /// </summary>
        public float FontSize
        {
            get => Font?.FontSize ?? _desiredFontSize;
            set
            {
                _desiredFontSize = value;
                _desiredFontSizeSet = true;
                // 字体就地重载并触发 FontChanged -> OnFontChanged 即时重排。
                // 字体尚未挂载（Font 为 null）时仅缓存期望字号，待挂载回退后应用。
                if (Font != null)
                    Font.FontSize = value;
            }
        }

        /// <summary>锚定标志位。设置时会以当前布局位置为新的锚定基准。</summary>
        public virtual AnchorStyles Anchor
        {
            get => _anchor;
            set
            {
                if (_anchor == value) return;
                _anchor = value;
                // 改变锚点类型时，以当前布局位置为新的锚定基准
                CaptureAnchorDistances();
                // 如果已经挂在父容器下，立即应用一次新锚定
                _parent?.PerformChildLayout(this);
            }
        }

        /// <summary>
        /// 父容器。挂载/变更时捕获锚定基准并立即应用一次锚定布局。
        /// 变更后触发 <see cref="OnParentChanged"/> 与 <see cref="ParentChanged"/> 事件。
        /// </summary>
        public virtual Control Parent
        {
            get => _parent;
            set
            {
                if (_parent == value) return;
                var oldParent = _parent;
                _parent = value;
                // 挂载到新父容器时捕获锚定基准
                CaptureAnchorDistances();
                // 若父容器已存在，立即应用一次锚定（保证挂载时位置就正确）
                _parent?.PerformChildLayout(this);
                // 生命周期通知：新钩子 + 兼容事件
                OnParentChanged(oldParent);
            }
        }

        /// <summary>父容器变更后触发（含移出父容器，此时新父为 null）。</summary>
        public event EventHandler ParentChanged;

        /// <summary>父容器变更钩子（<paramref name="oldParent"/> 为变更前的父容器，可为 null）。派生类可 override。</summary>
        protected internal virtual void OnParentChanged(Control oldParent)
        {
            ParentChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 所属桌面（顶级控件由 Desktop.AddControl 注入，嵌套子树由 <see cref="AddControl"/> 递归传播）。
        /// 赋值按方向触发生命周期钩子：
        /// null → 非null 触发 <see cref="OnAddedToDesktop"/>（内部再触发 <see cref="GotDesktop"/> 兼容事件）；
        /// 非null → null 触发 <see cref="OnRemovedFromDesktop"/>。
        /// </summary>
        public Desktop Desktop
        {
            get
            {
                return desktop;
            }
            set
            {
                var oldDesktop = desktop;
                desktop = value;
                if (oldDesktop == null && desktop != null)
                {
                    // —— 挂载（null → 非null）——
                    // 字体回退解析：控件挂载到桌面且未显式指定字体时，
                    // 优先使用父容器已解析的字体，否则回退到桌面默认字体（惰性创建）。
                    // 解析发生在挂载这一静止时刻，且父容器先于子控件被解析，
                    // 因此 Parent?.Font 此刻已是父容器的最终字体。
                    if (Font == null)
                    {
                        // 字体回退：优先父容器，否则桌面默认。
                        // 为避免共享同一字体资源导致"一处改字号影响多处"，经字体的 FontFactory
                        // 克隆出本控件独立的字体实例（复用同一 FontSystem/图集，不泄漏）。
                        var baseFont = Parent?.Font ?? desktop.DefaultFont;
                        Font = baseFont.FontFactory != null
                            ? baseFont.FontFactory(new FontRequest(baseFont.FontSize))
                            : baseFont;
                        // 若挂载前用户已显式设置过字号，则覆盖继承来的字号；
                        // 否则完整继承父容器/桌面默认的当前字号（默认的 _desiredFontSize=16 不应覆盖继承值）。
                        if (_desiredFontSizeSet && Math.Abs(_desiredFontSize - Font.FontSize) > 1e-3f)
                            Font.FontSize = _desiredFontSize;
                    }
                    else
                    {
                        // 已显式指定字体：挂载时仍需按该字体重建一次布局（折行/最小高度等）。
                        OnFontChanged();
                    }
                    // 顶级控件（Parent == null）：以 Desktop 为锚定参考。
                    // 子控件（Parent != null）：由 Parent 链条负责，这里不需要额外捕获。
                    if (_parent == null)
                    {
                        CaptureAnchorDistancesAgainstDesktop();
                        // 立即应用一次，保证挂载时就与当前 Desktop 尺寸对齐
                        ApplyAnchorsAgainstSize(desktop.Width, desktop.Height);
                    }
                    // 生命周期钩子：先新钩子（OnAddedToDesktop），再兼容旧事件（TabControl 等覆写 OnGotDesktop）
                    OnAddedToDesktop();
                    OnGotDesktop(this, EventArgs.Empty);
                }
                else if (oldDesktop != null && desktop == null)
                {
                    // —— 卸载（非null → null）——
                    OnRemovedFromDesktop();
                }
            }
        }

        /// <summary>
        /// 控件挂载到 <see cref="Desktop"/> 后触发（含子树传播路径上每个控件）。
        /// 派生类在此做一次性初始化（资源订阅、默认页创建等）。
        /// </summary>
        protected internal virtual void OnAddedToDesktop() { }

        /// <summary>
        /// 控件从 <see cref="Desktop"/> 移除后触发（含子树传播路径上每个控件）。
        /// 派生类在此对称释放 <see cref="OnAddedToDesktop"/> 中订阅的资源。
        /// </summary>
        protected internal virtual void OnRemovedFromDesktop() { }

        /// <summary>绘制层级（越大越靠上；仅已挂载到 Desktop/父容器时生效）。</summary>
        public int ZOrder
        {
            get { return _zOrder; }
            set
            {
                if (Desktop != null || Parent != null && value >= 0)
                {
                    _zOrder = value;
                }
            }
        }

        /// <summary>边框样式（None/Normal）。</summary>
        public virtual BorderStyle BorderStyle { get; set; } = BorderStyle.None;

        /// <summary>鼠标进入控件区域时触发（参数含指针设计坐标）。</summary>
        public event EventHandler<MouseEventArgs> MouseHover;

        /// <summary>鼠标离开控件区域时触发（参数含指针设计坐标）。</summary>
        public event EventHandler<MouseEventArgs> MouseLeave;

        /// <summary>鼠标按键按下时触发（参数含按键与指针设计坐标）。</summary>
        public event EventHandler<MouseEventArgs> MouseDown;

        /// <summary>鼠标按键松开时触发（参数含按键与指针设计坐标）。</summary>
        public event EventHandler<MouseEventArgs> MouseUp;

        /// <summary>鼠标在控件区域内移动时触发（参数含指针设计坐标）。</summary>
        public event EventHandler<MouseEventArgs> MouseMove;

        /// <summary>键盘按键按下时触发（订阅者可置 e.Handled 消费按键）。</summary>
        public event EventHandler<KeyEventArgs> KeyDown;

        /// <summary>键盘按键松开时触发（订阅者可置 e.Handled 消费按键）。</summary>
        public event EventHandler<KeyEventArgs> KeyUp;

        /// <summary>字符输入（含中文输入法组合字符）时触发；e.Handled = true 后不再向父容器冒泡。</summary>
        public event EventHandler<GuiTextInputEventArgs> KeyPress;

        /// <summary>控件获得焦点时触发。</summary>
        public event EventHandler Enter;

        /// <summary>控件失去焦点时触发。</summary>
        public event EventHandler Leave;

        /// <summary>控件被点击（按下并在同控件上松开）时触发；e.Handled = true 可拦截默认后续行为。</summary>
        public event EventHandler<ClickEventArgs> Click;

        /// <summary>控件尺寸变化时触发。</summary>
        public event EventHandler Resize;

        /// <summary>控件被添加到 Desktop 时触发。</summary>
        public event EventHandler GotDesktop;

        // ==================== IBindableControl ====================

        /// <summary>
        /// 可绑定属性变更事件。子类在可绑定属性的 setter 末尾调用
        /// <see cref="RaiseBindablePropertyChanged"/> 即可通知 Binding 同步。
        /// </summary>
        public event EventHandler<BindablePropertyChangedEventArgs> BindablePropertyChanged;

        /// <summary>触发可绑定属性变更通知。</summary>
        protected void RaiseBindablePropertyChanged(string propertyName)
        {
            BindablePropertyChanged?.Invoke(this, new BindablePropertyChangedEventArgs(propertyName));
        }

        /// <summary>
        /// 每帧更新：填充输入快照、处理键盘响应（仅焦点控件）。
        /// 鼠标事件由 <see cref="Desktop"/> 以命中驱动方式集中派发（悬停即接收，不再依赖焦点）。
        /// 派生控件的自定义每帧逻辑（拖拽状态机、滚轮等）应 override 本方法并在 base 调用后实现。
        /// </summary>
        /// <param name="gameTime">游戏时间。</param>
        /// <param name="input">本帧输入快照。</param>
        internal void Update(GameTime gameTime, ref InputState input) => UpdateCore(gameTime, ref input);

        /// <summary>
        /// 子类覆写：每帧逻辑（拖拽状态机、滚轮等）。
        /// <para>★ 2026-12-03：驱动入口 <c>Update</c> 改为 <c>internal</c> —— 外部与脚本都无法调用
        /// <c>control.Update(...)</c>；子类只覆写本方法。</para>
        /// </summary>
        protected virtual void UpdateCore(GameTime gameTime, ref InputState input)
        {
            if (Enabled == false) return;
            _input = input;
            if (HasFocus)
            {
                UpdateKeyboardResponse(gameTime);
            }
        }

        /// <summary>绘制控件（子类实现具体绘制逻辑）。</summary>
        /// <param name="gameTime">游戏时间。</param>
        /// <param name="ctx">安全绘制门面（桌面每帧创建、沿控件树共享）：普通控件直接调用绘制基元
        /// （批次由桌面/容器开启）；self-managed 控件用 <see cref="UIDrawContext.BeginBatch"/>/
        /// <see cref="UIDrawContext.EndBatch"/> 自管批次，用 <see cref="UIDrawContext.PushClip"/>
        /// 管理裁剪（自动与祖先裁剪取交集、离栈自动恢复）。</param>
        internal void Draw(GameTime gameTime, UIDrawContext ctx) => DrawCore(gameTime, ctx);

        /// <summary>
        /// 子类实现：具体绘制逻辑。
        /// <para>★ 2026-12-03：驱动入口 <c>Draw</c> 改为 <c>internal</c> —— 外部无法直接绘制某个控件
        /// （会绕过圆角作用域、裁剪栈与批次管理）；子类实现本方法。</para>
        /// </summary>
        protected abstract void DrawCore(GameTime gameTime, UIDrawContext ctx);

        /// <summary>获得焦点（可见、启用且父链可用时生效，并触发 Enter 事件）。</summary>
        public virtual void SetFocus()
        {
            if (Visible && Enabled && (Parent == null || Parent.Visible && Parent.Enabled))
            {
                _hasFocus = true;
                OnEnter(this, EventArgs.Empty);
            }
        }

        /// <summary>释放焦点（触发 Leave 事件）。</summary>
        public virtual void LoseFocus()
        {
            _hasFocus = false;
            //触发焦点事件
            OnLeave(this, EventArgs.Empty);
        }

        /// <summary>
        /// Click 事件分发。派生类可 override 在事件前后注入行为；
        /// 事件处理器将 e.Handled 置 true 后，Desktop 层的默认后续判定（如父级点击链）会跳过。
        /// </summary>
        protected internal virtual void OnClicked(object sender, ClickEventArgs e)
        {
            if (!CanFocus) return;
            Click?.Invoke(sender, e);
        }

        /// <summary>MouseHover 事件分发（派生类可 override 注入悬停行为）。</summary>
        protected internal virtual void OnMouseHover(object sender, MouseEventArgs e)
        {
            if (!CanFocus) return;
            Mouse.SetCursor(DefaultCursor);
            MouseHover?.Invoke(sender, e);
        }

        /// <summary>MouseLeave 事件分发（派生类可 override 注入离开行为）。</summary>
        protected internal virtual void OnMouseLeave(object sender, MouseEventArgs e)
        {
            if (!CanFocus) return;
            if (Parent != null)
            {
                Mouse.SetCursor(Parent.DefaultCursor);
            }
            else
            {
                Mouse.SetCursor(MouseCursor.Arrow);
            }
            MouseLeave?.Invoke(sender, e);
        }

        /// <summary>MouseMove 事件分发（派生类可 override 注入移动行为）。</summary>
        protected internal virtual void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!CanFocus) return;
            MouseMove?.Invoke(sender, e);
        }

        /// <summary>MouseDown 事件分发（派生类可 override 注入按下行为）。</summary>
        protected internal virtual void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (!CanFocus) return;
            MouseDown?.Invoke(sender, e);
        }

        /// <summary>MouseUp 事件分发（派生类可 override 注入松开行为）。</summary>
        protected internal virtual void OnMouseUp(object sender, MouseEventArgs e)
        {
            if (!CanFocus) return;
            MouseUp?.Invoke(sender, e);
        }

        /// <summary>KeyDown 事件分发（派生类可 override 拦截/增强按键处理）。</summary>
        protected internal virtual void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!CanFocus) return;
            KeyDown?.Invoke(sender, e);
        }

        /// <summary>KeyUp 事件分发（派生类可 override 拦截/增强按键处理）。</summary>
        protected internal virtual void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (!CanFocus) return;
            KeyUp?.Invoke(sender, e);
        }

        /// <summary>
        /// KeyPress 事件分发：事件触发后若 e.Handled 为 false 则继续向父容器冒泡（单向冒泡），
        /// 派生类或订阅者置 e.Handled = true 可终止冒泡。
        /// </summary>
        protected internal virtual void OnKeyPress(object sender, GuiTextInputEventArgs e)
        {
            if (!CanFocus) return;
            KeyPress?.Invoke(sender, e);
            if (!e.Handled)
            {
                Parent?.OnKeyPress(sender, e);
            }
        }

        protected internal virtual void OnEnter(object sender, EventArgs e)
        {
            Enter?.Invoke(sender, e);
        }

        protected internal virtual void OnLeave(object sender, EventArgs e)
        {
            Leave?.Invoke(sender, e);
        }

        protected internal virtual void OnResize(object sender, EventArgs e)
        {
            // 自身尺寸变化时，无论能否聚焦都必须重排子控件锚定
            // （例如 Visible=false 时改 Size，下次显示时子控件位置仍要正确）
            PerformLayout();
            if (!CanFocus) return;
            Resize?.Invoke(sender, e);
        }

        // ==================== 锚点系统核心方法 ====================

        /// <summary>
        /// 捕获当前位置到父容器边缘的基准距离，作为锚定计算的不变量。
        /// 调用时机：Parent setter、Anchor setter、用户手工调整 Location/Size 后。
        /// 可重入，幂等。
        /// 
        /// 重要约束：**绝对不能**把基准距离重置为 null。
        ///   - 顶级控件（Parent==null）：如果有 Desktop，立即 AgainstDesktop 捕获；
        ///   - 否则保持基准不变（静默 return）。
        ///   一旦置 null，会在父容器 resize 的中间态触发"懒捕获"，
        ///   用"新父容器尺寸 + 旧控件 Size"的错误组合捕获到畸形边距，
        ///   下次 resize 就会出现尺寸越改越偏的累积误差。
        /// </summary>
        internal void CaptureAnchorDistances()
        {
            if (_parent == null)
            {
                // 顶级控件：优先 AgainstDesktop 捕获；没有 Desktop 时保留原有基准，绝不置 null
                if (desktop != null)
                {
                    CaptureAnchorDistancesAgainstDesktop();
                }
                return;
            }
            // 使用当前实际布局位置计算：用户调整 Location/Size 后改 Anchor / Parent，
            // 以"当前视觉位置"为新基准，符合直觉
            _anchorRightDist = _parent.Width - (Location.X + Width);
            _anchorBottomDist = _parent.Height - (Location.Y + Height);
        }

        /// <summary>顶级控件：以当前 Desktop 尺寸为参考捕获锚定基准距离。</summary>
        internal void CaptureAnchorDistancesAgainstDesktop()
        {
            if (desktop == null) return;
            _anchorRightDist = desktop.Width - (Location.X + Width);
            _anchorBottomDist = desktop.Height - (Location.Y + Height);
        }

        /// <summary>
        /// 以**当前布局**重新捕获锚定边距并立即重排一次。
        /// <para>
        /// 用途：设计分辨率重新适配（窗口 resize / 编辑器视口尺寸变化）后，控件的位置/尺寸
        /// 已按新比例重写，锚定边距必须同步以新矩形为基准；否则下一次 resize 会按旧比例跳动。
        /// </para>
        /// </summary>
        public void RecaptureAnchors()
        {
            if (_parent != null)
            {
                CaptureAnchorDistances();
                _parent.PerformChildLayout(this);
            }
            else if (desktop != null)
            {
                CaptureAnchorDistancesAgainstDesktop();
                ApplyAnchorsAgainstSize(desktop.Width, desktop.Height);
            }
        }

        /// <summary>
        /// 锚定规则计算：纯函数（无副作用），返回新的布局位置/尺寸和变更标记。
        /// 由 PerformChildLayout 和 ApplyAnchorsAgainstSize（Desktop 路径）共用。
        /// </summary>
        private static (Point loc, Point size, bool locChanged, bool szChanged) CalculateAnchor(
            Point curLoc, Point curSize, AnchorStyles anchor,
            int rightDist, int bottomDist, int parentW, int parentH)
        {
            if (anchor == AnchorStyles.None)
            {
                return (curLoc, curSize, false, false);
            }

            // 分轴解析：水平/垂直各自决定「居中 / 拉伸 / 贴边」
            bool centerX = (anchor & (AnchorStyles.Center | AnchorStyles.CenterHorizontal)) != 0;
            bool centerY = (anchor & (AnchorStyles.Center | AnchorStyles.CenterVertical)) != 0;
            bool hasL = (anchor & AnchorStyles.Left) != 0;
            bool hasR = (anchor & AnchorStyles.Right) != 0;
            bool hasT = (anchor & AnchorStyles.Top) != 0;
            bool hasB = (anchor & AnchorStyles.Bottom) != 0;

            int nx = curLoc.X, ny = curLoc.Y;
            int nw = curSize.X, nh = curSize.Y;

            // ---------- 水平 ----------
            if (centerX)
            {
                // 水平居中：位置居中，宽度不随容器拉伸（忽略 Left/Right 的拉伸语义）
                nx = (parentW - nw) / 2;
            }
            else if (hasL && hasR)
            {
                nw = parentW - nx - rightDist;
                if (nw < 0) nw = 0;
            }
            else if (hasR && !hasL)
            {
                nx = parentW - rightDist - nw;
            }

            // ---------- 垂直 ----------
            if (centerY)
            {
                // 垂直居中：位置居中，高度不随容器拉伸（忽略 Top/Bottom 的拉伸语义）
                ny = (parentH - nh) / 2;
            }
            else if (hasT && hasB)
            {
                nh = parentH - ny - bottomDist;
                if (nh < 0) nh = 0;
            }
            else if (hasB && !hasT)
            {
                ny = parentH - bottomDist - nh;
            }

            bool locChanged = (nx != curLoc.X) || (ny != curLoc.Y);
            bool szChanged = (nw != curSize.X) || (nh != curSize.Y);
            return (new Point(nx, ny), new Point(nw, nh), locChanged, szChanged);
        }

        /// <summary>让所有直接子控件按锚点规则重新布局。</summary>
        protected internal void PerformLayout()
        {
            foreach (var child in _controls)
            {
                PerformChildLayout(child);
            }
        }

        /// <summary>
        /// 对单个子控件应用锚点规则。
        /// 由父控件在 Resize 或子控件挂载时调用；也可由子控件在 Anchor 改变后请求父控件调用。
        /// </summary>
        protected internal void PerformChildLayout(Control child)
        {
            // 防御：子控件可能在布局过程中被从 Controls 中移除
            if (!ReferenceEquals(child._parent, this)) return;

            // 注意：此处**不**做"懒捕获"。
            // 锚定基准距离的唯一捕获时机是三个"静止时刻"：Parent setter、Anchor setter、Desktop setter。
            // 若在此处（父容器尺寸已变、子控件Location/Size仍是旧值的中间态）做懒捕获，
            // 会用"新父尺寸 + 旧控件位置"的错误组合捕获到畸形边距，下次resize尺寸越跑越偏。
            // 所有合法控件在抵达 PerformChildLayout 之前，基准必然已通过上述入口被捕获。

            var result = CalculateAnchor(
                child.Location, child.Size, child._anchor,
                child._anchorRightDist ?? 0,
                child._anchorBottomDist ?? 0,
                Width, Height);

            // 无锚定变化时仍需递归——子控件的子控件可能有自己的锚定
            if (!result.locChanged && !result.szChanged)
            {
                child.PerformLayout();
                return;
            }

            if (result.locChanged) child.Location = result.loc;
            if (result.szChanged) child.Size = result.size;
            child.PerformLayout();
        }

        /// <summary>
        /// 以指定父容器宽高为参考，对本控件应用一次锚定规则。
        /// 供 Desktop（非 Control 继承）对顶级控件触发布局时使用。
        /// 等价于父控件 Control 视角下的 PerformChildLayout(this)。
        /// </summary>
        internal void ApplyAnchorsAgainstSize(int parentW, int parentH)
        {
            // 注意：此处**不**做"懒捕获"，理由同 PerformChildLayout——
            // resize 中间态用旧 Location/Size + 新父尺寸捕获基准会造成尺寸越改越偏累积误差。
            // 基准仅在 Parent/Anchor/Desktop 三个 setter 中的静止时刻捕获。

            var result = CalculateAnchor(
                Location, Size, _anchor,
                _anchorRightDist ?? 0,
                _anchorBottomDist ?? 0,
                parentW, parentH);

            if (!result.locChanged && !result.szChanged)
            {
                PerformLayout();   // 递归子控件链
                return;
            }

            if (result.locChanged) Location = result.loc;
            if (result.szChanged) Size = result.size;
            PerformLayout();
        }

        // ==================== 外观绘制作用域 ====================

        /// <summary>
        /// 带外观行为的绘制入口：把本控件的圆角边界压入 <see cref="UIDrawContext"/>，
        /// 控件内部的 FillRectangle/DrawRectangle 只有在与自身外边界匹配时才使用圆角。
        /// <para>
        /// 容器和桌面必须调用 <see cref="Render"/>，不要直接调用 <see cref="Draw"/>，
        /// 否则嵌套控件拿不到自己的圆角作用域。
        /// </para>
        /// </summary>
        internal void Render(GameTime gameTime, UIDrawContext ctx)
        {
            // 统一公式：所有控件都以最终 Bounds 为工作区，圆角 RT 裁掉工作区外的全部内容。
            int radius = AppearanceEffect.EffectiveRadius(Bounds);
            if (radius > 0)
            {
                // 组合控件：内部子控件共享同一外观行为（NumericUpDown 等不需要各自写圆角逻辑）。
                if (this is CompositeControl composite)
                    composite.SyncAppearanceToChildren();
                RoundedControlRenderer.Render(this, gameTime, ctx, Bounds, radius);
                return;
            }

            using (ctx.PushAppearance(Bounds, 0))
                DrawCore(gameTime, ctx);
        }

        // ==================== 背景绘制 ====================

        /// <summary>
        /// 统一的控件背景绘制入口。先填 <see cref="BackgroundColor"/>（非透明时），
        /// 再按 <see cref="BackgroundImageLayout"/> 规则绘制 <see cref="BackgroundImage"/>（若存在）。
        /// 绘制在调用方已 Begin 的 SpriteBatch 内进行，本方法内部绝不调用 Begin/End。
        /// 默认实现对所有控件生效，子类若需要异形裁剪/特效（如圆角、边框+贴图叠加）可 override。
        /// </summary>
        /// <param name="batch">已开启批次的 SpriteBatch（由控件自己的 Draw 或容器包裹的 Batch 负责 Begin/End）。</param>
        /// <param name="area">背景绘制区域（通常 = 控件 Bounds，或传入扣除边框后的内部区域）。</param>
        protected internal virtual void DrawBackground(SpriteBatch batch, Rectangle area)
        {
            // Step 1: 底色（A == 0 跳过，避免毫无意义的 Fill 调用）
            if (BackgroundColor.A > 0)
            {
                int radius = AppearanceEffect.EffectiveRadius(area);
                if (radius > 0)
                    RoundedRectangleMask.Fill(batch, area, radius, BackgroundColor);
                else
                    batch.FillRectangle(area, BackgroundColor);
            }

            // Step 2: 背景纹理（按 Layout 绘制）
            if (BackgroundImage != null)
            {
                DrawBackgroundImageByLayout(batch, area, BackgroundImage, BackgroundImageLayout);
            }
        }

        /// <summary>
        /// 只画背景<b>纹理</b>（不画底色）——供"自己填底色"的控件在自己已开启的批次里调用。
        /// <para>
        /// 之前的坑：<see cref="DrawBackground"/> 只有 Panel / GameForm 调用，Button/Label 等叶子控件
        /// 各自 FillRectangle 底色，于是 backgroundImage 在它们身上**完全不起作用**（实测反馈）。
        /// </para>
        /// </summary>
        protected internal void DrawBackgroundImageLayer(SpriteBatch batch, Rectangle area)
        {
            if (BackgroundImage == null) return;
            DrawBackgroundImageByLayout(batch, area, BackgroundImage, BackgroundImageLayout);
        }

        /// <summary>
        /// 按指定布局模式将 texture 画到 area 内。纯副作用辅助方法（无缓存、无状态、每次重算），
        /// 保证每次 Draw 时 area（控件当前尺寸）若已变化，背景会自动跟随锚定调整后的新尺寸重绘。
        /// </summary>
        private void DrawBackgroundImageByLayout(SpriteBatch batch, Rectangle area, Texture2D texture, BackgroundImageLayout layout)
        {
            if (batch == null || texture == null || area.Width <= 0 || area.Height <= 0) return;

            int texW = texture.Width;
            int texH = texture.Height;
            if (texW <= 0 || texH <= 0) return;

            // 整张纹理（默认 sourceRect，不裁剪）
            var src = new Rectangle(0, 0, texW, texH);

            switch (layout)
            {
                case BackgroundImageLayout.Stretch:
                    {
                        // 拉伸填满：destRect = area，可能不等比变形
                        batch.Draw(texture, area, src, Color.White);
                    }
                    break;

                case BackgroundImageLayout.None:
                    {
                        // 1:1 左上对齐，不缩放，不居中，超出被 Scissor 裁
                        var dest = new Rectangle(area.X, area.Y, texW, texH);
                        batch.Draw(texture, dest, src, Color.White);
                    }
                    break;

                case BackgroundImageLayout.Center:
                    {
                        // 原始大小，位置居中
                        int dx = area.X + (area.Width - texW) / 2;
                        int dy = area.Y + (area.Height - texH) / 2;
                        var dest = new Rectangle(dx, dy, texW, texH);
                        batch.Draw(texture, dest, src, Color.White);
                    }
                    break;

                case BackgroundImageLayout.Zoom:
                    {
                        // 等比缩放，取较小方向的比例，保证完整可见
                        float sx = (float)area.Width / texW;
                        float sy = (float)area.Height / texH;
                        float s = MathF.Min(sx, sy);
                        int destW = (int)MathF.Round(texW * s);
                        int destH = (int)MathF.Round(texH * s);
                        int dx = area.X + (area.Width - destW) / 2;
                        int dy = area.Y + (area.Height - destH) / 2;
                        var dest = new Rectangle(dx, dy, destW, destH);
                        batch.Draw(texture, dest, src, Color.White);
                    }
                    break;

                case BackgroundImageLayout.NineSlice:
                    {
                        // 统一走 NineSliceDrawer：四角原像素 + 四边单轴拉伸 + 中央按模式填充。
                        // 边宽为 0 / 目标过小时 Draw 内部降级为整图拉伸（永不抛、永不画破）。
                        NineSliceDrawer.Draw(batch, texture, area, BackgroundImageBorder,
                            Color.White, BackgroundImageCenterMode);
                    }
                    break;

                case BackgroundImageLayout.Tile:
                    {
                        // 平铺：(i,j) 网格循环，每个 cell = texW × texH
                        int cols = (area.Width + texW - 1) / texW;   // ceil(a.W / texW)
                        int rows = (area.Height + texH - 1) / texH;
                        for (int j = 0; j < rows; j++)
                        {
                            int y = area.Y + j * texH;
                            for (int i = 0; i < cols; i++)
                            {
                                int x = area.X + i * texW;
                                var dest = new Rectangle(x, y, texW, texH);
                                batch.Draw(texture, dest, src, Color.White);
                            }
                        }
                    }
                    break;

                default:
                    {
                        // 未知枚举值 → 安全 fallback 到 Stretch（不会漏画）
                        batch.Draw(texture, area, src, Color.White);
                    }
                    break;
            }
        }

        protected internal virtual void OnGotDesktop(object sender, EventArgs e)
        {
            GotDesktop?.Invoke(sender, e);
        }

        /// <summary>鼠标左键本帧刚刚按下（上一帧松开、本帧按下）。供派生控件在 Update 中查询输入快照。</summary>
        protected virtual bool IsMouseJustPressed()
        {
            return PreviousMouseState.LeftButton == ButtonState.Released && CurrentMouseState.LeftButton == ButtonState.Pressed;
        }

        /// <summary>鼠标左键本帧刚刚松开（上一帧按下、本帧松开）。供派生控件在 Update 中查询输入快照。</summary>
        protected virtual bool IsMouseJustReleased()
        {
            return PreviousMouseState.LeftButton == ButtonState.Pressed && CurrentMouseState.LeftButton == ButtonState.Released;
        }

        protected virtual bool IsKeyDown(Keys key)
        {
            return PreviousKeyboardState.IsKeyUp(key) && CurrentKeyboardState.IsKeyDown(key);
        }

        protected virtual bool IsKeyUp(Keys key)
        {
            return PreviousKeyboardState.IsKeyDown(key) && CurrentKeyboardState.IsKeyUp(key);
        }

        protected virtual bool IsMouseMove()
        {
            return CurrentMouseState.Position != PreviousMouseState.Position;
        }

        protected virtual void UpdateKeyboardResponse(GameTime gameTime)
        {
            var pressedKeys = CurrentKeyboardState.GetPressedKeys();
            foreach (var key in pressedKeys)
            {
                if (IsKeyDown(key))
                {
                    OnKeyDown(this, new KeyEventArgs(key));
                }
            }

            var releasedKeys = PreviousKeyboardState.GetPressedKeys().Except(pressedKeys);
            foreach (var key in releasedKeys)
            {
                if (IsKeyUp(key))
                {
                    OnKeyUp(this, new KeyEventArgs(key));
                }
            }
        }

        protected bool IsInParentArea()
        {
            // 递归检查所有父容器的区域
            Control current = Parent;
            var mousePos = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
            while (current != null)
            {
                if (!current.Bounds.Contains(mousePos))
                {
                    return false;
                }
                current = current.Parent;
            }
            return true;
        }

        public Control GetTopParent()
        {
            if (Parent == null)
            {
                return this;
            }
            return Parent.GetTopParent();
        }

        /// <summary>
        /// 将本控件移到同级兄弟的最前（ZOrder 置为最大值 + 1）。
        /// 兄弟的 ZOrder 保持不变——旧实现的整体交换算法已删除（脆弱且不可读）。
        /// </summary>
        public void BringToFront()
        {
            var siblings = Parent != null ? Parent.Controls : Desktop?.Controls;
            if (siblings == null) return;
            int maxZ = int.MinValue;
            foreach (var s in siblings)
            {
                if (!ReferenceEquals(s, this)) maxZ = Math.Max(maxZ, s.ZOrder);
            }
            if (maxZ == int.MinValue || ZOrder > maxZ) return;
            ZOrder = maxZ + 1;
        }

        /// <summary>
        /// 将本控件移到同级兄弟的最后：所有 ZOrder 低于自身的兄弟整体 +1，
        /// 自身成为最小值（无需负值，规避 ZOrder setter 的非负约束）。
        /// </summary>
        public void SendToBack()
        {
            var siblings = Parent != null ? Parent.Controls : Desktop?.Controls;
            if (siblings == null) return;
            foreach (var s in siblings)
            {
                if (!ReferenceEquals(s, this) && s.ZOrder < ZOrder)
                {
                    s.ZOrder++;
                }
            }
        }

        /// <summary>
        /// 添加子控件。
        /// <para>
        /// ★ 2026-12-02（B3）：级联逻辑（父引用 / ZOrder / Desktop 递归传播）已下沉到
        /// <see cref="ControlCollection"/> 的 <c>InsertItem</c> 钩子 —— 本方法只是语义别名，
        /// 与 <c>Controls.Add(control)</c> 完全等价。保留它是因为既有代码与派生类重写都依赖这个入口。
        /// </para>
        /// </summary>
        /// <param name="control">子控件。</param>
        public virtual void AddControl(Control control) => Controls.Add(control);

        /// <summary>递归设置控件子树的 Desktop 引用（挂载/卸载共用；Desktop setter 内部按方向触发 OnAddedToDesktop/OnRemovedFromDesktop）。</summary>
        internal static void SetDesktopRecursive(Control control, Desktop targetDesktop)
        {
            if (control.Desktop != targetDesktop)
            {
                control.Desktop = targetDesktop;
            }
            foreach (var child in control.Controls)
            {
                SetDesktopRecursive(child, targetDesktop);
            }
        }

        /// <summary>
        /// 移除子控件。
        /// <para>
        /// ★ 2026-12-02（B3）：ZOrder 收拢、Desktop 递归清除、父引用置空已下沉到
        /// <see cref="ControlCollection"/> 的 <c>RemoveItem</c> 钩子 —— 本方法与
        /// <c>Controls.Remove(control)</c> 完全等价。
        /// </para>
        /// </summary>
        /// <param name="control">子控件。</param>
        /// <returns>传入的控件（便于链式使用）。</returns>
        public virtual Control RemoveControl(Control control)
        {
            if (control != null) Controls.Remove(control);
            return control;
        }

        /// <summary>判断控件是否为容器/窗口/裁剪控件（需要在父批次外独立渲染）。</summary>
        protected static bool IsContainerControl(Control control)
            => (control.ControlType & (ControlType.ContainerControl | ControlType.WindowControl)) != 0;

        /// <summary>判断控件是否为自渲染控件（管理自己的 SpriteBatch Begin/End）。</summary>
        protected static bool IsSelfRenderControl(Control control)
            => (control.ControlType & ControlType.SelfRenderControl) != 0;

        /// <summary>判断控件是否为裁剪控件（需要 ScissorTest）。</summary>
        protected static bool IsClippingControl(Control control)
            => (control.ControlType & ControlType.ClippingControl) != 0;

        /// <summary>判断控件是否需要独立管理渲染批次（容器/窗口/裁剪/自渲染）。</summary>
        protected static bool IsSelfManagedControl(Control control)
            => (control.ControlType & (ControlType.ContainerControl | ControlType.WindowControl | ControlType.ClippingControl | ControlType.SelfRenderControl)) != 0;

        /// <summary>
        /// 自渲染文本控件（Label/Button/CheckBox）共用的裁剪光栅状态。
        /// 这些控件管理自己的批次（背景批次 + TextRenderer 批次），
        /// 默认 RasterizerState 不开启 ScissorTest，导致父容器
        /// （Panel/TabPage/TabControl 等）在绘制它们前设置的
        /// GraphicsDevice.ScissorRectangle 完全失效——超出裁剪区域的文本不被裁掉。
        /// 使用本状态后，设备上现存的 ScissorRectangle（父容器已设好，或桌面层默认全屏）即生效。
        /// </summary>
        protected static readonly RasterizerState TextScissorRasterizer = new RasterizerState { ScissorTestEnable = true };

        /// <summary>深度优先枚举控件的所有后代控件（不含自身）。<see cref="Desktop"/> 与 FindControl 系列共用。</summary>
        internal static IEnumerable<Control> EnumerateDescendants(Control control)
        {
            foreach (var child in control.Controls)
            {
                yield return child;
                foreach (var descendant in EnumerateDescendants(child))
                {
                    yield return descendant;
                }
            }
        }

        /// <summary>在 roots（含其后代）中查找第一个匹配的 T 类型控件。Control/Desktop 的 FindControl 共用实现。</summary>
        internal static T FindControlIn<T>(IEnumerable<Control> roots, Func<T, bool> predicate) where T : Control
            => FindControlsIn(roots, predicate).FirstOrDefault();

        /// <summary>在 roots（含其后代）中查找全部匹配的 T 类型控件。Control/Desktop 的 FindControls 共用实现。</summary>
        internal static IEnumerable<T> FindControlsIn<T>(IEnumerable<Control> roots, Func<T, bool> predicate) where T : Control
        {
            foreach (var root in roots)
            {
                if (root is T match && (predicate == null || predicate(match)))
                {
                    yield return match;
                }
                foreach (var descendant in EnumerateDescendants(root))
                {
                    if (descendant is T deep && (predicate == null || predicate(deep)))
                    {
                        yield return deep;
                    }
                }
            }
        }

        /// <summary>在子控件子树（含后代）中查找第一个匹配控件。</summary>
        public T FindControl<T>(Func<T, bool> predicate = null) where T : Control => FindControlIn(_controls, predicate);

        public T FindControl<T>(string name) where T : Control => FindControl<T>(c => c.Name == name);

        public T FindControl<T>(long id) where T : Control => FindControl<T>(c => c.Id == id);

        /// <summary>在子控件子树（含后代）中查找全部匹配控件。</summary>
        public IEnumerable<T> FindControls<T>(Func<T, bool> predicate = null) where T : Control => FindControlsIn(_controls, predicate);

        public IEnumerable<T> FindControls<T>(string name) where T : Control => FindControls<T>(c => c.Name == name);

        public IEnumerable<T> FindControls<T>(long id) where T : Control => FindControls<T>(c => c.Id == id);
    }

    public struct InputState
    {
        public MouseState PreviousMouse;
        public MouseState CurrentMouse;
        public KeyboardState PreviousKeyboard;
        public KeyboardState CurrentKeyboard;
    }
}