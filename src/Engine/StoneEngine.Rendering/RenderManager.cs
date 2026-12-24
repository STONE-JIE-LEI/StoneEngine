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
        // 阶段 5：可渲染项的世界 Y（收集期登记；启用 Y 排序时逐帧刷新，保证物体移动后排序立即跟随）。
        private readonly Dictionary<IRenderable<IRenderer>, float> _worldY = new();
        /// <summary>本帧收集结果里是否存在「可见 + 开启 Y 排序」的层。false ⇒ 排序只在脏时重算（历史行为）。</summary>
        private bool _hasYSortLayer;
        private readonly List<LayerBucket> _bucketList = new(capacity: 16);
        // —— 每帧暂存列表（跨帧复用，避免 Draw 内 new List / LINQ ToList 造成的逐帧 GC 分配）——
        private readonly List<IGrouping<RenderLayer, IRenderable<IRenderer>>> _chainGroupsScratch = new();
        private readonly List<IGrouping<RenderLayer, IRenderable<IRenderer>>> _postGroupsScratch = new();
        private readonly List<IGrouping<RenderLayer, IRenderable<IRenderer>>> _perCameraGroupsScratch = new();
        private readonly List<IGrouping<RenderLayer, IRenderable<IRenderer>>> _fullscreenGroupsScratch = new();
        private readonly List<IRenderable<IRenderer>> _batchScratch = new();
        /// <summary>相机栈合成用 SpriteBatch（跨帧复用；设备变化时重建；Dispose 释放）。</summary>
        private SpriteBatch? _compositeBatch;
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

            /// <summary>阶段 5：各可渲染项的世界 Y（收集/刷新期填）；仅 Y 排序层参与比较。</summary>
            internal Dictionary<IRenderable<IRenderer>, float>? WorldY;

            // ★ 比较规则**只有一份**：转调公开纯函数 CompareRenderablesForSort。
            //   这样回归/自检可以对着生产同源函数断言，不会出现"测试绿、实机红"的分叉。
            public int Compare(IRenderable<IRenderer>? x, IRenderable<IRenderer>? y)
                => CompareRenderablesForSort(x, y, WorldY, CollectOrder);
        }

        /// <summary>
        /// 渲染排序比较器（纯函数形态，生产排序与回归断言共用）。
        /// <para>
        /// 键序：<c>Layer.Order</c>（层序）→ <c>Order</c>（层内显式次序）→
        /// <b>[Y 排序启用时] 世界 Y</b> → 渲染器类型指纹 → 收集前序。
        /// </para>
        /// <para>
        /// ★ Y 键的生效条件（三者同时满足）：同一层实例、该层 <see cref="RenderLayer.YSortEnabled"/>、
        /// 两侧都已在 <paramref name="worldY"/> 里登记。任一不满足即回落原键序
        /// ⇒ 未开启 Y 排序的工程与历史逐项一致（默认关闭，零行为变化）。
        /// </para>
        /// <para>
        /// ★ 方向：Y <b>小的先画</b>（屏幕靠上 = 远），Y 大的后画（靠下 = 近，盖在上面）。
        /// 这是 2.5D 俯视的通行约定；若某天需要反向，必须做成显式开关而不是改这里的符号。
        /// </para>
        /// </summary>
        public static int CompareRenderablesForSort(
            IRenderable<IRenderer>? x, IRenderable<IRenderer>? y,
            IReadOnlyDictionary<IRenderable<IRenderer>, float>? worldY = null,
            IReadOnlyDictionary<IRenderable<IRenderer>, int>? collectOrder = null)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;

            int c = x.Layer.Order.CompareTo(y.Layer.Order);
            if (c != 0) return c;
            // 关键修复（历史）：Order（层内绘制顺序）必须优先于渲染器类型。
            // 原先先按 Renderer 类型哈希分组，导致不同渲染器（如 Sprite vs Text）的
            // 相对顺序由 Type.GetHashCode() 决定——而该哈希受 ASLR 影响在每次运行/
            // Debug-Release 间不稳定，可能出现 Text 先绘制、不透明 Sprite 后绘制覆盖文字的情况。
            // 改为先按 Order 排序后，用户显式设置的 Order（卡牌框 Order=200 < 文字 Order=202）
            // 才能正确保证"先画卡面、再画文字"的叠放关系。
            c = x.Order.CompareTo(y.Order);
            if (c != 0) return c;

            // ★ 阶段 5：Y 排序键（层内 Order 相等时才轮到它）。
            if (worldY != null
                && ReferenceEquals(x.Layer, y.Layer) && x.Layer.YSortEnabled
                && worldY.TryGetValue(x, out float wx) && worldY.TryGetValue(y, out float wy))
            {
                c = wx.CompareTo(wy);
                if (c != 0) return c;
            }

            int rhx = x.GetMatchRendererType().GetHashCode();
            int rhy = y.GetMatchRendererType().GetHashCode();
            c = rhx.CompareTo(rhy);
            if (c != 0) return c;
            // ★ 第 4 键 = **节点树前序序号**（同一节点的多个组件按组件顺序）：
            //   取代原先的"对象引用哈希"。理由：哈希只保证排序确定，结果对人毫无意义
            //   （同层同类型多个 Sprite 的 Order 默认都是 0 时，谁盖谁完全看哈希）；
            //   而按节点树前序（兄弟按 Order 升序递归）得到的次序，正好就是用户在层级面板里
            //   看到的叠放关系，并且**子节点永远待在父节点的槽位内**（不会盖过父节点更靠前的兄弟）。
            if (collectOrder != null
                && collectOrder.TryGetValue(x, out int ox) && collectOrder.TryGetValue(y, out int oy))
                return ox.CompareTo(oy);
            // 兜底（理论上收集期一定填过）：对象引用哈希，至少保证确定
            return RuntimeHelpers.GetHashCode(x).CompareTo(RuntimeHelpers.GetHashCode(y));
        }

        private static readonly RenderableOrderComparer SharedComparer = new();
        private List<IGrouping<RenderLayer, IRenderable<IRenderer>>> _groups = new();
        private bool _isRenderDataDirty = true;

        /// <summary>
        /// 诊断：>0 时在 Draw 里逐层打印输入/输出/直画屏幕（打印该帧数后自减到 0）。
        /// 独立运行排查"画面全黑但图层收集正常"用（<c>--probe</c> 会自动打开）。
        /// </summary>
        public static int GeometryDebugFrames;

        /// <summary>诊断：>0 时逐帧打印呈现链路（PresentTarget / presentRect / viewport）。</summary>
        public static int PresentDiagFrames;

        private static int _presentDiagIndex;

        /// <summary>上次重收集时所在的活动场景。若与当前活动场景不同，即便 dirty 标志未置位也要强制重收集（场景切换修复）。</summary>
        private Scene? _lastCollectedScene;

        // 双缓冲渲染目标
        private RenderTarget2D _renderTargetA;
        private RenderTarget2D _renderTargetB;
        private bool _useTargetA = true; // 当前写入的目标

        // 阶段 3 相机栈：每台相机的场景结果先画到独立合成 RT，再按顺序叠到 _cameraComposite。
        // 仅在有相机参与栈时按需创建 —— 单相机路径不分配、行为与旧版完全一致。
        private RenderTarget2D _cameraComposite;

        // ★ 阶段 4：RT 的深度/模板格式是启动期决策，但编辑器设置面板可在运行期改 StencilEnabled。
        //   EnsureRenderTarget 原本只按尺寸判重建，改档位不会生效；这里记下上次建 RT 时的档位，
        //   变化时一次性丢弃 A/B/相机栈合成 RT，下一帧按新档位重建（默认 false ⇒ 首次不触发）。
        private bool _rtStencilEnabled;

        /// <summary>诊断：最近一帧实际参与相机栈的相机数（0 = 走原单相机链）。自检据此断言未误启用栈。</summary>
        public int LastStackCameraCount { get; private set; }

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

        /// <summary>
        /// 最近一次 Draw 使用的<b>世界层离屏 RT 尺寸</b>（task-20 渲染分辨率诊断/自检；与 A/B/CameraComposite 实际宽高一致）。
        /// 由 <see cref="EngineGame.GetRenderResolutionFor"/> 按 Native/Scale/FixedHeight 配置计算；UI 表面尺寸不受影响。
        /// </summary>
        public Size2 LastWorldRenderResolution { get; private set; }

        /// <summary>
        /// 本帧刚刚 blit 到呈现表面的世界纹理（<c>null</c> = 本帧没有世界内容）。
        /// <para>
        /// 呈现后叠加层（UI）以它为 <see cref="IRenderInfo.InputTexture"/>：Player 路径下
        /// <see cref="UIRenderer"/> 需要把前层画面合成进自己的离屏 RT（圆角控件的 RT 隔离前提），
        /// 拿不到就会"UI 之外全黑"。
        /// </para>
        /// </summary>
        private Texture2D? _lastPresentedTexture;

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
        /// <summary>
        /// 计算并写入本帧的<b>呈现矩形</b>与<b>相机呈现变换</b>（设计空间 → 呈现表面像素）。
        /// <para>
        /// ★ 为什么要独立成方法且<b>每帧</b>都调：编辑器是"按需重绘"的，一幅画面可能在
        ///   PresentTarget 还没建立时先画了一帧（那时 presentRect 按窗口算），随后面板才把视口 RT
        ///   挂上 PresentTarget；如果这之后没有新的绘制（用户不动鼠标），相机里留着的仍是
        ///   <b>窗口尺寸</b>的呈现变换，而视口里显示的是 RT 里的画面 ⇒
        ///   叠加层（相机取景框/网格/Gizmo）会比实际画面放大"窗口÷RT"倍。
        ///   实测症状：1280×720 设计、窗口 1439×818、视口 RT 1423×726 时，取景框按 1.124 缩放画，
        ///   而世界按 1.112 缩放进 RT —— 用户看到的就是"视锥比实际大好几倍"。
        /// </para>
        /// <para>
        /// 唯一真源：<see cref="PresentRectInTarget"/>。绘制链与叠加层都用它导出的同一个变换。
        /// </para>
        /// </summary>
        /// <returns>本帧的呈现矩形（目标局部像素）。</returns>
        public Rectangle RefreshPresentRect()
        {
            Rectangle presentRect;
            if (PresentTarget != null)
            {
                if (_engineGame.CameraBoundsOverride is Size2 freeOv && freeOv.Width > 0 && freeOv.Height > 0)
                {
                    // 编辑器自由比例视口（opt-in）：世界按视口 RT 像素空间渲染（1 单位=1 像素@zoom1），
                    // 无信箱直接铺满呈现目标；改变面板大小只改变可视范围，不改变场景缩放。
                    presentRect = new Rectangle(0, 0, PresentTarget.Width, PresentTarget.Height);
                }
                else
                {
                    // 视口化：世界信箱/拉伸进视口 RT。
                    presentRect = FitVirtualResolutionInto(PresentTarget.Width, PresentTarget.Height);
                }
            }
            else
            {
                // 直画后备缓冲：按引擎设置的适配视口（CalculateViewport 的结果）。
                presentRect = new Rectangle(
                    GraphicsDevice.Viewport.X, GraphicsDevice.Viewport.Y,
                    GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            }

            PresentRectInTarget = presentRect;

            // 把设计空间→窗口的呈现变换写入**当前活跃相机**，使
            // WindowToWorld(鼠标窗口坐标) 与 DebugDraw/叠加层 的 World→Screen 都能正确逆推。
            // ★ 分母必须是设计分辨率（不是 RT 尺寸）：presentRect 是「设计空间 → 呈现表面像素」的映射，
            //   误用 RT 尺寸会让 RenderScale≠1 时鼠标拾取整体偏移。
            if (_engineGame.Scenes?.ActiveCamera is Camera2D cam2d)
            {
                if (PresentTarget != null && _engineGame.CameraBoundsOverride is Size2 freeOv2
                    && freeOv2.Width > 0 && freeOv2.Height > 0)
                {
                    // 自由比例视口空间 == 视口 RT 像素：呈现变换恒等（1:1），相机 Bounds 同为该尺寸。
                    ApplyPresentTransform(cam2d, presentRect, freeOv2);
                }
                else
                {
                    ApplyPresentTransform(cam2d, presentRect, _engineGame.VirtualResolution);
                }
            }
            
            return presentRect;
        }

        /// <summary>
        /// 把"设计空间 → 呈现表面"的变换写入<b>指定相机</b>（供编辑器给非活跃相机也写一份）。
        /// <para>
        /// ★ 为什么需要：只有活跃相机每帧被刷新。编辑器里"独立取景"后活跃相机是自由相机，
        ///   而主相机仍会被取景框/拾取等代码用 <c>WorldToScreen</c> 换算 —— 它若停留在旧变换
        ///   （典型是首帧窗口尺度），取景框就会按错误比例画出来，且"改一下缩放"才恢复。
        /// </para>
        /// </summary>
        public static void ApplyPresentTransform(ICamera2D? camera, Rectangle presentRect, Size2 designRes)
        {
            if (camera is not Camera2D cam2d) return;
            float sx = designRes.Width > 0 ? presentRect.Width / (float)designRes.Width : 1f;
            float sy = designRes.Height > 0 ? presentRect.Height / (float)designRes.Height : 1f;
            cam2d.SetPresentTransform(sx, sy, presentRect.X, presentRect.Y);
        }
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
            // 物理/渲染插值作用域（opt-in，默认关）：仅 Draw 期间 Transform 世界矩阵按 α 插值；
            // finally 保证异常时也恢复逻辑读取口径（绝不把插值状态漏到 Update/脚本/Gizmo）。
            RenderInterpolation.BeginRenderFrame(_engineGame != null ? _engineGame.FixedStepAlpha : 0f);
            try
            {
                DrawCore(gameTime);
            }
            finally
            {
                RenderInterpolation.EndRenderFrame();
                LastDrawMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0
                             / System.Diagnostics.Stopwatch.Frequency;
            }
        }

        private void DrawCore(GameTime gameTime)
        {
            if (!Visible) return;

            // ====== 每帧开始：清零剔除统计计数器 ======
            FrustumCulling2D.Stats.ResetFrame();
            _lastPresentedTexture = null;

            base.Draw(gameTime);
            ICamera2D camera = _engineGame.Scenes.ActiveCamera;

            // ★ 呈现矩形 + 相机呈现变换：**每帧无条件刷新**（放在"有无可渲染组"判断之前）。
            //   它只依赖 PresentTarget 与 GraphicsDevice.Viewport，与场景内容无关；
            //   放在判断之后会漏掉"空场景/刚改完窗口的前几帧"，宿主读到的就是上一帧的旧矩形
            //   （Player 改后备缓冲后 UI/世界的缩放会滞后若干帧）。
            var presentRect = RefreshPresentRect();

            // ★ 无可渲染组时也要"交付"呈现目标：把目标清成场景清屏色 ——
            //   否则目标 RT 从未被写入，视口呈全黑（实测：PresentRectInTarget=0x0、RT 非黑 0%）。
            if (_groups == null || _groups.Count == 0)
            {
                if (PresentTarget != null)
                {
                    SetTarget(PresentTarget);
                    ClearTarget(_engineGame.Scenes.Current?.EffectiveScreenClearColor ?? Microsoft.Xna.Framework.Color.Black, PresentTarget);
                    SetTarget(null);
                }
                return;
            }

            // ★ 分区：PostPresent 层（当前只有 UI）退出图层链。
            //   旧行为是 UI 当普通层画进世界 RT，再由 blit 缩放一次 ⇒ 排版空间与绘制空间不一致
            //   （编辑器视口"控件分辨率和位置严重错位"的根因）。现在它单独在呈现后画。
            var chainGroups = _chainGroupsScratch;
            var postGroups = _postGroupsScratch;
            chainGroups.Clear();
            postGroups.Clear();
            foreach (var group in _groups)
            {
                if (group.Key.PostPresent) postGroups.Add(group);
                else chainGroups.Add(group);
            }

            // 诊断（可选）：逐帧打印呈现链路，定位"presentRect 用了窗口尺寸"这类问题。
            if (PresentDiagFrames > 0)
            {
                PresentDiagFrames--;
                Console.WriteLine($"[RMPresent] frame#{_presentDiagIndex++} PresentTarget=" +
                                  $"{(PresentTarget == null ? "null" : PresentTarget.Width + "x" + PresentTarget.Height)} " +
                                  $"presentRect={presentRect} viewport={GraphicsDevice.Viewport.Bounds} " +
                                  $"VR={_engineGame.VirtualResolution.Width}x{_engineGame.VirtualResolution.Height} adapter={_engineGame.AdapterMode}");
            }

            // 渲染目标尺寸 = 渲染分辨率（task-20）：按 RenderingSettings 的 Native/Scale/FixedHeight 配置，
            // 由 EngineGame.GetRenderResolutionFor 计算（规则见 RenderResolutionMath）。
            // ★ 渲染分辨率只改世界层 RT 的采样密度：投影矩阵仍把设计空间铺满 RT 视口，相机视野/UI 布局不动；
            //   Native=表面尺寸；Scale=表面×比例；FixedHeight=固定高度（宽度按表面宽高比推导）。
            var renderRes = _engineGame.RenderResolution;
            if (PresentTarget != null && _engineGame.CameraBoundsOverride is Size2 freeSpace
                && freeSpace.Width > 0 && freeSpace.Height > 0)
            {
                // 编辑器自由比例视口：世界 RT 以 PresentTarget 表面尺寸套用同一套渲染分辨率配置
                // （Native=视口 RT 尺寸；Scale=视口×比例；FixedHeight=固定高、宽按视口比例推导）。
                renderRes = _engineGame.GetRenderResolutionFor(
                    new Size2(PresentTarget.Width, PresentTarget.Height));
            }
            LastWorldRenderResolution = renderRes;
            int width = renderRes.Width;
            int height = renderRes.Height;

            // 确保渲染目标尺寸正确
            EnsureRenderTarget(ref _renderTargetA, width, height);
            EnsureRenderTarget(ref _renderTargetB, width, height);

            // ====== 阶段 3：相机栈分派 ======
            // 有相机显式参与栈时走段 A（每相机）+ 段 B（全屏层）；否则走原单相机链（行为不变）。
            if (chainGroups.Count == 0)
            {
                // 场景里只有 PostPresent 层（例如只有一个 UIDesktop）：没有世界要画，
                // 呈现表面仍需按场景清屏色清一次，UI 随后 1:1 叠加。
                ClearPresentSurface();
            }
            else
            {
                var stackCameras = _engineGame.Scenes.EnumerateStackCameras();
                LastStackCameraCount = stackCameras.Count;
                if (stackCameras.Count > 0)
                {
                    DrawCoreCameraStack(gameTime, stackCameras, chainGroups, presentRect, width, height);
                }
                else
                {
                    // 当前输入纹理（第一个图层的输入为 null）
                    RenderTarget2D inputTexture = RenderLayerChain(gameTime, chainGroups, camera,
                        presentRect, frameStartIndex: 0, out _);

                    // 如果最后一层仍然输出到纹理，则需要将最终纹理 blit 到屏幕
                    if (inputTexture != null)
                    {
                        BlitToScreen(inputTexture, presentRect);
                    }
                }
            }

            // ★ 呈现后叠加（2026-12-12 结构改造）：UI 层不再是图层链的一环，而是在世界已经
            //   blit 到呈现表面<b>之后</b>直接画在同一表面上 ⇒ UI 坐标空间 == 呈现表面像素，1:1 不缩放。
            //   次序因此固定为「世界 → UI → 叠加层」：下面的 OnRendered 里编辑器才画网格/Gizmo/选中框。
            DrawPostPresentLayers(gameTime, postGroups);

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
                SetTarget(null);
        }

        /// <summary>
        /// 渲染一段图层链（阶段 3 抽取自原 DrawCore 循环）：逐层 ping-pong，返回最终纹理。
        /// <para>单相机路径一次调用处理全部层；相机栈路径每台相机调用一次（只传 PerCamera 层）。</para>
        /// </summary>
        /// <param name="groups">本段要渲染的图层组（已按 Order 排序）。</param>
        /// <param name="camera">本段使用的相机。</param>
        /// <param name="frameStartIndex">本段首层写入 RenderInfo 的帧序号。</param>
        /// <param name="renderedToScreen">本段是否曾直接绘制到屏幕（供调用方决定是否还需 blit）。</param>
        private RenderTarget2D RenderLayerChain(GameTime gameTime,
            IReadOnlyList<IGrouping<RenderLayer, IRenderable<IRenderer>>> groups,
            ICamera2D camera, Rectangle presentRect, int frameStartIndex, out bool renderedToScreen,
            Texture2D initialInput = null, bool allowDirectScreen = true)
        {
            renderedToScreen = false;
            // ★ 输入是通用纹理：单相机路径首层为 null；相机栈段 B 的首层输入是 _cameraComposite（RT）。
            //   不要在这里 as RenderTarget2D 丢掉非 RT 输入 —— 渲染器只认 Texture2D。
            Texture2D inputTexture = initialInput;
            _useTargetA = true;
            // ★ 阶段 5-2：视图矩阵**逐层**计算（视差层与普通层的视图不同），投影矩阵全场一致。
            Matrix projection = camera?.GetProjectionMatrix() ?? Matrix.Identity;

            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                var layer = group.Key;

                // ★ 层遮罩：本相机的 CullingMask 与该层 MaskBit 按位与为 0 则跳过（全屏层 MaskBit=0 不参与过滤）
                if (!CameraAcceptsLayer(camera, layer))
                    continue;

                // 决定是否直接输出到屏幕。
                // ★ 相机栈段 A/段 B 必须 allowDirectScreen=false：每段都要交回 RT 供合成/最终一次 Blit，
                //   否则每台相机都抢着画后备缓冲（最后一台覆盖前面，且段 B 拿不到合成纹理）。
                bool isLastLayer = (i == groups.Count - 1);
                bool renderToScreen = isLastLayer && !layer.OutputToTexture
                                      && PresentTarget == null && allowDirectScreen;

                if (renderToScreen && inputTexture != null)
                    BlitToScreen(inputTexture, presentRect);

                RenderTarget2D outputTarget = renderToScreen ? null : GetCurrentOutputTarget();
                // ★ 阶段 5-2：本层视图矩阵（普通层 = 相机视图；视差层 = 相机视图左侧乘世界平移）。
                //   渲染器一律读 input.ViewMatrix ⇒ 视差、相机栈、单相机三种路径共用同一份变换来源。
                Matrix view = ComputeLayerViewMatrix(camera, layer.ParallaxFactor);
                var renderInfo = new RenderInfo(GraphicsDevice, inputTexture, outputTarget, camera,
                    view, projection, frameStartIndex);

                if (GeometryDebugFrames > 0)
                    DebugLog.Info($"[RMDraw] {layer.Name} count={System.Linq.Enumerable.Count(group)} " +
                                  $"input={(inputTexture == null ? "-" : inputTexture.Width + "x" + inputTexture.Height)} " +
                                  $"out={(outputTarget == null ? "backbuffer" : outputTarget.Width + "x" + outputTarget.Height)} " +
                                  $"toScreen={renderToScreen}");

                SetTarget(outputTarget);
                if (outputTarget != null)
                    ClearTarget(_engineGame.Scenes.Current?.EffectiveScreenClearColor ?? Color.Black, outputTarget);

                var finalInfo = RenderGroup(group, gameTime, renderInfo);

                if (renderToScreen)
                {
                    inputTexture = null;
                    renderedToScreen = true;
                }
                else
                {
                    // 注意：同一图层有多个批次（例如 SkeletonRenderer + SpriteRenderer）时，RenderGroup 会在层内
                    // ping-pong 到另一个 RT；此时最终输出是**当前** target，而不是进入本层时捕获的 outputTarget。
                    // 若仍拿初始 outputTarget 比较，会把“本层自己写的 RT”误判成没写 → 误报 RT 自我采样并多切一次。
                    // 以 RenderGroup 返回后的当前 target 为准：两者相等=本层写了 RT；不相等=透传/未写。
                    bool wroteOwnTarget = ReferenceEquals(finalInfo?.OutputTarget, GetCurrentOutputTarget());
                    inputTexture = finalInfo?.OutputTarget ?? outputTarget;
                    if (wroteOwnTarget) _useTargetA = !_useTargetA;

                    if (inputTexture != null && ReferenceEquals(GetCurrentOutputTarget(), inputTexture))
                    {
                        _useTargetA = !_useTargetA;
                        DebugLog.Warn($"[RenderManager] 检测到 RT 自我采样（{layer.Name} 之后 input==下一层输出），" +
                                      "已自动切换双缓冲。通常是某个渲染器透传时未写本层 RT。");
                    }
                }
            }
            // 链尾必须是 RT（渲染器输出或 GetCurrentOutputTarget）；若整段被层遮罩全部跳过，
            // 则回传 initialInput 中的 RT（非 RT 输入返回 null，调用方按“无结果”处理）。
            return inputTexture as RenderTarget2D;
        }

        /// <summary>阶段 3 相机栈主流程：段 A 逐相机渲染 PerCamera 层并合成，段 B 画一次全屏层。</summary>
        private void DrawCoreCameraStack(GameTime gameTime, IReadOnlyList<ICamera2D> cameras,
            IReadOnlyList<IGrouping<RenderLayer, IRenderable<IRenderer>>> groups,
            Rectangle presentRect, int width, int height)
        {
            // 合成目标：持有相机栈的累积结果（与双缓冲分离，避免与逐相机 A/B 撞车）
            EnsureRenderTarget(ref _cameraComposite, width, height);
            SetTarget(_cameraComposite);
            ClearTarget(Color.Transparent, _cameraComposite);

            // 分段只算一次：段 A 的层集合对所有相机相同，段 B 只画一次。
            // ★ 暂存列表跨帧复用（旧实现 Where().ToList() 每帧分配两个 List）。
            var perCameraGroups = _perCameraGroupsScratch;
            var fullscreenGroups = _fullscreenGroupsScratch;
            perCameraGroups.Clear();
            fullscreenGroups.Clear();
            foreach (var g in groups)
            {
                if (g.Key.PerCamera) perCameraGroups.Add(g);
                else fullscreenGroups.Add(g);
            }

            int frameIndex = 0;
            // ★ 独立 SpriteBatch 跨帧复用（旧实现每帧 new SpriteBatch → 每帧重新分配 GPU 顶点缓冲）；
            //   不与渲染器共用的 _spriteBatch 混用，避免把渲染器残留的 Begin/End 状态带进合成阶段。
            //   Begin/End 用 try/finally 严格配对：异常时不会把"已 Begin 未 End"的状态留给下一帧。
            SpriteBatch compositeBatch = EnsureCompositeBatch();
            foreach (var camera in cameras)
            {
                // 段 A：本相机只画 PerCamera 层（层遮罩在 RenderLayerChain 内按本相机过滤）。
                // ★ allowDirectScreen=false：结果必须交回 RT 才能合成，禁止抢画后备缓冲。
                var cameraResult = RenderLayerChain(gameTime, perCameraGroups, camera,
                    presentRect, frameStartIndex: frameIndex++, out bool drewToScreen,
                    allowDirectScreen: false);

                if (cameraResult == null || drewToScreen) continue;

                // 合成到累积目标：Override=Opaque 覆盖，Additive=加法叠加。
                SetTarget(_cameraComposite);
                compositeBatch.Begin(SpriteSortMode.Deferred,
                    camera.StackBlend == CameraStackBlendMode.Additive ? BlendState.Additive : BlendState.Opaque,
                    SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                try
                {
                    compositeBatch.Draw(cameraResult, _cameraComposite.Bounds, Color.White);
                }
                finally
                {
                    compositeBatch.End();
                }
            }

            // 段 B：全屏层（PerCamera=false）以相机栈合成结果为输入，只画一次。
            // ★ 同样 allowDirectScreen=false：最后统一由本方法 BlitToScreen。
            RenderTarget2D final = _cameraComposite;
            if (fullscreenGroups.Count > 0)
            {
                ICamera2D fullscreenCamera = _engineGame.Scenes.ActiveCamera ?? cameras[0];
                final = RenderLayerChain(gameTime, fullscreenGroups, fullscreenCamera,
                    presentRect, frameStartIndex: frameIndex, out _,
                    initialInput: _cameraComposite, allowDirectScreen: false);
            }

            SetTarget(null);
            if (final != null) BlitToScreen(final, presentRect);
        }

        /// <summary>
        /// 阶段 5-2：计算某图层在本帧使用的<b>视图矩阵</b>（视差的核心，纯函数，回归可直接断言）。
        /// <para>
        /// 推导（MonoGame 行向量约定：<c>Vector2.Transform(v, M) = v * M</c>，<c>A*B</c> 先 A 后 B）：
        /// 普通层屏幕坐标 <c>S = W − camPos</c>。视差系数 <c>p</c> 定义为"本层跟随相机的比例"，
        /// 即希望 <c>S = W − p·camPos</c>。把世界内容先平移 <c>(1−p)·camPos</c> 再走原视图矩阵即可：
        /// <c>(W + (1−p)camPos) − camPos = W − p·camPos</c> ✓。
        /// 故 <c>View = T((1−p)·camPos) × cameraView</c>（左侧乘 = 在世界空间先平移）。
        /// </para>
        /// <para>
        /// 校验：<c>p=(1,1)</c> ⇒ 平移 0 ⇒ 与历史逐字节一致（默认关闭）；<c>p=(0,0)</c> ⇒ 内容钉在相机上；
        /// <c>p=(0.5,0.5)</c> ⇒ 半速滚动（远景）。
        /// </para>
        /// <para>
        /// ★ 为什么不右乘（相机局部空间平移）：右乘会让平移量随 zoom 缩放、随 rotation 旋转，
        ///   远景层在缩放时会抖动；左乘的语义是"世界整体挪一段"，与美术对视差的预期一致。
        ///   ！限制：相机<b>旋转</b>时本方法不做补偿（见 <see cref="RenderLayer.ParallaxFactor"/> 的限制说明）。
        /// </para>
        /// </summary>
        /// <param name="camera">本帧相机（null ⇒ 单位矩阵，与历史行为一致）。</param>
        /// <param name="parallaxFactor">本层视差系数（(1,1) = 普通层）。</param>
        public static Matrix ComputeLayerViewMatrix(ICamera2D? camera, Vector2 parallaxFactor)
        {
            if (camera == null) return Matrix.Identity;
            Matrix view = camera.GetViewMatrix();
            if (parallaxFactor.X == 1f && parallaxFactor.Y == 1f) return view;   // 快速路径：普通层不做任何额外运算
            Vector2 shift = (Vector2.One - parallaxFactor) * camera.Position;
            return Matrix.CreateTranslation(shift.X, shift.Y, 0f) * view;
        }

        /// <summary>
        /// 阶段 5-2：视差层的<b>剔除换算</b>（纯函数）。把"视差层里的世界坐标"折算成
        /// "基础相机视角下等价的世界坐标"，供 <see cref="FrustumCulling2D"/> 用同一套视锥判定：
        /// 由 <c>S = W − p·camPos</c> 与基础相机的 <c>S = W' − camPos</c> 相等解出
        /// <c>W' = W + (1−p)·camPos</c> ⇒ 与视图矩阵用的是同一个平移量，两条路径不可能分叉。
        /// </summary>
        public static Vector2 ToParallaxCullSpace(Vector2 worldPosition, Vector2 parallaxFactor, ICamera2D? camera)
        {
            if (camera == null) return worldPosition;
            if (parallaxFactor.X == 1f && parallaxFactor.Y == 1f) return worldPosition;
            return worldPosition + (Vector2.One - parallaxFactor) * camera.Position;
        }

        private RenderTarget2D GetCurrentOutputTarget()
        {
            return _useTargetA ? _renderTargetA : _renderTargetB;
        }

        /// <summary>取得相机栈合成用 SpriteBatch（懒创建 / 跨帧复用；GraphicsDevice 变化时重建）。</summary>
        private SpriteBatch EnsureCompositeBatch()
        {
            if (_compositeBatch == null || !ReferenceEquals(_compositeBatch.GraphicsDevice, GraphicsDevice))
            {
                _compositeBatch?.Dispose();
                _compositeBatch = new SpriteBatch(GraphicsDevice);
            }
            return _compositeBatch;
        }

        /// <summary>
        /// 阶段 4：切换渲染目标后重设裁剪矩形。MonoGame 的 SetRenderTarget 会把 ScissorRectangle
        /// 重置为整个目标；没有活跃 ScissorScope 时是纯零开销判断。
        /// </summary>
        private void SetTarget(RenderTarget2D target)
        {
            GraphicsDevice.SetRenderTarget(target);
            if (StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.ScissorDepth > 0
                && StoneEngine.Rendering.Compositing.RenderScissorScope.ActiveRectangle is Microsoft.Xna.Framework.Rectangle r)
            {
                Viewport vp = GraphicsDevice.Viewport;
                int x = Math.Clamp(r.X, 0, vp.Width);
                int y = Math.Clamp(r.Y, 0, vp.Height);
                GraphicsDevice.ScissorRectangle = new Microsoft.Xna.Framework.Rectangle(
                    x, y,
                    Math.Clamp(r.Width, 0, vp.Width - x),
                    Math.Clamp(r.Height, 0, vp.Height - y));
                GraphicsDevice.RasterizerState = StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.ScissorRasterizerState;
            }
        }

        /// <summary>
        /// 阶段 4：清屏时按目标实际格式决定是否同时清模板位。降级到 Depth24 的目标不会收到 Stencil 清理，
        /// 因此低端点设备不会因 ClearOptions.Stencil 抛异常。
        /// </summary>
        private void ClearTarget(Microsoft.Xna.Framework.Color color, RenderTarget2D target)
        {
            if (target != null && target.DepthStencilFormat == DepthFormat.Depth24Stencil8)
                GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, color, 1f, 0);
            else
                GraphicsDevice.Clear(color);
        }

        /// <summary>
        /// 把设计分辨率 RT 缩放进窗口：重置视口为整块后备缓冲（覆盖引擎设置的信箱子视口），
        /// 用绝对坐标把纹理绘制到 <paramref name="presentRect"/>（引擎算出的信箱/适配子视口）。
        /// 黑边由 <see cref="EngineGame.Draw"/> 预先清好（整块黑 + 子区域清屏色），此处不再清屏以免擦掉黑边。
        /// </summary>
        /// <param name="texture">设计分辨率渲染目标。</param>
        /// <param name="presentRect">窗口内目标矩形（绝对 BackBuffer 坐标，已含信箱居中偏移）。</param>
        private void BlitToScreen(Texture2D texture, Rectangle presentRect)
        {
            _lastPresentedTexture = texture;
            SetTarget(PresentTarget); // null = 后备缓冲（原行为）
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
                ClearTarget(Microsoft.Xna.Framework.Color.Black, PresentTarget);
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
                SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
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

        /// <summary>
        /// 只有呈现后叠加层（没有世界层）时清一次呈现表面：UI 需要一层确定的底色，
        /// 否则 Player 路径下 UI 的圆角合成 RT 会把未初始化的旧内容带上来。
        /// </summary>
        private void ClearPresentSurface()
        {
            _lastPresentedTexture = null;
            if (PresentTarget == null) return;   // 后备缓冲由 EngineGame.Draw 每帧预清
            PresentRectInTarget = _engineGame.CameraBoundsOverride is Size2 freeOv && freeOv.Width > 0 && freeOv.Height > 0
                ? new Rectangle(0, 0, PresentTarget.Width, PresentTarget.Height)
                : FitVirtualResolutionInto(PresentTarget.Width, PresentTarget.Height);
            SetTarget(PresentTarget);
            GraphicsDevice.Viewport = new Viewport(0, 0, PresentTarget.Width, PresentTarget.Height);
            ClearTarget(_engineGame.Scenes.Current?.EffectiveScreenClearColor
                        ?? Microsoft.Xna.Framework.Color.Black, PresentTarget);
        }

        /// <summary>
        /// <b>呈现后叠加层</b>（<see cref="RenderLayer.PostPresent"/>，当前 = UI）：
        /// 世界已经 blit 到呈现表面（视口 RT / 后备缓冲）之后，把这些层<b>直接</b>画在同一表面上。
        /// <para>
        /// ★ 坐标空间 = 呈现表面像素（编辑器视口 RT 像素 / 窗口像素），<b>不经信箱缩放</b>：
        /// 这正是"UI 恒等于窗口像素、永不缩放"的落点。旧实现把 UI 画进世界 RT 再缩放一次，
        /// 于是"按表面像素排版、按设计空间绘制"⇒ 控件整体错位。
        /// </para>
        /// <para>调用点固定在 <see cref="Rendered"/> 之前 ⇒ 次序恒为「世界 → UI → 叠加层」。</para>
        /// </summary>
        private void DrawPostPresentLayers(GameTime gameTime,
            IReadOnlyList<IGrouping<RenderLayer, IRenderable<IRenderer>>> groups)
        {
            if (groups == null || groups.Count == 0) return;

            // 呈现表面：视口 RT（编辑器）或后备缓冲（Player）。Viewport 必须铺满整块表面，
            // 否则 UI 的 Scissor / 坐标会被世界信箱矩形裁剪（旧实现遗留的视口偏移）。
            SetTarget(PresentTarget);
            int vpW = PresentTarget?.Width ?? GraphicsDevice.PresentationParameters.BackBufferWidth;
            int vpH = PresentTarget?.Height ?? GraphicsDevice.PresentationParameters.BackBufferHeight;
            if (vpW < 1 || vpH < 1) return;
            GraphicsDevice.Viewport = new Viewport(0, 0, vpW, vpH);

            ICamera2D camera = _engineGame.Scenes.ActiveCamera;
            Matrix view = camera?.GetViewMatrix() ?? Matrix.Identity;
            Matrix projection = camera?.GetProjectionMatrix() ?? Matrix.Identity;

            int frameIndex = 0;
            foreach (var group in groups)
            {
                if (!group.Key.Visible) continue;
                // OutputTarget = null ⇒ 直接画在呈现表面上（渲染器不会另开 ping-pong）。
                // InputTexture = 刚 blit 的世界纹理：UIRenderer 的 Player 路径要靠它把前层画面
                // 合成进自己的离屏 RT（圆角控件的 RT 隔离前提，否则"UI 之外全黑"）。
                var renderInfo = new RenderInfo(GraphicsDevice, _lastPresentedTexture, null,
                    camera, view, projection, frameIndex++);
                if (GeometryDebugFrames > 0)
                {
                    DebugLog.Info($"[RMDraw] {group.Key.Name}(post-present) " +
                                  $"count={System.Linq.Enumerable.Count(group)} surface={vpW}x{vpH} " +
                                  $"input={(_lastPresentedTexture == null ? "-" : _lastPresentedTexture.Width + "x" + _lastPresentedTexture.Height)}");
                }
                RenderGroup(group, gameTime, renderInfo);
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
            // ★ 阶段 4：模板位是 opt-in。默认 StencilEnabled=false 时档位与阶段 1 逐项一致（Depth24），
            //   开启后才请求 Depth24Stencil8；设备不支持由工厂降级链回退，不把异常抛进渲染循环。
            bool stencil = StoneEngine.Core.RenderingSettings.Current.StencilEnabled;
            RenderTargetDesc desc = StoneEngine.Core.RenderingSettings.Current.IsHdrScene
                ? (stencil ? RenderTargetDesc.HdrSceneStencil(width, height, MultiSampleCount)
                           : RenderTargetDesc.HdrScene(width, height, MultiSampleCount))
                : (stencil ? RenderTargetDesc.LdrChainStencil(width, height, MultiSampleCount)
                           : RenderTargetDesc.LdrChain(width, height, MultiSampleCount));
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
            bool stencil = StoneEngine.Core.RenderingSettings.Current.StencilEnabled;
            if (stencil != _rtStencilEnabled)
            {
                _renderTargetA?.Dispose();
                _renderTargetA = null;
                _renderTargetB?.Dispose();
                _renderTargetB = null;
                _cameraComposite?.Dispose();
                _cameraComposite = null;
                _rtStencilEnabled = stencil;
            }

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
        /// 阶段 3 层遮罩判定（纯函数）：相机 CullingMask 与该层 MaskBit 按位与为 0 则本相机不画该层。
        /// <para>MaskBit=0（全屏层）或 camera=null（无相机上下文）时恒放行，保持单相机路径行为。</para>
        /// </summary>
        public static bool CameraAcceptsLayer(ICamera2D camera, RenderLayer layer)
        {
            if (layer == null || layer.MaskBit == 0 || camera == null) return true;
            return (camera.CullingMask & (ulong)layer.MaskBit) != 0;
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
            // ★ 必须保留输入段的 View/Projection/FrameIndex：阶段 3 多遍渲染靠 FrameIndex
            //   区分“每台相机/全屏段”的采样，4 参重载会把帧号重置为 0（自检反向断言抓过）。
            return new RenderInfo(result.GraphicsDevice, result.InputTexture, result.OutputTarget,
                input.Camera, input.ViewMatrix, input.ProjectionMatrix, input.FrameIndex);
        }

        private IRenderInfo RenderGroup(IGrouping<RenderLayer, IRenderable<IRenderer>> group, GameTime gameTime, IRenderInfo renderInfo)
        {
            var layer = group.Key;

            // ★ 阶段 4：模板分段。默认项（不实现 IStencilRenderable / Stencil=Disabled）不进新桶，
            //   仍按原 renderer 批次走；只有显式声明才切开批次并套 StencilScope。
            static StoneEngine.Rendering.Compositing.StencilMode ModeOf(IRenderable<IRenderer> r)
                => r is StoneEngine.Rendering.Compositing.IStencilRenderable s
                    ? s.Stencil
                    : StoneEngine.Rendering.Compositing.StencilMode.Disabled;

            if (layer.ProcessMode == RendererProcessMode.Single)
            {
                bool hasRendered = false;
                StoneEngine.Rendering.Compositing.StencilScope? scope = null;
                StoneEngine.Rendering.Compositing.StencilMode scopeMode =
                    StoneEngine.Rendering.Compositing.StencilMode.Disabled;
                foreach (var renderable in group)
                {
                    var renderer = Renderers.Get(renderable);
                    if (renderer == null) continue;

                    var mode = ModeOf(renderable);
                    if (mode != scopeMode)
                    {
                        scope?.Dispose();
                        scope = mode == StoneEngine.Rendering.Compositing.StencilMode.Disabled
                            ? null
                            : new StoneEngine.Rendering.Compositing.StencilScope(GraphicsDevice, mode);
                        scopeMode = mode;
                    }

                    // 从第二个可渲染对象开始，ping-pong 到另一个离屏目标，
                    // 把上一个对象绘制的结果作为背景输入。
                    if (hasRendered && renderInfo.OutputTarget != null)
                    {
                        var nextTarget = GetNextOutputTarget();
                        // ★ 保留 View/Projection/FrameIndex：ping-pong 只换输入/输出 RT，
                        //   不能把阶段 3 的每相机帧序号重置成 0。
                        renderInfo = new RenderInfo(renderInfo.GraphicsDevice, renderInfo.OutputTarget, nextTarget,
                            renderInfo.Camera, renderInfo.ViewMatrix, renderInfo.ProjectionMatrix, renderInfo.FrameIndex);
                        SetTarget(renderInfo.OutputTarget);
                    }

                    IRenderInfo? afterSingle = renderer.Render(renderable, gameTime, renderInfo);
                    afterSingle = EnsureCameraPropagated(afterSingle, renderInfo, renderer.GetType().Name);
                    // ★ 采纳渲染器返回的渲染信息：后处理等"透传"渲染器不写本层 RT，而是把上游纹理
                    //   作为自己的 OutputTarget 交回。丢掉返回值会让下游拿到本层刚 Clear 过的空 RT
                    //   ⇒ 整层内容丢失（独立运行时"UI 之外全黑"的根因）。
                    if (afterSingle?.OutputTarget != null) renderInfo = afterSingle;
                    hasRendered = true;
                }
                scope?.Dispose();
            }
            else if (layer.ProcessMode == RendererProcessMode.Batch)
            {
                var enumerator = group.GetEnumerator();

                List<IRenderable<IRenderer>> currentBatch = _batchScratch;
                currentBatch.Clear();
                IRenderer currentRenderer = null;
                bool hasBatches = false;

                void SubmitBatch()
                {
                    if (currentBatch.Count == 0) return;

                    // 从第二个批次开始，ping-pong 到新的离屏目标，避免自我采样并正确链式叠加。
                    if (hasBatches && renderInfo.OutputTarget != null)
                    {
                        var nextTarget = GetNextOutputTarget();
                        // ★ 保留 View/Projection/FrameIndex：ping-pong 只换输入/输出 RT，
                        //   不能把阶段 3 的每相机帧序号重置成 0。
                        renderInfo = new RenderInfo(renderInfo.GraphicsDevice, renderInfo.OutputTarget, nextTarget,
                            renderInfo.Camera, renderInfo.ViewMatrix, renderInfo.ProjectionMatrix, renderInfo.FrameIndex);
                        SetTarget(renderInfo.OutputTarget);
                    }

                    IRenderInfo? afterBatch = currentRenderer.BatchRender(currentBatch, gameTime, renderInfo);
                    afterBatch = EnsureCameraPropagated(afterBatch, renderInfo, currentRenderer.GetType().Name);
                    // 同 Single 路径：采纳渲染器交回的输出（透传型渲染器会把 OutputTarget 指向上游纹理）。
                    if (afterBatch?.OutputTarget != null) renderInfo = afterBatch;
                    currentBatch.Clear();
                    hasBatches = true;
                }

                StoneEngine.Rendering.Compositing.StencilScope? scope = null;
                StoneEngine.Rendering.Compositing.StencilMode scopeMode =
                    StoneEngine.Rendering.Compositing.StencilMode.Disabled;

                while (enumerator.MoveNext())
                {
                    var renderable = enumerator.Current;
                    if (renderable == null) continue;
                    var renderer = Renderers.Get(renderable);
                    if (renderer == null) continue;

                    // 模板模式变化必须切批并换 scope；即使 renderer 相同也不能合批。
                    var mode = ModeOf(renderable);
                    if (mode != scopeMode)
                    {
                        SubmitBatch();
                        scope?.Dispose();
                        scope = mode == StoneEngine.Rendering.Compositing.StencilMode.Disabled
                            ? null
                            : new StoneEngine.Rendering.Compositing.StencilScope(GraphicsDevice, mode);
                        scopeMode = mode;
                        currentRenderer = null;
                    }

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
                scope?.Dispose();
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
            if (!_isRenderDataDirty && ReferenceEquals(_lastCollectedScene, currentScene))
            {
                // ★ 阶段 5：Y 排序层必须逐帧跟随物体的世界位置——Transform 变更不会走
                //   RenderManager.Invalidate（否则移动一个精灵就要重收集整棵场景树）。
                //   因此这里只刷 Y 值 + 重排一次。没有 Y 排序层时仍走零开销快速路径（历史行为）。
                if (!_hasYSortLayer) return;
                RefreshWorldYValues();
                SortAndBucketRenderables();
                return;
            }
            CollectRenderablesFromScene(currentScene);
            _isRenderDataDirty = false;
            _lastCollectedScene = currentScene;
            SortAndBucketRenderables();
        }

        /// <summary>
        /// 阶段 5 抽出：把 <see cref="_renderables"/> 排序并按图层分桶
        /// （原 <see cref="RefreshRenderDataIfDirty"/> 的后半段，供「脏时收集」与「Y 排序逐帧重排」共用）。
        /// </summary>
        private void SortAndBucketRenderables()
        {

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

            // 4) 阶段 5：本帧是否存在真正参与绘制的 Y 排序层（决定下一帧是否要逐帧重排）
            _hasYSortLayer = false;
            foreach (var kv in _buckets)
            {
                if (kv.Value.Count > 0 && kv.Key.YSortEnabled) { _hasYSortLayer = true; break; }
            }
        }

        /// <summary>
        /// 阶段 5：刷新各可渲染项的世界 Y（启用 Y 排序时每帧调用）。
        /// <para>
        /// ★ 为什么不把 <c>WorldPosition</c> 直接丢进比较器：一次排序要比较 O(n log n) 次，
        ///   而 <c>WorldPosition</c> 通常要合成父级变换；逐项读一次（O(n)）再比缓存值才划算。
        /// </para>
        /// </summary>
        private void RefreshWorldYValues()
        {
            int n = _renderables.Count;
            for (int i = 0; i < n; i++)
            {
                var r = _renderables[i];
                if (r is ITransform2DRenderable t) _worldY[r] = t.WorldPosition.Y;
                else _worldY.Remove(r);   // 不再提供位置（组件被移除/换类型）时清掉旧值，避免用过期 Y 排序
            }
        }

        private void CollectRenderablesFromScene(Scene scene)
        {
            CollectPassCount++;
            _renderables.Clear();
            _collectOrder.Clear();
            _worldY.Clear();
            SharedComparer.CollectOrder = _collectOrder;
            SharedComparer.WorldY = _worldY;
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
                    // 阶段 5：登记世界 Y（供 Y 排序层使用；非 ITransform2DRenderable 不登记 ⇒ 该键对它不生效）
                    if (nodeRenderable is ITransform2DRenderable nodeTransform)
                        _worldY[nodeRenderable] = nodeTransform.WorldPosition.Y;
                }

                foreach (var comp in node.Components)
                {
                    if (comp == null) continue;
                    if (comp is Component c && !c.Enabled) continue;
                    if (comp is not IRenderable<IRenderer> renderable || !renderable.Visible) continue;
                    _collectOrder[renderable] = _renderables.Count;   // 收集序号 = 前序叠放次序
                    _renderables.Add(renderable);
                    if (renderable is ITransform2DRenderable compTransform)
                        _worldY[renderable] = compTransform.WorldPosition.Y;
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
                _cameraComposite?.Dispose();   // 阶段 3 相机栈合成 RT
                _compositeBatch?.Dispose();    // 相机栈合成批（跨帧复用）
                _compositeBatch = null;
            }
            base.Dispose(disposing);
        }

        /// <summary>触发 <see cref="Rendered"/>。</summary>
        protected void OnRendered(object sender, Core.RenderManagerEventArgs e) => Rendered?.Invoke(sender, e);
    }
}
