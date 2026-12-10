using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Nodes;
using StoneEngine.Core;
using StoneEngine.Rendering.Canvas;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.PostProcessing;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Targets;
using StoneEngine.Rendering.Text;
using System.Collections;
using System.Runtime.CompilerServices;


namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染管理器：引擎渲染总管（DrawableGameComponent）。每帧从当前场景收集可见的
    /// <see cref="IRenderable{T}"/>（带池化/禁用防御过滤），按 (图层 Order → 渲染器 → 对象 Order) 排序分桶，
    /// 再按图层遍历，把每个图层的对象按渲染器分批（<see cref="IRenderer.BatchRender"/>）或逐个
    /// （<see cref="IRenderer.Render"/>）绘制，图层间用双缓冲 RT ping-pong 链式传递（支持多图层后处理与光照叠加）。
    /// 数据变更（节点增删/属性变化）通过 <see cref="Invalidate"/> 触发重收集。
    /// </summary>
    public partial class RenderManager : DrawableGameComponent, IFixedUpdateableSettings, IFixedUpdateDriver, IMarkableInvalidate, IRenderManager
    {
        private EngineGame _engineGame;
        private SpriteBatch _spriteBatch;
        private List<IRenderable<IRenderer>> _renderables = new List<IRenderable<IRenderer>>();

        // —— 渲染分组：替代原先 IGrouping<RenderLayer, T> + LINQ 每帧重建的高分配版本 ——
        // 使用自定义类 + RenderLayer 对象本身作 key，按 (Layer.Order, Renderable.Order, RendererHashCode)
        // 稳定三分排序，一次性在 _renderables 里就地分区（避免所有 IGrouping/匿名/迭代器分配）。
        private sealed class LayerBucket : IGrouping<RenderLayer, IRenderable<IRenderer>>
        {
            public RenderLayer Key { get; }
            private readonly IReadOnlyList<IRenderable<IRenderer>> _items;
            public LayerBucket(RenderLayer key, IReadOnlyList<IRenderable<IRenderer>> items) { Key = key; _items = items; }
            public IEnumerator<IRenderable<IRenderer>> GetEnumerator() => _items.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
            // 缓存容量（容量命中时直接复用内部列表，避免每帧 IReadOnlyList 分配）
            public int Count => _items.Count;
        }

        // 预存的 Layer → List<IRenderable> 桶（跨帧复用，避免每帧 Dictionary + List 重新分配）
        private readonly Dictionary<RenderLayer, List<IRenderable<IRenderer>>> _buckets = new();
        /// <summary>收集期分配的叠放次序（前序序号）——排序比较器的第 4 键，键相等时用它而不是对象哈希。</summary>
        private readonly Dictionary<IRenderable<IRenderer>, int> _collectOrder = new();
        private readonly List<LayerBucket> _bucketList = new(capacity: 16);
        // —— 渲染排序比较器（按 (Layer.Order, RendererTypeHash, Renderable.Order, 对象引用哈希)）——
        // 关键：桶内排序主键改为 Renderer 指纹，次键才是用户指定 Renderable.Order。
        // 这样同 Layer 下 SpriteRenderer/TextRenderer/Light2DRenderer 的项会各自形成连续段，
        // RenderGroup.Batch 的 "renderer 改变就 SubmitBatch + ping-pong RT" 分支就只会触发
        // (#renderer-types - 1) 次，而不是 renderables 交叉的 O(N) 次，
        // 彻底避免 "Sprite↔Text↔Sprite" 交错导致每 2 个 renderable 就重 Begin/End 一次。
        // ⚠️ 第 4 键（对象引用哈希）用于修复 C# List.Sort 不稳定排序导致的 Bug：
        // 当 Layer.Order/RendererTypeHash/Renderable.Order 三元组完全相同（例如同层同类型
        // 多个 Sprite 的 Order 默认都是 0）时，不稳定的 Introsort/QuickSort 会根据输入
        // 规模 N 和 pivot 策略随机改变元素相对顺序，结果同一个 Dummy 内的血量条背景
        // （半透明黑底 Color(25,25,30,210)）可能被排到填充条（红色不透明）之后绘制，
        // 半透明黑底盖红 → 视觉上血量条"变暗"。加入第 4 键保证排序确定性。
        private sealed class RenderableOrderComparer : IComparer<IRenderable<IRenderer>>
        {
            /// <summary>收集期分配的前序序号（= 节点树叠放次序）；键相等时用它替代对象哈希。</summary>
            internal Dictionary<IRenderable<IRenderer>, int>? CollectOrder;

            public int Compare(IRenderable<IRenderer>? x, IRenderable<IRenderer>? y)
            {
                if (ReferenceEquals(x, y)) return 0;
                if (x == null) return -1;
                if (y == null) return 1;
                int c = x.Layer.Order.CompareTo(y.Layer.Order);
                if (c != 0) return c;
                // 关键修复：Order（层内绘制顺序）必须优先于渲染器类型。
                // 原先先按 Renderer 类型哈希分组，导致不同渲染器（如 Sprite vs Text）的
                // 相对顺序由 Type.GetHashCode() 决定——而该哈希受 ASLR 影响在每次运行/
                // Debug-Release 间不稳定，可能出现 Text 先绘制、不透明 Sprite 后绘制覆盖文字的情况。
                // 改为先按 Order 排序后，用户显式设置的 Order（卡牌框 Order=200 < 文字 Order=202）
                // 才能正确保证"先画卡面、再画文字"的叠放关系。
                c = x.Order.CompareTo(y.Order);
                if (c != 0) return c;
                int rhx = x.GetMatchRendererType().GetHashCode();
                int rhy = y.GetMatchRendererType().GetHashCode();
                c = rhx.CompareTo(rhy);
                if (c != 0) return c;
                // ★ 第 4 键 = **节点树前序序号**（同一节点的多个组件按组件顺序）：
                //   取代原先的"对象引用哈希"。理由：哈希只保证排序确定，结果对人毫无意义
                //   （同层同类型多个 Sprite 的 Order 默认都是 0 时，谁盖谁完全看哈希）；
                //   而按节点树前序（兄弟按 Order 升序递归）得到的次序，正好就是用户在层级面板里
                //   看到的叠放关系，并且**子节点永远待在父节点的槽位内**（不会盖过父节点更靠前的兄弟）。
                if (CollectOrder != null
                    && CollectOrder.TryGetValue(x, out int ox) && CollectOrder.TryGetValue(y, out int oy))
                    return ox.CompareTo(oy);
                // 兜底（理论上收集期一定填过）：对象引用哈希，至少保证确定
                return RuntimeHelpers.GetHashCode(x).CompareTo(RuntimeHelpers.GetHashCode(y));
            }
        }

        private static readonly RenderableOrderComparer SharedComparer = new();
        private List<IGrouping<RenderLayer, IRenderable<IRenderer>>> _groups = new();

        private bool _isRenderDataDirty = true;

        /// <summary>
        /// 诊断：>0 时在 Draw 里逐层打印输入/输出/直画屏幕（打印该帧数后自减到 0）。
        /// 独立运行排查"画面全黑但图层收集正常"用（<c>--probe</c> 会自动打开）。
        /// </summary>
        public static int GeometryDebugFrames;

        /// <summary>上次重收集时所在的活动场景。若与当前活动场景不同，即便 dirty 标志未置位也要强制重收集（场景切换修复）。</summary>
        private Scene? _lastCollectedScene;

        // 双缓冲渲染目标
        private RenderTarget2D _renderTargetA;
        private RenderTarget2D _renderTargetB;
        private bool _useTargetA = true; // 当前写入的目标

        /// <summary>
        /// 已注册的渲染图层（按 Order 排序；Default/Background/Foreground/Lighting/UI）。
        /// <para>★ 2026-12-01 起为 <c>internal</c>：外部读用 <c>GetRenderLayers()</c>，
        /// 注册自定义图层用 <see cref="RenderLayer.RegisterCustom"/>。</para>
        /// </summary>
        internal RenderLayerCollection RenderLayers { get; }

        /// <summary>
        /// 已注册的渲染器集合（Sprite/Text/Light 等）。
        /// <para>★ 2026-12-01 起为 <c>internal</c>：外部读用 <c>GetRenderers()</c> /
        /// <c>GetRenderer&lt;T&gt;()</c>，注册渲染器走引擎的装配流程。</para>
        /// </summary>
        internal RendererCollection Renderers { get; }

        /// <summary>当前渲染层数量（只读状态）。</summary>
        [SceneProperty(Category = "Rendering", Label = "渲染层数", Order = 0)]
        public int RenderLayerCount => RenderLayers.Count;

        /// <summary>已注册渲染器数量（只读状态）。</summary>
        [SceneProperty(Category = "Rendering", Label = "渲染器数", Order = 1)]
        public int RendererCount => Renderers.Count;

        /// <summary>一帧绘制完成后触发，携带本帧 SpriteBatch。</summary>
        public event EventHandler<Core.RenderManagerEventArgs> Rendered;

        /// <summary>
        /// <b>最终呈现目标</b>（<c>null</c> = 后备缓冲，即原行为）。
        /// <para>
        /// 宿主可指向一张 <see cref="RenderTarget2D"/>，把整帧场景渲染进它 ——
        /// 编辑器「视口化」正是靠这个：场景渲染进视口 RT，再由 ImGui 作为<b>图像</b>显示在视口面板里，
        /// 于是编辑器视口成为真正的视口（输入/渲染都在视口内处理）。
        /// </para>
        /// <para>设为非 null 时，呈现矩形自动改为该目标的完整区域（信箱适配交给视口内的相机）。</para>
        /// </summary>
        public RenderTarget2D? PresentTarget { get; set; }

        /// <summary>
        /// <see cref="PresentTarget"/> 内实际绘制世界的矩形（目标局部坐标，已含信箱居中偏移）。
        /// <para>
        /// ★ 宿主（编辑器）必须用它把<b>鼠标坐标反算回虚拟分辨率空间</b>才能正确拾取 ——
        /// 否则坐标只减了视口原点、漏了信箱偏移与缩放，会出现"点不中节点"。
        /// </para>
        /// </summary>
        public Rectangle PresentRectInTarget { get; private set; }

        /// <summary>构造渲染管理器：注册默认图层与渲染器，并加载内置光照 effect。</summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="spriteBatch">共享 SpriteBatch。</param>
        public RenderManager(EngineGame game, SpriteBatch spriteBatch) : base(game)
        {
            _engineGame = game;
            _spriteBatch = spriteBatch;
            DrawOrder = 999;
            RenderLayers = new RenderLayerCollection()
            {
                RenderLayer.Default,
                RenderLayer.Background,
                RenderLayer.Foreground,
                RenderLayer.Lighting,
                RenderLayer.PostProcessing,
                RenderLayer.UI
            };
            // 输出变换层只在 HDR 场景链下存在：Legacy 路径不注册该层，
            // 因而图层循环、收集桶、编辑器面板都不会看到它（行为零变更）。
            bool hdrScene = StoneEngine.Core.RenderingSettings.Current.IsHdrScene;
            if (hdrScene) RenderLayers.Add(RenderLayer.OutputTransform);

            Renderers = new RendererCollection()
            {
                new SpriteRenderer(_spriteBatch),
                new Light2DRenderer(_spriteBatch, game),   // 传 game：让 Light2DRenderer 能在 SceneLoaded 时自动注册 ambient virtual light
                new TextRenderer(_spriteBatch),
                new PostProcessingRenderer(_spriteBatch, game),    // 后处理：Bloom / Color Grading（+ 自定义效果，见 Effects 集合）
                new CanvasRenderer(_spriteBatch),          // 画布：可编程 2D 绘制功能节点（CanvasNode 的专用渲染器）
            };
            if (hdrScene)
            {
                Renderers.Add(new Presentation.OutputTransformRenderer(_spriteBatch, game));
            }

            var lightEffcet = _engineGame.LoadEffectFromFile("res://StoneEngine.Rendering/StoneEngine.Rendering.shaders_sources.light.mgfxo", GraphicsDevice);
            Renderers.Get<Light2DRenderer>().SetLightEffect(lightEffcet);

            if (hdrScene)
            {
                var tonemapEffect = _engineGame.LoadEffectFromFile("res://StoneEngine.Rendering/StoneEngine.Rendering.shaders_sources.tonemap.mgfxo", GraphicsDevice);
                Renderers.Get<Presentation.OutputTransformRenderer>().SetTonemapEffect(tonemapEffect);
            }
        }

        /// <inheritdoc/>
        public override void Initialize()
        {
            base.Initialize();           
        }

        /// <summary>固定步长更新：刷新渲染数据。</summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime)
        {
            if (!Enabled) return;
            RefreshRenderDataIfDirty();
        }

        /// <summary>每帧更新：刷新渲染数据。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public override void Update(GameTime gameTime)
        {
            if (!Enabled) return;
            base.Update(gameTime);
            RefreshRenderDataIfDirty();
        }

        /// <summary>
        /// 把虚拟分辨率（世界坐标系尺寸）按适配模式缩放进宿主呈现目标，返回目标局部矩形。
        /// <para>
        /// ★ 不能直接铺满目标：世界 RT 是虚拟分辨率尺寸，铺满会改变宽高比 ⇒ 世界内容非等比缩放、
        /// 细线（如编辑器网格）落在非整数像素上被抹掉，表现为"某些行列缺失、像被合并成大格"。
        /// </para>
        /// </summary>
        private Rectangle FitVirtualResolutionInto(int targetW, int targetH)
        {
            var vr = _engineGame.VirtualResolution;
            if (vr.Width <= 0 || vr.Height <= 0) return new Rectangle(0, 0, targetW, targetH);
            if (_engineGame.AdapterMode == ViewportAdapterMode.Stretch) return new Rectangle(0, 0, targetW, targetH);

            float scale = Math.Min((float)targetW / vr.Width, (float)targetH / vr.Height);
            int w = Math.Max(1, (int)MathF.Round(vr.Width * scale));
            int h = Math.Max(1, (int)MathF.Round(vr.Height * scale));
            return new Rectangle((targetW - w) / 2, (targetH - h) / 2, w, h);
        }

        /// <summary>
        /// 每帧绘制：收集当前场景可见可渲染对象 → 排序分桶 → 按图层绘制（双缓冲 RT ping-pong
        /// 链式传递，图层输出到纹理时作为下一图层输入，末层直接输出到屏幕）→ 触发 <see cref="Rendered"/>。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        /// <summary>最近一帧 <see cref="Draw"/> 的总耗时（毫秒，含收集/排序/全部图层绘制）。诊断用。</summary>
        public double LastDrawMs { get; private set; }

        public override void Draw(GameTime gameTime)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                DrawCore(gameTime);
            }
            finally
            {
                LastDrawMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0
                             / System.Diagnostics.Stopwatch.Frequency;
            }
        }

        private void DrawCore(GameTime gameTime)
        {
            if (!Visible) return;

            // ====== 每帧开始：清零剔除统计计数器 ======
            FrustumCulling2D.Stats.ResetFrame();

            base.Draw(gameTime);
            ICamera2D camera = _engineGame.Scenes.ActiveCamera;

            // ★ 无可渲染组时也要"交付"呈现目标：计算呈现矩形（宿主靠它反算鼠标坐标）并
            //   把目标清成场景清屏色 —— 否则（1）宿主拿到的矩形恒为 0×0，鼠标换算失效；
            //   （2）目标 RT 从未被写入，视口呈全黑（实测：PresentRectInTarget=0x0、RT 非黑 0%）。
            if (_groups == null || _groups.Count == 0)
            {
                if (PresentTarget != null)
                {
                    PresentRectInTarget = FitVirtualResolutionInto(PresentTarget.Width, PresentTarget.Height);
                    GraphicsDevice.SetRenderTarget(PresentTarget);
                    GraphicsDevice.Clear(_engineGame.Scenes.Current?.EffectiveScreenClearColor ?? Microsoft.Xna.Framework.Color.Black);
                    GraphicsDevice.SetRenderTarget(null);
                }
                return;
            }

            // 记录引擎在 Draw 中设置的信箱/适配子视口（绝对 BackBuffer 坐标）：
            // 世界 RT 以虚拟分辨率（设计分辨率）渲染，最终缩放进该矩形 → “适配窗口缩放”。
            // 视口化：呈现目标由宿主指定（编辑器视口 RT），此时呈现矩形即该目标全域；
            // 否则按原来的窗口/适配模式计算（行为不变）。
            var presentRect = PresentTarget != null
                ? FitVirtualResolutionInto(PresentTarget.Width, PresentTarget.Height)
                : new Rectangle(
                GraphicsDevice.Viewport.X, GraphicsDevice.Viewport.Y,
                GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            // 无论是否视口化都记录：Player 直画后缓冲时 UI 层要靠它把前层画面按信箱矩形落到自己的合成 RT。
            PresentRectInTarget = presentRect;

            // 渲染目标尺寸固定为虚拟分辨率（设计分辨率）：窗口缩放只改变最后的 blit 缩放，
            // 不改变世界坐标系尺寸——保证世界内容（物体大小）随窗口比例统一缩放，且 RT 不会随窗口反复重建。
            int width = _engineGame.VirtualResolution.Width;
            int height = _engineGame.VirtualResolution.Height;

            // 把设计空间→窗口的呈现变换（信箱缩放+偏移）写入相机，
            // 使 WindowToWorld(鼠标窗口坐标) 能正确逆推回设计空间（否则鼠标拾取会因 VR→窗口缩放而错位）。
            if (camera is Camera2D cam2d)
            {
                float sx = width > 0 ? (float)presentRect.Width / width : 1f;
                float sy = height > 0 ? (float)presentRect.Height / height : 1f;
                cam2d.SetPresentTransform(sx, sy, presentRect.X, presentRect.Y);
            }

            // 确保渲染目标尺寸正确
            EnsureRenderTarget(ref _renderTargetA, width, height);
            EnsureRenderTarget(ref _renderTargetB, width, height);

            // 当前输入纹理（第一个图层的输入为 null）
            RenderTarget2D inputTexture = null;
            _useTargetA = true;

            // 遍历所有图层（已按 Layer.Order 排序）
            for (int i = 0; i < _groups.Count; i++)
            {
                var group = _groups[i];
                var layer = group.Key;

                // 决定是否直接输出到屏幕：
                // 1. 如果是最后一个图层 且 图层未强制输出到纹理，则直接绘制到屏幕
                // 2. 否则绘制到离屏纹理（供下一图层使用）
                // ★ 视口化（PresentTarget != null）时绝不能直接写 BackBuffer：编辑器要把
                //   整帧（含 UI 层）合成进视口 RT，Rendered 叠加层也必须继续画在同一 RT。
                //   UI 层 OutputToTexture=false 曾让最后一层切到 BackBuffer，导致网格/Gizmo
                //   画到窗口背后、编辑器视口里完全看不到（UIDesktop 存在即触发）。
                bool isLastLayer = (i == _groups.Count - 1);
                bool renderToScreen = isLastLayer && !layer.OutputToTexture && PresentTarget == null;

                // 关键修复：如果当前图层要直接绘制到屏幕，且之前积累了中间纹理，
                // 必须先把中间纹理 blit 到屏幕，否则前面图层（尤其是 Lighting）的结果会丢失。
                // ★ 但**不置空 inputTexture**：末层渲染器（UIRenderer）要把"已合成的场景"画进
                //   自己的合成 RT（圆角控件需要 RT 隔离，不能直接画在后缓冲上）。置空会让它
                //   只画 UI、把场景丢掉（实测整屏只剩 UI 与黑底）。已 blit 过 ⇒ 不处理的渲染器也有画面。
                if (renderToScreen && inputTexture != null)
                {
                    BlitToScreen(inputTexture, presentRect);
                }

                RenderTarget2D outputTarget = renderToScreen ? null : GetCurrentOutputTarget();

                var renderInfo = new RenderInfo(GraphicsDevice, inputTexture, outputTarget, camera);

                // 临时诊断（定位黑屏）：每层输入/输出/是否直画屏幕
                if (GeometryDebugFrames > 0)
                    DebugLog.Info($"[RMDraw] {layer.Name} count={System.Linq.Enumerable.Count(group)} " +
                                  $"input={(inputTexture == null ? "-" : inputTexture.Width + "x" + inputTexture.Height)} " +
                                  $"out={(outputTarget == null ? "backbuffer" : outputTarget.Width + "x" + outputTarget.Height)} " +
                                  $"toScreen={renderToScreen}");

                // 设置渲染目标并清屏（离屏纹理需要清除；直接绘制到屏幕时不自动清除）
                GraphicsDevice.SetRenderTarget(outputTarget);
                if (outputTarget != null)
                {
                    // 清屏色取自活动场景链（子场景可覆盖父场景），与 EngineGame.Draw 保持一致
                    GraphicsDevice.Clear(_engineGame.Scenes.Current?.EffectiveScreenClearColor ?? Color.Black);
                }

                // 执行此图层的所有渲染器；RenderGroup 内部会在多个渲染器之间做 ping-pong 链式传递，
                // 避免后一个渲染器把“本图层初始输入”当成背景而覆盖掉前一个渲染器已绘制的内容。
                var finalInfo = RenderGroup(group, gameTime, renderInfo);

                // 准备下一图层的输入
                if (renderToScreen)
                {
                    // 已直接绘制到屏幕，后续图层无法获得纹理输入（因此后续图层应直接绘制到屏幕）
                    inputTexture = null;
                    // 一旦遇到 OutputToTexture=false 的图层，它直接绘制到屏幕，后续图层直接叠加。
                    // 继续循环，后续图层的 inputTexture 为 null，它们自己决定如何绘制。
                }
                else
                {
                    // 输出到纹理，该纹理成为下一图层的输入。
                    //
                    // ★ 双缓冲只在"本层真的写了 outputTarget"时翻转：
                    //   透传型渲染器（后处理在"无启用效果"时）会把上游纹理原样交回，
                    //   本层分配的 RT 一个像素都没写。若无条件翻转，下一层的
                    //   GetCurrentOutputTarget() 会和 inputTexture 撞成同一个 RT
                    //   ⇒ 自我采样 ⇒ **关掉后处理效果后整屏黑**（实测）。
                    bool wroteOwnTarget = ReferenceEquals(finalInfo?.OutputTarget, outputTarget);
                    inputTexture = finalInfo?.OutputTarget ?? outputTarget;
                    if (wroteOwnTarget) _useTargetA = !_useTargetA;

                    // 兜底：万一仍有"输入 == 下一层输出"的撞车（任何 provider 漏写都能自愈）
                    if (inputTexture != null && ReferenceEquals(GetCurrentOutputTarget(), inputTexture))
                    {
                        _useTargetA = !_useTargetA;
                        DebugLog.Warn($"[RenderManager] 检测到 RT 自我采样（{layer.Name} 之后 input==下一层输出），" +
                                      "已自动切换双缓冲。通常是某个渲染器透传时未写本层 RT。");
                    }
                }
            }

            // 如果最后一层仍然输出到纹理，则需要将最终纹理 blit 到屏幕
            if (inputTexture != null)
            {
                BlitToScreen(inputTexture, presentRect);
            }

            OnRendered(this, new RenderManagerEventArgs(_spriteBatch));
            if (GeometryDebugFrames > 0 && PresentTarget == null)
            {
                try
                {
                    int bw = GraphicsDevice.PresentationParameters.BackBufferWidth;
                    int bh = GraphicsDevice.PresentationParameters.BackBufferHeight;
                    var all = new Microsoft.Xna.Framework.Color[bw * bh];
                    GraphicsDevice.GetBackBufferData(all);
                    int black = 0, green = 0, red = 0, other = 0;
                    foreach (var c in all)
                    {
                        if (c.R < 8 && c.G < 8 && c.B < 8) black++;
                        else if (c.G > 200 && c.R < 60) green++;
                        else if (c.R > 200 && c.G < 60) red++;
                        else other++;
                    }
                    int total = all.Length;
                    DebugLog.Info($"[RMDraw] backbuffer {bw}x{bh} black={black * 100.0 / total:0.0}% " +
                                  $"red={red * 100.0 / total:0.0}% green={green * 100.0 / total:0.0}% " +
                                  $"other={other * 100.0 / total:0.0}% rect={presentRect}");
                }
                catch (Exception ex)
                {
                    DebugLog.Info("[RMDraw] backbuffer 回读失败：" + ex.Message);
                }
            }
            if (GeometryDebugFrames > 0) GeometryDebugFrames--;

            // ★ 帧末必须解除渲染目标：视口化后呈现目标是视口 RT，若一直绑定着，
            //   MonoGame 在 DoDraw 里 Present 会抛
            //   "Cannot call Present when a render target is active."（用户实测崩溃）。
            //   叠加层（网格/Gizmo/选中框）在上面的 Rendered 事件里已经画进 RT，此处安全解除；
            //   ImGui（DrawOrder=1000）随后绘制到后备缓冲。
            if (PresentTarget != null)
                GraphicsDevice.SetRenderTarget(null);
        }

        private RenderTarget2D GetCurrentOutputTarget()
        {
            return _useTargetA ? _renderTargetA : _renderTargetB;
        }

        /// <summary>
        /// 把设计分辨率 RT 缩放进窗口：重置视口为整块后备缓冲（覆盖引擎设置的信箱子视口），
        /// 用绝对坐标把纹理绘制到 <paramref name="presentRect"/>（引擎算出的信箱/适配子视口）。
        /// 黑边由 <see cref="EngineGame.Draw"/> 预先清好（整块黑 + 子区域清屏色），此处不再清屏以免擦掉黑边。
        /// </summary>
        /// <param name="texture">设计分辨率渲染目标。</param>
        /// <param name="presentRect">窗口内目标矩形（绝对 BackBuffer 坐标，已含信箱居中偏移）。</param>
        private void BlitToScreen(RenderTarget2D texture, Rectangle presentRect)
        {
            GraphicsDevice.SetRenderTarget(PresentTarget); // null = 后备缓冲（原行为）
            // 重置为「整个呈现目标」：destinationRectangle 用绝对坐标，避免被信箱子视口的偏移二次叠加。
            // ★ 尺寸必须跟随<b>呈现目标</b>而不是窗口：视口化后目标是视口 RT（小于窗口），
            //   若仍按窗口尺寸设视口，之后画进该目标的叠加层（编辑器网格/Gizmo/选中框）
            //   会按窗口级映射绘制 ⇒ 位置与大小都与实际不符（用户报障的"编辑可视化内容变换错误"）。
            int vpW = PresentTarget?.Width ?? GraphicsDevice.PresentationParameters.BackBufferWidth;
            int vpH = PresentTarget?.Height ?? GraphicsDevice.PresentationParameters.BackBufferHeight;
            GraphicsDevice.Viewport = new Viewport(0, 0, vpW, vpH);

            // ★ PresentTarget 模式下必须先清黑：信箱黑边区域<b>没有任何人清理</b> ——
            //   旧注释"黑边由 EngineGame.Draw 预先清好"只对后备缓冲成立；
            //   不清的话 RT 里未被 blit 覆盖的上下条带会显示<b>未初始化的旧内容</b>
            //   （用户截图：上下两条定格的彩色噪声 = 正是这个洞）。
            if (PresentTarget != null)
                GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Black);
            if (GeometryDebugFrames > 0)
            {
                DebugLog.Info($"[RMBlit] tex={texture.Width}x{texture.Height} " +
                              $"presentRect={presentRect.X},{presentRect.Y} {presentRect.Width}x{presentRect.Height} " +
                              $"target={(PresentTarget == null ? "backbuffer" : PresentTarget.Width + "x" + PresentTarget.Height)}");

                var probePx = new Microsoft.Xna.Framework.Color[1];
                texture.GetData(0, new Rectangle(texture.Width / 2, texture.Height / 2, 1, 1), probePx, 0, 1);
                Microsoft.Xna.Framework.Color center = probePx[0];
                texture.GetData(0, new Rectangle(8, 8, 1, 1), probePx, 0, 1);
                Microsoft.Xna.Framework.Color corner = probePx[0];
                DebugLog.Info($"[RMDraw] blit tex={texture.Width}x{texture.Height} rect={presentRect} " +
                              $"center={center} corner={corner}");
            }
            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                SpriteRenderConfiguration.DefaultSamplerState, DepthStencilState.None, RasterizerState.CullNone);
            _spriteBatch.Draw(texture, presentRect, Color.White);
            _spriteBatch.End();
            if (GeometryDebugFrames > 0 && PresentTarget == null)
            {
                try
                {
                    var afterPx = new Microsoft.Xna.Framework.Color[1];
                    GraphicsDevice.GetBackBufferData(
                        new Rectangle(presentRect.X + 40, presentRect.Y + 40, 1, 1), afterPx, 0, 1);
                    DebugLog.Info($"[RMDraw] after-blit backbuffer(40,40+rect)={afterPx[0]}");
                }
                catch (Exception ex)
                {
                    DebugLog.Info("[RMDraw] after-blit 回读失败：" + ex.Message);
                }
            }
        }

        private RenderTarget2D GetNextOutputTarget()
        {
            _useTargetA = !_useTargetA;
            return GetCurrentOutputTarget();
        }

        /// <summary>创建图层离屏 RT；格式/深度/采样数统一由 <see cref="RenderTargetDesc"/> 声明，设备不支持时按降级链回退。</summary>
        private static RenderTarget2D CreateMultiSampleTarget(GraphicsDevice gd, int width, int height)
        {
            // 线性/HDR 模式用 HalfVector4（允许 >1 的高光信息进入 Bloom/tonemap）；
            // Legacy 用 Color，与历史逐项一致。
            // ★ 色彩空间是启动期决策：运行期切换需要整条链重建（EnsureRenderTarget 只按尺寸判重建），
            //   当前不支持热切换。
            RenderTargetDesc desc = StoneEngine.Core.RenderingSettings.Current.IsHdrScene
                ? RenderTargetDesc.HdrScene(width, height, MultiSampleCount)
                : RenderTargetDesc.LdrChain(width, height, MultiSampleCount);
            return RenderTargetFactory.Create(gd, desc);
        }

        /// <summary>
        /// 图层离屏 RT 的多重采样数（0 = 关；默认 4）。
        /// <para>
        /// 这是<b>唯一</b>能同时平滑"不透明填充"与"线段 quad"的手段：两者都是 GPU 光栅化，
        /// 光栅化阶段每像素只取 1 个覆盖样本时边缘必然硬切（换采样器无效）。
        /// MSAA 把覆盖样本提到 4 个，边缘自动产生过渡；代价是 RT 显存/带宽 ×4。
        /// </para>
        /// <para>设备不支持时由 <c>EnsureRenderTarget</c> 回退到 0。</para>
        /// </summary>
        public static int MultiSampleCount = 4;

        private void EnsureRenderTarget(ref RenderTarget2D target, int width, int height)
        {
            if (target == null || target.Width != width || target.Height != height)
            {
                target?.Dispose();
                // 关键：必须使用 PreserveContents。
                // 双缓冲 RT 会在图层内被某些渲染器（如 TextRenderer 的 1+1 叠加路径）
                // 临时切换到中间 RT 再切回。若为默认的 DiscardContents，DirectX11 后端
                // 在切回时会丢弃主 RT 上已绘制的内容（前面图层/同图层先前渲染器的结果），
                // 导致背景消失——只剩当前渲染器叠加的内容。
                // ping-pong 链式渲染自身不受影响（每个 renderer 开头用 Opaque 覆盖），
                // 但 RT 内切换路径依赖内容保留。
                target = CreateMultiSampleTarget(GraphicsDevice, width, height);
            }
        }

        /// <summary>
        /// 自检开关：渲染器返回的 <see cref="IRenderInfo"/> 若丢掉了相机，直接抛错（默认关，生产环境只补回并警告一次）。
        /// <para>
        /// 为什么要有：渲染器的输出会被<b>同一图层的下一批次</b>当作输入，相机一旦在这里丢掉，
        /// 下一批次的 <c>input.Camera</c> 就是 null ⇒ 画布/精灵按屏幕坐标绘制（"移动相机内容不动"的真实成因）。
        /// 这类错误在画面上只表现为"某些东西位置不对"，没有断言就会长期潜伏。
        /// </para>
        /// </summary>
        public static bool StrictCameraPropagation { get; set; }

        /// <summary>每个渲染器类型只警告一次（避免每帧刷屏）。</summary>
        private static readonly HashSet<string> _cameraDropWarned = new(StringComparer.Ordinal);

        /// <summary>渲染器输出若丢了相机，按输入相机补回（自检模式下直接抛错）。</summary>
        public static IRenderInfo? EnsureCameraPropagated(IRenderInfo? result, IRenderInfo input, string rendererName)
        {
            if (result == null || result.Camera != null || input.Camera == null) return result;

            if (StrictCameraPropagation)
            {
                throw new InvalidOperationException(
                    $"[RenderManager] {rendererName} 的渲染输出丢掉了 Camera —— " +
                    "下一批次会按屏幕坐标绘制（画布/精灵不跟随相机）。请在 BuildOutputInfo 里透传 input.Camera。");
            }
            if (_cameraDropWarned.Add(rendererName))
            {
                DebugLog.Warn($"[RenderManager] {rendererName} 的输出没有携带相机，已自动补回" +
                              "（否则同图层后续批次会退化为屏幕坐标绘制）");
            }
            return new RenderInfo(result.GraphicsDevice, result.InputTexture, result.OutputTarget, input.Camera);
        }

        private IRenderInfo RenderGroup(IGrouping<RenderLayer, IRenderable<IRenderer>> group, GameTime gameTime, IRenderInfo renderInfo)
        {
            var layer = group.Key;

            if (layer.ProcessMode == RendererProcessMode.Single)
            {
                bool hasRendered = false;
                foreach (var renderable in group)
                {
                    var renderer = Renderers.Get(renderable);
                    if (renderer == null) continue;

                    // 从第二个可渲染对象开始，ping-pong 到另一个离屏目标，
                    // 把上一个对象绘制的结果作为背景输入。
                    if (hasRendered && renderInfo.OutputTarget != null)
                    {
                        var nextTarget = GetNextOutputTarget();
                        renderInfo = new RenderInfo(renderInfo.GraphicsDevice, renderInfo.OutputTarget, nextTarget, renderInfo.Camera);
                        GraphicsDevice.SetRenderTarget(renderInfo.OutputTarget);
                    }

                    IRenderInfo? afterSingle = renderer.Render(renderable, gameTime, renderInfo);
                    afterSingle = EnsureCameraPropagated(afterSingle, renderInfo, renderer.GetType().Name);
                    // ★ 采纳渲染器返回的渲染信息：后处理等"透传"渲染器不写本层 RT，而是把上游纹理
                    //   作为自己的 OutputTarget 交回。丢掉返回值会让下游拿到本层刚 Clear 过的空 RT
                    //   ⇒ 整层内容丢失（独立运行时"UI 之外全黑"的根因）。
                    if (afterSingle?.OutputTarget != null) renderInfo = afterSingle;
                    hasRendered = true;
                }
            }
            else if (layer.ProcessMode == RendererProcessMode.Batch)
            {
                var enumerator = group.GetEnumerator();

                List<IRenderable<IRenderer>> currentBatch = new List<IRenderable<IRenderer>>();
                IRenderer currentRenderer = null;
                bool hasBatches = false;

                void SubmitBatch()
                {
                    if (currentBatch.Count == 0) return;

                    // 从第二个批次开始，ping-pong 到新的离屏目标，避免自我采样并正确链式叠加。
                    if (hasBatches && renderInfo.OutputTarget != null)
                    {
                        var nextTarget = GetNextOutputTarget();
                        renderInfo = new RenderInfo(renderInfo.GraphicsDevice, renderInfo.OutputTarget, nextTarget, renderInfo.Camera);
                        GraphicsDevice.SetRenderTarget(renderInfo.OutputTarget);
                    }

                    IRenderInfo? afterBatch = currentRenderer.BatchRender(currentBatch, gameTime, renderInfo);
                    afterBatch = EnsureCameraPropagated(afterBatch, renderInfo, currentRenderer.GetType().Name);
                    // 同 Single 路径：采纳渲染器交回的输出（透传型渲染器会把 OutputTarget 指向上游纹理）。
                    if (afterBatch?.OutputTarget != null) renderInfo = afterBatch;
                    currentBatch.Clear();
                    hasBatches = true;
                }

                while (enumerator.MoveNext())
                {
                    var renderable = enumerator.Current;
                    if (renderable == null) continue;
                    var renderer = Renderers.Get(renderable);
                    if (renderer == null) continue;
                    if (currentRenderer == null)
                    {
                        currentRenderer = renderer;
                        currentBatch.Add(renderable);
                    }
                    else if (currentRenderer == renderer)
                    {
                        currentBatch.Add(renderable);
                    }
                    else
                    {
                        SubmitBatch();
                        currentRenderer = renderer;
                        currentBatch.Add(renderable);
                    }
                }
                SubmitBatch();
            }

            return renderInfo;
        }

        private void RefreshRenderDataIfDirty()
        {
            var currentScene = _engineGame.Scenes.Current;
            // 关键修复：即便 dirty 标志未置位，只要活动场景变化了（Push/Pop/Change 切换后
            // 新场景的节点早已存在、不会触发 Invalidate），也必须重新收集。
            // 否则 _groups 会停留在上一个场景（如 ParticleDemoScene）的渲染项上，
            // 造成「逻辑已切回 TestScene，画面却定格在旧场景最后一帧」。
            if (!_isRenderDataDirty && ReferenceEquals(_lastCollectedScene, currentScene)) return;
            CollectRenderablesFromScene(currentScene);

            // —— CPU 优化：用单趟 List<T>.Sort(Comparer) + Dictionary 分桶复用，
            //    代替原先 _renderables.Where.OrderBy.ThenBy.GroupBy.ToList 的 4 次遍历
            //    + N 个 IGrouping 堆分配。对 10,000 个 renderable 约省 50%~80% CPU 时间，
            //    更重要的是几乎完全消除 GC 分配（仅 bucket 列表容量扩展时才补分配）。
            _renderables.Sort(SharedComparer);

            // 1) 把 _buckets 内每个 list 的 Count 清零（内部数组保留，避免重分配）
            foreach (var kv in _buckets)
                kv.Value.Clear();

            // 2) 一趟扫 _renderables，按 Layer 入桶（顺便执行 Layer.CanAccept 过滤）
            int n = _renderables.Count;
            for (int i = 0; i < n; i++)
            {
                var r = _renderables[i];
                if (r == null) continue;
                var layer = r.Layer;
                if (layer == null) continue;
                if (!layer.CanAccept(r)) continue;
                if (!layer.Visible) continue; // 图层被隐藏 → 该层全部可渲染项不绘制

                if (!_buckets.TryGetValue(layer, out var list))
                {
                    // 每层第一次命中才分配 List，后续帧复用 Clear 后的 Capacity
                    list = new List<IRenderable<IRenderer>>(128);
                    _buckets.Add(layer, list);
                }
                list.Add(r);
            }

            // 3) 按 layer.Order 升序重建 _bucketList（每个 LayerBucket 包一层 Range 语义）
            _bucketList.Clear();
            _groups.Clear();
            foreach (var kv in _buckets)
            {
                if (kv.Value.Count == 0) continue;
                var b = new LayerBucket(kv.Key, kv.Value);
                // 找到按 Order 插入的位置（layers 数量通常 4~10，线性搜索 OK）
                int insertAt = _bucketList.Count;
                for (int i = 0; i < _bucketList.Count; i++)
                {
                    if (_bucketList[i].Key.Order > kv.Key.Order) { insertAt = i; break; }
                }
                _bucketList.Insert(insertAt, b);
                _groups.Insert(insertAt, b);
            }

            _isRenderDataDirty = false;
            _lastCollectedScene = currentScene;
        }

        private void CollectRenderablesFromScene(Scene scene)
        {
            CollectPassCount++;
            _renderables.Clear();
            _collectOrder.Clear();
            SharedComparer.CollectOrder = _collectOrder;
            if (scene == null) return;

            // 递归主场景 + 全部后代子场景，合并收集所有节点的可渲染组件。
            // 合并进同一个 _renderables 后整体排序，保证 Layer.Order + Renderer + Order 跨场景正确叠绘。
            // 例如主场景 UI Layer Order=0 与子场景 UI Layer Order=100 会按顺序绘制。
            //
            // ★ 遍历顺序 = **节点树叠放次序**：父节点先于其子节点；同一节点的组件按组件顺序；
            //   兄弟节点按 (可渲染次序, 原兄弟下标) 升序递归 —— 即"靠后的兄弟（及其整棵子树）画在前面"，
            //   而子树始终待在父节点那一层的位置里（不会盖过父节点更靠前的兄弟）。
            //   收集序号同时作为排序比较器的第 4 键（取代原先无意义的对象引用哈希）。
            foreach (var sub in EnumerateScenesDepthFirst(scene))
                CollectOrdered(sub.Nodes.Root);
        }

        /// <summary>主场景 → 全部后代子场景（深度优先，与渲染收集顺序一致）。</summary>
        private static IEnumerable<Scene> EnumerateScenesDepthFirst(Scene scene)
        {
            if (scene == null) yield break;
            yield return scene;
            // 子场景集合是内部字段，用公开枚举 API 更稳妥
            foreach (var sub in scene.SubScenes)
                foreach (var nested in EnumerateScenesDepthFirst(sub))
                    yield return nested;
        }

        /// <summary>按"节点树叠放次序"前序收集：自身组件 → 兄弟按(次序,下标)升序递归。</summary>
        private void CollectOrdered(Node node)
        {
            if (node == null) return;

            // ===== 池化 / 销毁 / 禁用节点防御过滤 =====
            // ① 节点已被 Dispose（ClearAllIdle 走 Dispose 但还没从 Children 摘掉）
            //   → 节点子树 Components 已经 Clear()，再取 Components 会空引用。
            // ② Enabled=false（OnReturnedToPool 已把节点禁用、IRenderable.Visible 没关）
            //   → 也跳过，避免视觉残留的最后保险。
            bool usable = !node.IsNodeDisposed && node.Enabled;

            if (usable)
            {
                // ★ 节点自身也可以是渲染项（CanvasNode 这类"节点即渲染参与者"的功能节点）：
                //   语义上节点先于其组件入列 —— 宿主先于内容，与"父节点先于子节点"的叠放次序一致。
                //   判定与组件同口径：仅 Visible 的渲染项入列；禁用/已释放节点由 usable 统一拦截。
                if (node is IRenderable<IRenderer> nodeRenderable && nodeRenderable.Visible)
                {
                    _collectOrder[nodeRenderable] = _renderables.Count;
                    _renderables.Add(nodeRenderable);
                }

                foreach (var comp in node.Components)
                {
                    if (comp == null) continue;
                    if (comp is Component c && !c.Enabled) continue;
                    if (comp is IRenderable<IRenderer> renderable && renderable.Visible)
                        _collectOrder[renderable] = _renderables.Count;   // 收集序号 = 前序叠放次序
                    if (comp is IRenderable<IRenderer> r2 && r2.Visible)
                        _renderables.Add(r2);
                }
            }

            // 子节点：按 (节点叠放次序, 原下标) 升序 —— 次序 = 该节点可渲染组件的层内排序值（无则 0）
            var children = node.Children;
            if (children == null || children.Count == 0) return;
            if (children.Count == 1)
            {
                CollectOrdered(children[0]);
                return;
            }
            var ordered = new List<(Node Node, int Order, int Index)>(children.Count);
            for (int i = 0; i < children.Count; i++)
                ordered.Add((children[i], EffectiveNodeOrder(children[i]), i));
            ordered.Sort(static (a, b) =>
            {
                int c = a.Order.CompareTo(b.Order);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });
            foreach (var (child, _, _) in ordered) CollectOrdered(child);
        }

        /// <summary>节点的叠放次序 = 其可见可渲染项（节点自身 + 组件）的最大 <see cref="IRenderable{T}.Order"/>（无则 0）。</summary>
        private static int EffectiveNodeOrder(Node node)
        {
            int order = 0;
            bool any = false;
            // 节点自身若是渲染项，同样参与叠放次序（与 CollectOrdered 的收集口径一致）
            if (node is IRenderable<IRenderer> self && self.Visible)
            {
                order = self.Order;
                any = true;
            }
            foreach (var comp in node.Components)
            {
                if (comp is IRenderable<IRenderer> r && r.Visible)
                {
                    if (!any) { order = r.Order; any = true; }
                    else if (r.Order > order) order = r.Order;
                }
            }
            return order;
        }


        /// <summary>标记渲染数据为脏：下一帧重新收集场景可渲染对象并排序分桶。</summary>
        public void Invalidate() => _isRenderDataDirty = true;

        /// <summary>诊断：已收集的渲染项数量（含<b>节点级</b>渲染项，如 <c>CanvasNode</c>）。</summary>
        public int CollectedRenderableCount => _renderables.Count;

        /// <summary>
        /// 诊断：当前已收集的渲染项（只读快照）。
        /// <para>
        /// 用途：验证"渲染器画的节点"与"编辑器选中的节点"是不是<b>同一个实例</b> ——
        /// 场景重建后若收集表里还留着旧实例，两者属性（尤其 <c>CanvasNode.Mode</c> / Transform）会不一致，
        /// 表现为"面板显示 World、画面却按 Screen 画"这类错位。
        /// </para>
        /// </summary>
        public IReadOnlyList<IRenderable<IRenderer>> CollectedRenderables => _renderables;

        /// <summary>
        /// 诊断：场景重收集（<see cref="CollectRenderablesFromScene"/>）累计次数。
        /// 稳态下它必须**停止增长**；若随帧数线性增长，说明有人每帧 <see cref="Invalidate"/>。
        /// </summary>
        public int CollectPassCount { get; private set; }

        /// <summary>
        /// 诊断：当前渲染分组摘要（<c>层名:数量(Order)</c>）。独立运行排查"画面全黑/缺层"时
        /// 唯一能看到"到底收集到了什么、按什么顺序合成"的出口（--probe 打印）。
        /// </summary>
        public string DebugGroupSummary()
        {
            if (_groups.Count == 0) return "(empty)";
            var sb = new System.Text.StringBuilder();
            foreach (IGrouping<RenderLayer, IRenderable<IRenderer>> group in _groups)
                sb.Append(group.Key.Name).Append(':').Append(group.Count())
                    .Append("(o").Append(group.Key.Order).Append(')').Append(' ');
            return sb.ToString().TrimEnd();
        }

        /// <summary>释放渲染器与双缓冲渲染目标。</summary>
        /// <param name="disposing">是否释放托管资源。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var renderer in Renderers)
                {
                    if (renderer is IDisposable d)
                    {
                        d.Dispose();
                    }
                }
                _renderTargetA?.Dispose();
                _renderTargetB?.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>触发 <see cref="Rendered"/>。</summary>
        protected void OnRendered(object sender, Core.RenderManagerEventArgs e) => Rendered?.Invoke(sender, e);
    }
}
