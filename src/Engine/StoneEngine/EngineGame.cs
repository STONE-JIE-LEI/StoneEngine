using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using System.Diagnostics;
using System.Security.Policy;
using System.Windows.Forms;
using Color = Microsoft.Xna.Framework.Color;
using Point = Microsoft.Xna.Framework.Point;

namespace StoneEngine
{
    /// <summary>视口适配模式：决定窗口宽高比与虚拟分辨率不一致时如何显示。</summary>
    public enum ViewportAdapterMode
    {
        /// <summary>信箱模式：保持宽高比，两侧留黑边。</summary>
        LetterBox,
        /// <summary>拉伸模式：铺满窗口，可能变形。</summary>
        Stretch
    }

    /// <summary>渲染宿主模式：决定引擎如何组织每帧的绘制流程。</summary>
    public enum RenderHostMode
    {
        /// <summary>托管模式：由引擎自动完成场景/组件绘制。</summary>
        Managed = 0,
        /// <summary>自定义模式：由子类重写 <see cref="EngineGame.Render"/> 全权接管渲染循环。</summary>
        Custom = 1,
        /// <summary>混合模式：托管与自定义结合（预留）。</summary>
        Hybrid = 2
    }
    
    /// <summary>游戏生命周期事件的委托（无载荷）。</summary>
    public delegate void GameLifecycleEventHandler();

    /// <summary>游戏生命周期事件的泛型委托（携带事件参数 <typeparamref name="TEventArgs"/>）。</summary>
    public delegate void GameLifecycleEventHandler<TEventArgs>(object sender, TEventArgs e);

    /// <summary>
    /// 引擎游戏宿主。所有游戏的主入口基类：管理窗口/图形设备、固定时间步、渲染模式、
    /// 场景栈、输入管线与游戏服务。子类（如 <c>Demo</c>）在其构造函数中注册各子系统 Initializer，
    /// 并重写 <see cref="OnInitialize"/> 等生命周期钩子。
    /// <para>注意：静态 <see cref="Instance"/> 直到 <see cref="BeginRun"/> 才可用（引擎启动早期为 null）。</para>
    /// </summary>
    public partial class EngineGame : Game, IGameHost
    {
        private static EngineGame _instance;
        private static GraphicsDeviceManager _graphics;
        private static SpriteBatch _spriteBatch;
        private readonly FixedStepAccumulator _fixedStep = new FixedStepAccumulator();
        private TimeSpan _fixedTotalTime;
        private RenderHostMode _renderMode = RenderHostMode.Managed;
        private Stopwatch _updateSW = new Stopwatch();
        private Stopwatch _drawSW = new Stopwatch();
        private Stopwatch _fixedTickSW = new Stopwatch();
        private bool _isBatchActive;
        private bool _deviceReady;
        private bool _isRunning;

        private Size2 _backBufferSize;


        /* FixedTimeStep 可选预设参数
         * 1.6666668E-2F 约60Hz 平衡精确度和性能
         * 1.1111111E-2F 约90Hz 较高精确度，适合需要更精确物理模拟
         * 8.3333333E-3F 约120Hz 高精确度，适合需要极高物理精确度的物理模拟
        */
        /// <summary>固定时间步长（秒），默认约 60Hz。大部分 2D 游戏 60Hz 即可。</summary>
        public const float FixedTimeStep = 1.6666668E-2F;

        /// <summary>游戏即将启动时触发（<see cref="BeginRun"/> 阶段）。</summary>
        public event GameLifecycleEventHandler Starting;

        /// <summary>每帧 Update 完成（含固定步长循环）后触发，携带本帧耗时与内存信息。</summary>
        public event GameLifecycleEventHandler<GameLifecycleEventArgs> Ticking;

        /// <summary>每个固定时间步执行后触发，携带该步耗时与内存信息。</summary>
        public event GameLifecycleEventHandler<GameLifecycleEventArgs> FixedTicking;

        /// <summary>每帧 Draw 完成后触发，携带本帧耗时与内存信息。</summary>
        public event GameLifecycleEventHandler<GameLifecycleEventArgs> Rendering;

        /// <summary>游戏核心的单例对象（<see cref="BeginRun"/> 之后才可用）。</summary>
        public static EngineGame Instance { get { return _instance; } }

        /// <summary>全局图形设备管理器（静态，构造阶段即可用；其 GraphicsDevice 在 Initialize 后才就绪）。
        /// <para><b>标注 <see cref="EngineBottomAttribute"/>：</b>拿到它即可 <c>ApplyChanges()</c> 改分辨率、
        /// <c>.Device</c> 拿 GraphicsDevice 直接 Begin/EndDraw 接管呈现。</para>
        /// </summary>
        [EngineBottom(EngineBottomCategory.RenderLoop,
            "全局图形设备管理器：拿到即可 ApplyChanges() 改分辨率、或经 .Device 直接接管呈现。"
            + "脚本如需读视口尺寸请用 ScriptEnvironment.ActiveScene 对应视口 / EngineGame.VirtualResolution。")]
        public static GraphicsDeviceManager Graphics { get { return _graphics; } }

        /// <summary>引擎共享的 SpriteBatch（LoadContent 阶段创建）。
        /// <para><b>标注 <see cref="EngineBottomAttribute"/>：</b>Begin/End 未配对会导致 SpriteBatch
        /// 状态泄漏（黑屏/花屏）。脚本请用渲染管线或 GUI/调试绘制接口。</para>
        /// </summary>
        [EngineBottom(EngineBottomCategory.RenderLoop,
            "引擎共享 SpriteBatch：Begin/End 未配对会造成状态泄漏（引擎侧已有 ForceEndBatch 兜底，说明这是已知脆弱点）。"
            + "脚本请通过渲染管线/组件提交绘制，不要直接 Begin/End。")]
        public static SpriteBatch SpriteBatch { get { return _spriteBatch; } }

        /// <summary>当前游戏程序的运行目录（默认 AppContext.BaseDirectory；可由宿主指向外部游戏数据根）。</summary>
        public string RunningDirectory
        {
            get => _runningDirectory;
            set => _runningDirectory = string.IsNullOrWhiteSpace(value)
                ? AppContext.BaseDirectory
                : Path.GetFullPath(value);
        }

        private string _runningDirectory = AppContext.BaseDirectory;

