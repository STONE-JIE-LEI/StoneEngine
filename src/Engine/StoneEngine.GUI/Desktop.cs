using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Rendering.Text;
using StoneEngine.GUI.Controls;

namespace StoneEngine.GUI
{
    /// <summary>
    /// UI 桌面：整个 UI 控件树的根容器（WinForms 的"桌面/窗体宿主"等价物）。
    /// 持有全部顶级控件、焦点/悬停状态、模态对话框（ShowDialog）管理、
    /// 输入采集（鼠标/键盘/Tab 焦点循环/TextInput 派发）与统一绘制调度。
    /// 由 <see cref="UIDesktop"/> 组件创建并接入引擎渲染/输入管线。
    /// </summary>
    public class Desktop : IDisposable
    {
        protected EngineGame _core;
        protected Control _focusedControl;
        protected Control _previousHoveredControl;
        protected Control _currentHoveredControl;
        /// <summary>
        /// 命中驱动鼠标的"按下捕获"控件：本帧序列中最近一次按下命中的最深控件。
        /// 松开/拖拽移动事件统一派发给它（捕获语义），Click 仅在按下与松开都落在该控件上时触发。
        /// </summary>
        protected Control _mouseDownControl;
        protected List<Control> _controls = new List<Control>();
        protected MouseState _previousMouseState;
        protected MouseState _currentMouseState;

        /// <summary>宿主表面尺寸覆盖（编辑器视口 RT）；null = BackBuffer。</summary>
        private Point? _surfaceSizeOverride;
        protected KeyboardState _previousKeyboardState;
        protected KeyboardState _currentKeyboardState;
        protected Matrix _globalTransform = Matrix.Identity;
        protected IFormControls _dialogForm = null;
        protected Point _designSize;

        /// <summary>设计画布覆盖（null = 设计 == 表面，旧行为逐字节不变）。</summary>
        private Point? _designSizeOverride;
        /// <summary>设计→表面的缩放模式（Stretch / Fit），仅在 DesignSizeOverride 存在时生效。</summary>
        private GuiScaleMode _presentMode = GuiScaleMode.Stretch;
        /// <summary>上一次 UpdateTransform 时的表面尺寸（EnsureSurfaceUpToDate 用它判变化）。</summary>
        private Point _lastSurfaceSize;

        /// <summary>
        /// IME 共享钩子（与 ImGui 共用同一窗口级实例）：拦截 WM_IME_COMPOSITION，
        /// 提取中文输入法组合结果字符并注入到 OnKeyPress 派发链。
        /// </summary>
        private IMEWindowHook? _imeHook;

        /// <summary>本桌面在共享 IME 钩子上的消费者（持有焦点判定、字符回传与候选框定位）。</summary>
        private IMEWindowHook.Consumer? _imeConsumer;

        /// <summary>
        /// 是否允许本桌面注册共享 IME 钩子的消费者（默认 <c>true</c>）。
        /// <para>★ 缩略图 / 主题预览 / 组合控件预览这类<b>没有输入焦点</b>的辅助桌面必须设 <c>false</c>：
        /// 本桌面也会成为共享钩子的一个 IME 消费者，参与焦点归属仲裁与窗口级 IME 启停；
        /// 辅助桌面若参与其中，会在重建/更新时抢走真实输入焦点 —— 表现为输入法图标乱闪、
        /// 真实桌面或 ImGui 的输入被关掉。</para>
        /// <para>与"禁用 IME"是两件事：设 false 只是<b>不注册消费者</b>，真实桌面与 ImGui
        /// 仍共用共享钩子，设计态也能输入中文。</para>
        /// </summary>
        public bool ImeHookEnabled { get; set; } = true;

        /// <summary>
        /// 引擎文本渲染器实例（由 UIDesktop 从 RenderManager 获取并注入）。
        /// 文本控件通过此实例调用 TextRenderer.Render() 实现高级文本渲染
        /// （描边/阴影/发光/渐变/自定义着色器 + IFont 中文字体支持）。
        /// 可能为 null（UIDesktop 初始化前），文本控件需做空检查降级。
        /// </summary>
        public TextRenderer TextRenderer { get; internal set; }

        /// <summary>
        /// 宿主注入文本渲染器（编辑器独立组合控件预览等非 UIDesktop 宿主用）。
        /// 正常运行仍由 <see cref="UIDesktop"/> 从 RenderManager 注入。
        /// </summary>
        public void AttachTextRenderer(TextRenderer? renderer) => TextRenderer = renderer!;

        /// <summary>
        /// 全局默认字体：未显式指定字体的文本控件挂载时回退到此处。
        /// 未设置时惰性创建引擎内置字体（<see cref="FontLoader.LoadBuiltinFont"/>，默认 16px 思源黑体）；
        /// 可赋值为自定义字体以统一整个桌面的默认字号/字族。
        /// </summary>
        private IFont _defaultFont;

        /// <summary>全局默认字体（见 <see cref="_defaultFont"/>）。</summary>
        public IFont DefaultFont
        {
            get => _defaultFont ??= FontLoader.LoadBuiltinFont();
            set => _defaultFont = value;
        }

        /// <summary>桌面名称（调试用）。</summary>
        public string Name { get; set; }

        /// <summary>桌面位置（恒为原点 (0,0)）。</summary>
        public Point Location => Point.Zero;

        /// <summary>桌面边界（从原点开始，尺寸 = 窗口 BackBuffer）。</summary>
        public Rectangle Bounds { get { return new Rectangle(Location, _designSize); } }

        /// <summary>
        /// Desktop 工作区尺寸 = 当前 Graphics BackBuffer 像素尺寸。
        /// 注意：UI 层直接铺满整个 BackBuffer，不受引擎 CalculateViewport 的游戏场景 LetterBox 限制。
        /// 锚定（PerformLayout）、控件 Location/Size、鼠标命中、绘制变换全部统一在此空间内。
        /// </summary>
        public Point Size
        {
            get
            {
                if (_surfaceSizeOverride is { } surface) return surface;
                var pp = _core.GraphicsDevice.PresentationParameters;
                return new Point(pp.BackBufferWidth, pp.BackBufferHeight);
            }
        }

        /// <summary>
        /// 宿主表面尺寸覆盖（编辑器视口 RT）：非 null 时 <see cref="Size"/> 不再取 BackBuffer。
        /// <para>
        /// ★ 编辑器把 UI 绘制进视口 RT，UI 必须按 RT 尺寸布局/命中；Player 不设置（BackBuffer）。
        /// 变化会触发 <see cref="UpdateTransform"/>（→ <see cref="LayoutChanged"/> → UIDesktop 重适配）。
        /// </para>
        /// </summary>
        public Point? SurfaceSizeOverride
        {
            get => _surfaceSizeOverride;
            set
            {
                if (Nullable.Equals(_surfaceSizeOverride, value)) return;
                _surfaceSizeOverride = value;
                if (_core?.GraphicsDevice != null) UpdateTransform();
            }
        }

