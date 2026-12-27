using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace StoneEngine.ImGui
{
    /// <summary>
    /// ImGui 系统组件：自持渲染器 + 输入桥 + 字体图集。
    /// 作为 <see cref="DrawableGameComponent"/> 挂入引擎（DrawOrder=1000，位于 RenderManager=999 之后），
    /// 在场景渲染完毕、后备缓冲 Present 之前叠加 ImGui UI。
    ///
    /// 用法：
    /// <code>
    /// Services.AddService(typeof(IImGuiInitializer), new ImGuiSystemInitializer());
    /// </code>
    /// 之后任何代码经 <c>game.GetService&lt;IImGuiSystem&gt;()</c> 订阅 <see cref="OnFrame"/> 绘制 UI。
    /// 注意：当前命名空间名恰为 <c>ImGui</c>，裸名 <c>ImGui.xxx</c> 会命中命名空间而非 <c>ImGuiNET.ImGui</c>，
    /// 因此本文件统一使用全限定 <c>ImGuiNET.ImGui</c>。
    /// </summary>
    public sealed class ImGuiSystem : DrawableGameComponent, IImGuiSystem
    {
        /// <summary>
        /// 引擎内置字体字节提供者（由宿主注入：<c>FontLoader.LoadBuiltinFontBytes</c>）。
        /// 编辑器把它喂给 ImGui 图集，保证"编辑器 UI / 游戏 UI / Player"引用<b>同一个字体文件</b>。
        /// </summary>
        public static Func<byte[]>? EmbeddedFontProvider { get; set; }

        private readonly EngineGame _engine;
        private ImGuiRenderer? _renderer;
        private readonly Dictionary<nint, Texture2D> _textures = new();
        private nint _textureCounter;
        private bool _ownsContext;

        // ==================== IME 输入桥 ====================
        // 与 GUI 桌面共用窗口级共享钩子：MonoGame 的 Window.TextInput 只覆盖 WM_CHAR，
        // 中文输入法的 WM_IME_COMPOSITION 确认结果由共享钩子按消费者派发到这里。
        private IMEWindowHook? _imeHook;
        private IMEWindowHook.Consumer? _imeConsumer;
        private SetPlatformImeDataDelegate? _imeDataCallback;
        private bool _imguiImeVisible;
        private System.Numerics.Vector2 _imguiImePos;
        private float _imguiImeLineHeight;

        /// <summary>
        /// UI 缩放目标值（DPI；1 = 96 DPI / 100%）。
        /// <para>
        /// ★ 2026-12-15（运行时缩放崩溃修复）：setter <b>只记录目标值并置 pending</b>，绝不在 ImGui 帧内
        /// （<see cref="OnFrame"/> / 菜单点击）同步重建字体图集 —— Dear ImGui 在 <c>NewFrame()</c> 到
        /// <c>EndFrame/Render()</c> 之间会锁住 <c>ImFontAtlas</c>，帧内调用 <c>ClearFonts/GetTexDataAsRGBA32</c>
        /// 会触发 cimgui 断言（<c>Cannot modify a locked ImFontAtlas between NewFrame() and EndFrame/Render()</c>）。
        /// 真正的 style 增量缩放 + 字体图集重建延迟到下一次 <see cref="BeforeLayout"/> 开头
        /// （<c>ImGui.NewFrame()</c> 之前）由 <see cref="ApplyPendingUiScale"/> 执行。
        /// </para>
        /// <para>
        /// ★ 2026-12-13：字号 = 18 × 缩放真实光栅化 + <c>Style.ScaleAllSizes</c> 同步增量缩放（旧实现只写
        /// <c>io.FontGlobalScale</c>，位图放大发糊）。getter 返回<b>目标值</b>（菜单勾选即时反馈）；
        /// 实际生效值见 <see cref="AppliedUiScale"/>。
        /// </para>
        /// </summary>
        public float UiScale
        {
            get => _uiScale;
            set
            {
                float v = Math.Clamp(value, 0.75f, 3f);
                if (MathF.Abs(v - _uiScale) < 0.01f) return;
                _uiScale = v;
                _pendingUiScaleApply = true; // 仅记录目标值；下一次 BeforeLayout（NewFrame 前）应用
            }
        }

        /// <summary>进程启动时的默认 UI 缩放（编辑器按 Windows DPI 设置，CLI 可覆盖）。</summary>
        public static float DefaultUiScale { get; set; } = 1f;

        /// <summary>
        /// <b>[自检/取证]</b> 组帧时临时覆盖鼠标状态（null = 读真实 <c>Mouse.GetState()</c>）。
        /// 仅由 Editor 自检/取证显式设置并在结束后清空；用于在无法使用真实鼠标的环境里验证 ImGui 点击链路。
        /// </summary>
        public static Microsoft.Xna.Framework.Input.MouseState? SelfCheckMouseOverride { get; set; }

        /// <summary>
        /// <b>[自检/取证]</b> 让 ImGui 侧 Esc 持续保持按下（模拟系统卡键 / 长按），用于验证 key-repeat 回归；
        /// 默认 false。仅由自动化取证设置并在结束后清除。
        /// </summary>
        public static bool SelfCheckHoldEscape { get; set; }

        private float _uiScale = Math.Clamp(DefaultUiScale, 0.75f, 3f);
        private float _appliedUiScale = Math.Clamp(DefaultUiScale, 0.75f, 3f);
        private float _styleScaleApplied = 1f;
        private bool _pendingUiScaleApply;
        private int _fontAtlasGeneration;
        private nint _fontAtlasTextureId;
        private Texture2D? _fontAtlasTexture;
        private string? _lastUiScaleError;
        private byte[]? _baseStyleBytes;
        private bool _hasBaseStyle;

        /// <summary>
        /// 实际已生效的 UI 缩放（下一次 <see cref="BeforeLayout"/> 应用后更新；自检/诊断用）。
        /// 启动时等于 <see cref="DefaultUiScale"/>（style 与字体图集在首帧前已按它构建）。
        /// </summary>
        public float AppliedUiScale => _appliedUiScale;

        /// <summary>
        /// 字体图集重建代数：初始构建为 1；此后每次成功按新缩放重建图集 +1
        /// （快速连续切换同一帧只应用最后值 ⇒ 至多 +1；净切换回原值不重建 ⇒ 不增）。
        /// 自检可用它判断"图集确实重建过、且只重建一次"。
        /// </summary>
        public int FontAtlasGeneration => _fontAtlasGeneration;

        /// <summary>是否存在尚未应用的 UI 缩放目标（setter 置位；<see cref="BeforeLayout"/> 应用后或应用失败后清除）。</summary>
        public bool UiScaleApplyPending => _pendingUiScaleApply;

        /// <summary>已注册纹理数量（用户纹理 + 本类自持字体图集；诊断旧图集是否残留 / 用户纹理是否被误删）。</summary>
        public int RegisteredTextureCount => _textures.Count;

        /// <summary>当前字体图集纹理 ID（0 = 尚未构建；诊断用）。</summary>
        public nint FontAtlasTextureId => _fontAtlasTextureId;

        /// <summary>最近一次 UI 缩放应用失败的错误信息；成功后清空（诊断用）。</summary>
        public string? LastUiScaleError => _lastUiScaleError;

        /// <summary>给定缩放下的 ImGui 字体像素字号（基准 18px × 缩放）。</summary>
        private static float FontPixelsFor(float scale) => 18f * scale;

        /// <summary>当前目标缩放下的字体像素字号（初始化构建用）。</summary>
        private float FontPixels => FontPixelsFor(_uiScale);

        /// <summary>
        /// 在 <c>ImGui.NewFrame()</c> <b>之前</b>应用待生效的 UI 缩放：重建/上传字体图集 → 按增量缩放 style →
        /// 更新 <see cref="AppliedUiScale"/> 与 <see cref="FontAtlasGeneration"/>。
        /// <para>
        /// 幂等：无 pending 时直接返回；同一帧内多次设置只应用最后的 <see cref="UiScale"/> 目标；
        /// 目标与已生效值相同（快速切走又切回）不重建图集。
        /// 异常安全：图集重建失败只记录 <see cref="LastUiScaleError"/> 并尽量恢复旧缩放图集，
        /// 不让异常冒泡到渲染循环（下一帧仍可正常绘制 / 再次切换可重试）。
        /// </para>
        /// </summary>
        private void ApplyPendingUiScale()
        {
            if (!_pendingUiScaleApply) return;
            _pendingUiScaleApply = false; // 先清：无论成败本帧不再重复尝试（异常不每帧刷屏）
            if (!IsInited || _renderer == null) return;

            float target = _uiScale;
            if (MathF.Abs(target - _appliedUiScale) < 0.001f) return; // 净变化为 0：不重建

            try
            {
                // ① 重建并上传字体图集（NewFrame 前：图集未锁定；旧图集纹理在换用新纹理之后才释放）
                RebuildFontAtlas(target);
                // ② style：先恢复启动基准快照，再按目标缩放一次性 ScaleAllSizes
                //    （ImGui 的 ScaleAllSizes 对部分字段取整；若按增量反复缩放会累乘漂移，如 3 → 3.75→3 → /1.25→2）
                float delta = target / MathF.Max(0.01f, _styleScaleApplied);
                ApplyStyleScale(target);
                _styleScaleApplied = target;
                _appliedUiScale = target;
                _fontAtlasGeneration++;
                _lastUiScaleError = null;
                Console.WriteLine($"[ImGui] 应用 UI 缩放 {target:0.##}×（style 相对上次={delta:0.###}，字体 {FontPixelsFor(target):0.#}px，图集重建 gen={_fontAtlasGeneration}）");
            }
            catch (Exception ex)
            {
                _lastUiScaleError = ex.GetType().Name + ": " + ex.Message;
                Console.Error.WriteLine($"[ImGui] 应用 UI 缩放 {target:0.##}× 失败（保持 {_appliedUiScale:0.##}×）：" + ex);
                // 图集字体可能已被 ClearFonts 清掉：尽量按旧缩放重建一次，保证后续帧仍可绘制
                try
                {
                    RebuildFontAtlas(_appliedUiScale);
                    _fontAtlasGeneration++;
                    Console.Error.WriteLine($"[ImGui] 已恢复旧缩放图集 {_appliedUiScale:0.##}×（gen={_fontAtlasGeneration}）");
                }
                catch (Exception ex2)
                {
                    Console.Error.WriteLine("[ImGui] 恢复旧缩放图集失败：" + ex2.Message);
                }
            }
        }

        /// <summary>
        /// 启动时应用 <see cref="DefaultUiScale"/> 对应的 style 增量缩放（字体图集在
        /// <see cref="LoadFontsAndBuildAtlas"/> 中已按 <c>FontPixels</c> 真实字号构建）。
        /// 只能在 <c>ImGui.NewFrame()</c> 之前调用。
        /// </summary>
        private void ApplyStartupStyleScale()
        {
            try
            {
                ApplyStyleScale(_uiScale);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[ImGui] 启动 style 缩放失败：" + ex.Message);
            }
            _styleScaleApplied = _uiScale;
            _appliedUiScale = _uiScale;
            if (_fontAtlasGeneration < 1) _fontAtlasGeneration = 1;
            _pendingUiScaleApply = false;
            if (MathF.Abs(_uiScale - 1f) > 1e-3f)
                Console.WriteLine($"[ImGui] 启动 UI 缩放 {_uiScale:0.##}×（style 已按基准缩放，字体 {FontPixelsFor(_uiScale):0.#}px，图集 gen={_fontAtlasGeneration}）");
        }

        /// <summary>
        /// 捕获 <b>未缩放</b> 的样式基准快照（暗色主题 + 自定义配色设置完成、任何 ScaleAllSizes 之前）。
        /// 用原始字节拷贝（<c>sizeof(ImGuiStyle)</c>）而非逐字段复制：ImGuiStyle 为 blittable 结构，
        /// 整体快照保证每次缩放都从同一基准出发（无累乘/取整漂移），且不依赖 ImGui.NET 字段生成细节。
        /// </summary>
        private unsafe void CaptureBaseStyle()
        {
            try
            {
                var style = ImGuiNET.ImGui.GetStyle();
                int size = sizeof(ImGuiStyle);
                var bytes = new byte[size];
                fixed (byte* dst = bytes)
                {
                    Buffer.MemoryCopy(style.NativePtr, dst, size, size);
                }
                _baseStyleBytes = bytes;
                _hasBaseStyle = true;
            }
            catch (Exception ex)
            {
                _hasBaseStyle = false;
                Console.Error.WriteLine("[ImGui] 捕获样式基准快照失败（将退回增量缩放）：" + ex.Message);
            }
        }

        /// <summary>
        /// 把样式设为「基准快照 × targetScale」：先恢复启动基准，再一次性 <c>ScaleAllSizes(target)</c>。
        /// 这样 style 是目标缩放的纯函数（1.0→1.25→1.0 精确回到基准，不因 ImGui 取整而漂移）。
        /// 只能在 <c>ImGui.NewFrame()</c> 之前调用。无基准快照时退回按上次倍率的增量缩放。
        /// </summary>
        private unsafe void ApplyStyleScale(float targetScale)
        {
            var style = ImGuiNET.ImGui.GetStyle();
            if (_hasBaseStyle && _baseStyleBytes != null)
            {
                fixed (byte* src = _baseStyleBytes)
                {
                    Buffer.MemoryCopy(src, style.NativePtr, _baseStyleBytes.Length, _baseStyleBytes.Length);
                }
                if (MathF.Abs(targetScale - 1f) > 1e-4f) style.ScaleAllSizes(targetScale);
                return;
            }
            // 回退：无基准快照（理论上不会发生）时按增量缩放，至少保证单次切换正确
            float delta = targetScale / MathF.Max(0.01f, _styleScaleApplied);
            if (MathF.Abs(delta - 1f) > 1e-4f) style.ScaleAllSizes(delta);
        }

        /// <summary>
        /// 鼠标位置无效哨兵（对齐 Dear ImGui 后端惯例 <c>-FLT_MAX</c>；数值上等于 <see cref="float.MinValue"/>）。
        /// 窗口失焦 / 被上层窗口遮挡时喂此值 ⇒ ImGui 视为"鼠标离开"，全部 hover/active 判定自动失效。
        /// </summary>
        public const float MousePosInvalid = -float.MaxValue;

        /// <summary>
        /// 纯函数（自检 4.31）：按输入焦点决定喂给 ImGui 的鼠标位置——
        /// 失效时返回哨兵位置（消除 hover 外观穿透）。
        /// </summary>
        public static (float X, float Y) MousePosFor(bool inputFocused, float x, float y)
            => inputFocused ? (x, y) : (MousePosInvalid, MousePosInvalid);

        private MouseState _prevMouse;
        /// <summary>上一帧的<b>原始</b>滚轮值（滚轮 diff 专用；门控置零不影响它，避免恢复焦点首帧暴冲）。</summary>
        private int _prevScrollWheelRaw;
        private KeyboardState _prevKeyboard;
        private readonly Dictionary<Keys, ImGuiKey> _keyMap;

        /// <inheritdoc />
        public bool IsInited { get; private set; }

        /// <inheritdoc />
        public bool WantCaptureKeyboard => IsInited && ImGuiNET.ImGui.GetIO().WantCaptureKeyboard;

        /// <inheritdoc />
        public bool WantCaptureMouse => IsInited && ImGuiNET.ImGui.GetIO().WantCaptureMouse;

        /// <inheritdoc />
        public event ImGuiFrameCallback? OnFrame;

        /// <summary>
        /// 构造 ImGui 系统（由 <see cref="ImGuiSystemInitializer"/> 创建）并立即完成初始化。
        /// <para>
        /// ★ 引擎时序：组件在 <c>EngineGame.InitializeComponents()</c> 阶段加入 Components，
        /// 此时 <c>Game.Initialize()</c>（含 GraphicsDevice 创建）已经执行完毕，MonoGame
        /// <b>不会</b>再回调后续加入组件的 <c>Initialize()/LoadContent()</c>——
        /// RenderManager 同此引擎惯例：GPU 初始化直接放构造函数（此时设备已就绪）。
        /// </para>
        /// </summary>
        public ImGuiSystem(EngineGame game) : base(game)
        {
            _engine = game;
            DrawOrder = 1000; // RenderManager = 999，场景渲染完成后叠加 ImGui
            _keyMap = ImGuiKeyMapper.Build();
            InitializeBackend();
        }

        /// <summary>
        /// 幂等后备初始化（构造函数已调用；此 override 仅在框架额外回调时兜底，直接返回）。
        /// </summary>
        public override void Initialize()
        {
            base.Initialize();
            InitializeBackend();
        }

        /// <summary>一次性完成后端初始化：上下文 / IO 配置 / 渲染器 / 字体图集 / 文本输入桥。</summary>
        private void InitializeBackend()
        {
            if (IsInited) return; // 幂等：构造与框架回调至多生效一次

            if (ImGuiNET.ImGui.GetCurrentContext() == IntPtr.Zero)
            {
                ImGuiNET.ImGui.CreateContext();
                _ownsContext = true;
            }

            var io = ImGuiNET.ImGui.GetIO();
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard | ImGuiConfigFlags.DockingEnable;

            // 布局持久化：默认落到运行目录；宿主可用 UseIniFile 改成自己的路径
            //（编辑器把它指向<b>工程根目录</b>，随保存工程一起落盘）。
            // ★ 必须显式保存：本集成从不调 ImGui.Shutdown()（避免渲染后端销毁问题），
            //   而 ini 的自动保存发生在 Shutdown 里 —— 不显式保存就永远不落盘。
            UseIniFile(System.IO.Path.Combine(AppContext.BaseDirectory, "imgui.ini"));
            // 不声明 RendererHasVtxOffset：让 ImGui 使用全局索引（indices 直接下标 VtxBuffer），
            // 避免本地索引 + VtxOffset 偏移在 SpriteBatch 手动解码时出错导致部分字形乱码。

            // 暗色主题 + 关键控件配色修正：
            // 未设主题时 ImGui 使用经典灰底，CheckMark 与 FrameBg 对比度过低，
            // 导致「复选框看不出勾选状态」。
            ImGuiNET.ImGui.StyleColorsDark();
            var style = ImGuiNET.ImGui.GetStyle();
            style.Colors[(int)ImGuiCol.CheckMark] = new System.Numerics.Vector4(0.20f, 0.85f, 0.35f, 1.00f); // 勾选：亮绿
            style.Colors[(int)ImGuiCol.FrameBg] = new System.Numerics.Vector4(0.28f, 0.28f, 0.32f, 1.00f);     // 输入框底：中灰
            style.Colors[(int)ImGuiCol.FrameBgHovered] = new System.Numerics.Vector4(0.38f, 0.38f, 0.42f, 1.00f);
            style.Colors[(int)ImGuiCol.FrameBgActive] = new System.Numerics.Vector4(0.48f, 0.48f, 0.52f, 1.00f);
            // 输入光标：复用 Text 色（纯白），确保在深色 FrameBg 上清晰可见
            style.Colors[(int)ImGuiCol.Text] = new System.Numerics.Vector4(1.00f, 1.00f, 1.00f, 1.00f);

            // 记录未缩放样式基准（暗色主题 + 自定义配色之后、任何 ScaleAllSizes 之前）
            CaptureBaseStyle();

            _renderer = new ImGuiRenderer(GraphicsDevice, id => _textures.TryGetValue(id, out var t) ? t : null);

            // —— 字体 + 图集：系统 TrueType 中文字体（候选尝试）→ 构建校验 → 上传 GPU ——
            //    （按 FontPixels = 18 × DefaultUiScale 真实字号构建；随后应用 style 增量缩放，启动即正确）
            LoadFontsAndBuildAtlas(io);
            ApplyStartupStyleScale();

            // 字符输入事件（含 IME 上屏字符）：键盘原始状态不携带字符，靠窗口文本输入事件补充
            _engine.Window.TextInput += OnTextInput;
            IsInited = true;

            // IME 桥：注册为共享钩子的消费者。ImGui 文本框获得焦点时窗口 IME 保持启用
            // （即使同一窗口的 GUI 桌面没有文本框焦点，也不会再把整个窗口的 IME 关掉）。
            _imeHook = IMEWindowHook.Shared;
            _imeConsumer = _imeHook.RegisterConsumer(
                "ImGui",
                () => IsInited && _engine.IsInputFocused && ImGuiNET.ImGui.GetIO().WantTextInput,
                OnImeText,
                GetPlatformImePosition);
            InstallPlatformImeDataHook();
            UpdateImeState();
        }

        /// <summary>
        /// 加载 UI 字体并构建/上传字体图集（仅后端初始化阶段调用；运行时缩放重建走 <see cref="RebuildFontAtlas"/>）。
        /// <para>
        /// ★ 为什么不用引擎内置思源黑体：它是 CFF 轮廓（OTTO）的 OpenType，而 ImGui 内置的
        /// stb_truetype 仅支持 TrueType 轮廓——<c>AddFontFromMemoryTTF</c> 登记成功但 build 时
        /// 静默失败（无字形，UI 全是方块）。故改用 Windows 系统 TrueType 中文字体（编辑器进程
        /// 本就依赖 Windows/WinForms）。
        /// </para>
        /// 候选顺序：微软雅黑(msyh.ttc) → 黑体(simhei.ttf) → 宋体(simsun.ttc)；逐一尝试并
        /// 在 build 后用 <c>IsLoaded()</c> 校验（stbtt 对 TTC/坏文件的失败只在 build 阶段暴露），
        /// 全部失败回退 ImGui 默认字体（仅 ASCII）。
        /// </summary>
        private unsafe void LoadFontsAndBuildAtlas(ImGuiIOPtr io)
        {
            RebuildFontAtlas(_uiScale);
            _fontAtlasGeneration = 1;
            _appliedUiScale = _uiScale;
        }

        /// <summary>
        /// 按指定缩放重建字体图集并上传 GPU（<b>必须在 ImGui 帧外调用</b>：<see cref="BeforeLayout"/> 开头 /
        /// 后端初始化阶段；帧内 <c>ImFontAtlas</c> 被锁定，调用会触发 cimgui 断言）。
        /// <para>
        /// 旧字体图集纹理只有在新区集上传成功并 <c>SetTexID</c> 之后才反注册 + Dispose
        /// （只动本类自持的字体图集纹理，不触碰通过 <see cref="RegisterTexture"/> 注册的用户纹理）；
        /// 异常时旧纹理保持注册且新纹理被清理。
        /// </para>
        /// <para>
        /// 注意：本方法只替换图集与纹理，不改 style / 不改 <see cref="AppliedUiScale"/> / 不递增
        /// <see cref="FontAtlasGeneration"/>（由调用方在整体成功后统一提交，便于异常回滚）。
        /// </para>
        /// </summary>
        /// <param name="targetScale">目标 UI 缩放（字体像素字号 = 18 × targetScale）。</param>
        private void RebuildFontAtlas(float targetScale)
        {
            var io = ImGuiNET.ImGui.GetIO();
            BuildAtlasPixels(io, FontPixelsFor(targetScale), dumpDebugPng: _fontAtlasGeneration == 0, out byte[] atlasBytes, out int atlasW, out int atlasH, out string source);

            // 先创建并填充新纹理（失败时释放半成品，旧图集纹理与 TexID 保持原样）
            var newAtlas = new Texture2D(GraphicsDevice, atlasW, atlasH, false, SurfaceFormat.Color);
            try
            {
                newAtlas.SetData(atlasBytes);
            }
            catch
            {
                newAtlas.Dispose();
                throw;
            }

            nint newId = RegisterTexture(newAtlas);
            nint oldId = _fontAtlasTextureId;
            Texture2D? oldAtlas = _fontAtlasTexture;

            // 切换：ImGui 指向新图集 → 记录自持引用 → 释放 ImGui 内部 CPU 像素 → 反注册/释放旧图集纹理
            io.Fonts.SetTexID(newId);
            _fontAtlasTextureId = newId;
            _fontAtlasTexture = newAtlas;
            io.Fonts.ClearTexData();
            if (oldId != 0) _textures.Remove(oldId);
            if (oldAtlas != null)
            {
                try { oldAtlas.Dispose(); } catch { /* 旧图集释放失败不影响新图集 */ }
            }

            Console.WriteLine("[ImGui] UI 字体：" + source + $"（缩放 {targetScale:0.##}×，字号 {FontPixelsFor(targetScale):0.#}px，图集 {atlasW}x{atlasH}）");
        }

        /// <summary>
        /// 仅 CPU 侧：清空字体 → 按候选顺序加载中文字体（内置思源黑体 → 系统字体 → 默认字体）→
        /// 构建图集并拷出 RGBA 像素。不创建 GPU 纹理、不改 TexID（供初始化与运行时重建共用）。
        /// <para>
        /// ★ 清空必须用 <c>Fonts.Clear()</c>：ImGui 1.91.6 的 <c>ClearFonts()</c> 后再次
        /// <c>GetTexDataAsRGBA32()</c> 会卡死（独立最小探针实测；<c>Clear()</c> 正常，且会重置 TexID=0，
        /// 随后由 <see cref="RebuildFontAtlas"/> 重新 <c>SetTexID</c>）。
        /// </para>
        /// </summary>
        private unsafe void BuildAtlasPixels(ImGuiIOPtr io, float fontPixels, bool dumpDebugPng, out byte[] atlasBytes, out int atlasW, out int atlasH, out string source)
        {
            // ChineseFull（完整 CJK 表 ~2 万字）而非 SimplifiedCommon（2500 常用字）：
            // 编辑器 UI 文案含次常用字（辑/拽等），常用字表会渲染为 "?" fallback
            nint ranges = io.Fonts.GetGlyphRangesChineseFull();
            bool loaded = false;
            source = "";

            // ★ 1) 引擎内置思源黑体（TrueType 轮廓）：与游戏 UI / Player 同一个字体文件，
            //    商用授权只需覆盖这一份（SIL OFL），不依赖 Windows 的 msyh/simhei。
            byte[]? embedded = EmbeddedFontProvider?.Invoke();
            if (embedded is { Length: > 0 })
            {
                io.Fonts.Clear();
                var cfg = new ImFontConfigPtr(ImGuiNative.ImFontConfig_ImFontConfig());
                // ★ 关键：托管数组由 GCHandle 固定、不归 ImGui 所有。ImFontConfig 默认 FontDataOwnedByAtlas=true，
                //   重建时 Clear() 会 IM_FREE 这个 pinned 托管指针 → 堆损坏/挂起（已用独立探针定位）。
                //   置 false 后 ImGui 不会 free 它；我们只在构建期使用该字节数组。
                cfg.FontDataOwnedByAtlas = false;
                cfg.SizePixels = fontPixels;
                var pin = GCHandle.Alloc(embedded, GCHandleType.Pinned);
                try
                {
                    var font = io.Fonts.AddFontFromMemoryTTF(pin.AddrOfPinnedObject(), embedded.Length,
                        cfg.SizePixels, cfg, ranges);
                    if (font.NativePtr != null)
                    {
                        // 试构建：触发 stbtt 解析；IsLoaded == build 成功（失败字体不会有 ContainerAtlas）
                        io.Fonts.GetTexDataAsRGBA32(out byte* _px, out int _w, out int _h);
                        if (font.IsLoaded())
                        {
                            loaded = true;
                            source = $"引擎内置思源黑体（{embedded.Length / 1024} KB，字形数={font.Glyphs.Size}）";
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[ImGui] 内置字体加载失败：" + ex.Message);
                }
                finally
                {
                    pin.Free();
                }
            }

            // 2) 回退：系统中文 TrueType（仅当没有内置字节或解析失败）。
            if (!loaded)
            {
                string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                string[] candidates =
                {
                    System.IO.Path.Combine(fontsDir, "msyh.ttc"),
                    System.IO.Path.Combine(fontsDir, "simhei.ttf"),
                    System.IO.Path.Combine(fontsDir, "simsun.ttc"),
                };
                foreach (var path in candidates)
                {
                    if (!System.IO.File.Exists(path)) continue;
                    io.Fonts.Clear();
                    var fileCfg = new ImFontConfigPtr(ImGuiNative.ImFontConfig_ImFontConfig());
                    fileCfg.SizePixels = fontPixels;
                    var font = io.Fonts.AddFontFromFileTTF(path, fileCfg.SizePixels, fileCfg, ranges);
                    if (font.NativePtr == null) continue;
                    io.Fonts.GetTexDataAsRGBA32(out byte* _px, out int _w, out int _h);
                    if (font.IsLoaded())
                    {
                        loaded = true;
                        source = "系统字体 " + System.IO.Path.GetFileName(path) + "（回退；商用需自行确认授权）";
                        break;
                    }
                }
            }

            if (!loaded)
            {
                Console.Error.WriteLine("[ImGui] 未找到可用中文字体（msyh/simhei/simsun），回退默认字体（中文将显示为方块）");
                io.Fonts.Clear();
                io.Fonts.AddFontDefault();
            }

            // —— 取最终图集像素（GetTexDataAsRGBA32 已 build）——
            io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out atlasW, out atlasH);
            atlasBytes = new byte[atlasW * atlasH * 4];
            Marshal.Copy((IntPtr)pixels, atlasBytes, 0, atlasBytes.Length);

            // 仅首次构建落盘调试 PNG（4096×4096 PNG 编码耗时 ~1s）；运行时缩放重建跳过以缩短切换延迟。
            if (dumpDebugPng) DumpAtlasDebugPng(atlasBytes, atlasW, atlasH);
        }

        /// <summary>调试：把字体图集存盘（RGBA→BGRA 后存 PNG），肉眼确认字形排布无重叠/错位；失败不影响主流程。</summary>
        private static void DumpAtlasDebugPng(byte[] atlasBytes, int atlasW, int atlasH)
        {
            try
            {
                string dbgPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stone_font_atlas.png");
                using var bmp = new System.Drawing.Bitmap(atlasW, atlasH, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var rect = new System.Drawing.Rectangle(0, 0, atlasW, atlasH);
                var bd = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                // atlasBytes 是 RGBA，GDI+ 需要 BGRA（A<<24 | R<<16 | G<<8 | B）
                int[] argb = new int[atlasW * atlasH];
                for (int i = 0; i < argb.Length; i++)
                {
                    byte r = atlasBytes[i * 4], g = atlasBytes[i * 4 + 1], b = atlasBytes[i * 4 + 2], a = atlasBytes[i * 4 + 3];
                    argb[i] = (a << 24) | (r << 16) | (g << 8) | b;
                }
                Marshal.Copy(argb, 0, bd.Scan0, argb.Length);
                bmp.UnlockBits(bd);
                bmp.Save(dbgPath, System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine($"[ImGui] 字体图集调试图：{dbgPath}（{atlasW}x{atlasH}）");
            }
            catch { /* 存盘失败不影响主流程 */ }
        }

        /// <inheritdoc />
        public override void Draw(GameTime gameTime) => RenderFrame(gameTime);

        /// <summary>
        /// 单独渲染一帧 ImGui（含 <see cref="OnFrame"/> 面板回调）。
        /// <para>
        /// ★ 失焦重绘用：MonoGame 在窗口不活跃时会跳过整个 Draw（连同 DrawableGameComponent 的
        /// Component.Draw），此时由宿主在 Update 里主动调本方法，面板/日志/动画才不会"冻住"。
        /// </para>
        /// </summary>
        public void RenderFrame(GameTime gameTime)
        {
            if (!IsInited || _renderer == null) return;
            BeforeLayout(gameTime);
            // 2026-12-22：逐个订阅者隔离异常。旧实现用 OnFrame?.Invoke()：一个面板抛异常会跳过后续所有面板
            // （包括全局异常弹窗本身），并直接打到 ImGui 原生层导致 cimgui 断言崩溃。现在每个订阅者单独 try/catch，
            // 交给 GlobalExceptionGuard 记录/弹窗；后续订阅者照常绘制，下一帧恢复正常。
            ImGuiFrameCallback? frameHandlers = OnFrame;
            if (frameHandlers != null)
            {
                Delegate[] list = frameHandlers.GetInvocationList();
                for (int i = 0; i < list.Length; i++)
                {
                    try { ((ImGuiFrameCallback)list[i])(); }
                    catch (Exception ex) { GlobalExceptionGuard.Capture(ex, "ImGui.OnFrame", "OnFrame handler[" + i + "]"); }
                }
            }
            AfterLayout();
            // 帧末刷新共享 IME 钩子：此时 io.WantTextInput 已按本帧最终状态更新，
            // 下一帧消息泵到来前窗口 IME 的启停与候选框位置即已正确。
            UpdateImeState();
            CaptureBackBufferIfRequested();
        }

        // ==================== 调试截图（验证渲染真实落盘，非仅“不崩溃”） ====================

        /// <summary>非 null 时：下一帧 ImGui 渲染完毕后回读整块后备缓冲存 PNG，并触发 <see cref="OnCaptured"/>。</summary>
        public string? CaptureOutputPath { get; set; }

        /// <summary>截图完成事件（携带像素统计，供无人值守自检断言）。</summary>
        public event Action<CaptureStats>? OnCaptured;

        /// <summary>一帧画面的像素统计。</summary>
        public sealed class CaptureStats
        {
            /// <summary>全画面“非黑”像素数（亮度阈值 18）。</summary>
            public int NonBlackWhole;
            /// <summary>顶部 28px 菜单栏区域非黑像素数。</summary>
            public int NonBlackTopBar;
            /// <summary>高饱和纯红像素数（异常“红点”特征：R 高、G/B 低）。</summary>
            public int RedPixels;
            /// <summary>关注区域（<see cref="CaptureRegion"/>）内的非黑像素数。</summary>
            public int NonBlackRegion;
            /// <summary>关注区域的像素总数（算比例用；区域未设置时为 0）。</summary>
            public int RegionPixels;
            /// <summary>画面宽。</summary>
            public int Width;
            /// <summary>画面高。</summary>
            public int Height;
        }

        /// <summary>
        /// 可选的「关注区域」（<b>视口化</b>后用于统计视口内像素）。
        /// <para>编辑器把视口面板的屏幕矩形传进来 ⇒ 截帧可断言「场景确实渲染进了视口」，
        /// 而不是依赖「整屏非黑」这种在 UI 叠层架构下会失真的口径。</para>
        /// </summary>
        public Microsoft.Xna.Framework.Rectangle? CaptureRegion { get; set; }

        private void CaptureBackBufferIfRequested()
        {
            string? path = CaptureOutputPath;
            if (string.IsNullOrEmpty(path)) return;
            CaptureOutputPath = null; // 只截一次

            try
            {
                var pp = GraphicsDevice.PresentationParameters;
                int w = pp.BackBufferWidth, h = pp.BackBufferHeight;
                var data = new Microsoft.Xna.Framework.Color[w * h];
                GraphicsDevice.GetBackBufferData(data);

                var stats = new CaptureStats { Width = w, Height = h };
                var region = CaptureRegion;
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        var c = data[y * w + x];
                        bool nonBlack = c.R > 18 || c.G > 18 || c.B > 18;
                        if (nonBlack)
                        {
                            stats.NonBlackWhole++;
                            if (y < 28) stats.NonBlackTopBar++;
                        }
                        // 关注区域（视口）统计
                        if (region.HasValue && x >= region.Value.Left && x < region.Value.Right
                                             && y >= region.Value.Top && y < region.Value.Bottom)
                        {
                            stats.RegionPixels++;
                            if (nonBlack) stats.NonBlackRegion++;
                        }
                        // 红点特征：红通道高、绿蓝显著低且整体亮
                        if (c.R > 150 && c.G < 70 && c.B < 70) stats.RedPixels++;
                    }
                }

                using var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var rect = new System.Drawing.Rectangle(0, 0, w, h);
                var bd = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                // ★ 通道序：GDI Format32bppArgb 的内存布局是 AARRGGBB，而 XNA Color 是 R,G,B,A 四字节
                //   ⇒ int 必须是 (A<<24 | R<<16 | G<<8 | B)。曾写成 B<<16 | R（R/B 互换），
                //   截图里的红/蓝会互换 —— 取证图与屏幕不一致，误导判断。
                Marshal.Copy(
                    data.Select(c => (int)(c.A << 24 | c.R << 16 | c.G << 8 | c.B)).ToArray(),
                    0, bd.Scan0, data.Length);
                bmp.UnlockBits(bd);
                string? dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);

                // 验证辅助：顶部菜单栏区域 4× 放大另存（小字号在整屏压缩图上无法人工/机器辨识）
                try
                {
                    int barH = Math.Min(30, h);
                    using var crop = new System.Drawing.Bitmap(w, barH);
                    using (var g = System.Drawing.Graphics.FromImage(crop))
                    {
                        g.DrawImage(bmp, new System.Drawing.Rectangle(0, 0, w, barH),
                            new System.Drawing.Rectangle(0, 0, w, barH), System.Drawing.GraphicsUnit.Pixel);
                    }
                    using var zoom = new System.Drawing.Bitmap(w * 4, barH * 4);
                    using (var g = System.Drawing.Graphics.FromImage(zoom))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.DrawImage(crop, new System.Drawing.Rectangle(0, 0, w * 4, barH * 4));
                    }
                    zoom.Save(System.IO.Path.ChangeExtension(path, ".topbar.png"), System.Drawing.Imaging.ImageFormat.Png);

                    // 调试辅助：右侧检查器区域 3× 放大（确认中文/英文文本渲染）
                    try
                    {
                        int rx = (int)(w * 0.72f);
                        int rw = w - rx;
                        int rh = (int)(h * 0.55f);
                        using var cropR = new System.Drawing.Bitmap(rw, rh);
                        using (var g = System.Drawing.Graphics.FromImage(cropR))
                        {
                            g.DrawImage(bmp, new System.Drawing.Rectangle(0, 0, rw, rh),
                                new System.Drawing.Rectangle(rx, 0, rw, rh), System.Drawing.GraphicsUnit.Pixel);
                        }
                        using var zoomR = new System.Drawing.Bitmap(rw * 3, rh * 3);
                        using (var g = System.Drawing.Graphics.FromImage(zoomR))
                        {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                            g.DrawImage(cropR, new System.Drawing.Rectangle(0, 0, rw * 3, rh * 3));
                        }
                        zoomR.Save(System.IO.Path.ChangeExtension(path, ".inspector.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    catch { /* 放大截图失败不影响主流程 */ }
                }
                catch { /* 放大截图失败不影响主流程 */ }

                OnCaptured?.Invoke(stats);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[ImGui] 截图失败：" + ex);
            }
        }

        /// <summary>组帧：刷新 IO（尺寸/时间/键鼠状态）并 <c>ImGui.NewFrame()</c>。</summary>
        public void BeforeLayout(GameTime gameTime)
        {
            // ★ 运行时 UI 缩放延迟应用：必须在 ImGui.NewFrame() 之前（帧内 ImFontAtlas 被锁定，重建会触发 cimgui 断言）
            ApplyPendingUiScale();

            var io = ImGuiNET.ImGui.GetIO();
            io.FontGlobalScale = 1f;   // 字号已在图集里按 UiScale 光栅化，避免二次放大发糊
            var bounds = _engine.Window.ClientBounds;
            io.DisplaySize = new System.Numerics.Vector2(bounds.Width, bounds.Height);

            var pp = GraphicsDevice.PresentationParameters;
            io.DisplayFramebufferScale = new System.Numerics.Vector2(
                (float)pp.BackBufferWidth / Math.Max(1, bounds.Width),
                (float)pp.BackBufferHeight / Math.Max(1, bounds.Height));

            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            io.DeltaTime = dt <= 0f ? 1f / 60f : Math.Min(dt, 1f / 30f);

            // ★ 输入焦点门控：窗口失焦 / 被上层窗口遮挡时把按键类量置零上报（消除输入穿透）。
            //   位置仍喂（避免 ImGui 悬停跳变）；"全部松开"的边沿会让 ImGui 结束拖拽（避免 ActiveId 粘住）。
            // 自检/取证可临时覆盖鼠标（模拟悬停/按下/松开，验证 ImGui 真实点击链路）；默认读真实输入。
            bool inputFocused = _engine.IsInputFocused || SelfCheckMouseOverride.HasValue;
            var rawMouse = SelfCheckMouseOverride ?? Mouse.GetState();
            var mouse = inputFocused ? rawMouse : InputNeutralizer.Neutralize(rawMouse);
            // ★ 位置哨兵化：失效时喂「鼠标离开」位置 ⇒ ImGui 全部 hover/active 失效（消除悬停外观穿透）。
            //   按钮/滚轮逻辑不受影响（AddMouseButtonEvent 只读 _prevMouse 的按键位）。
            var (mx, my) = MousePosFor(inputFocused, rawMouse.X, rawMouse.Y);
            io.AddMousePosEvent(mx, my);
            AddMouseButtonEvent((int)ImGuiMouseButton.Left, mouse.LeftButton == ButtonState.Pressed);
            AddMouseButtonEvent((int)ImGuiMouseButton.Right, mouse.RightButton == ButtonState.Pressed);
            AddMouseButtonEvent((int)ImGuiMouseButton.Middle, mouse.MiddleButton == ButtonState.Pressed);
            AddMouseButtonEvent(3, mouse.XButton1 == ButtonState.Pressed); // X1
            AddMouseButtonEvent(4, mouse.XButton2 == ButtonState.Pressed); // X2
            // 滚轮 diff 用「原始值 vs 原始值」并始终推进基准；失效期间强制 0（否则过渡帧会暴冲）
            int wheelDelta = inputFocused ? rawMouse.ScrollWheelValue - _prevScrollWheelRaw : 0;
            if (wheelDelta != 0) io.AddMouseWheelEvent(0f, wheelDelta / 120f);
            _prevScrollWheelRaw = rawMouse.ScrollWheelValue;

            // 键事件（仅差异）：上一帧按住 ∪ 当前按住，变化者发 AddKeyEvent
            var rawKb = Keyboard.GetState();
            var kb = inputFocused ? rawKb : InputNeutralizer.Neutralize(rawKb);
            var prevKeys = _prevKeyboard.GetPressedKeys();
            var curKeys = kb.GetPressedKeys();
            var pressed = new HashSet<Keys>(prevKeys);
            pressed.UnionWith(curKeys);
            foreach (var key in pressed)
            {
                bool down = curKeys.Contains(key);
                bool wasDown = prevKeys.Contains(key);
                if (down != wasDown && _keyMap.TryGetValue(key, out var imguiKey))
                    io.AddKeyEvent(imguiKey, down);
            }
            // ★ Esc 在 ImGui 侧只做“单帧按下”的边沿事件：Windows 的 key-up 可能在焦点/IME 切换时丢失，
            //   使 Esc 长期残留为按下（GetAsyncKeyState 持续高电平）。ImGui 的 InputText 内部会响应默认
            //   repeat=true 的 Esc（取消编辑/清焦点），于是“点一下输入框马上失焦、无法输入”，模态框也会被
            //   重复取消。这里在喂入层处理：首次按下照常发 down，下一帧若物理仍按住则补发 up（不让 ImGui
            //   进入 key-repeat）；物理松开后正常 up，再次按下重新 down。只影响 ImGui 层，游戏输入仍读真实键盘。
            if (SelfCheckHoldEscape)
            {
                io.AddKeyEvent(ImGuiKey.Escape, true);       // 自检强制持续按下（用于复现 repeat 回归）
            }
            else if (curKeys.Contains(Keys.Escape) && prevKeys.Contains(Keys.Escape))
            {
                io.AddKeyEvent(ImGuiKey.Escape, false);
            }

            // 存「馈入值」（含门控置零）：按钮/按键 diff 基于实际喂给 ImGui 的状态 ⇒ 恢复焦点首帧能正确补发按下
            _prevMouse = mouse;
            _prevKeyboard = kb;
            ImGuiNET.ImGui.NewFrame();
        }

        /// <summary>结束组帧：<c>ImGui.Render()</c> 并由自持渲染器绘制。</summary>
        public void AfterLayout()
        {
            if (_renderer == null) return;
            ImGuiNET.ImGui.Render();
            _renderer.RenderDrawData();
        }

        /// <summary>注册纹理供 ImGui.Image/DrawImage 使用，返回稳定纹理 ID；同一纹理重复注册每次返回新 ID。</summary>
        public nint RegisterTexture(Texture2D? texture)
        {
            if (texture == null) return 0;
            nint id = ++_textureCounter;
            _textures[id] = texture;
            return id;
        }

        /// <summary>反注册纹理 ID（幂等）。★ 只反注册句柄，不释放 GPU 资源 —— Texture2D 由注册方自行 Dispose。</summary>
        public void UnregisterTexture(nint id)
        {
            if (id != 0) _textures.Remove(id);
        }

        /// <inheritdoc />
        public SamplerState ImageSampler
        {
            get => _renderer?.ImageSampler ?? SamplerState.LinearClamp;
            set { if (_renderer != null) _renderer.ImageSampler = value; }
        }

        private void AddMouseButtonEvent(int button, bool down)
        {
            var io = ImGuiNET.ImGui.GetIO();
            bool prev = button switch
            {
                (int)ImGuiMouseButton.Left => _prevMouse.LeftButton == ButtonState.Pressed,
                (int)ImGuiMouseButton.Right => _prevMouse.RightButton == ButtonState.Pressed,
                (int)ImGuiMouseButton.Middle => _prevMouse.MiddleButton == ButtonState.Pressed,
                3 => _prevMouse.XButton1 == ButtonState.Pressed,
                _ => _prevMouse.XButton2 == ButtonState.Pressed,
            };
            if (prev != down) io.AddMouseButtonEvent(button, down);
        }

        private void OnTextInput(object? sender, TextInputEventArgs e)
        {
            if (!IsInited) return;
            ImGuiNET.ImGui.GetIO().AddInputCharacter(e.Character);
        }

        /// <summary>
        /// 共享 IME 钩子回传的确认字符（中文等输入法上屏结果）。
        /// 与 <see cref="OnTextInput"/> 走同一条 ImGui 字符输入队列；共享钩子已拦截
        /// WM_IME_COMPOSITION 的结果字符串，因此不会与 Window.TextInput 重复。
        /// </summary>
        private void OnImeText(char c)
        {
            if (!IsInited) return;
            ImGuiNET.ImGui.GetIO().AddInputCharacter(c);
        }

        /// <summary>每帧驱动共享 IME 钩子（挂载兜底 + 消费者需求并集 + 候选框定位）。</summary>
        private void UpdateImeState()
        {
            if (_imeHook == null) return;
            IntPtr handle;
            try { handle = _engine.Window.Handle; }
            catch { return; }
            if (handle == IntPtr.Zero) return;
            _imeHook.UpdateState(handle);
        }

        /// <summary>
        /// 供共享 IME 钩子定位组合/候选窗口的 ImGui 文本光标位置（窗口客户区坐标）。
        /// 数据来自 ImGui 的 <c>Platform_SetImeDataFn</c> 回调；单视口模式下
        /// <c>InputPos</c> 即客户区坐标，y 加上行高让候选框落在文本行下方。
        /// </summary>
        private System.Drawing.Point? GetPlatformImePosition()
        {
            if (!_imguiImeVisible) return null;
            int x = (int)MathF.Round(_imguiImePos.X);
            int y = (int)MathF.Round(_imguiImePos.Y + MathF.Max(0f, _imguiImeLineHeight));
            return new System.Drawing.Point(x, y);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetPlatformImeDataDelegate(IntPtr ctx, IntPtr viewport, IntPtr data);

        /// <summary>
        /// ImGui 1.91 的 <c>ImGuiPlatformImeData</c> 原生布局：
        /// <c>bool WantVisible</c>（1 字节 + 3 字节对齐）、<c>ImVec2 InputPos</c>、<c>float InputLineHeight</c>。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct PlatformImeDataNative
        {
            public byte WantVisible;
            public float InputPosX;
            public float InputPosY;
            public float InputLineHeight;
        }

        /// <summary>
        /// 安装 ImGui 的 platform IME 数据回调（等价于官方 Win32 后端的
        /// <c>ImGui_ImplWin32_SetImeInputPos</c> 数据来源）。失败不影响文字输入本身。
        /// </summary>
        private void InstallPlatformImeDataHook()
        {
            try
            {
                _imeDataCallback = OnPlatformImeData;
                ImGuiNET.ImGui.GetPlatformIO().Platform_SetImeDataFn =
                    Marshal.GetFunctionPointerForDelegate(_imeDataCallback);
            }
            catch (Exception ex)
            {
                _imeDataCallback = null;
                Console.Error.WriteLine("[ImGui] 安装 IME 平台数据回调失败：" + ex.Message);
            }
        }

        private void OnPlatformImeData(IntPtr ctx, IntPtr viewport, IntPtr data)
        {
            try
            {
                if (data == IntPtr.Zero)
                {
                    _imguiImeVisible = false;
                    return;
                }
                var d = Marshal.PtrToStructure<PlatformImeDataNative>(data);
                _imguiImeVisible = d.WantVisible != 0;
                _imguiImePos = new System.Numerics.Vector2(d.InputPosX, d.InputPosY);
                _imguiImeLineHeight = d.InputLineHeight;
            }
            catch
            {
                _imguiImeVisible = false;
            }
        }

        /// <inheritdoc />
        /// <summary>imgui.ini 的绝对路径（布局持久化）。由宿主经 <see cref="UseIniFile"/> 指定。</summary>
        private string? _iniFilePath;
        private int _layoutLoadSerial;
        private bool _lastIniFileExisted;
        private bool _lastIniHadUserLayout;

        /// <summary>
        /// 布局加载序号：每次 <see cref="UseIniFile"/> 递增。宿主（编辑器）据此识别"工程布局切换"，
        /// 仅在切换到一个没有用户布局的工程时建立一次默认停靠布局（不会每帧重建、不会覆盖已有用户布局）。
        /// </summary>
        public int LayoutLoadSerial => _layoutLoadSerial;

        /// <summary>最近一次 <see cref="UseIniFile"/> 时目标 ini 文件是否存在。</summary>
        public bool LastIniFileExisted => _lastIniFileExisted;

        /// <summary>
        /// 最近一次加载的 ini 是否包含真实用户布局：存在 <c>[Docking][Data]</c> 段，
        /// 或存在除 <c>Debug##Default</c> 之外的真实 <c>[Window][…]</c> 段。
        /// 仅有空文件/只剩 ImGui 默认 Debug 窗口壳的 ini 视为"尚无布局"（例如首帧前保存产生的占位）。
        /// </summary>
        public bool LastIniHadUserLayout => _lastIniHadUserLayout;

        /// <summary>判断 ini 文本是否承载真实布局（Docking 数据或非 Debug 的窗口段）。</summary>
        public static bool IniTextHasUserLayout(string? iniText)
        {
            if (string.IsNullOrWhiteSpace(iniText)) return false;
            if (iniText.Contains("[Docking][Data]", StringComparison.Ordinal)) return true;
            foreach (string rawLine in iniText.Split('\n'))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("[Window][", StringComparison.Ordinal)) continue;
                if (string.Equals(line, "[Window][Debug##Default]", StringComparison.Ordinal)) continue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 指定布局文件路径并<b>立即读取</b>（存在时）。供宿主把布局切到工程目录等位置。
        /// <para>切工程时调用即可让该工程使用自己的布局；不存在的文件视为"该工程尚无布局"。</para>
        /// <para>
        /// ★ 2026-12-15 修复：目标 ini 不存在时旧实现<b>什么都不做</b>，于是此前加载的布局
        /// （上一个工程 / 运行目录残留的 <c>imgui.ini</c>）会继续生效 —— 违背"尚无布局"语义。
        /// 自检临时工程因此继承了运行目录里被用户停靠过的旧布局，AI 工作台冒烟在停靠态下
        /// 页签轮换失败（干净 ini 下 253 PASS，带旧 ini 则稳定 FAIL）。现改为清空布局设置回到默认。
        /// </para>
        /// </summary>
        public void UseIniFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            _iniFilePath = path;
            _layoutLoadSerial++;
            _lastIniFileExisted = System.IO.File.Exists(path);
            _lastIniHadUserLayout = false;
            try
            {
                if (_lastIniFileExisted)
                {
                    ImGuiNET.ImGui.LoadIniSettingsFromDisk(path);
                    _lastIniHadUserLayout = IniTextHasUserLayout(System.IO.File.ReadAllText(path));
                }
                else
                {
                    ImGuiNET.ImGui.LoadIniSettingsFromMemory(string.Empty, 0); // 空串 = 清空全部布局设置
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ImGui] 布局读取失败：{ex.Message}");
            }
        }

        /// <summary>把当前布局写回 <see cref="UseIniFile"/> 指定的路径（目录不存在则创建）。</summary>
        public void SaveIniFile()
        {
            if (string.IsNullOrEmpty(_iniFilePath) || !_ownsContext) return;
            try
            {
                string? dir = System.IO.Path.GetDirectoryName(_iniFilePath);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                ImGuiNET.ImGui.SaveIniSettingsToDisk(_iniFilePath);

                // 首帧之前（自检/OnInitialize）ImGui 还没有提交任何窗口，SaveIniSettingsToDisk
                // 可能写出空文件；补一个最小 [Window] 段，保证“布局文件可被下一次 Load 解析”。
                // 真正画过一帧后，后续 Save 会用真实窗口布局覆盖。
                if (!System.IO.File.Exists(_iniFilePath) ||
                    !System.IO.File.ReadAllText(_iniFilePath).Contains("[Window]"))
                {
                    System.IO.File.AppendAllText(_iniFilePath,
                        "[Window][Debug##Default]\nPos=60,60\nSize=400,400\nCollapsed=0\n\n");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ImGui] 布局保存失败：{ex.Message}");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _engine.Window.TextInput -= OnTextInput;
                // 注销 ImGui 在共享 IME 钩子上的消费者；钩子本身归 GUI/ImGui 共用，不在此释放。
                _imeConsumer?.Dispose();
                _imeConsumer = null;
                _imeHook = null;
                _imguiImeVisible = false;
                try
                {
                    if (ImGuiNET.ImGui.GetCurrentContext() != IntPtr.Zero)
                        ImGuiNET.ImGui.GetPlatformIO().Platform_SetImeDataFn = IntPtr.Zero;
                }
                catch { /* 上下文可能已失效 */ }
                _imeDataCallback = null;
                SaveIniFile(); // 退出时落盘（工程目录；未保存工程也不丢布局）
                // 自持字体图集：反注册并释放（用户通过 RegisterTexture 注册的纹理不归本类所有，不在此释放）
                if (_fontAtlasTextureId != 0) { _textures.Remove(_fontAtlasTextureId); _fontAtlasTextureId = 0; }
                _fontAtlasTexture?.Dispose();
                _fontAtlasTexture = null;
                _renderer?.Dispose();
                _renderer = null;
                if (_ownsContext)
                {
                    ImGuiNET.ImGui.DestroyContext();
                    _ownsContext = false;
                }
                IsInited = false;
            }
            base.Dispose(disposing);
        }
    }
}