        /// <summary>目标最大帧率（由 <see cref="Game.TargetElapsedTime"/> 换算；≤0 表示不限帧）。</summary>
        public int TargetFrameRate
        {
            get
            {
                return (int)(1.0 / TargetElapsedTime.TotalSeconds);
            }
            set
            {
                TargetElapsedTime = value <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(1.0 / value);
            }
        }

        /// <summary>
        /// 单帧允许计入的最大帧间隔（秒），默认 0.25。长于该值的卡顿帧按此值截断，
        /// 防止断点/拖窗后的积压时间一次性灌入固定步进循环。
        /// </summary>
        public float MaxFrameDelta
        {
            get => _fixedStep.MaxFrameDelta;
            set => _fixedStep.MaxFrameDelta = value;
        }

        /// <summary>
        /// 单帧最多执行的固定步数，默认 8（60Hz 下约 133ms 的补步上限）。
        /// 超出部分丢弃并计入 <see cref="DroppedFixedStepCount"/>，避免"死亡螺旋"。
        /// </summary>
        public int MaxFixedStepsPerFrame
        {
            get => _fixedStep.MaxStepsPerFrame;
            set => _fixedStep.MaxStepsPerFrame = value;
        }

        /// <summary>最近一帧 Update 实际执行的固定步数（诊断用）。</summary>
        public int LastFixedStepCount => _fixedStep.LastSteps;

        /// <summary>运行以来因超过 <see cref="MaxFrameDelta"/> / <see cref="MaxFixedStepsPerFrame"/> 被丢弃的积压固定步数（诊断用）。</summary>
        public long DroppedFixedStepCount => _fixedStep.DroppedSteps;

        /// <summary>
        /// 固定步插值系数（0..1）= 当前固定步余量 / 固定步长。
        /// 渲染插值（<see cref="StoneEngine.Components.RenderInterpolation"/>，opt-in）用它在上一步与当前步之间插值。
        /// </summary>
        public float FixedStepAlpha
        {
            get
            {
                float step = _fixedStep.StepSeconds;
                if (step <= 0f) return 0f;
                float alpha = _fixedStep.Remainder / step;
                if (float.IsNaN(alpha) || alpha < 0f) return 0f;
                return alpha > 1f ? 1f : alpha;
            }
        }

        /// <summary>
        /// 相机坐标系临时覆盖（<b>仅编辑器编辑视口使用</b>）：非空时 <see cref="Camera2D.Bounds"/> 与
        /// 世界渲染目标尺寸按该"视口 RT 像素空间"计算（1 世界单位 = 1 像素 @zoom1，改变面板大小只改变可视范围、
        /// 不改变场景缩放、无信箱黑边）；为 null 时按 <see cref="VirtualResolution"/> 取景（F6/Play/Player 的
        /// 所见即所得口径不变）。
        /// <para>由 EditorApp 在编辑态维护（= ViewportTarget 尺寸）；引擎默认 null，不影响运行时与既有断言。</para>
        /// </summary>
        public Size2? CameraBoundsOverride { get; set; }

        /// <summary>
        /// 虚拟分辨率（设计分辨率）：<b>相机能看到多大世界</b>，也是 UI 设计画布/视口适配比例的基准。
        /// <para>
        /// ★ task-20 口径：<see cref="AutoVirtualResolution"/>=true（默认，Player/独立运行）时，本值**始终等于
        /// 实际窗口/后备缓冲尺寸**，并在窗口 resize / 全屏 / 程序化改 BackBuffer 后自动同步 —— "虚拟/缓冲=实际窗口"。
        /// 编辑器构造后把 AutoVirtualResolution 设为 false，保持「设计分辨率 = 工程初始窗口大小」的既有编辑视口/F6 口径。
        /// </para>
        /// <para>
        /// 本属性只决定世界坐标系尺寸与 UI 设计画布，<b>不</b>决定渲染精度。渲染精度/清晰度请用
        /// <see cref="RenderingSettings.RenderResolutionMode"/>（渲染分辨率；<see cref="RenderScale"/> 仍为兼容入口）。
        /// </para>
        /// </summary>
        public Size2 VirtualResolution { get; set; }

        /// <summary>
        /// 是否把 <see cref="VirtualResolution"/> 自动同步为<b>实际 BackBuffer 尺寸</b>（默认 true）。
        /// <para>
        /// Player/独立运行：Update/Draw 开头、窗口 resize（ClientSizeChanged）与 LoadContent 后，把 VirtualResolution
        /// 同步为实际窗口客户区/BackBuffer 尺寸（窗口变大 = 看到更多世界，UI 设计画布 = 窗口）。
        /// 编辑器构造后设为 false（保持既有设计分辨率/编辑视口/F6 口径，由工程初始窗口大小决定）。
        /// </para>
        /// </summary>
        public bool AutoVirtualResolution { get; set; } = true;

        /// <summary>
        /// 渲染缩放<b>兼容入口</b>（task-20 起映射到 <see cref="RenderingSettings.RenderResolutionMode"/>=Scale + Scale 字段）。
        /// <para>
        /// getter：Scale 模式返回配置比例；其它模式返回当前实际比例（RenderResolution / VirtualResolution）。
        /// setter：切到 Scale 模式并写 <see cref="RenderingSettings.RenderResolutionScale"/>（clamp 0.25–4.0；≤0/NaN→1）。
        /// 新代码/UI 请直接用 <see cref="RenderingSettings.RenderResolutionMode"/> 等字段；旧的 1.0 原生 / 0.5 降采样 /
        /// 1.5~2.0 超采样语义保持。
        /// </para>
        /// </summary>
        public float RenderScale
        {
            get
            {
                RenderingSettings current = RenderingSettings.Current;
                if (string.Equals(RenderResolutionMath.NormalizeMode(current.RenderResolutionMode),
                        RenderResolutionMath.ModeScale, StringComparison.Ordinal))
                    return RenderResolutionMath.NormalizeScale(current.RenderResolutionScale);
                var vr = VirtualResolution;
                var rr = RenderResolution;
                return vr.Height > 0 ? rr.Height / (float)vr.Height : 1f;
            }
            set
            {
                RenderingSettings current = RenderingSettings.Current;
                float v = float.IsNaN(value) || float.IsInfinity(value) || value <= 0f ? 1f : value;
                current.RenderResolutionMode = RenderResolutionMath.ModeScale;
                current.RenderResolutionScale = RenderResolutionMath.NormalizeScale(v);
            }
        }