        /// <summary>呈现表面尺寸（视口 RT / 后备缓冲；= Size，语义更明确的别名）。</summary>
        public Point SurfaceSize => Size;

        /// <summary>
        /// 设计画布尺寸（布局空间；null = 设计 == 表面）。
        /// <para>★ 这是"UI 统一绘制模型"的核心：控件坐标永远在设计画布里，缩放交给呈现变换。</para>
        /// </summary>
        public Point? DesignSizeOverride
        {
            get => _designSizeOverride;
            set
            {
                if (Nullable.Equals(_designSizeOverride, value)) return;
                _designSizeOverride = value;
                if (_core?.GraphicsDevice != null) UpdateTransform();
            }
        }

        /// <summary>设计→表面的缩放模式（仅在 <see cref="DesignSizeOverride"/> 存在时生效）。</summary>
        public GuiScaleMode PresentationMode
        {
            get => _presentMode;
            set
            {
                if (_presentMode == value) return;
                _presentMode = value;
                if (_core?.GraphicsDevice != null) UpdateTransform();
            }
        }

        /// <summary>当前"设计 → 表面"的呈现变换（供宿主/自检断言；设计==表面时为单位变换）。</summary>
        public GuiDesignTransform Presentation { get; private set; } = GuiDesignTransform.Identity;

        /// <summary>
        /// 统一配置 UI 的"呈现表面 + 设计画布 + 缩放模式"（编辑器视口与 Player 走同一个入口）。
        /// <para>
        /// 只做一次 <see cref="UpdateTransform"/>（尺寸/模式都没变时零开销），不会因为逐帧调用而重建布局。
        /// </para>
        /// </summary>
        public void ConfigurePresentation(Point surfaceSize, Point designSize, GuiScaleMode mode)
        {
            bool changed = !Nullable.Equals(_surfaceSizeOverride, surfaceSize)
                           || !Nullable.Equals(_designSizeOverride, designSize)
                           || _presentMode != mode;
            _surfaceSizeOverride = surfaceSize;
            _designSizeOverride = designSize;
            _presentMode = mode;
            if (changed && _core?.GraphicsDevice != null) UpdateTransform();
        }
        /// <summary>
        /// 鼠标屏幕坐标 → 表面坐标的平移（编辑器视口面板在窗口内的原点 + 世界呈现矩形原点；Player 恒为 0）。
        /// </summary>
        public Point PointerOffset { get; set; }

        /// <summary>
        /// 鼠标屏幕坐标 → 表面坐标的缩放（默认 1:1）。
        /// <para>
        /// ★ 只有当"表面"不等于"面板像素"时才需要：编辑器把 UI 画进世界 RT（设计空间）后，
        /// 鼠标在窗口里是面板像素，必须除以世界呈现缩放才能落回设计空间。
        /// 未设置时 = (1,1)，Player 与旧行为完全不变。
        /// </para>
        /// </summary>
        public Vector2 PointerScale { get; set; } = Vector2.One;

        /// <summary>桌面宽度（= BackBuffer 宽）。</summary>
        public int Width { get { return _designSize.X; } }

        /// <summary>桌面高度（= BackBuffer 高）。</summary>
        public int Height { get { return _designSize.Y; } }

        /// <summary>当前拥有焦点的控件（可为 null）。</summary>
        public Control FocusedControl { get { return _focusedControl; } }

        /// <summary>当前鼠标悬停的最深控件（可为 null）。</summary>
        public Control HoveredControl { get { return _currentHoveredControl; } }

        /// <summary>
        /// 本帧滚轮是否已被某个控件消费（如 ListBox/TextArea/RichTextBox/TextBox 内部滚动，或文本框获得焦点处于输入激活态）。
        /// 消费后父级滚动容器（Panel AutoScroll）不再响应滚轮，避免嵌套滚动双滚——
        /// 即文本框被激活输入时，外层容器的滚动条不会跟着滚轮一起滚动。
        /// 每帧 Update 开头重置。
        /// </summary>
        public bool WheelConsumed { get; set; }

        /// <summary>桌面是否启用（false 时 Update 直接返回，控件树不更新）。</summary>
        public bool IsEnable { get; set; } = true;

        /// <summary>
        /// 是否处理输入（指针/键盘/IME）。false 时仍正常绘制，只是不派发任何输入事件；
        /// GUI 编辑模式用它做“只渲染、不触发游戏逻辑”的活预览。默认 true。
        /// </summary>
        public bool InputEnabled { get; set; } = true;

        /// <summary>桌面是否可见（false 时 Draw 直接返回，不绘制任何控件）。</summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>当前是否有模态对话框打开（供 UILayer 判断是否消费全部输入）。</summary>
        public bool HasModalDialog => _dialogForm != null;

        /// <summary>只读视图缓存（增删顶级控件时失效；读路径零分配）。</summary>
        private IReadOnlyList<Control>? _controlsView;

        /// <summary>
        /// 全部顶级控件（<b>只读视图</b>）。
        /// <para>★ 2026-12-02（P2）：旧实现返回 <c>IEnumerable</c> 但底层是 <c>List</c>，外部强转即可增删；
        /// 现在外部只能读，增删走 <c>Desktop.AddControl</c> / <c>RemoveControl</c>。</para>
        /// </summary>
        public IReadOnlyList<Control> Controls => _controlsView ??= _controls.AsReadOnly();

        /// <summary>引擎宿主实例。</summary>
        public EngineGame Core { get { return _core; } }

        /// <summary>当前设计分辨率（= BackBuffer 尺寸，UI 采用 Stretch 填满策略）。</summary>
        public Point DesignSize { get { return _designSize; } }

        /// <summary>
        /// 桌面尺寸/布局基准发生变化（窗口 resize / 设备重置）。
        /// <para>控件树（如 <see cref="UIDesktop"/>）订阅它，按新尺寸重新适配设计分辨率。</para>
        /// </summary>
        public event EventHandler? LayoutChanged;

        /// <summary>
        /// 文本光栅倍率变化（2→3→4）：宿主据此把 <see cref="StoneEngine.Rendering.Text.FontLoader.UiRasterScale"/>
        /// 调上去并重建界面树，使字形图集密度跟上屏幕像素。
        /// </summary>
        public event EventHandler? TextRasterFactorChanged;

