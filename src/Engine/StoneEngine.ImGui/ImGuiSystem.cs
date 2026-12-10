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
        private readonly EngineGame _engine;
        private ImGuiRenderer? _renderer;
        private readonly Dictionary<nint, Texture2D> _textures = new();
        private nint _textureCounter;
        private bool _ownsContext;

        /// <summary>
        /// UI 缩放（DPI；1 = 96 DPI / 100%）。写到 <c>io.FontGlobalScale</c>：
        /// 字体图集不重建，仅按比例放大文本（高 DPI 下可读性更好；控件 padding 不变）。
        /// </summary>
        public float UiScale { get; set; } = 1f;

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

            _renderer = new ImGuiRenderer(GraphicsDevice, id => _textures.TryGetValue(id, out var t) ? t : null);

            // —— 字体 + 图集：系统 TrueType 中文字体（候选尝试）→ 构建校验 → 上传 GPU ——
            LoadFontsAndBuildAtlas(io);

            // 字符输入事件（含 IME 上屏字符）：键盘原始状态不携带字符，靠窗口文本输入事件补充
            _engine.Window.TextInput += OnTextInput;
            IsInited = true;
        }

        /// <summary>
        /// 加载 UI 字体并构建/上传字体图集。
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
            string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            string[] candidates =
            {
                System.IO.Path.Combine(fontsDir, "msyh.ttc"),
                System.IO.Path.Combine(fontsDir, "simhei.ttf"),
                System.IO.Path.Combine(fontsDir, "simsun.ttc"),
            };
            // ChineseFull（完整 CJK 表 ~2 万字）而非 SimplifiedCommon（2500 常用字）：
            // 编辑器 UI 文案含次常用字（辑/拽等），常用字表会渲染为 "?" fallback
            nint ranges = io.Fonts.GetGlyphRangesChineseFull();

            bool loaded = false;
            string? usedPath = null;
            foreach (var path in candidates)
            {
                if (!System.IO.File.Exists(path)) continue;
                io.Fonts.ClearFonts();
                var cfg = new ImFontConfigPtr(ImGuiNative.ImFontConfig_ImFontConfig());
                cfg.SizePixels = 18f;
                var font = io.Fonts.AddFontFromFileTTF(path, cfg.SizePixels, cfg, ranges);
                if (font.NativePtr == null) continue;

                // 试构建：触发 stbtt 解析；IsLoaded == build 成功（失败字体不会有 ContainerAtlas）
                io.Fonts.GetTexDataAsRGBA32(out byte* _px, out int _w, out int _h);
                if (font.IsLoaded())
                {
                    loaded = true;
                    usedPath = path;
                    Console.WriteLine($"[ImGui] 字体构建成功：字形数={font.Glyphs.Size}（≈2500+ 表示中文已入集）");
                    break;
                }
            }

            if (!loaded)
            {
                Console.Error.WriteLine("[ImGui] 未找到可用中文字体（msyh/simhei/simsun），回退默认字体（中文将显示为方块）");
                io.Fonts.ClearFonts();
                io.Fonts.AddFontDefault();
            }
            else
            {
                Console.WriteLine("[ImGui] UI 字体：" + usedPath);
            }

            // —— 上传最终图集（GetTexDataAsRGBA32 已 build，此处取像素转 Texture2D）——
            byte[] atlasBytes;
            int atlasW, atlasH;
            io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out atlasW, out atlasH);
            atlasBytes = new byte[atlasW * atlasH * 4];
            Marshal.Copy((IntPtr)pixels, atlasBytes, 0, atlasBytes.Length);
            var atlas = new Texture2D(GraphicsDevice, atlasW, atlasH, false, SurfaceFormat.Color);
            atlas.SetData(atlasBytes);

            // 调试：把字体图集存盘（RGBA→BGRA 后存 PNG），肉眼确认字形排布无重叠/错位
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
            io.Fonts.SetTexID(RegisterTexture(atlas));
            io.Fonts.ClearTexData();
        }

        /// <inheritdoc />
        public override void Draw(GameTime gameTime)
        {
            if (!IsInited || _renderer == null) return;
            BeforeLayout(gameTime);
            try
            {
                OnFrame?.Invoke();
            }
            catch (Exception ex)
            {
                // 面板代码异常不得打穿到 ImGui 原生层（Begin/End 栈中断会引发 cimgui 断言崩溃）。
                // 吞掉并告警：当帧 UI 可能不完整，但下一帧会恢复。
                Console.Error.WriteLine("[ImGui] 面板绘制异常（已跳过当帧剩余 UI）：" + ex);
            }
            AfterLayout();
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
                Marshal.Copy(
                    data.Select(c => (int)(c.A << 24 | c.B << 16 | c.G << 8 | c.R)).ToArray(),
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
            var io = ImGuiNET.ImGui.GetIO();
            io.FontGlobalScale = UiScale;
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
            bool inputFocused = _engine.IsInputFocused;
            var rawMouse = Mouse.GetState();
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

        /// <inheritdoc />
        /// <summary>imgui.ini 的绝对路径（布局持久化）。由宿主经 <see cref="UseIniFile"/> 指定。</summary>
        private string? _iniFilePath;

        /// <summary>
        /// 指定布局文件路径并<b>立即读取</b>（存在时）。供宿主把布局切到工程目录等位置。
        /// <para>切工程时调用即可让该工程使用自己的布局；不存在的文件视为"该工程尚无布局"。</para>
        /// </summary>
        public void UseIniFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            _iniFilePath = path;
            try
            {
                if (System.IO.File.Exists(path))
                    ImGuiNET.ImGui.LoadIniSettingsFromDisk(path);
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
                SaveIniFile(); // 退出时落盘（工程目录；未保存工程也不丢布局）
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