        /// <summary>
        /// 世界离屏渲染目标的实际像素尺寸（task-20）：按 <see cref="RenderingSettings"/> 的渲染分辨率配置对
        /// <see cref="VirtualResolution"/> 计算（Native/Scale/FixedHeight；规则见 <see cref="RenderResolutionMath"/>）。
        /// <para>★ 这是引擎"渲染分辨率"出口；<see cref="RenderManager"/> 用它创建世界 RT（编辑器自由视口用
        /// <see cref="GetRenderResolutionFor"/> 传入 PresentTarget 尺寸）。</para>
        /// </summary>
        public Size2 RenderResolution => GetRenderResolutionFor(VirtualResolution);

        /// <summary>
        /// 按给定表面尺寸（实际窗口 / 编辑器 PresentTarget / 设计分辨率）计算世界层渲染分辨率。
        /// RenderManager 自由视口分支与自检/诊断共用；规则见 <see cref="RenderResolutionMath.Compute"/>。
        /// </summary>
        public Size2 GetRenderResolutionFor(Size2 surface)
        {
            RenderingSettings s = RenderingSettings.Current;
            return RenderResolutionMath.Compute(surface, s.RenderResolutionMode, s.RenderResolutionScale, s.RenderResolutionHeight);
        }

        /// <summary>
        /// 视口适配模式（<see cref="ViewportAdapterMode"/>）。<see cref="Draw"/> 每帧都会读取该值，
        /// 因此运行时随时可更改且下一帧立即生效（无需重启或重新加载内容）。
        /// <list type="bullet">
        /// <item><see cref="ViewportAdapterMode.LetterBox"/>：按 <see cref="VirtualResolution"/> 设计宽高比在窗口中央留信箱黑边，画面不变形。</item>
        /// <item><see cref="ViewportAdapterMode.Stretch"/>：把虚拟分辨率画面拉伸铺满整个窗口（非 16:9 窗口下画面会被拉伸变形、无黑边）。</item>
        /// </list>
        /// 默认值在构造函数中设为 <see cref="ViewportAdapterMode.LetterBox"/>。
        /// </summary>
        public ViewportAdapterMode AdapterMode { get; set; }

        /// <summary>当前渲染宿主模式（<see cref="RenderHostMode"/>，通过 <see cref="SetRenderMode"/> 修改）。</summary>
        public RenderHostMode RenderMode { get { return _renderMode; } }

        /// <summary>
        /// 当前图形设备实际视口（随当前渲染目标/窗口尺寸实时变化）。
        /// <list type="bullet">
        /// <item>场景渲染到离屏 RenderTarget 时，它等于 RT 视口；渲染到屏幕时等于屏幕视口。</item>
        /// <item>引擎在 <see cref="Draw"/> 中把它设置为 <see cref="CalculateViewport"/> 算出的信箱/适配子视口
        /// （绝对 BackBuffer 坐标），供 <see cref="RenderManager"/> 把虚拟分辨率 RT 缩放进该矩形——这是“适配窗口缩放”的关键。</item>
        /// <item><see cref="Camera2D.Bounds"/> 现固定为 <see cref="VirtualResolution"/>（设计分辨率），不读此视口；
        /// 世界坐标系尺寸恒定 = 设计分辨率，窗口缩放只改变最后的 blit 缩放，相机坐标与 SpriteBatch 投影/
        /// 视锥剔除（均基于 RT 视口=VR）天然一致，不会因窗口尺寸/RT 重建而错配
        /// （此前相机 Bounds 跟随 BackBuffer 才导致坐标错配、世界偏移或消失）。</item>
        /// </list>
        /// </summary>
        public Viewport Viewport => GraphicsDevice.Viewport;  

        /// <summary>渲染管理器（由 Rendering 模块经 Initializer 注入）。</summary>
        public IRenderManager RenderManager { get; set; }

        /// <summary>输入管线：系统级 GameComponent，管理输入层注册、设备采样与消费追踪。
        /// <list type="bullet">
        /// <item>默认注册引擎内置两层：<c>DebugConsole</c>（Priority 100） / <c>GamePlayer</c>（Priority 300）</item>
        /// <item>UI 层（<c>UI</c>，Priority 200）由 StoneEngine.GUI 模块的 UIDesktop 组件在首次初始化时懒注册</item>
        /// <item>不提供任何输入层的直接属性访问；取得层请使用 <c>InputPipeline.GetLayer&lt;T&gt;()</c> 或索引器 <c>InputPipeline["层名"]</c></item>
        /// <item>输入查询必须显式提供层名；若希望便捷查询方法，请使用 <see cref="StoneEngine.Scene"/> 基类提供的方法</item>
        /// </list>
        /// </summary>
        public IInputPipeline InputPipeline { get; set; }

        static EngineGame()
        {
            
        }

        /// <summary>构造游戏宿主：使用 <see cref="GameStartConfig.Default"/>（即原写死的 1280×720 窗口、1920×1080 虚拟分辨率、信箱、60 帧）。</summary>
        protected internal EngineGame() : this(null) { }