        /// <summary>当前文本光栅倍率（= clamp(ceil(呈现缩放), 2, 4)）。</summary>
        public int TextRasterFactor { get; private set; } = 2;

        /// <summary>
        /// 创建 UI 桌面：订阅引擎窗口 TextInput（向焦点控件派发字符输入）、
        /// DeviceResetting/ClientSizeChanged（尺寸变化时更新变换与重排锚定布局）。
        /// </summary>
        /// <param name="core">引擎宿主。</param>
        public Desktop(EngineGame core)
        {
            _core = core;
            int backBufferWidth = _core.GraphicsDevice.PresentationParameters.BackBufferWidth;
            int backBufferHeight = _core.GraphicsDevice.PresentationParameters.BackBufferHeight;
            _designSize = new Point(backBufferWidth, backBufferHeight);
            _core.Window.TextInput += (s, e) =>
            {
                if (_focusedControl != null && Core.IsActive)
                {
                    _focusedControl.OnKeyPress(s, new GuiTextInputEventArgs(e.Character, e.Key));
                }
            };

            // IME 输入拦截：子类化游戏窗口，拦截 WM_IME_COMPOSITION，
            // 提取中文输入法组合结果字符，走与 TextInput 相同的 OnKeyPress 派发路径。
            // 解决 MonoGame WindowsDX 不处理 WM_IME_* 消息导致中文输入法无法输入的问题。
            // ★ 懒注册：<b>不</b>在构造里注册 IME 消费者 —— 调用方常用对象初始化器
            //   `new Desktop(app) { ImeHookEnabled = false }`，初始化器在构造之后才执行；
            //   构造期注册会让"应该禁用的辅助桌面"也参与 IME 仲裁。改到首次 Update 时注册。
            _core.GraphicsDevice.DeviceResetting += GraphicsDevice_DeviceResetting;
            _core.Window.ClientSizeChanged += Window_ClientSizeChanged;
            UpdateTransform();
        }

        /// <summary>
        /// 注册共享 IME 钩子的消费者（幂等）。只有 <see cref="ImeHookEnabled"/> 为 true 才注册；
        /// 真正挂载窗口子类化由 <see cref="UpdateImeHook"/> 每帧驱动。
        /// </summary>
        private void EnsureImeHook()
        {
            if (!ImeHookEnabled || _imeHook != null) return;
            _imeHook = IMEWindowHook.Shared;
            // 诊断：仅真正参与输入的真实桌面会打印（辅助桌面 ImeHookEnabled=false，不注册）。
            Console.WriteLine("[GUI] IME 钩子安装：" + (Name ?? "Desktop"));
            _imeConsumer = _imeHook.RegisterConsumer(
                "GUI:" + (Name ?? "Desktop"),
                // 本桌面当前是否想要文本输入：焦点控件处于输入态且本桌面可交互。
                () => ImeHookEnabled && InputEnabled && Core.IsActive
                      && _focusedControl is ITextInputControl textInput && textInput.IsInputting,
                c =>
                {
                    if (_focusedControl != null && Core.IsActive)
                    {
                        // IME 字符没有对应物理键，用 Keys.None
                        _focusedControl.OnKeyPress(this, new GuiTextInputEventArgs(c, Microsoft.Xna.Framework.Input.Keys.None));
                    }
                },
                GetCompositionPosition);
        }

        private void Window_ClientSizeChanged(object sender, EventArgs e)
        {
            // 全屏切换等场景窗口句柄可能重建；重挂一次 IME 钩子以保持拦截
            // （辅助桌面 _imeHook == null，Reattach 内部直接返回，无副作用）。
            ReattachImeHook();
            UpdateTransform();
        }

        /// <summary>
        /// 每帧驱动共享 IME 钩子：维护窗口子类化、按"所有消费者（本桌面 + ImGui 等）需求并集"
        /// 启停窗口级 IME，并让组合/候选窗口贴合当前文本光标。
        /// 未注册消费者的辅助桌面（预览/缩略图）直接跳过，不碰输入法。
        /// </summary>
        private void UpdateImeHook()
        {
            // 未装钩子的桌面（辅助预览/缩略图）直接跳过：不挂、不重挂、不碰输入法。
            if (_imeHook == null) return;
            IntPtr handle;
            try { handle = _core.Window.Handle; }
            catch { return; }
            if (handle == IntPtr.Zero) return;
            // 共享钩子内部会同时评估 ImGui 等其它消费者：只要任一方在输入，
            // 窗口 IME 就保持启用（旧实现由本方法单独 DisableIme 会把 ImGui 的输入法也关掉）。
            _imeHook.UpdateState(handle);
        }

        /// <summary>
        /// 强制重挂共享 IME 钩子到当前 <see cref="EngineGame.Window"/> 的句柄。
        /// <para>
        /// 焦点落到文本控件 / 窗口尺寸变化（全屏重建）时调用，保证钩子落在当前真实窗口句柄
        /// 与 MonoGame 就绪的 WndProc 链上。
        /// </para>
        /// </summary>
        private void ReattachImeHook()
        {
            if (_imeHook == null) return;
            IntPtr handle;
            try { handle = _core.Window.Handle; }
            catch { return; }
            if (handle == IntPtr.Zero) return;
            _imeHook.ForceReattach(handle);
        }

        ~Desktop() => Dispose();

        private void GraphicsDevice_DeviceResetting(object sender, EventArgs e) => UpdateTransform();

        /// <summary>
        /// 表面尺寸跟随：窗口缩放（Player）/ 视口 RT 尺寸变化（编辑器）之后，桌面必须按<b>新</b>尺寸
        /// 重新布局 —— 根面板铺满新表面、锚定随动、命中换算与新尺寸一致。
        /// <para>
        /// ★ 旧实现只在 <see cref="SurfaceSizeOverride"/> 变化或设备重置时更新：Player 里拖动/最大化窗口
        /// 只改了后备缓冲，<c>_designSize</c> 与控件布局都停在旧尺寸 ⇒
        /// "放大窗口 UI 直接错位"（用户实测）。每帧两次 int 比较即可，无需挂窗口事件。
        /// </para>
        /// </summary>
        internal void EnsureSurfaceUpToDate()
        {
            if (_core?.GraphicsDevice == null) return;
            if (Size == _lastSurfaceSize) return;
            UpdateTransform();
        }

