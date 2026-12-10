using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Sprites;
using TextComponent = StoneEngine.Rendering.Text.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 画布节点：承载画布功能的<b>功能节点</b>（对标 TileMap 这类"专用节点"）。
    /// <para>
    /// <b>为什么是节点而不是组件</b>：画布需要几何（Transform）、图层/排序/可见性、坐标模式与烘焙尺寸，
    /// 这些本身就是"这个节点是什么"的一部分，而不是"节点装了什么"。把它们做成可自由挂载的组件，
    /// 会导致「普通 Node + Canvas 组件」与「CanvasNode」两套语义并存、属性分散在组件区、
    /// 且画布离开宿主节点就失去坐标基准。<b>节点绑定</b>把这份语义收敛到唯一宿主上。
    /// </para>
    /// <para>
    /// <b>绑定关系</b>：本节点在构造期创建并持有唯一一个 <see cref="Canvas"/>（<see cref="Canvas"/>），
    /// 二者一一绑定、不可改挂。节点是<b>渲染参与者</b>（实现 <see cref="IRenderable{T}"/>，由
    /// <see cref="CanvasRenderer"/> 绘制）；画布是<b>内容宿主</b>（命令集合 / Drawing 事件 / 烘焙）。
    /// </para>
    /// <para>
    /// <b>使用方式</b>：
    /// <list type="number">
    /// <item>继承本节点并重写 <see cref="ConfigureCanvas"/>（配置 Mode/Layer/Order 等）与
    /// <see cref="OnDraw"/>（绘制内容）；</item>
    /// <item>或直接用本节点，订阅 <see cref="Canvas.Drawing"/> / 向 <see cref="Canvas.Commands"/> 添加保留式命令。</item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>持久化</b>：可编辑属性全部落在本节点的 <c>[SceneProperty]</c> 上（检查器「节点属性」区），
    /// 随 <c>.scene.json</c> 的 <c>node.properties</c> 落盘；不再作为组件条目出现。
    /// </para>
    /// </summary>
    public class CanvasNode : Node, IRenderable<IRenderer>, IWorldBoundsProvider, IEditorNodePolicy
    {
        private RenderLayer _layer = RenderLayer.Default;
        private int _order;
        private float _depth;
        private bool _visible = true;
        private bool _configured;
        private bool _lastEnabledState;

        /// <summary>构造画布节点（自动生成 Guid）。</summary>
        public CanvasNode() : this(Guid.NewGuid())
        {
        }

        /// <summary>构造画布节点并指定 Guid（存档 / 场景文档按原标识重建）。</summary>
        /// <param name="guid">节点唯一标识；<see cref="Guid.Empty"/> 表示自动生成。</param>
        public CanvasNode(Guid guid) : base(guid)
        {
            Canvas = new Canvas(this);
            _lastEnabledState = Enabled;
            // 节点禁用/启用会改变渲染收集结果（CollectRenderables 按 node.Enabled 过滤），
            // 与可渲染组件订阅自身 EnabledChanged 的语义保持一致。
            EnabledChanged += OnNodeEnabledChanged;
        }

        /// <summary>与本节点绑定的画布表面（构造期创建，生命周期与本节点一致）。</summary>
        public Canvas Canvas { get; }

        #region 画布配置（可持久化：检查器「节点属性」区）

        /// <summary>
        /// 画布坐标模式（World/Screen）。与 <see cref="Canvas.Mode"/> 是同一份状态：
        /// 本属性是 <c>[SceneProperty]</c> 持久化入口，实际值存放在绑定的画布上。
        /// </summary>
        [SceneProperty(Category = "Canvas", Label = "画布空间", Order = 0)]
        public CanvasSpaceMode Mode
        {
            get { return Canvas.Mode; }
            set { Canvas.Mode = value; }
        }

        /// <summary>空内容时的兜底导出宽度（像素）。有内容时导出尺寸按内容包围盒走（本值不参与）。</summary>
        [SceneProperty(Category = "Canvas", Label = "空内容烘焙宽度（像素）", Min = 1, Max = Canvas.MaxBakeSize, Step = 8, Order = 1)]
        public int BakeWidth
        {
            get { return Canvas.BakeWidth; }
            set { Canvas.BakeWidth = value; }
        }

        /// <summary>空内容时的兜底导出高度（像素）。</summary>
        [SceneProperty(Category = "Canvas", Label = "空内容烘焙高度（像素）", Min = 1, Max = Canvas.MaxBakeSize, Step = 8, Order = 2)]
        public int BakeHeight
        {
            get { return Canvas.BakeHeight; }
            set { Canvas.BakeHeight = value; }
        }

        private string? _shapeAssetName;

        /// <summary>
        /// 矢量内容资产名（<c>Content/**/*.cvsh</c> 相对路径去扩展名）。
        /// <para>
        /// 与 <c>TileMap.MapAssetName</c> 同构：节点只存名字，内容与 IO 在资产/绑定器侧。
        /// 改名字由 <c>SceneCanvasBinder.BindOne</c> 重新装载；本属性只负责持久化，不做 IO。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Canvas", Label = "矢量内容", Order = 3,
            AssetType = ScenePropertyAssetType.CanvasShape)]
        public string? ShapeAssetName
        {
            get { return _shapeAssetName; }
            set
            {
                if (string.Equals(_shapeAssetName, value, StringComparison.Ordinal)) return;   // 等值早退
                _shapeAssetName = value;
            }
        }

        /// <summary>当前装载的矢量内容资产（未绑定为 null）。</summary>
        public CanvasShapeAsset? ShapeAsset => Canvas.ShapeAsset;

        /// <summary>
        /// 设置矢量内容资产（绑定器与编辑器会话共用；不触发渲染收集失效 —— 内容变化不需要重建批次）。
        /// </summary>
        /// <param name="asset">资产实例（null = 解绑，退化为只有代码绘制）。</param>
        public void SetShapeAsset(CanvasShapeAsset? asset) => Canvas.ShapeAsset = asset;

        /// <summary>
        /// 按当前 <see cref="ShapeAssetName"/> 重新装载资产（运行时改名字后调用）。
        /// <para>
        /// 为什么需要：<see cref="ShapeAssetName"/> 只是个字符串，setter 不做 IO；
        /// 编辑器靠"改结构 → ReloadScene → 绑定器重跑"生效，而运行时脚本改名字后必须有个显式入口。
        /// </para>
        /// </summary>
        /// <param name="force">false 时若已绑定同名资产则直接返回。</param>
        /// <returns>装载成功返回 true；名字为空或资源管理器不可用返回 false。</returns>
        public bool ReloadShapeAsset(bool force = true)
            => LoadShapeAsset(null, null, force);

        /// <summary>装载指定（或当前）名字的画布资产，并注入纹理/字体。</summary>
        /// <param name="rm">资源管理器（null = 从所属场景的 Game 取）。</param>
        /// <param name="name">资产名（null = 用当前 <see cref="ShapeAssetName"/>）。</param>
        /// <param name="force">false 时同名已绑定则跳过。</param>
        public bool LoadShapeAsset(IResourceManager? rm = null, string? name = null, bool force = true)
        {
            string? target = name ?? ShapeAssetName;
            if (string.IsNullOrWhiteSpace(target))
            {
                SetShapeAsset(null);
                return false;
            }

            if (!force && ShapeAsset != null
                && string.Equals(ShapeAsset.Name, target, StringComparison.Ordinal))
            {
                return true;
            }

            IResourceManager? resources = rm ?? OwnerScene?.Game?.GetService<IResourceManager>();
            if (resources == null) return false;

            var asset = CanvasAssetLoader.Load(resources, target);
            SetShapeAsset(asset);
            if (asset != null) ShapeAssetName = target;
            return asset != null;
        }

        #endregion

        #region 渲染参与者（IRenderable<IRenderer>）

        /// <summary>所属渲染图层。</summary>
        [SceneProperty(Category = "Rendering", Label = "图层", Order = 10)]
        public RenderLayer Layer
        {
            get { return _layer; }
            set
            {
                // ★ 等值早退：属性同步/动画代码常"每帧赋一次"，若不做比较，每次赋值都会
                //   Invalidate 渲染收集 ⇒ 每帧全场重收集（排序 + 分桶 O(N log N)），大场景直接卡死。
                if (ReferenceEquals(_layer, value)) return;
                _layer = value;
                OnRenderLayerChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>层内排序值（数值越小越先绘制）。</summary>
        [SceneProperty(Category = "Rendering", Label = "排序", Min = 0f, Step = 0.1f, Order = 11)]
        public int Order
        {
            get { return _order; }
            set
            {
                if (_order == value) return;   // 等值早退（同上）
                _order = value;
                OnRenderOrderChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>深度值。</summary>
        [SceneProperty(Category = "Rendering", Label = "深度", Min = 0f, Step = 0.1f, Order = 12)]
        public float Depth
        {
            get { return _depth; }
            set
            {
                if (_depth.Equals(value)) return;   // 等值早退（NaN 也视为不变）
                _depth = value;
                OnRenderDepthChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>是否可见。</summary>
        [SceneProperty(Category = "Rendering", Label = "可见", Order = 13)]
        public bool Visible
        {
            get { return _visible; }
            set
            {
                if (_visible == value) return;   // 等值早退（同上）
                _visible = value;
                OnVisableChanged(this, EventArgs.Empty);
            }
        }

        /// <inheritdoc/>
        public event EventHandler<EventArgs> RenderLayerChanged;

        /// <inheritdoc/>
        public event EventHandler<EventArgs> RenderOrderChanged;

        /// <inheritdoc/>
        public event EventHandler<EventArgs> RenderDepthChanged;

        /// <inheritdoc/>
        public event EventHandler<EventArgs> VisableChanged;

        /// <inheritdoc/>
        public Type GetMatchRendererType()
        {
            return typeof(CanvasRenderer);
        }

        /// <summary>
        /// 引用节点是否跟随本节点的排序（默认关）。
        /// <para>
        /// 关：引用节点由用户自己在层级面板排（"我想让某个 Sprite 盖在画布上"是合法需求）。
        /// 开：本节点的 Layer/Order/Depth 变化时自动把引用节点排到画布之后（一次性对齐，非每帧同步）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Canvas", Label = "引用节点跟随排序", Order = 4)]
        public bool SyncReferencedOrdering { get; set; }

        /// <summary>
        /// 画质档位（向量图元的抗锯齿与细分；默认 Medium）。
        /// <para>
        /// Medium：画布批次线性采样 + 圆/弧按半径自适应细分（边缘平滑）。
        /// Low：点采样 + 固定 32 段（旧行为；像素风纹理所需要）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Canvas", Label = "画质档位", Order = 5)]
        public CanvasQualityPreset Quality
        {
            get => Canvas.Quality;
            set => Canvas.Quality = value;
        }

        /// <summary>开关打开时把引用节点对齐到画布之后（由排序变更回调触发）。</summary>
        protected void SyncReferencedOrderingIfEnabled()
        {
            if (SyncReferencedOrdering) AlignReferencedNodeOrdering();
        }

        /// <summary>触发 <see cref="RenderLayerChanged"/> 并使渲染收集失效。</summary>
        protected internal virtual void OnRenderLayerChanged(object sender, EventArgs e)
        {
            InvalidateRenderData();
            SyncReferencedOrderingIfEnabled();
            RenderLayerChanged?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="RenderOrderChanged"/> 并使渲染收集失效。</summary>
        protected internal virtual void OnRenderOrderChanged(object sender, EventArgs e)
        {
            InvalidateRenderData();
            SyncReferencedOrderingIfEnabled();
            RenderOrderChanged?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="RenderDepthChanged"/> 并使渲染收集失效。</summary>
        protected internal virtual void OnRenderDepthChanged(object sender, EventArgs e)
        {
            InvalidateRenderData();
            SyncReferencedOrderingIfEnabled();
            RenderDepthChanged?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="VisableChanged"/> 并使渲染收集失效。</summary>
        protected internal virtual void OnVisableChanged(object sender, EventArgs e)
        {
            InvalidateRenderData();
            VisableChanged?.Invoke(sender, e);
        }

        /// <summary>让渲染收集失效（下一帧按新的图层/排序/可见性重建批次）。</summary>
        private void InvalidateRenderData()
        {
            (OwnerScene?.Game?.RenderManager as IMarkableInvalidate)?.Invalidate();
        }

        /// <summary>
        /// 节点启用状态变化：<see cref="Node.Enabled"/> 的 setter <b>无条件</b>触发事件（值不变也触发），
        /// 所以这里自行比较，避免"每帧 Enabled = true"这类写法把渲染收集打成每帧全量重建。
        /// </summary>
        private void OnNodeEnabledChanged(object sender, EventArgs e)
        {
            if (_lastEnabledState == Enabled) return;
            _lastEnabledState = Enabled;
            InvalidateRenderData();
        }

        #endregion

        /// <summary>
        /// 画布配置钩子：结构构建后、首帧渲染前调用一次，子类重写以设置
        /// <see cref="Mode"/> / <see cref="Layer"/> / <see cref="Order"/> 等属性。
        /// </summary>
        /// <param name="canvas">绑定的画布表面。</param>
        protected virtual void ConfigureCanvas(Canvas canvas) { }

        /// <summary>
        /// 命令式绘制入口：子类重写，每帧在渲染器批次内被调用。
        /// 使用传入的 <see cref="CanvasDrawContext"/> 绘制图元/曲线/文本，坐标为画布局部坐标。
        /// </summary>
        /// <param name="ctx">画布绘制上下文。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        protected internal virtual void OnDraw(CanvasDrawContext ctx, GameTime gameTime) { }

        /// <summary>
        /// 渲染器提交入口：按序执行 <see cref="OnDraw"/> → <see cref="Canvas.Drawing"/> → 保留式命令（内部调用）。
        /// 顺序与重构前一致（虚方法 → 事件 → 命令集合）。
        /// </summary>
        /// <param name="ctx">画布绘制上下文。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        internal void SubmitDraw(CanvasDrawContext ctx, GameTime gameTime)
        {
            // ① 资产图元（可编辑内容，最底层）
            Canvas.SubmitShapes(ctx);
            // ② 代码绘制（调试/程序化内容，压在资产之上）
            OnDraw(ctx, gameTime);
            // ③ Drawing 事件 → 保留式命令（最上层）
            Canvas.SubmitDraw(ctx, gameTime);
        }

        #region 编辑器拾取（IWorldBoundsProvider / IEditorNodePolicy）

        /// <summary>
        /// 节点本地空间的拾取包围盒 = 资产内容包围盒。
        /// <para>
        /// ⚠ <b>Screen 模式返回空</b>：编辑器拾取链（<c>ScenePicker</c>）按轴对齐的世界坐标换算，
        /// 不理解 <see cref="CanvasSpaceMode.Screen"/> 的"钉在设计空间"语义，硬算会得到错位包围盒。
        /// Screen 模式下请用层级面板/检查器选中节点，或进入画布编辑模式后按图元精确拾取
        /// （<c>CanvasEditController</c> 会用 <c>CanvasViewTransform</c> 正确处理两种模式）。
        /// </para>
        /// </summary>
        public RectangleF GetLocalPickBounds()
        {
            if (Mode == CanvasSpaceMode.Screen) return RectangleF.Empty;
            return ShapeAsset?.GetLocalBounds() ?? RectangleF.Empty;
        }

        /// <inheritdoc/>
        public RectangleF GetLocalContentBounds() => GetLocalPickBounds();

        /// <summary>
        /// 取内容包围盒（<b>两种 <see cref="CanvasSpaceMode"/> 都有效</b>）。
        /// <para>
        /// 与 <see cref="GetLocalPickBounds"/> 的区别：后者在 Screen 模式刻意返回空（服务于 <c>ScenePicker</c>
        /// 的轴对齐世界坐标换算）；而画布内容编辑已经有 <c>CanvasViewTransform</c> 处理两种模式，
        /// 所以判断"点是否落在内容上"必须用这份不含模式折损的包围盒。
        /// </para>
        /// </summary>
        /// <param name="bounds">内容包围盒（空资产为 <see cref="RectangleF.Empty"/>）。</param>
        /// <returns>是否有非空内容。</returns>
        public bool TryGetContentBounds(out RectangleF bounds)
        {
            bounds = ShapeAsset?.GetLocalBounds() ?? RectangleF.Empty;
            return !bounds.IsEmpty;
        }

        /// <summary>实际导出尺寸（只读派生：有内容 = 内容包围盒对称扩展，无内容 = 空内容兜底值）。</summary>
        public Microsoft.Xna.Framework.Point ActualBakeSize => Canvas.ActualBakeSize;

        /// <summary>导出区域原点（内容负坐标时的平移量，只读派生）。</summary>
        public Microsoft.Xna.Framework.Point BakeOrigin => Canvas.BakeOrigin;

        /// <summary>
        /// 枚举"引用节点"：挂在本画布节点下、带 <see cref="Sprite"/> 或 <see cref="TextComponent"/> 组件的直接子节点。
        /// <para>
        /// <b>引用 ≠ 图元</b>：这些节点由各自的 Renderer 独立渲染（保留动画、脚本、物理、图层语义），
        /// 画布只负责"把它们排在画布之后"，不参与它们的绘制与序列化。
        /// 与"图元"（存在 <c>.cvsh</c> 里、由画布批内绘制）是两条完全不同的路径 ——
        /// 需要"能复用整棵节点能力"的内容用引用节点，需要"轻量可复用资产"的内容用图元。
        /// </para>
        /// </summary>
        public IEnumerable<Node> EnumerateReferencedNodes()
        {
            foreach (var child in Children)
            {
                if (child.GetComponent<Sprite>() != null || child.GetComponent<TextComponent>() != null)
                    yield return child;
            }
        }

        /// <summary>
        /// 把引用节点的渲染排序对齐到"紧跟本画布之后"（<b>一次性</b>操作，不每帧同步）。
        /// <para>
        /// 为什么必须手动触发：节点渲染顺序是用户可见的语义（谁盖谁），
        /// 每帧强制改写会让"我想让某个 Sprite 盖在画布上"变成不可能。
        /// 因此只提供"一键对齐"，之后由用户自己在层级面板微调。
        /// </para>
        /// <para><b>幂等</b>：按当前 Order 稳定排序后重新编号，重复调用结果不变。</para>
        /// </summary>
        /// <returns>被对齐的节点数。</returns>
        public int AlignReferencedNodeOrdering()
        {
            var referenced = EnumerateReferencedNodes()
                .OrderBy(RenderOrderOf)
                .ThenBy(n => n.Guid.ToString("N"), StringComparer.Ordinal)   // 同序时按 Guid 稳定
                .ToList();

            int index = 0;
            foreach (var child in referenced)
            {
                int order = Order + 1 + index;

                var sprite = child.GetComponent<Sprite>();
                if (sprite != null)
                {
                    sprite.Layer = Layer;
                    sprite.Order = order;
                    sprite.Depth = Depth;
                }

                var text = child.GetComponent<TextComponent>();
                if (text != null)
                {
                    text.Layer = Layer;
                    text.Order = order;
                    text.Depth = Depth;
                }

                index++;
            }
            return index;
        }

        /// <summary>取子节点的当前渲染排序值（Sprite 优先，其次 Text，都没有按 0）。</summary>
        private static int RenderOrderOf(Node child)
        {
            var sprite = child.GetComponent<Sprite>();
            if (sprite != null) return sprite.Order;
            var text = child.GetComponent<TextComponent>();
            return text?.Order ?? 0;
        }

        /// <summary>本地坐标是否命中某个图元（容差 4 局部像素）。</summary>
        public bool ContainsLocalPoint(Vector2 localPoint)
            => ShapeAsset?.HitTest(localPoint, 4f, out _) == true;

        /// <summary>编辑器视口模式：绑定了矢量内容的画布声明为 <see cref="EditorViewportModes.Canvas"/>。</summary>
        public string ViewportMode
            => string.IsNullOrWhiteSpace(ShapeAssetName) ? EditorViewportModes.Default : EditorViewportModes.Canvas;

        /// <summary>画布节点允许用 Transform Gizmo 移动/缩放。</summary>
        public bool IsTransformLocked => false;

        /// <inheritdoc/>
        public bool IsComponentLocked(string componentTypeKey) => false;

        #endregion

        /// <inheritdoc/>
        protected override void InitializeCore()
        {
            base.InitializeCore();
            if (_configured) return;    // 结构守卫：池化复用 / 重复进入场景只配置一次
            _configured = true;
            ConfigureCanvas(Canvas);
        }

        /// <inheritdoc/>
        protected override void UnloadContentCore()
        {
            Canvas.ResetRuntimeResources();
            base.UnloadContentCore();
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                EnabledChanged -= OnNodeEnabledChanged;
                Canvas.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