        /// <summary>
        /// 构造游戏宿主：按 <paramref name="config"/> 在构造阶段应用窗口与渲染参数（启动前即可配置，不再写死）。
        /// <paramref name="config"/> 为 null 时等价于 <see cref="GameStartConfig.Default"/>，与原无参构造行为完全一致。
        /// </summary>
        /// <param name="config">启动配置；可空。其默认值与无参构造写死值一致。</param>
        protected internal EngineGame(GameStartConfig config) : base()
        {
            config ??= GameStartConfig.Default;

            _graphics = new GraphicsDeviceManager(this)
            {
                PreferredBackBufferWidth = config.BackBufferWidth,
                PreferredBackBufferHeight = config.BackBufferHeight,
                IsFullScreen = config.IsFullScreen,
                HardwareModeSwitch = config.HardwareModeSwitch,
                SynchronizeWithVerticalRetrace = config.SynchronizeWithVerticalRetrace,
                GraphicsProfile = config.GraphicsProfile
            };
            _backBufferSize = new Size2(Graphics.PreferredBackBufferWidth, Graphics.PreferredBackBufferHeight);
            // 虚拟分辨率（设计分辨率）：独立 Demo / 无 HostCore 注入配置时也能正常创建（非 0）渲染目标，
            // 否则 VirtualResolution 保持 (0,0) 会让 RenderManager 以宽高为 0 创建 RT 而崩溃。
            VirtualResolution = config.VirtualResolution;
            // 视口适配模式：默认信箱。运行时可经 SetAdapterMode 切换，下一帧立即生效，
            // 不要在 LoadContent 里再无条件覆盖，否则会盖掉用户/子类在生命周期更早阶段设置的值。
            AdapterMode = config.AdapterMode;
            // 允许窗口缩放，并把窗口尺寸变化接入后备缓冲同步（否则缩放后画面不随窗口适配）。
            Window.AllowUserResizing = config.AllowUserResizing;
            Window.ClientSizeChanged += OnClientSizeChanged;
            if (!string.IsNullOrEmpty(config.WindowTitle))
                Window.Title = config.WindowTitle;
            Content.RootDirectory = "Content";
            TargetFrameRate = config.TargetFrameRate;
            // 离开运行态的唯一时机（MonoGame 没有可重写的 OnExiting 虚方法，只能订阅事件）。
            Exiting += (_, _) => _isRunning = false;

            // ★ 2026-12-03：窗口尺寸收敛到屏幕工作区内。
            //   原因：配置里的 BackBufferWidth/Height 是**客户区**逻辑尺寸，某些 DPI 缩放下
            //   窗口外框会超过屏幕（实测 Editor 请求 1600x900 → 实际 1467x895，而屏幕只有 1463x914），
            //   系统把超屏窗口贴边摆放，标题栏被顶到屏幕外 ⇒ 观感是"全屏、看不到标题栏"。
            ClampWindowToDisplay();
        }

        /// <summary>
        /// 把窗口客户区限制在屏幕可用区域内（预留边框 / 标题栏 / 任务栏）。
        /// <para>全屏模式下不处理；屏幕信息不可用时不做任何改动。</para>
        /// </summary>
        private void ClampWindowToDisplay()
        {
            if (_graphics.IsFullScreen) return;

            Microsoft.Xna.Framework.Graphics.DisplayMode display;
            try
            {
                display = Microsoft.Xna.Framework.Graphics.GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
            }
            catch
            {
                return; // 某些无头/远程桌面环境取不到显示模式
            }
            if (display.Width <= 0 || display.Height <= 0) return;

            // 预留：左右边框各 8px + 标题栏 40px + 任务栏 48px（保守值）
            const int marginWidth = 24;
            const int marginHeight = 96;
            int maxW = Math.Max(640, display.Width - marginWidth);
            int maxH = Math.Max(480, display.Height - marginHeight);

            int w = Math.Min(_graphics.PreferredBackBufferWidth, maxW);
            int h = Math.Min(_graphics.PreferredBackBufferHeight, maxH);
            if (w == _graphics.PreferredBackBufferWidth && h == _graphics.PreferredBackBufferHeight) return;

            Console.WriteLine($"[窗口] 请求 {_graphics.PreferredBackBufferWidth}x{_graphics.PreferredBackBufferHeight} 超出屏幕可用区 " +
                              $"{display.Width}x{display.Height}，收敛为 {w}x{h}（否则标题栏会被顶出屏幕外）。");
            _graphics.PreferredBackBufferWidth = w;
            _graphics.PreferredBackBufferHeight = h;
        }

        /// <summary>从 .mgfxo 编译后的效果文件直接创建 <see cref="Effect"/>（运行时热载 shader 用）。</summary>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <param name="filePath">.mgfxo 文件路径。</param>
        /// <returns>创建的 Effect。</returns>
        public static Effect ReadEffectFromMGFXOFile(GraphicsDevice graphicsDevice, string filePath)
        {
            byte[] effectCode = File.ReadAllBytes(filePath);
            Effect effect = new Effect(graphicsDevice, effectCode);
            return effect;
        }

        /// <summary>用无参构造注册一个服务（泛型 T 需有 public 无参构造）。</summary>
        /// <typeparam name="T">服务类型。</typeparam>
        public void RegisterService<T>() where T : class, new()
        {
            Services.AddService(new T());
        }

        /// <summary>用既有实例注册服务。</summary>
        /// <typeparam name="T">服务类型。</typeparam>
        /// <param name="provider">服务实例。</param>
        public void RegisterService<T>(T provider) where T : class
        {
            Services.AddService(provider);
        }

        /// <summary>按接口类型注册服务实现。</summary>
        /// <param name="type">服务接口类型。</param>
        /// <param name="provider">服务实例。</param>
        public void RegisterService(Type type, object provider)
        {
            Services.AddService(type, provider);
        }

        /// <summary>按实例实际类型注册服务。</summary>
        /// <param name="service">服务实例。</param>
        public void RegisterService(object service)
        {
            Services.AddService(service.GetType(), service);
        }

        /// <summary>按类型解析服务。</summary>
        /// <typeparam name="T">服务类型。</typeparam>
        /// <returns>服务实例；未注册返回 null。</returns>
        public T GetService<T>() where T : class
        {
            return Services.GetService(typeof(T)) as T;
        }

        /// <summary>按比例缩放窗口后备缓冲（以 <see cref="VirtualResolution"/> 为基准）。</summary>
        /// <param name="scale">缩放比例。</param>
        public void SetScreenScale(float scale)
        {
            Graphics.PreferredBackBufferWidth = (int)(VirtualResolution.Width * scale);
            Graphics.PreferredBackBufferHeight = (int)(VirtualResolution.Height * scale);
            Graphics.ApplyChanges();
        }

        /// <summary>切换渲染宿主模式。切换前若存在活动批次会先强制结束，避免状态泄漏。
        /// <para><b>标注 <see cref="EngineBottomAttribute"/>：</b>切到 <see cref="RenderHostMode.Custom"/>
        /// 后子类重写的 <see cref="Render(GameTime)"/> 即全权接管渲染循环 —— 这是渲染循环的入口开关。</para>
        /// </summary>
        /// <param name="value">目标模式。</param>
        [EngineBottom(EngineBottomCategory.RenderLoop,
            "切到 Custom 后子类重写的 Render 即全权接管渲染循环。脚本请勿切换渲染宿主模式。")]
        public void SetRenderMode(RenderHostMode value)
        {
            if (_renderMode == value) return;
            if (_isBatchActive)
            {
                ForceEndBatch();
            }
            _renderMode = value;
        }