                protected void UpdateTransform()
        {
            // ★ 2026-12-12 深夜：UI 统一绘制模型（这次是"一份逻辑、多表面"的唯一真源）。
            //
            //   布局空间 = **设计画布**（_designSize，来自 DesignSizeOverride 或 = 表面尺寸）；
            //   绘制空间 = **呈现表面**（视口 RT / 后备缓冲）；
            //   两者之间的缩放/居中由 _globalTransform 表达（与世界的呈现矩形同一套规则），
            //   UIDrawContext 已按该矩阵绘制并把裁剪矩形从设计坐标换算到屏幕坐标。
            //
            //   因此：编辑器视口、GUI 编辑预览、Play 运行时**画的是同一套代码**，
            //   差别只有"表面尺寸"和"呈现缩放"——这正是用户要的"只按窗口大小呈现不同尺度"。
            if (_core?.GraphicsDevice == null) return;
            Point surface = Size;
            _lastSurfaceSize = surface;

            Point design = _designSizeOverride ?? surface;
            if (design.X < 1 || design.Y < 1) design = surface;
            _designSize = design;

            // 设计 → 表面：Stretch（两轴各自拉伸）/ Fit（等比居中）；设计 == 表面时恒等。
            GuiDesignTransform presentation = GuiDesignTransform.Compute(
                design.X, design.Y, surface.X, surface.Y,
                _designSizeOverride == null ? GuiScaleMode.None : _presentMode);
            Presentation = presentation;
            _globalTransform = Matrix.CreateScale(presentation.ScaleX, presentation.ScaleY, 1f)
                             * Matrix.CreateTranslation(presentation.OffsetX, presentation.OffsetY, 0f);

            // 文本动态超采样：N ≈ 屏幕像素/设计像素；绘制时 1/N 画回设计空间 ⇒ 位置不变、采样变密。
            TextSupersampleScale = MathF.Max(presentation.ScaleX, presentation.ScaleY);
            // 文本光栅倍率：屏幕像素比基准 2× 更高时才需要重建字形图集（2→3→4）。
            int rasterFactor = Math.Clamp((int)MathF.Ceiling(TextSupersampleScale), 2, 4);
            if (rasterFactor != TextRasterFactor)
            {
                TextRasterFactor = rasterFactor;
                TextRasterFactorChanged?.Invoke(this, EventArgs.Empty);
            }

            // 锚定以**设计画布**为基准（Width/Height = _designSize）⇒ 窗口变化只放大缩小，不改控件相对布局。
            PerformLayout();
            // 通知订阅者（UIDesktop）：宿主可借此重放资产布局（仍是设计坐标）。
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 对所有顶级控件（Parent == null 的桌面直挂控件）应用锚定规则。
        /// 顶级控件的锚定参考尺寸为当前窗口实际尺寸（ClientBounds）。
        /// </summary>
        public void PerformLayout()
        {
            int pw = Width, ph = Height;
            foreach (var ctrl in _controls)
            {
                ctrl.ApplyAnchorsAgainstSize(pw, ph);
            }
        }

        /// <summary>
        /// 当前文本超采样因子（1 = 关闭）。由呈现缩放推导（ceil(max(sx,sy))，夹在 [1,4]），
        /// 供 <see cref="UIDrawContext"/> 用"字号×N + 1/N 缩放"方式绘制文本：
        /// 位置与度量不变，字形采样数接近屏幕像素数。
        /// </summary>
        public float TextSupersampleScale { get; private set; }
        /// <summary>获取全局设计坐标变换矩阵（绘制与坐标换算用）。</summary>
        private UIThemeData _theme;

        /// <summary>
        /// 桌面主题（null = 跟随 <see cref="UITheme.Current"/> 全局主题）。
        /// 控件绘制时逐帧解析主题（ThemeOverride → Parent → Desktop → 全局），
        /// 运行时切换主题（含 <see cref="UITheme.Apply"/> 一键换肤）无需重建 UI，下一帧即生效。
        /// </summary>
        public UIThemeData Theme
        {
            get => _theme ?? UITheme.Current;
            set => _theme = value;
        }

        public Matrix GetTransform() => _globalTransform;

        /// <summary>屏幕坐标 → 设计坐标（逆变换）。</summary>
        /// <param name="screenPos">屏幕像素坐标。</param>
        /// <returns>设计坐标。</returns>
        public Point ScreenLocationToDesign(Point screenPos)
        {
            Vector2 pos = new Vector2(screenPos.X - PointerOffset.X, screenPos.Y - PointerOffset.Y);
            pos.X *= PointerScale.X;
            pos.Y *= PointerScale.Y;
            Matrix inv = Matrix.Invert(_globalTransform);
            return Vector2.Transform(pos, inv).ToPoint();
        }

        /// <summary>
        /// 供 IME 钩子定位候选/组合窗口的光标位置来源。
        /// 返回焦点文本控件内光标的<b>窗口客户区坐标</b>（与鼠标坐标同一空间，由 <see cref="DesignLocationToScreen"/> 映射）。
        /// </summary>
        private System.Drawing.Point? GetCompositionPosition()
        {
            var control = _focusedControl;
            if (control == null || !control.Visible) return null;

            Point design;
            if (control is InputBox inputBox)
            {
                design = inputBox.GetCaretLocation();
            }
            else
            {
                // 其它文本控件：退化为控件底部中线
                design = new Point(control.Bounds.Left + control.Bounds.Width / 2, control.Bounds.Bottom);
            }

            Point client = DesignLocationToScreen(design);
            return new System.Drawing.Point(client.X, client.Y);
        }

        /// <summary>设计坐标 → 屏幕坐标（正变换）。</summary>
        /// <param name="design">设计坐标。</param>
        /// <returns>屏幕像素坐标。</returns>
        public Point DesignLocationToScreen(Point design)
        {
           Vector2 screen = Vector2.Transform(design.ToVector2(), _globalTransform);
           screen.X /= MathF.Abs(PointerScale.X) > 1e-6f ? PointerScale.X : 1f;
           screen.Y /= MathF.Abs(PointerScale.Y) > 1e-6f ? PointerScale.Y : 1f;
           return new Point((int)MathF.Round(screen.X) + PointerOffset.X, (int)MathF.Round(screen.Y) + PointerOffset.Y);
        }

        /// <summary>屏幕矩形 → 设计矩形（逆变换）。</summary>
        public Rectangle ScreenRectToDesign(Rectangle screenRect)
        {
            var inv = Matrix.Invert(_globalTransform);
            Vector2 topLeft = new Vector2(screenRect.Left - PointerOffset.X, screenRect.Top - PointerOffset.Y);
            Vector2 botRight = new Vector2(screenRect.Right - PointerOffset.X, screenRect.Bottom - PointerOffset.Y);
            topLeft.X *= PointerScale.X; topLeft.Y *= PointerScale.Y;
            botRight.X *= PointerScale.X; botRight.Y *= PointerScale.Y;
            topLeft = Vector2.Transform(topLeft, inv);
            botRight = Vector2.Transform(botRight, inv);
            return new Rectangle(
                (int)topLeft.X,
                (int)topLeft.Y,
                (int)(botRight.X - topLeft.X),
                (int)(botRight.Y - topLeft.Y));
        }

        /// <summary>设计矩形 → 屏幕矩形（正变换）。</summary>
        public Rectangle DesignRectToScreen(Rectangle designRect)
        {
            Vector2 topLeft = Vector2.Transform(new Vector2(designRect.Left, designRect.Top), GetTransform());
            Vector2 botRight = Vector2.Transform(new Vector2(designRect.Right, designRect.Bottom), GetTransform());
            return new Rectangle(
                (int)topLeft.X,
                (int)topLeft.Y,
                (int)(botRight.X - topLeft.X),
                (int)(botRight.Y - topLeft.Y));
        }

        /// <summary>
        /// 更新 UI 控件树：输入采集、焦点/hover 检测、控件事件派发。
        /// 由 UILayer.ProcessInput 每帧调用（在 InputPipeline 分发阶段，先于场景组件更新）。
        /// </summary>
        /// <param name="gameTime">本帧 GameTime（由 InputLayer 传入）。</param>
        /// <param name="snapshot">本帧输入快照（由 InputPipeline 从 InputSystem 设备采样）。</param>
        internal void Update(GameTime gameTime, in InputSnapshot snapshot)
        {
            if (!IsEnable) return;
            // ★ 先跟表面尺寸：窗口刚被放大/缩小时，本帧的命中换算与布局都必须是新尺寸。
            EnsureSurfaceUpToDate();
            // ★ 数据绑定必须在 InputEnabled 早退之前 tick：GUI 编辑模式只渲染不交互，
            //   若放到后面，编辑器视口里的绑定永远不会刷新。
            GuiBindings.Tick(this);
            TwoWayDataBindingEngine.Tick(this); // 独立「双向数据源绑定」引擎

            // 每帧重置滚轮消费标志（由控件在消费滚轮时置位，如 ListBox 内部滚动）
            WheelConsumed = false;

            if (!InputEnabled)
            {
                // 只渲染不交互：释放焦点/悬停/按下捕获，避免编辑时控件停在 hover/pressed 状态。
                if (_focusedControl != null) SetFocus(null);
                if (_currentHoveredControl != null || _previousHoveredControl != null)
                {
                    var leavePos = ScreenLocationToDesign(_currentMouseState.Position);
                    _currentHoveredControl?.OnMouseLeave(this, new MouseEventArgs(leavePos));
                    _previousHoveredControl?.OnMouseLeave(this, new MouseEventArgs(leavePos));
                    _currentHoveredControl = null;
                    _previousHoveredControl = null;
                }
                _mouseDownControl = null;
                return;
            }

            _previousMouseState = snapshot.MousePrevious;
            _currentMouseState = snapshot.MouseCurrent;
            _previousKeyboardState = snapshot.KeyboardPrevious;
            _currentKeyboardState = snapshot.KeyboardCurrent;

            var input = new InputState
            {
                PreviousMouse = _previousMouseState,
                CurrentMouse = _currentMouseState,
                PreviousKeyboard = _previousKeyboardState,
                CurrentKeyboard = _currentKeyboardState,
            };
            // 命中最深控件提前计算：命中驱动的鼠标派发（UpdateMouseState）与悬停变化事件都依赖它
            _currentHoveredControl = FindDeepestHoveredControl(_controls, ScreenLocationToDesign(_currentMouseState.Position));
            UpdateMouseState();
            UpdateKeyboardState();
            if (_previousHoveredControl != _currentHoveredControl)
            {
                var hoverPos = ScreenLocationToDesign(_currentMouseState.Position);
                _previousHoveredControl?.OnMouseLeave(this, new MouseEventArgs(hoverPos));
                _currentHoveredControl?.OnMouseHover(this, new MouseEventArgs(hoverPos));
            }
            foreach (var item in _controls.OrderBy(c => c.ZOrder).ToList())
            {
                item.Update(gameTime, ref input);
            }
            _previousHoveredControl = _currentHoveredControl;

            // IME 钩子维护：启动期限频重挂、检测窗口句柄变化（全屏/重建），
            // 并按"所有消费者（本桌面 + ImGui 等）需求并集"启停窗口 IME、
            // 让候选/组合窗口跟随当前文本光标。只输入时才启用，其余时间保持停用。
            EnsureImeHook();   // 对象初始化器已执行完，ImeHookEnabled 在此刻才定型
            UpdateImeHook();
        }

        /// <summary>
        /// UI 帧的裁剪基准矩形：优先取<b>当前绑定的渲染目标</b>尺寸（编辑器视口 RT），
        /// 未绑定 RT 时退化为后备缓冲尺寸（Player / 独立窗口）。
        /// </summary>
        private static Rectangle ResolveFrameClip(GraphicsDevice device)
        {
            RenderTargetBinding[] bound = device.GetRenderTargets();
            if (bound.Length > 0 && bound[0].RenderTarget is Texture2D rt)
                return new Rectangle(0, 0, Math.Max(1, rt.Width), Math.Max(1, rt.Height));
            return device.PresentationParameters.Bounds;
        }

        internal void Draw(GameTime gameTime)
        {
            if (!IsVisible) return;
            // ★ 兜底跟随表面尺寸：UI 可能被"只渲染不交互"地画（InputEnabled=false 时 Update 提前收尾），
            //   绘制前必须保证布局与当前表面一致，否则一帧的画面会按旧尺寸错位。
            EnsureSurfaceUpToDate();
            // Draw 兜底：UIInputLayer 只持有一个桌面、且被停用的界面不会走 Update；
            // 绑定写入是幂等的（值未变零写入），双挂只多一次读。
            GuiBindings.Tick(this);
            TwoWayDataBindingEngine.Tick(this); // 独立「双向数据源绑定」引擎
            // 模态遮罩：每帧只画一次，且紧贴对话框窗体之前绘制——
            // 保证遮罩位于对话框之下、其余所有内容之上。
            // 旧实现给每个 self-managed 控件都各画一遍遮罩，而 Hide() 的窗体
            // 并不移出控件树（每次弹出对话框都会新增一个常驻 GameForm），
            // 导致遮罩层数随弹出次数不断叠加、画面越来越黑。
            Control dialogControl = _dialogForm as Control;
            bool modalMaskDrawn = false;
            // 重置设备 scissor 为<b>当前呈现表面</b>：UI 帧起点裁剪必须是全屏，
            // 若其他渲染器（世界空间精灵等）留下了较小的 scissor，顶层 UI 会被意外裁剪。
            // 该值同时作为 UIDrawContext 裁剪栈的栈底（帧内所有裁剪都与它取交集）。
            // ★ 不能再用 PresentationParameters.Bounds（后备缓冲）：编辑器视口把 UI 画进视口 RT，
            //   RT 比窗口小 ⇒ 裁剪基准比实际表面大，控件溢出视口后仍被绘制（UI 与面板边缘错位）。
            GraphicsDevice guiDevice = EngineGame.SpriteBatch.GraphicsDevice;
            Rectangle frameClip = ResolveFrameClip(guiDevice);
            guiDevice.ScissorRectangle = frameClip;
            // UI 文本的字形采样补偿：把呈现缩放告诉 TextRenderer（Label/Button 走它的渲染路径）。
            if (TextRenderer != null)
            {
                TextRenderer.DefaultSupersampleScale = TextSupersampleScale;
                // MSDF（可选）：由 GuiFonts.MsdfFont 全局提供；null = 位图字体（默认行为不变）。
                TextRenderer.MsdfFontOverride = GuiFonts.MsdfFont;
            }
            var ctx = new UIDrawContext(EngineGame.SpriteBatch, _globalTransform, frameClip, TextSupersampleScale);

            // 覆盖层控件（IsOverlay，如 ToolTip）不参与普通 ZOrder 排序：
            // TopMost 覆盖层绘制在所有控件（含模态对话框）之后；
            // 分层覆盖层（锚点非 null）紧随其锚点控件之后绘制——
            // 覆盖该窗口的内容，但会被更高层的窗口覆盖。
            // 覆盖层始终是顶层控件，不进入任何容器，因此不会被容器裁剪。
            List<Control> overlays = null;
            var orderedControls = new List<Control>(_controls.Count);
            foreach (var c in _controls)
            {
                if (c.IsOverlay)
                {
                    (overlays ??= new List<Control>()).Add(c);
                }
                else
                {
                    orderedControls.Add(c);
                }
            }
            orderedControls.Sort((a, b) => a.ZOrder.CompareTo(b.ZOrder));

            foreach (var item in orderedControls)
            {
                if (_dialogForm != null && item == dialogControl && !modalMaskDrawn)
                {
                    modalMaskDrawn = true;
                    // 模态遮罩不受裁剪约束（覆盖整个桌面）
                    ctx.BeginBatch(clipped: false);
                    ctx.FillRectangle(Bounds, new Color(0, 0, 0, 255 / 2));
                    ctx.EndBatch();
                }

                DrawControl(item, gameTime, ctx);
                // 分层覆盖层：锚定到本控件的覆盖层紧随其后绘制
                if (overlays != null)
                {
                    foreach (var overlay in overlays)
                    {
                        if (overlay.Visible && ReferenceEquals(overlay.GetOverlayDrawAnchor(), item))
                        {
                            DrawControl(overlay, gameTime, ctx);
                        }
                    }
                }
            }

            // TopMost 覆盖层：所有控件（含模态对话框）之后绘制，任何控件不会覆盖它
            if (overlays != null)
            {
                foreach (var overlay in overlays)
                {
                    if (overlay.Visible && overlay.GetOverlayDrawAnchor() == null)
                    {
                        DrawControl(overlay, gameTime, ctx);
                    }
                }
            }
        }

        /// <summary>按控件类型决定绘制方式：self-managed 控件自管理批次（经 UIDrawContext），
        /// 其余由桌面公共批次包裹。</summary>
        private void DrawControl(Control item, GameTime gameTime, UIDrawContext ctx)
        {
            bool isSelfManaged =
                (item.ControlType & (ControlType.ContainerControl | ControlType.WindowControl | ControlType.ClippingControl | ControlType.SelfRenderControl)) != 0;

            if (!isSelfManaged)
            {
                ctx.BeginBatch();
                item.Render(gameTime, ctx);
                ctx.EndBatch();
            }
            else
            {
                item.Render(gameTime, ctx);
            }
        }

        /// <summary>
        /// 命中驱动鼠标派发（集中式，替代旧的逐控件轮询）：
        /// <list type="bullet">
        /// <item>按下：派发 <see cref="Control.OnMouseDown"/> 给命中最深控件并捕获为 <see cref="_mouseDownControl"/>，
        ///       随后按原规则转移焦点（模态对话框覆盖区域外点击不夺焦点）；</item>
        /// <item>松开：<see cref="Control.OnMouseUp"/> 派发给按下捕获的控件（捕获语义，指针已滑出也收到）；
        ///       松开位置仍在该控件上时派发 <see cref="Control.OnClicked"/>（Click = 按下与松开同控件）；</item>
        /// <item>拖拽：按住期间 MouseMove 持续派发给捕获控件（滑块/选区/窗口拖动）；
        ///       未按下时 MouseMove 派发给当前悬停控件。</item>
        /// </list>
        /// 鼠标事件不再依赖焦点：悬停即可接收（"先点一下才有鼠标事件"的旧行为已移除）。
        /// 派生控件重写 OnMouseDown/OnMouseUp/OnClicked/OnMouseMove 即可接入。
        /// </summary>
        protected void UpdateMouseState()
        {
            var hoveredControl = _currentHoveredControl;
            Point mousePos = ScreenLocationToDesign(_currentMouseState.Position);
            bool pressed = _currentMouseState.LeftButton == ButtonState.Pressed;
            bool wasPressed = _previousMouseState.LeftButton == ButtonState.Pressed;

            if (pressed && !wasPressed)
            {
                // 模态对话框（ShowDialog）激活期间，焦点必须锁死在对话框内部：
                // 在对话框覆盖区域之外（桌面空白、被禁用的其他窗体）点击不应夺走焦点，
                // 否则只要鼠标在对话框窗口外一点就导致对话框失去焦点。
                Control modalRoot = GetActiveModalRoot();
                if (modalRoot != null && (hoveredControl == null || !IsSelfOrDescendant(hoveredControl, modalRoot)))
                {
                    return;
                }
                // 与旧实现时序一致：先转移焦点（SetFocus 可能置顶 GameForm），再派发 MouseDown
                SetFocus(hoveredControl);
                _mouseDownControl = hoveredControl;
                hoveredControl?.OnMouseDown(this, new MouseEventArgs(GuiMouseButton.Left, mousePos));
            }
            else if (!pressed && wasPressed)
            {
                var downControl = _mouseDownControl;
                _mouseDownControl = null;
                // 按下捕获的控件可能在按住期间被事件处理器移除/隐藏：Desktop 被清空或不可见/禁用时跳过
                if (downControl != null && downControl.Desktop != null && downControl.Visible && downControl.Enabled)
                {
                    downControl.OnMouseUp(this, new MouseEventArgs(GuiMouseButton.Left, mousePos));
                    // 松开位置仍在该控件边界内（且窗口激活）才视为一次完整点击
                    if (downControl.Bounds.Contains(mousePos) && Core.IsActive)
                    {
                        downControl.OnClicked(this, new ClickEventArgs(GuiMouseButton.Left, mousePos));
                    }
                }
            }

            if (_currentMouseState.Position != _previousMouseState.Position)
            {
                if (_mouseDownControl != null && _mouseDownControl.Desktop != null)
                {
                    // 拖拽捕获语义：按住期间移动事件派发给按下控件（即使指针已滑出）
                    _mouseDownControl.OnMouseMove(this, new MouseEventArgs(mousePos));
                }
                else
                {
                    hoveredControl?.OnMouseMove(this, new MouseEventArgs(mousePos));
                }
            }
        }

        protected void UpdateKeyboardState()
        {
            if (_currentKeyboardState.IsKeyDown(Keys.Tab) && _previousKeyboardState.IsKeyUp(Keys.Tab))
            {
                var focusable = _controls
                    .Where(c => c.Visible && c.Enabled && c.CanFocus && c.HitTestVisible)
                    .OrderBy(c => c.ZOrder)
                    .ToList();

                // 模态对话框激活时，Tab 也只能在对话框内部循环，不逸出到外部控件。
                Control modalRoot = GetActiveModalRoot();
                if (modalRoot != null)
                {
                    focusable = focusable.Where(c => IsSelfOrDescendant(c, modalRoot)).ToList();
                    if (!focusable.Any()) return;
                }

                if (focusable.Any())
                {
                    int index = _focusedControl != null ?
                        focusable.IndexOf(_focusedControl) : -1;
                    SetFocus(focusable[(index + 1) % focusable.Count]);
                }
            }
        }

        /// <summary>
        /// 设置焦点控件：旧焦点 LoseFocus、新焦点 SetFocus；若新焦点为窗体则将其 ZOrder 置顶。
        /// </summary>
        /// <param name="control">要获得焦点的控件（null = 释放焦点）。</param>
        public void SetFocus(Control control)
        {
            if (_focusedControl == control) return;
            _focusedControl?.LoseFocus();
            _focusedControl = control;
            _focusedControl?.SetFocus();
            // 焦点落到新控件（用户即将输入）时就地重挂 IME 钩子到当前真实窗口句柄，
            // 保证"点击输入框即可输入中文"，不依赖启动时序/IsActive/手动改变客户区。
            ReattachImeHook();
            if (control is GameForm focusedWindow)
            {
                var allWindows = control.Parent != null ? control.Parent.Controls.OfType<GameForm>() : _controls.OfType<GameForm>();
                if (allWindows.Count() > 0)
                {
                    int maxZOrder = allWindows.Max(w => w.ZOrder);
                    focusedWindow.ZOrder = maxZOrder + 1;
                }
                else
                {
                    focusedWindow.ZOrder = 1;
                }
                allWindows = allWindows.OrderBy(c => c is GameForm ? 1 : 0).ThenBy(c => c.ZOrder);
            }
        }

        /// <summary>
        /// 若当前焦点控件是 <paramref name="root"/> 自身或其后代（即焦点落在 root 内部），
        /// 则释放焦点（SetFocus(null)）。
        /// 典型用途：窗体被隐藏/关闭时清理悬空焦点，避免 <see cref="UIInputLayer"/> 因
        /// “仍有控件获得焦点”而长期吞掉全部键盘输入，导致关闭窗体后游戏层键盘失灵
        /// （表现为必须等下一次鼠标左键点击才会恢复）。
        /// </summary>
        internal void ReleaseFocusIfContained(Control root)
        {
            if (_focusedControl != null && IsSelfOrDescendant(_focusedControl, root))
            {
                SetFocus(null);
            }
        }

        /// <summary>添加顶级控件（分配 ZOrder、注入 Desktop 引用并递归传播给后代、订阅窗体对话框事件）。</summary>
        /// <param name="control">要添加的控件。</param>
        public void AddControl(Control control)
        {
            if (!_controls.Contains(control))
            {
                if (_controls.Count > 0)
                {
                    control.ZOrder = _controls.Last().ZOrder + 1;
                }
                else
                {
                    control.ZOrder = 0;
                }
                control.Desktop = this;
                // 递归向后代传播 Desktop 引用：
                // 子控件可能先于父控件挂到桌面（Parent.Desktop 当时还是 null），此处统一补齐
                PropagateDesktop(control);
                _controls.Add(control);
                _controlsView = null;
                if (control is GameForm win && win.Parent == null)
                {
                    win.DialogShowing += ProcessingShowDialog;
                    win.DialogHiding += ProcessingDialogHide;
                }
            }
        }

        /// <summary>移除顶级控件：清理后代 Desktop 引用、悬空焦点/悬停引用、模态状态与窗体事件订阅。</summary>
        /// <param name="control">要移除的控件。</param>
        public void RemoveControl(Control control)
        {
            if (_controls.Contains(control))
            {
                _controls.Remove(control);
                _controlsView = null;
                control.Desktop = null;
                // 同步清除后代控件的 Desktop 引用
                foreach (var descendant in Control.EnumerateDescendants(control))
                {
                    descendant.Desktop = null;
                }

                // —— 清理 Desktop 自身指向该控件（或其后代）的悬空引用 ——
                // 焦点：悬空焦点控件会在 TextInput 派发时继续接收键盘输入
                if (IsSelfOrDescendant(_focusedControl, control))
                {
                    SetFocus(null);
                }
                // 悬停：避免向已移除控件派发 OnMouseLeave/OnMouseHover
                if (IsSelfOrDescendant(_currentHoveredControl, control))
                {
                    _currentHoveredControl = null;
                }
                if (IsSelfOrDescendant(_previousHoveredControl, control))
                {
                    _previousHoveredControl = null;
                }
                // 模态对话框被移除：复位模态状态并恢复其余控件 Enabled，
                // 否则模态打开时移除对话框会导致全部控件永久禁用
                if (_dialogForm != null && ReferenceEquals(_dialogForm as Control, control))
                {
                    _dialogForm = null;
                    foreach (Control c in _controls.Where(c => c != control))
                    {
                        c.Enabled = true;
                    }
                }
                // 顶级 GameForm：退订对话框事件（AddControl 中订阅），避免 Desktop→窗体强引用泄漏与重复触发
                if (control is GameForm form && form.Parent == null)
                {
                    form.DialogShowing -= ProcessingShowDialog;
                    form.DialogHiding -= ProcessingDialogHide;
                }
            }
        }

        /// <summary>判断 target 是否为 root 自身或其后代控件。</summary>
        private static bool IsSelfOrDescendant(Control target, Control root)
        {
            if (target == null || root == null) return false;
            if (ReferenceEquals(target, root)) return true;
            foreach (var descendant in Control.EnumerateDescendants(root))
            {
                if (ReferenceEquals(descendant, target)) return true;
            }
            return false;
        }

        /// <summary>
        /// 解析当前处于激活状态的模态对话框根控件（用于焦点陷阱）：
        /// 同时覆盖桌面级模态（顶级窗体 ShowDialog 置 <see cref="_dialogForm"/>）
        /// 与任意层级的嵌套模态对话框（某 GameForm 内部通过 <see cref="GameForm.ActiveNestedDialog"/> 持有子对话框）。
        /// 返回 null 表示当前无模态对话框，焦点行为恢复常规。
        /// </summary>
        private Control? GetActiveModalRoot()
        {
            // 1) 桌面级模态入口：从 Desktop._dialogForm 向下钻取最深的嵌套对话框。
            Control root = _dialogForm as Control;
            while (root is GameForm gf && gf.ActiveNestedDialog != null)
            {
                root = gf.ActiveNestedDialog;
            }
            if (root != null) return root;

            // 2) 非模态顶级窗体内部打开了子对话框：桌面级并未进入模态，但窗体自身持有模态。
            foreach (var win in _controls.OfType<GameForm>())
            {
                var nested = win.ActiveNestedDialog;
                if (nested != null)
                {
                    while (nested is GameForm ng && ng.ActiveNestedDialog != null)
                    {
                        nested = ng.ActiveNestedDialog;
                    }
                    return nested;
                }
            }
            return null;
        }

        /// <summary>递归把当前桌面引用传播到控件的所有后代。</summary>
        protected void PropagateDesktop(Control control)
        {
            foreach (var child in control.Controls)
            {
                if (child.Desktop != this)
                {
                    child.Desktop = this;
                }
                PropagateDesktop(child);
            }
        }

        protected Control? FindDeepestHoveredControl(IEnumerable<Control> controls, Point mousePos)
        {
            if (!Core.Window.IsFocalWindow()) return null;
            foreach (var control in controls.OrderByDescending(c => c.ZOrder))
            {
                if (!control.Visible || !control.Enabled) continue;

                // 容器先下钻：即使容器本身输入穿透（如全屏根 Panel），子控件仍必须能被命中。
                bool container = (control.ControlType &
                    (ControlType.ContainerControl | ControlType.WindowControl)) != 0;
                if (container)
                {
                    if (control.Bounds.Contains(mousePos))
                    {
                        var child = FindDeepestHoveredControl(control.Controls, mousePos);
                        if (child != null) return child;
                    }
                }

                // 覆盖层控件（HitTestVisible=false，如 ToolTip）或输入穿透容器不参与自身命中。
                if (!control.HitTestVisible || !control.Bounds.Contains(mousePos)) continue;
                return control;
            }
            return null;
        }

        // —— FindControl / FindControls：与 Control 共用静态实现（消重复） ——

        /// <summary>在顶级控件（含其后代子树）中按谓词查找第一个匹配控件。</summary>
        public T FindControl<T>(Func<T, bool> predicate = null) where T : Control => Control.FindControlIn(_controls, predicate);

        /// <summary>按名称查找顶级控件（含后代）。</summary>
        public T FindControl<T>(string name) where T : Control => FindControl<T>(c => c.Name == name);

        /// <summary>按 Id 查找顶级控件（含后代）。</summary>
        public T FindControl<T>(long id) where T : Control => FindControl<T>(c => c.Id == id);

        /// <summary>在顶级控件（含其后代子树）中查找全部匹配控件。</summary>
        public IEnumerable<T> FindControls<T>(Func<T, bool> predicate = null) where T : Control => Control.FindControlsIn(_controls, predicate);

        /// <summary>按名称查找全部顶级控件（含后代）。</summary>
        public IEnumerable<T> FindControls<T>(string name) where T : Control => FindControls<T>(c => c.Name == name);

        /// <summary>按 Id 查找全部顶级控件（含后代）。</summary>
        public IEnumerable<T> FindControls<T>(long id) where T : Control => FindControls<T>(c => c.Id == id);

        protected void ProcessingShowDialog(object sender, EventArgs e)
        {
            GameForm window = sender as GameForm;
            if (window.Parent == null)
            {
                _dialogForm = window;
                // 仅禁用背景交互控件：覆盖层（如 ToolTip）是被动显示层、HitTestVisible=false
                // 不抢输入，禁用它会令其 Control.Update 早退、读不到实时鼠标，
                // 导致跟随光标的 ToolTip 定位冻结在对话框打开前的坐标。故排除 IsOverlay。
                foreach (Control c in _controls.Where(c => c != sender && !c.IsOverlay)) c.Enabled = false;
            }
            else
            {
                window.DialogShowing -= ProcessingShowDialog;
            }
        }

        private void ProcessingDialogHide(object sender, EventArgs e)
        {
            GameForm window = sender as GameForm;
            if (window.Parent == null)
            {
                _dialogForm = null;
                foreach (Control c in _controls.Where(c => c != sender && !c.IsOverlay)) c.Enabled = true;
            }
            else
            {
                window.DialogHiding -= ProcessingDialogHide;
            }
        }

        /// <summary>释放桌面：解除 IME 窗口子类化、重置鼠标光标并禁止终结器重复执行（控件树由 UIDesktop 另行释放）。</summary>
        public void Dispose()
        {
            // 只注销本桌面在共享 IME 钩子上的消费者；钩子本身与 ImGui 等其它消费者共享，
            // 不能在此释放/解除窗口子类化。
            _imeConsumer?.Dispose();
            _imeConsumer = null;
            _imeHook = null;
            Mouse.SetCursor(MouseCursor.Arrow);
            GC.SuppressFinalize(this);
        }
    }
}