        /// <summary>切换全屏/窗口模式。</summary>
        public void ToggleFullScreen()
        {
            if (Graphics.IsFullScreen == true) return;
            _backBufferSize = new Size2(_backBufferSize.Width, _backBufferSize.Height);
            Graphics.ToggleFullScreen();
        }

        public void ToggleWindow()
        {
            if (Graphics.IsFullScreen == true)
            {
                Graphics.IsFullScreen = false;
                Graphics.PreferredBackBufferWidth = _backBufferSize.Width;
                Graphics.PreferredBackBufferHeight = _backBufferSize.Height;
                _graphics.ApplyChanges();
            }
            if (Window.IsBorderless == false) return;
            Window.IsBorderless = false;
        }

        public void ToggleBorderlessWindow()
        {
            if (Graphics.IsFullScreen == true)
            {
                Graphics.IsFullScreen = false;
                Graphics.PreferredBackBufferWidth = _backBufferSize.Width;
                Graphics.PreferredBackBufferHeight = _backBufferSize.Height;
                _graphics.ApplyChanges();
            }
            if (Window.IsBorderless == true) return;
            Window.IsBorderless = true;
        }

        public T GetRenderManager<T>() where T : class, IRenderManager
        {
            return RenderManager as T;
        }

        /// <summary>启动钩子：<see cref="BeginRun"/> 阶段触发 <see cref="Starting"/> 事件。子类可重写。</summary>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "引擎启动钩子，只能由引擎 BeginRun 流程调用。脚本请用 Script.OnCreate。")]
        protected internal virtual void Start()
        {
            Starting?.Invoke();
        }

        /// <summary>逐帧逻辑钩子（每帧 Update 的主回调）。子类重写。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "逐帧驱动钩子，只能由引擎 Update 调用。脚本请用 Script.OnUpdate。")]
        protected internal virtual void Tick(GameTime gameTime) { }

        /// <summary>固定步长逻辑钩子：默认驱动所有固定步长驱动面组件。子类可重写。</summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "固定步长驱动钩子，只能由引擎 Update 的累积循环调用。脚本请用 Script.OnFixedUpdate。")]
        protected internal virtual void FixedTick(GameTime gameTime) 
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.EngineGame.FixedTick",
                EngineBottomCategory.UpdateLoop,
                "固定步长驱动钩子，只能由引擎 Update 的累积循环调用。脚本请用 Script.OnFixedUpdate。");
            // 两段式驱动（与 Node 的节点组件驱动语义一致）：
            //   ① 内部驱动面（引擎组件，internal 接口）先跑完；
            //   ② 外部兼容面（脚本/游戏自定义组件）随后，跳过同时实现内部驱动的，避免双驱动。
            foreach (var comp in Components)
            {
                if (comp is IFixedUpdateDriver driver)
                {
                    if (comp is IFixedUpdateableSettings fs ? fs.Enabled : true)
                        driver.FixedUpdate(gameTime);
                }
            }
            foreach (var comp in Components)
            {
                if (comp is IFixedUpdateDriver) continue; // 内部已驱动
                if (comp is IFixedUpdatable external)
                {
                    if (external.Enabled) external.FixedUpdate(gameTime);
                }
                else if (comp is IFixedUpdateable legacy && legacy.Enabled)
                {
                    legacy.FixedUpdate(gameTime);
                }
            }
        }

        /// <summary>自定义渲染钩子（仅 <see cref="RenderHostMode.Custom"/> 模式调用）。子类重写以全权接管绘制。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        [EngineBottom(EngineBottomCategory.RenderLoop,
            "自定义渲染钩子：RenderHostMode.Custom 下重写它即全权接管整个渲染循环。脚本请勿使用。")]
        protected internal virtual void Render(GameTime gameTime) { }

        /// <summary>初始化钩子：<see cref="Game.Initialize"/> 流程末尾调用（组件/服务/输入已就绪）。子类在此 Push 初始场景等。</summary>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "引擎初始化钩子，只能由引擎 Initialize 流程调用。脚本请用 Script.OnCreate。")]
        protected internal virtual void OnInitialize() { }

        /// <summary>内容加载钩子：<see cref="Game.LoadContent"/> 末尾调用（SpriteBatch 已创建）。子类重写加载资源。</summary>
        [EngineBottom(EngineBottomCategory.Assembly,
            "内容加载钩子，只能由引擎 LoadContent 流程调用。脚本请用资源管理器按名获取已加载资源。")]
        protected internal virtual void OnLoadContent() { }

        /// <summary>内容卸载钩子：<see cref="Game.UnloadContent"/> 末尾调用。子类重写释放资源。</summary>
        [EngineBottom(EngineBottomCategory.Assembly,
            "内容卸载钩子，只能由引擎 UnloadContent 流程调用。脚本请勿卸载引擎资源。")]
        protected internal virtual void OnUnloadContent() { }

        /// <summary>宿主是否处于运行态（<see cref="BeginRun"/> 之后为 <c>true</c>，退出/释放时置 <c>false</c>）。</summary>
        public bool IsRunning => _isRunning;

        /// <summary>
        /// 退出请求的<b>宿主拦截点</b>。返回 <c>true</c> 表示已由宿主接管（不要退出进程）；
        /// 返回 <c>false</c> 走默认行为（真正退出）。
        /// <para>编辑器视口预览重写此方法：结束预览会话并回到编辑模式，进程继续存活。</para>
        /// </summary>
        /// <param name="reason">退出原因（供宿主区分"玩家结束一局"与"运行期错误"）。</param>
        protected virtual bool TryRequestExit(GameExitReason reason) => false;

        /// <summary>
        /// <see cref="IGameHost.RequestExit"/> 的实现：先询问宿主，无人接管才真正退出。
        /// <para>★ 脚本侧只应经 <see cref="IGameHost"/> 调用；直接调 <c>Game.Exit()</c> 会绕过本拦截点。</para>
        /// </summary>
        void IGameHost.RequestExit(GameExitReason reason)
        {
            if (TryRequestExit(reason))
            {
                return;
            }
            DebugLog.Info($"[宿主] 接受退出请求（{reason}），进程即将结束。");
            Exit();
        }

        /// <summary>引擎启动入口（sealed）：设置单例并触发 <see cref="Start"/>。</summary>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "引擎启动入口（sealed override）。脚本请勿调用。")]
        protected sealed override void BeginRun()
        {
            base.BeginRun();
            _instance = this;
            _isRunning = true;
            Start();
        }

        /// <summary>初始化流程（sealed）：组件初始化 → 扫描游戏服务 → 初始化服务 → 初始化输入 → <see cref="OnInitialize"/>。</summary>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "引擎初始化流程入口（sealed override）。脚本请勿调用。")]
        protected sealed override void Initialize()
        {           
            base.Initialize();
            InitializeComponents(); //初始化组件
            ScanGameService();    //扫描游戏服务
            GameServiceLocator.InitializeServices();    //初始化所有注册的服务
            InitializeInput();  //初始化输入
            OnInitialize();
        }

        /// <summary>加载内容（sealed）：配置固定步长/虚拟分辨率/视口模式，创建共享 SpriteBatch，调用 <see cref="OnLoadContent"/>。</summary>
        [EngineBottom(EngineBottomCategory.Assembly,
            "内容加载流程入口（sealed override）。脚本请按名从资源管理器获取已加载资源。")]
        protected sealed override void LoadContent()
        {
            base.LoadContent();
            IsMouseVisible = true;
            IsFixedTimeStep = true;
            _spriteBatch = new SpriteBatch(GraphicsDevice);
            _deviceReady = true;
            SyncBackBufferToWindow();   // 启动即按当前窗口尺寸校正后备缓冲，避免初始不匹配
            OnLoadContent();
        }

        /// <summary>卸载内容（sealed）：调用 <see cref="OnUnloadContent"/>。</summary>
        [EngineBottom(EngineBottomCategory.Assembly,
            "内容卸载流程入口（sealed override）。脚本请勿卸载引擎资源。")]
        protected sealed override void UnloadContent()
        {
            base.UnloadContent();
            OnUnloadContent();
        }

        /// <summary>
        /// 强制放行输入焦点（自检 / 无头 / CI 场景：窗口常不在前台，
        /// 否则输入会被门控置零而影响断言与冒烟渲染）。
        /// </summary>
        public bool ForceInputFocused { get; set; }

        /// <summary>
        /// 本帧窗口是否具有<b>输入焦点</b>（窗口处于激活/前台状态）。
        /// <para>
        /// ★ 键盘输入只应取决于窗口是否激活：旧实现要求“前台 + 鼠标悬停在窗口内”，
        /// 导致鼠标不在游戏窗口上时（独立运行/双屏/键盘操作）键盘被整体置零，
        /// 表现为“桌面运行输入完全不可用”。鼠标是否在窗口内由鼠标事件自身坐标判定。
        /// </para>
        /// 每帧缓存一次，供输入链路统一读取。
        /// </summary>
        public bool IsInputFocused => ForceInputFocused || _inputFocused;

        private bool _inputFocused;

        /// <summary>刷新输入焦点缓存（每帧一次）。</summary>
        private void RefreshInputFocus()
            => _inputFocused = IsActive;

        /// <summary>每帧更新（sealed）：刷新输入焦点 → 输入采样 → 固定步长累积循环（<see cref="FixedTick"/>）→ <see cref="Tick"/> → 触发 <see cref="Ticking"/>。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "核心更新循环本体（sealed override），脚本调用即伪造帧驱动。脚本请用 Script.OnUpdate。")]
        protected sealed override void Update(GameTime gameTime)
        {
            if (!CatchLoopExceptions)
            {
                UpdateCore(gameTime);
                return;
            }
            try { UpdateCore(gameTime); }
            catch (Exception ex) { GlobalExceptionGuard.Capture(ex, "EngineGame.Update", "主循环 Update（Ticking/FixedTick 等）"); }
        }

        private void UpdateCore(GameTime gameTime)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.EngineGame.Update",
                EngineBottomCategory.UpdateLoop,
                "核心更新循环本体（sealed override），脚本调用即伪造帧驱动。脚本请用 Script.OnUpdate。");
            _updateSW.Restart();
            // ★ task-20：「虚拟/缓冲 = 实际窗口」——每帧开头把 VirtualResolution 对齐实际 BackBuffer
            //   （覆盖程序化 ApplyChanges / 全屏 / --gui-resize-test 等不触发 ClientSizeChanged 的路径）。
            SyncVirtualResolutionToBackBuffer();
            long workingSet = Process.GetCurrentProcess().WorkingSet64;
            RefreshInputFocus();                 // ★ 输入门控判据（本帧缓存）
            _input?.Update(gameTime);
            float deltaTime = gameTime.GetDeltaTime();
            long droppedBefore = _fixedStep.DroppedSteps;
            int fixedSteps = _fixedStep.Advance(deltaTime);
            if (_fixedStep.DroppedSteps != droppedBefore)
            {
                // 仅诊断输出，不抛异常：丢步是保护动作而非错误（断点/长卡顿/窗口拖动后常见）。
                Debug.WriteLine(
                    $"[EngineGame] 固定步超限：本帧间隔 {deltaTime:F3}s 超过 {MaxFrameDelta:F3}s / {MaxFixedStepsPerFrame} 步上限，" +
                    $"执行 {fixedSteps} 步并丢弃 {_fixedStep.DroppedSteps - droppedBefore} 个积压步。");
            }
            for (int step = 0; step < fixedSteps; step++)
            {
                // 物理/渲染插值：固定步代次自增，使本轮未刷新的插值位姿失效（默认关闭时零副作用）。
                StoneEngine.Components.RenderInterpolation.BeginFixedStep();
                _fixedTickSW.Restart();
                _fixedTotalTime += TimeSpan.FromSeconds(FixedTimeStep);
                GameTime fixedGameTime = new GameTime(_fixedTotalTime, TimeSpan.FromSeconds(FixedTimeStep));
                FixedTick(fixedGameTime);
                _fixedTickSW.Stop();
                FixedTicking?.Invoke(this, new GameLifecycleEventArgs(gameTime)
                {
                    MemoryUsage = workingSet,  
                    Duration = _fixedTickSW.Elapsed
                });
            }
            Tick(gameTime);
            // ★ 失焦重绘：窗口不活跃时 MonoGame 跳过 Draw，宿主可要求"低速续帧"，面板/日志不冻结。
            if (InactiveRepaintEnabled && (!IsActive || ForceInactiveRepaintForTest))
            {
                double now = gameTime.TotalGameTime.TotalSeconds;
                if (now - _lastInactiveRepaintSeconds >= InactiveRepaintInterval)
                {
                    _lastInactiveRepaintSeconds = now;
                    InactiveRepaint(gameTime);
                }
            }
            base.Update(gameTime);
            _updateSW.Stop();
            Ticking?.Invoke(this, new GameLifecycleEventArgs(gameTime)
            {
                MemoryUsage = workingSet,
                Duration = _updateSW.Elapsed
            });
        }

        /// <summary>每帧绘制（sealed）：清屏 → 计算适配视口 → 按 <see cref="RenderMode"/> 分发（Managed 走 <see cref="ManagedRender"/>，Custom 调 <see cref="Render"/>）→ 触发 <see cref="Rendering"/>。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        [EngineBottom(EngineBottomCategory.RenderLoop,
            "核心绘制循环本体（sealed override）。脚本请通过渲染管线/组件提交绘制内容。")]
        protected sealed override void Draw(GameTime gameTime) => RenderFrameBody(gameTime);

        /// <summary>
        /// 失焦重绘（每帧 Update 里按间隔调用）：重跑一帧世界渲染 → <paramref name="afterWorld"/>（宿主画 UI）→ Present。
        /// <para>
        /// 背景：MonoGame 在窗口不活跃时跳过整个 Draw（实测 90 帧只画 4 帧），
        /// 编辑器面板/日志会"冻住"。要恢复 ImGui 这类 DrawableGameComponent，宿主把自己那层画进来即可。
        /// </para>
        /// </summary>
        /// <param name="gameTime">当前帧时间。</param>
        /// <param name="afterWorld">世界画完、Present 之前的回调（通常画 ImGui）。</param>
        public void RenderInactiveFrame(GameTime gameTime, Action? afterWorld = null)
        {
            RenderFrameBody(gameTime);
            try { afterWorld?.Invoke(); }
            catch (Exception ex) { GlobalExceptionGuard.Capture(ex, "EngineGame.InactiveRepaint", "失焦重绘 UI"); }
            GraphicsDevice.Present();
            InactiveRepaintCount++;
        }

        /// <summary>失焦重绘帧数（诊断/自检用）。</summary>
        public int InactiveRepaintCount { get; private set; }

        /// <summary>
        /// 2026-12-22：是否捕获主循环（Update/Draw）里未处理的异常，交给 <see cref="GlobalExceptionGuard"/> 记录并分发，
        /// 而不是打穿 MonoGame 主循环终止进程。编辑器/游戏默认开启；自检模式可关闭以保持异常冒泡。
        /// </summary>
        public bool CatchLoopExceptions { get; set; } = true;

        /// <summary>失焦时是否继续出帧（默认关；编辑器开启）。</summary>
        public bool InactiveRepaintEnabled { get; set; }

        /// <summary>自检用：假装窗口失焦，强制走失焦重绘路径（不改变真实焦点）。</summary>
        public bool ForceInactiveRepaintForTest { get; set; }

        /// <summary>失焦重绘最小间隔（秒），默认 0.1s（≈10fps）。</summary>
        public double InactiveRepaintInterval { get; set; } = 0.1;

        private double _lastInactiveRepaintSeconds;

        /// <summary>失焦重绘的 UI 扩展点：默认什么都不画（编辑器重写以画 ImGui）。</summary>
        protected virtual void InactiveRepaint(GameTime gameTime) => RenderInactiveFrame(gameTime);

        /// <summary>已渲染帧数（含失焦重绘；诊断/自检用）。</summary>
        public int RenderedFrameCount { get; private set; }

        private void RenderFrameBody(GameTime gameTime)
        {
            if (!CatchLoopExceptions)
            {
                RenderFrameCore(gameTime);
                return;
            }
            try { RenderFrameCore(gameTime); }
            catch (Exception ex) { GlobalExceptionGuard.Capture(ex, "EngineGame.Draw", "主循环 Draw（RenderManager/Rendering/Render）"); }
        }

        private void RenderFrameCore(GameTime gameTime)
        {
            // ★ task-20：绘制前再对齐一次实际 BackBuffer（Update 后若宿主又改了窗口尺寸，本帧画面也正确）。
            SyncVirtualResolutionToBackBuffer();
            RenderedFrameCount++;
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.EngineGame.Draw",
                EngineBottomCategory.RenderLoop,
                "核心绘制循环本体（sealed override）。脚本请通过渲染管线/组件提交绘制内容。");
            _drawSW.Restart();
            long workingSet = Process.GetCurrentProcess().WorkingSet64;
            // 先清整块后备缓冲为黑色（兜底黑边）。
            GraphicsDevice.Clear(Color.Black);
            var viewport = CalculateViewport();
            GraphicsDevice.Viewport = viewport;
            // 信箱模式下仅清游戏区域为清屏色，黑边保留；拉伸模式视口即全屏，整屏清屏色。
            // 清屏色由活动场景链决定（子场景可覆盖父场景），见 Scene.EffectiveScreenClearColor。
            if (AdapterMode == ViewportAdapterMode.LetterBox)
            {
                GraphicsDevice.Clear(Scenes.Current?.EffectiveScreenClearColor ?? Color.Black);
            }
            if (_renderMode == RenderHostMode.Managed)
            {
                ManagedRender(gameTime);
            }
            else if (_renderMode == RenderHostMode.Custom)
            {
                //当启用Custom选项时，将调用子类重写的Render方法，整个游戏的渲染循环周期将由用户自己实现
                Render(gameTime);
            }            
            _drawSW.Stop();
            Rendering?.Invoke(this, new GameLifecycleEventArgs(gameTime)
            {
                MemoryUsage = workingSet,
                Duration = _drawSW.Elapsed
            });
        }

        /// <summary>释放资源。</summary>
        /// <param name="disposing">是否释放托管资源。</param>
        protected override void Dispose(bool disposing)
        {
            _isRunning = false;
            base.Dispose(disposing);
        }

        /// <summary>托管渲染：调用基类 Draw 驱动游戏级服务组件的绘制（位于最上层）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        [EngineBottom(EngineBottomCategory.RenderLoop,
            "托管渲染本体。脚本请通过渲染管线/组件提交绘制内容。")]
        internal void ManagedRender(GameTime gameTime)
        {
            base.Draw(gameTime);    //base.Draw负责调用游戏级服务组件的绘制，位于最上层
        }

        private void ForceEndBatch()
        {
            if (_isBatchActive)
            {
                // 强制结束当前SpriteBatch，防止状态泄漏
                _isBatchActive = false;
            }
        }

        /// <summary>窗口尺寸变化回调：把后备缓冲同步为当前窗口客户区尺寸（仅尺寸变化时才 ApplyChanges，避免无谓重建）。</summary>
        private void OnClientSizeChanged(object sender, EventArgs e)
        {
            SyncBackBufferToWindow();
        }

        /// <summary>将后备缓冲尺寸同步到窗口客户区；设备就绪前（构造/Initialize 阶段）忽略，避免过早 ApplyChanges。</summary>
        private void SyncBackBufferToWindow()
        {
            if (!_deviceReady) return;
            int w = Window.ClientBounds.Width;
            int h = Window.ClientBounds.Height;
            if (w > 0 && h > 0 && (w != Graphics.PreferredBackBufferWidth || h != Graphics.PreferredBackBufferHeight))
            {
                Graphics.PreferredBackBufferWidth = w;
                Graphics.PreferredBackBufferHeight = h;
                Graphics.ApplyChanges();
            }
            // ★ task-20：即使本次没有改后备缓冲，也把 VirtualResolution 对齐实际 BackBuffer。
            SyncVirtualResolutionToBackBuffer();
        }

        /// <summary>
        /// 把 <see cref="VirtualResolution"/> 同步为<b>实际 BackBuffer 尺寸</b>（task-20）。
        /// <para>
        /// 仅在 <see cref="AutoVirtualResolution"/>=true 且图形设备就绪时生效：Player/独立运行中窗口 resize、
        /// 全屏切换、程序化改 BackBuffer 后，虚拟分辨率=实际窗口（UI 设计画布同样跟随；世界 1 单位=1 像素）。
        /// Editor 构造后设 AutoVirtualResolution=false，由工程初始窗口大小控制设计分辨率（保持既有编辑/F6 口径）。
        /// </para>
        /// <para>Update/Draw 开头、ClientSizeChanged（SyncBackBufferToWindow）与 LoadContent 均会调用；也可供自检/宿主显式调用。</para>
        /// </summary>
        public void SyncVirtualResolutionToBackBuffer()
        {
            if (!AutoVirtualResolution || !_deviceReady) return;
            GraphicsDevice? device = GraphicsDevice;
            if (device == null) return;
            Microsoft.Xna.Framework.Graphics.PresentationParameters pp = device.PresentationParameters;
            int w = pp.BackBufferWidth;
            int h = pp.BackBufferHeight;
            if (w <= 0 || h <= 0) return;
            if (VirtualResolution.Width == w && VirtualResolution.Height == h) return;
            VirtualResolution = new Size2(w, h);
        }

        private Viewport CalculateViewport()
        {
            // 以窗口/后备缓冲尺寸为适配目标（而非被改写的 GraphicsDevice.Viewport），保持宽高比。
            int backW = Graphics.PreferredBackBufferWidth;
            int backH = Graphics.PreferredBackBufferHeight;
            float targetAspect = VirtualResolution.Width / (float)VirtualResolution.Height;
            float backAspect = backW / (float)backH;

            int width = backW;
            int height = backH;
            int x = 0;
            int y = 0;

            if (AdapterMode == ViewportAdapterMode.LetterBox)
            {
                if (backAspect > targetAspect)
                {
                    width = (int)(height * targetAspect);
                    x = (backW - width) / 2;
                }
                else
                {
                    height = (int)(width / targetAspect);
                    y = (backH - height) / 2;
                }
            }
            // Stretch 模式：铺满整块后备缓冲（由相机用窗口宽高比渲染，可能变形）。
            return new Viewport(x, y, width, height);
        }
    }

    /// <summary>
    /// 游戏生命周期事件参数（Ticking/FixedTicking/Rendering 共用）。
    /// 携带当前游戏时间、估算帧耗时、本阶段耗时与进程内存占用等信息，便于调试与统计。
    /// </summary>
    public readonly struct GameLifecycleEventArgs
    {
        /// <summary>触发事件的游戏时间。</summary>
        public GameTime Time { get; }

        /// <summary>按本帧耗时估算的帧周期（TimeSpan；字段名沿用历史命名，实际为每帧时长而非帧率数值）。</summary>
        public TimeSpan FramesPerSecond { get; }

        /// <summary>本阶段实际耗时（Update/Draw/FixedTick 各阶段测时）。</summary>
        public TimeSpan? Duration { get; init; }

        /// <summary>按帧耗时估算的累计帧数。</summary>
        public long FrameCount { get; }

        /// <summary>触发时刻进程工作集内存（字节）。</summary>
        public long? MemoryUsage { get; init; }

        /// <summary>任意用户附加数据。</summary>
        public object? UserData { get; init; }

        /// <summary>基于游戏时间构造事件参数。</summary>
        /// <param name="gameTime">当前游戏时间。</param>
        public GameLifecycleEventArgs(GameTime gameTime)
        {
            Time = gameTime;
            // 防止首帧/编辑器场景 elapsed=0（或极小）时 1/elapsed 溢出 TimeSpan：
            // 先钳制分母，再把帧耗时封顶到 TimeSpan 可表示范围。
            double secs = Math.Max(gameTime.ElapsedGameTime.TotalSeconds, 1e-7);
            double frameMs = Math.Min(1e7, 1.0 / secs);
            FramesPerSecond = TimeSpan.FromSeconds(frameMs);
            FrameCount = (int)(1 / Math.Max(gameTime.ElapsedGameTime.TotalSeconds, 1e-7) * gameTime.TotalGameTime.TotalSeconds);
        }
    }
}
