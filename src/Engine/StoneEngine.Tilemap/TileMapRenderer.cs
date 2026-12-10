using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Resources;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 瓦片地图渲染组件：从 TileMap 读取数据进行渲染。
    /// 观察 TileMap 的数据变化，根据瓦片 GID 查表渲染瓦片。
    /// 当挂载到 TileMap 节点时具有唯一性和不可移除约束。
    ///
    /// <para>瓦片阴影遮挡支持：</para>
    /// <list type="bullet">
    /// <item>设置 <see cref="CastsShadow"/>=true：TileMap 会把带 <see cref="TileLayerMask.Shadow"/>
    ///       掩码的图层中所有非空瓦片按"实心矩形"写入屏幕空间遮挡遮罩 OcclusionRT，
    ///       从而让 Light2DRenderer 的步进阴影判定把一整片瓦片墙当成完整的挡光物体。</item>
    /// <item>哪些图层挡光由图层自身的 <see cref="TileLayerMask.Shadow"/> 掩码决定（编辑器里直接勾选，
    ///       或运行时 <see cref="TileLayer.EnableMask(TileLayerMask)"/> 动态开启），
    ///       渲染器不再持有全局遮挡掩码。Shadow 与 Render 相互独立，
    ///       可以做出"只挡光不显示"的隐形遮挡层。</item>
    /// <item>底层实现：挂接 <see cref="Light2DRenderer.BakeOccluders"/> 多播委托，
    ///       在 Registry 遍历绘制完 Sprite 遮挡体后再追加瓦片实心矩形，
    ///       与场景自带的 BakeOccluders 回调（自定义多边形、瓦片用户程序）互不冲突。</item>
    /// </list>
    /// </summary>
    [UniqueComponent(TargetNodeType = typeof(TileMap))]
    [RequiredComponent(TargetNodeType = typeof(TileMap))]
    public sealed class TileMapRenderer : RenderableComponent<GridRenderer>, IRenderable<IRenderer>
    {
        private TileMap? _tileMap;
        private bool _texturesLoaded;
        private readonly List<Texture2D> _fromStreamTextures = new();
        private bool _tileMapDataChangedSubscribed;
        private bool _tileMapTileChangedSubscribed;

        /// <summary>无图集兜底用的 1×1 白色像素（懒创建；随 UnloadContent 释放）。</summary>
        private Texture2D? _fallbackPixel;

        private long _animLastUpdateTick = long.MinValue;

        // —— 瓦片阴影遮挡 ——
        private bool _castsShadow;
        /// <summary>缓存 BakeOccluders 多播委托引用，保证 Unregister(-=) 可以精确摘下当前实例的方法组。</summary>
        private Action<SpriteBatch, GraphicsDevice, ICamera2D>? _shadowBakeDelegate;
        private Light2DRenderer? _attachedLightRenderer;

        // —— 逐精灵像素对齐（SpritePixelSnap）——
        /// <summary>
        /// 瓦片绘制逐精灵像素对齐：把每个瓦片的四角变换到 RT 像素空间取整，
        /// 再反解回世界空间提交（浮点 scale），保证 PointClamp 采样下瓦片边界
        /// 稳定落在整数像素上——根治非整数 zoom 时 <c>整数世界坐标 × zoom</c>
        /// 落在半像素导致的网格游移/抖动（相机 <c>Camera2D.PixelSnap</c> 只能
        /// 对齐视图平移项，管不到瓦片自身坐标与 zoom 的乘积）。
        /// </summary>
        /// <remarks>
        /// 默认 false；相机为 <see cref="Camera2D"/> 且其 <c>PixelSnap</c> 开启时自动联动启用。
        /// 仅在视图为"纯缩放+平移"（Rotation≈0）时生效；Isometric/Staggered 的
        /// 位置公式照常先算，再统一走对齐变换。阴影遮挡路径未对齐——偏差
        /// ≤ 0.5 世界像素，遮挡体边缘语义上可接受。
        /// </remarks>
        [SceneProperty(Category = "瓦片地图", Label = "逐瓦片像素对齐", Order = 40)]
        public bool SpritePixelSnap { get; set; } = false;

        /// <summary>
        /// <b>无图集单色兜底</b>：GID 解析不到瓦片集/纹理时，用 <see cref="TileFallbackPalette"/> 的固定颜色画单色块。
        /// <para>
        /// 解决的工作流断点：新建 TileMap 还没配 <c>.sepa</c> 时，画笔写进去的 GID 本来<b>一格都看不见</b>
        /// （<see cref="DrawTile"/> 直接 return），用户会以为"画不上/编辑器坏了"。
        /// 开启后至少能看到不同 GID 的色块分布，能画、能擦、能保存；绑定瓦片集后同一 GID 自动变成真实瓦片。
        /// </para>
        /// <para>
        /// 默认 <b>true</b>（兜底必须默认生效才有意义）；正式项目也可用它暴露"GID 超出瓦片集范围"的错误——
        /// 那些格子会显示为占位色而不是静默消失。关闭即回到旧行为（解析不到就不画）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "瓦片地图", Label = "无图集单色兜底", Order = 45)]
        public bool FallbackTileRendering { get; set; } = true;

        /// <summary>
        /// 自定义占位色表（GID 9 起按列表顺序）：由编辑器从工程配置注入，<b>不参与场景序列化</b>。
        /// <para>不写进 .setmx（避免改二进制格式破坏外部导入）；换工程时回退到固定 8 色循环。</para>
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<Color>? CustomFallbackColors { get; set; }

        /// <summary>本帧对齐参数（SubmitRenderCall 开头解析；M11=NaN 表示禁用）。</summary>
        private float _snapM11 = float.NaN;
        private float _snapTx, _snapTy;

        // ==================== 诊断（只读，供编辑器/自检排查"瓦片不显示"）====================
        // 为什么需要：`sb.Draw` 是**静默**的 —— 瓦片集没解析到或纹理没装载时 `DrawTile` 直接 return，
        // 画面上只能看到"什么都没有"，无法与"被剔除/图层被跳过"区分。这几个计数把三种原因分开。
        // （与 `TileMapComponent.AllArtifacts` 同一思路：运行期产物的可观测入口。）

        /// <summary>【诊断】上一帧真正提交绘制的瓦片数（<see cref="SubmitRenderCall"/> 开头清零）。</summary>
        public int DebugDrawnTiles { get; private set; }

        /// <summary>
        /// 【诊断】<b>进程内累计</b>提交绘制的瓦片数（只增不减，跨实例/跨帧）。
        /// <para>为什么需要：编辑器重载场景后"实况节点"可能换实例，按引用去读某个渲染器的计数会读到<b>没在渲染的那个</b>
        /// （实测踩过：断言读到全 0）。要判"瓦片到底画出来了没有"，用这个全局量做差即可（与实例无关）。</para>
        /// </summary>
        public static long DebugDrawnTilesTotal { get; private set; }

        /// <summary>【诊断】上一帧因"按层解析不到瓦片集"跳过的瓦片数。</summary>
        public int DebugSkippedNoTileset { get; private set; }

        /// <summary>【诊断】上一帧因"瓦片集给不出纹理"跳过的瓦片数（Per-Tile 贴图没装载就会是这里）。</summary>
        public int DebugSkippedNoTexture { get; private set; }

        /// <summary>【诊断】上一帧走"无图集单色兜底"绘制的瓦片数（&gt;0 说明该图还没绑定瓦片集或 GID 越界）。</summary>
        public int DebugFallbackTiles { get; private set; }

        /// <summary>【诊断】上一帧因"可见区间为空"整层跳过的图层数。</summary>
        public int DebugSkippedLayers { get; private set; }

        /// <summary>【诊断】上一帧渲染器持有的运行时瓦片集数（0 = 还没装载 ⇒ 一帧都不画）。</summary>
        public int DebugTilesetCount { get; private set; }

        /// <summary>【诊断】上一次真正进入绘制的可见格区间（空区间 = <c>maxX &lt; minX</c>）。</summary>
        public (int minX, int minY, int maxX, int maxY) DebugLastRange { get; private set; }

        /// <summary>
        /// 【诊断】最近一次 <see cref="LoadContent"/> 是否<b>拿不到 GraphicsDevice</b>。
        /// <para>★ 这一项最阴：拿不到 gd 时 Per-Tile 贴图会被<b>静默跳过</b>，但 <c>_texturesLoaded</c> 已置 true
        /// ⇒ 之后永不重试，表现为"瓦片集/图层/数据全对，就是一格都画不出来"。</para>
        /// </summary>
        public bool DebugLoadHadNoGraphicsDevice { get; private set; }



        /// <summary>渲染配置</summary>
        public TileMapRenderConfiguration RenderConfiguration { get; set; } = new();

        /// <summary>纹理解析器</summary>
        public Func<TilesetData, Texture2D?>? TextureResolver { get; set; }

        /// <summary>局部像素偏移（叠加在节点世界坐标之上；用于把瓦片网格对齐到想要的锚点）</summary>
        [SceneProperty(Category = "瓦片地图", Label = "局部像素偏移", Order = 20)]
        public Vector2 Position { get; set; }

        /// <summary>
        /// 是否让瓦片作为阴影遮挡物写入 OcclusionRT。
        /// 开启后：带 <see cref="TileLayerMask.Shadow"/> 掩码的图层中，GID!=0 的瓦片按"实心矩形"
        /// 作为剪影参与所有 <c>CastsShadow=true</c> 光源的动态阴影计算。
        /// <para>哪些图层挡光由图层自身的 Shadow 掩码决定
        /// （编辑器勾选，或运行时 <see cref="TileLayer.EnableMask(TileLayerMask)"/> /
        /// <see cref="TileLayer.DisableMask(TileLayerMask)"/> 动态开关）。</para>
        /// </summary>
        [SceneProperty(Category = "瓦片地图", Label = "投射阴影", Order = 30)]
        public bool CastsShadow
        {
            get => _castsShadow;
            set
            {
                if (_castsShadow == value) return;
                _castsShadow = value;
                SyncShadowOccluderRegistration(force: false);
            }
        }

        private TileMap GetTileMap() => _tileMap ??= MountNode as TileMap ?? throw new InvalidOperationException("TileMapRenderer 必须挂载在 TileMap 节点上");

        protected override void InitializeCore()
        {
            base.InitializeCore();
            Visible = true;
            Layer ??= RenderLayer.Background;
            SubscribeTileMapEvents();
            TryEnsureRendererInstalled();
            // Initialize 时同步挂接：如果用户在 Initialize 之前就已经把 CastsShadow=true，
            // 也能在首帧烘焙 OcclusionRT 时正确写入瓦片剪影。
            SyncShadowOccluderRegistration(force: true);
        }

        protected internal override void OnEnteredSceneOwner()
        {
            base.OnEnteredSceneOwner();
            SubscribeTileMapEvents();
            TryEnsureRendererInstalled();
            SyncShadowOccluderRegistration(force: true);
        }

        protected internal override void OnEnable()
        {
            base.OnEnable();
            SyncShadowOccluderRegistration(force: true);
        }

        protected internal override void OnDisable()
        {
            UnregisterShadowOccluder();
            base.OnDisable();
        }

        // ============================================================
        //  瓦片阴影遮挡：挂接/摘除 Light2DRenderer.BakeOccluders
        // ============================================================
        private Light2DRenderer? GetLight2DRenderer()
        {
            var game = MountNode?.OwnerScene?.Game;
            if (game?.RenderManager is StoneEngine.Rendering.RenderManager rm)
                return rm.Renderers.Get<Light2DRenderer>();
            return null;
        }

        /// <summary>按 CastsShadow + Enabled + IsMounted 的当前状态同步 BakeOccluders 委托。</summary>
        private void SyncShadowOccluderRegistration(bool force)
        {
            bool shouldAttach = CastsShadow && Enabled && MountNode != null;
            if (shouldAttach)
            {
                if (_attachedLightRenderer != null && !force) return; // 已挂接、非强制 → 保持
                var renderer = GetLight2DRenderer();
                if (renderer == null) return;   // RenderManager / Light2DRenderer 可能是演示工程关闭了的
                if (_attachedLightRenderer == renderer && !force) return;

                // 如果之前挂到了旧的 renderer（理论上不会发生，但兜底）先摘除
                if (_attachedLightRenderer != null && _attachedLightRenderer != renderer)
                    UnregisterShadowOccluder();

                _shadowBakeDelegate ??= SubmitShadowOcclusion;
                renderer.BakeOccluders += _shadowBakeDelegate;
                _attachedLightRenderer = renderer;
            }
            else
            {
                // 当前状态要求摘掉
                UnregisterShadowOccluder();
            }
        }

        private void UnregisterShadowOccluder()
        {
            if (_attachedLightRenderer != null && _shadowBakeDelegate != null)
            {
                _attachedLightRenderer.BakeOccluders -= _shadowBakeDelegate;
            }
            _attachedLightRenderer = null;
        }

        /// <summary>
        /// 重新挂接 BakeOccluders 回调（幂等：先摘再挂，重复调用不会叠加多份委托）。
        /// 场景被 Pop(KeepInMemory) 缓存时 UnloadContent 会把回调摘下；
        /// 重新 Push 该场景不会重跑 Initialize/LoadContent（SceneManager.SwitchTo 只对
        /// 未初始化场景调 DoInitialize），因此场景需在重新激活（OnActive）时调用本方法
        /// 恢复瓦片遮挡烘焙——否则第二次进入场景会出现"瓦片阴影全部失效"。
        /// </summary>
        public void RefreshShadowOccluderAttachment()
        {
            UnregisterShadowOccluder();
            SyncShadowOccluderRegistration(force: true);
        }

        /// <summary>
        /// BakeOccluders 回调：把带 <see cref="TileLayerMask.Shadow"/> 掩码的图层中所有非空瓦片，
        /// 以"实心白色矩形"(A=1 → 完全遮挡)的方式填入 OcclusionRT，
        /// 视觉效果等同于给每个瓦片一个不透明的遮罩。
        /// </summary>
        /// <remarks>
        /// 这里复用 SubmitRenderCall 同一套可见范围 + 网格坐标计算，保证遮挡矩形
        /// 与渲染时的 SpriteBatch.Draw(tex, dst, src, color) 的 dst 矩形像素级对齐。
        /// </remarks>
        private void SubmitShadowOcclusion(SpriteBatch sb, GraphicsDevice gd, ICamera2D camera)
        {
            if (!CastsShadow || !Enabled) return;

            // ★ 场景守卫（2026-09-03 跨场景遮挡泄漏修复）：
            //   仅当本组件所属场景的顶层场景是当前活动场景时才烘焙。
            //   场景被 Pop(KeepInMemory) 缓存、或被 Push 压到下层（SetWait 未退出）时，
            //   本回调可能仍挂在 Light2DRenderer.BakeOccluders 上，但当前渲染的是别的
            //   场景——不拦截的话瓦片剪影会被画进别的场景的阴影遮罩（表现为
            //   "阴影场景/瓦片场景的画面互相叠加对方的阴影"）。
            var ownerScene = MountNode?.OwnerScene;
            if (ownerScene != null)
            {
                var top = ownerScene;
                while (top.ParentScene != null) top = top.ParentScene;
                if (!ReferenceEquals(top.Game?.Scenes?.Current, top)) return;
            }

            var tileMap = _tileMap;
            var data = tileMap?.Data;
            if (tileMap == null || data == null) return;

            int tw = data.TileWidth, th = data.TileHeight;
            Vector2 origin = MountNode?.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            origin += Position;

            // 视口：相机 Bounds 宽/高（可见范围在"设计空间"里的像素），没有相机就 fallback 到整张地图
            int vpw = (gd?.Viewport.Width ?? 0);
            int vph = (gd?.Viewport.Height ?? 0);

            for (int li = 0; li < tileMap.Layers.Count; li++)
            {
                var layer = tileMap.Layers[li];
                if (layer == null) continue;
                if (!layer.Data.Visible) continue;

                // 只烘焙带 Shadow 掩码的图层（按运行期生效掩码判定，
                // 可用 TileLayer.EnableMask/DisableMask 动态开关）
                if ((layer.Mask & TileLayerMask.Shadow) == 0) continue;

                var layerOff = layer.Data.Offset;
                Vector2 refCenter = (data.CenterScope == TileMapCenterScope.WholeMap)
                    ? tileMap.WholeMapCenter
                    : (li < tileMap.LayerCenters.Count ? tileMap.LayerCenters[li] : Vector2.Zero);
                Vector2 layerOrigin = new Vector2(origin.X + layerOff.X - refCenter.X,
                                                  origin.Y + layerOff.Y - refCenter.Y);

                var (minX, minY, maxX, maxY) = ComputeVisibleTileRange(camera, vpw, vph, li);
                if (minX > maxX || minY > maxY) continue;
                // ★ 与可见瓦片同一处理：节点缩放时可见格区间不再可靠 ⇒ 小图直接整图，大图放大补边
                var shadowScale = GetTileMap()?.Transform?.GetWorldScale2D() ?? Vector2.One;
                if (MathF.Abs(MathF.Abs(shadowScale.X) - 1f) > 0.0001f
                    || MathF.Abs(MathF.Abs(shadowScale.Y) - 1f) > 0.0001f)
                {
                    if ((long)data.Width * data.Height <= 512L * 512L)
                    {
                        minX = 0; minY = 0; maxX = data.Width - 1; maxY = data.Height - 1;
                    }
                    else
                    {
                        int pad = (int)MathF.Ceiling(MathF.Max(MathF.Abs(shadowScale.X), MathF.Abs(shadowScale.Y))) + 2;
                        minX -= pad; minY -= pad; maxX += pad; maxY += pad;
                    }
                }

                // 对每个非空瓦片：写入一块同位置同尺寸的"实心矩形"遮挡
                //   颜色必须使用 Color.White（RGB 不重要，关键是 A=255 → 遮挡覆盖率 1.0）
                var chunked = layer.ChunkedGrid;
                if (chunked != null)
                {
                    // 分块模式：可见区间 → chunk 区间 → 块内夹取后 span 直读（零分配）
                    int cs = chunked.ChunkSize;
                    int cMinX = minX / cs, cMaxX = maxX / cs;
                    int cMinY = minY / cs, cMaxY = maxY / cs;
                    for (int cy = cMinY; cy <= cMaxY; cy++)
                    for (int cx = cMinX; cx <= cMaxX; cx++)
                    {
                        if (!chunked.TryGetChunkView(cx, cy, out var view)) continue;
                        int lx0 = Math.Max(minX - view.OriginX, 0);
                        int lx1 = Math.Min(maxX - view.OriginX, view.Width - 1);
                        int ly0 = Math.Max(minY - view.OriginY, 0);
                        int ly1 = Math.Min(maxY - view.OriginY, view.Height - 1);
                        for (int ly = ly0; ly <= ly1; ly++)
                        {
                            var row = view.Span.Slice(ly * view.Width + lx0, lx1 - lx0 + 1);
                            int gy = view.OriginY + ly;
                            int gxBase = view.OriginX + lx0;
                            for (int i = 0; i < row.Length; i++)
                            {
                                if (row[i] == 0) continue;
                                FillShadowTile(sb, tileMap, data, layerOrigin, tw, th, gxBase + i, gy);
                            }
                        }
                    }
                }
                else
                {
                    // 遍历顺序按 y 外 x 内，与 SubmitRenderCall 保持一致以便肉眼对齐
                    for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        if (layer[x, y] == 0) continue;
                        FillShadowTile(sb, tileMap, data, layerOrigin, tw, th, x, y);
                    }
                }
            }
        }

        /// <summary>写入单个瓦片的实心遮挡矩形（从 SubmitShadowOcclusion 内层循环提取，两模式共用）。</summary>
        /// <summary>
        /// 把阴影遮挡矩形按节点缩放变换（与 <c>DrawTile</c> 完全同一约定）：
        /// <c>nodePos + (p − nodePos) × scale</c>，尺寸同步缩放（至少 1px）。
        /// 不缩放时原样返回（零开销）。
        /// </summary>
        private static Rectangle ScaleShadowRect(TileMap tileMap, Vector2 layerOrigin, Rectangle rect)
        {
            var scale = tileMap?.Transform?.GetWorldScale2D() ?? Vector2.One;
            float sx = MathF.Abs(scale.X), sy = MathF.Abs(scale.Y);
            if (MathF.Abs(sx - 1f) <= 0.0001f && MathF.Abs(sy - 1f) <= 0.0001f) return rect;
            var nodePos = tileMap!.Transform.GetWorldPosition2D();
            float ox = nodePos.X + (layerOrigin.X - nodePos.X) * sx;
            float oy = nodePos.Y + (layerOrigin.Y - nodePos.Y) * sy;
            return new Rectangle(
                (int)MathF.Round(ox + (rect.X - layerOrigin.X) * sx),
                (int)MathF.Round(oy + (rect.Y - layerOrigin.Y) * sy),
                Math.Max(1, (int)MathF.Round(rect.Width * sx)),
                Math.Max(1, (int)MathF.Round(rect.Height * sy)));
        }
        /// <summary>
        /// 写入单个瓦片的实心遮挡形状（从 SubmitShadowOcclusion 内层循环提取，两模式共用）。
        /// <para>
        /// ★ 形状 = 该格的<b>格形状</b>（<see cref="TileProjection"/>）：正交/错位 = 矩形（直接 <c>FillRectangle</c>），
        /// 等距 = <b>菱形</b>（4 顶点 <c>FillPolygon</c>）—— 菱形才是等距地图上的真实遮挡面。
        /// 旧实现把等距的遮挡矩形按"锚点再减半格"摆放，与可见瓦片差 <c>(−tw/2, −th/2)</c> 半个瓦片。
        /// </para>
        /// </summary>
        private void FillShadowTile(SpriteBatch sb, TileMap tileMap, TileMapData data, Vector2 layerOrigin, int tw, int th, int x, int y)
        {
            // ★ 节点旋转时矩形不再是矩形 ⇒ 与等距一样走"四顶点多边形"，否则遮挡面会与瓦片错开。
            bool rotated = MathF.Abs(tileMap?.Transform?.GetWorldRotation2D() ?? 0f) > 0.0001f;
            if (data.Orientation == TileMapOrientation.Isometric || rotated)
            {
                Vector2[] quad = TileProjection.CellQuadArray(data.Orientation, x, y, tw, th);
                for (int i = 0; i < quad.Length; i++)
                    quad[i] = TransformShadowPoint(tileMap, layerOrigin, quad[i] + layerOrigin);
                sb.FillPolygon(quad, Color.White);
                return;
            }

            var bounds = TileProjection.CellShapeBounds(data.Orientation, x, y, tw, th);
            var rect = new Rectangle(
                (int)MathF.Round(layerOrigin.X + bounds.X), (int)MathF.Round(layerOrigin.Y + bounds.Y),
                Math.Max(1, (int)MathF.Round(bounds.Width)), Math.Max(1, (int)MathF.Round(bounds.Height)));
            rect = ScaleShadowRect(tileMap, layerOrigin, rect);
            sb.FillRectangle(rect, Color.White);
        }

        /// <summary>
        /// 把层本地点按节点变换（缩放 + 绕节点世界原点旋转）变换到世界 ——
        /// 与 <c>DrawTile</c> / 编辑器叠加层共用 <see cref="TileProjection.NodeLocalToWorld"/> 同一约定。
        /// </summary>
        private static Vector2 TransformShadowPoint(TileMap tileMap, Vector2 layerOrigin, Vector2 localPoint)
        {
            var scale = tileMap?.Transform?.GetWorldScale2D() ?? Vector2.One;
            float rotation = tileMap?.Transform?.GetWorldRotation2D() ?? 0f;
            var nodePos = tileMap?.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            return TileProjection.NodeLocalToWorld(localPoint, nodePos, rotation,
                new Vector2(MathF.Abs(scale.X), MathF.Abs(scale.Y)));
        }

        private void SubscribeTileMapEvents()
        {
            if (_tileMapDataChangedSubscribed && _tileMapTileChangedSubscribed) return;
            var tileMap = GetTileMap();
            if (tileMap != null)
            {
                if (!_tileMapDataChangedSubscribed)
                {
                    tileMap.DataChanged += OnTileMapDataChanged;
                    _tileMapDataChangedSubscribed = true;
                }
                if (!_tileMapTileChangedSubscribed)
                {
                    tileMap.TileChanged += OnTileMapTileChanged;
                    _tileMapTileChangedSubscribed = true;
                }
            }
        }

        /// <summary>
        /// <b>取图集纹理的像素字节</b>，支持两种引用：
        /// <list type="bullet">
        /// <item><c>.png</c>/其它图片：按地图 <c>BaseDirectory</c> 直接读文件；</item>
        /// <item><c>.sepa</c>（引擎推荐）：<c>.sepa</c> 只存元数据，像素在它声明的纹理资产里
        ///   ⇒ 解析出 <c>texture</c> 字段后再取其字节（纹理资产名是 Content 相对，优先走资源管理器，
        ///   失败再按地图目录解析）。</item>
        /// </list>
        /// 注：这里只读 <c>texture</c> 一个字段（用 <c>JsonDocument</c>），<b>刻意不引用</b> SepaAtlas 模型 ——
        /// 瓦片模块不该反向依赖动画模块；区域表由各自的消费者自行解析。
        /// </summary>
        /// <param name="imageUri">瓦片集声明的图片/图集引用。</param>
        /// <param name="baseDir">地图资源基准目录。</param>
        /// <returns>像素字节；解析失败返回 null（调用方按"纹理缺失"处理）。</returns>
        private (byte[]? Pixels, List<Rectangle>? Regions) ResolveAtlasImage(string bytes, string baseDir)
            => ResolveAtlasImageCore(bytes, baseDir);

        /// <summary>
        /// <b>取图集像素 + .sepa 区域表</b>（<paramref name="bytes"/> 形参名为 imageUri，见调用点）：
        /// <list type="bullet">
        /// <item><c>.png</c>：按地图 BaseDirectory 读像素，区域表为 null（走网格切片，兼容旧数据）；</item>
        /// <item><c>.sepa</c>：读 <c>texture</c>（像素所在纹理资产）与 <c>regions</c>（<c>{x,y,w,h}</c> 数组）——
        ///   瓦片集直接按区域原始矩形取瓦片，<b>不用网格/间隔</b>。</item>
        /// </list>
        /// 只读这两个字段（<c>JsonDocument</c>），不引用 SepaAtlas 模型（瓦片模块不反向依赖动画模块）。
        /// </summary>
        private (byte[]? Pixels, List<Rectangle>? Regions) ResolveAtlasImageCore(string imageUri, string baseDir)
        {
            if (string.IsNullOrEmpty(imageUri)) return (null, null);
            if (!imageUri.EndsWith(".sepa", StringComparison.OrdinalIgnoreCase))
                return (ResourceHelper.LoadBytes(imageUri, baseDir), null);

            try
            {
                byte[] sepaRaw = ResourceHelper.LoadBytes(imageUri, baseDir);
                using var doc = System.Text.Json.JsonDocument.Parse(sepaRaw);
                string? textureAsset = null;
                if (doc.RootElement.TryGetProperty("texture", out var texProp)
                    && texProp.ValueKind == System.Text.Json.JsonValueKind.String)
                    textureAsset = texProp.GetString();

                var regions = new List<Rectangle>();
                if (doc.RootElement.TryGetProperty("regions", out var regProp)
                    && regProp.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var r in regProp.EnumerateArray())
                    {
                        int x = r.TryGetProperty("x", out var px) ? px.GetInt32() : 0;
                        int y = r.TryGetProperty("y", out var py) ? py.GetInt32() : 0;
                        int w = r.TryGetProperty("w", out var pw) ? pw.GetInt32() : 0;
                        int h = r.TryGetProperty("h", out var ph) ? ph.GetInt32() : 0;
                        regions.Add(new Rectangle(x, y, w, h));
                    }
                }
                if (string.IsNullOrEmpty(textureAsset)) return (null, regions.Count > 0 ? regions : null);

                var rm = MountNode?.OwnerScene?.Game?.Services
                    .GetService(typeof(StoneEngine.Core.IResourceManager)) as StoneEngine.Core.IResourceManager;
                try
                {
                    var bytes = rm?.Load<byte[]>(textureAsset!);
                    if (bytes != null) return (bytes, regions.Count > 0 ? regions : null);
                }
                catch { /* 回退到按地图目录解析 */ }
                return (ResourceHelper.LoadBytes(textureAsset!, baseDir), regions.Count > 0 ? regions : null);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TileMapRenderer] .sepa 解析失败 '{imageUri}'：{ex.Message}");
                return (null, null);
            }
        }
        private void OnTileMapDataChanged(object? sender, EventArgs e)
        {
            _texturesLoaded = false;
            LoadContentCore();
        }

        private void OnTileMapTileChanged(object? sender, TileChangedEventArgs e)
        {
            var tileMap = GetTileMap();
            if (tileMap?.Data == null) return;

            if (tileMap.Data.CenterReference == TileMapCenterReference.NonEmptyBounds)
            {
                tileMap.RecomputeCenters();
            }
        }

        private void TryEnsureRendererInstalled()
        {
            var game = MountNode?.OwnerScene?.Game;
            if (game == null) return;
            try { GridRendererInstaller.EnsureInstalled(game); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TileMapRenderer] 渲染器注册失败：{ex.Message}");
            }
        }

        protected override void LoadContentCore()
        {
            base.LoadContentCore();
            var tileMap = GetTileMap();
            var data = tileMap?.Data;
            if (data == null || _texturesLoaded) return;

            var game = MountNode?.OwnerScene?.Game;
            GraphicsDevice? gd = game?.GraphicsDevice;
            DebugLoadHadNoGraphicsDevice = gd == null;
            string baseDir = data.BaseDirectory ?? game?.RunningDirectory ?? "";

            // ★ 重装前先清空运行时瓦片集（不 Dispose）：否则每次 DataChanged
            //   （保存后重绑 / 外部工具改文件热重载）都会把瓦片集再追加一遍 ⇒ 调色板越用越多。
            GetTileMap()?.DetachTilesetsForReload();
            foreach (var ts in data.Tilesets)
            {
                if (ts.PerTileImageUris != null && ts.PerTileImageUris.Count > 0)
                {
                    var runtimeTileset = new Tileset(ts);
                    foreach (var kv in ts.PerTileImageUris)
                    {
                        Texture2D? tileTex = null;
                        if (gd != null)
                        {
                            try
                            {
                                var raw = ResourceHelper.LoadBytes(kv.Value, baseDir);
                                using var ms = new System.IO.MemoryStream(raw);
                                tileTex = Texture2D.FromStream(gd, ms);
                                _fromStreamTextures.Add(tileTex);
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine(
                                    $"[TileMapRenderer] Per-Tile 纹理加载失败 '{kv.Value}'（localId={kv.Key}）：{ex.Message}");
                            }
                        }
                        if (tileTex != null)
                            runtimeTileset.PerTileTextures![kv.Key] = tileTex;
                    }
                    tileMap.AddTileset(runtimeTileset);
                    continue;
                }

                Texture2D? atlasTex = TextureResolver?.Invoke(ts);
                bool fromStream = false;
                List<Microsoft.Xna.Framework.Rectangle>? sepaRegions = null;   // .sepa 区域表（区域模式切片的唯一依据）
                if (atlasTex == null && gd != null && !string.IsNullOrEmpty(ts.ImageUri))
                {
                    try
                    {
                        (byte[]? raw, sepaRegions) = ResolveAtlasImage(bytes: ts.ImageUri, baseDir);
                        if (raw != null)
                        {
                            using var ms = new System.IO.MemoryStream(raw);
                            atlasTex = Texture2D.FromStream(gd, ms);
                            fromStream = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[TileMapRenderer] 瓦片集纹理加载失败 '{ts.ImageUri}'：{ex.Message}");
                    }
                }
                if (atlasTex != null)
                {
                    if (fromStream) _fromStreamTextures.Add(atlasTex);
                    var runtimeAtlas = new Tileset(atlasTex, ts);
                    if (sepaRegions is { Count: > 0 })
                    {
                        // ★ .sepa：瓦片数 = 区域数（不再由网格参数推算），切片走区域原始矩形
                        runtimeAtlas.AtlasRegions = sepaRegions;
                        ts.TileCount = sepaRegions.Count;
                        if (sepaRegions[0].Width > 0 && ts.TileWidth <= 1) ts.TileWidth = sepaRegions[0].Width;
                        if (sepaRegions[0].Height > 0 && ts.TileHeight <= 1) ts.TileHeight = sepaRegions[0].Height;
                        ts.Columns = 1;   // 区域表模式下 Columns 无意义（EffectiveColumns 也不会被用到）
                    }
                    tileMap.AddTileset(runtimeAtlas);
                }
            }
            tileMap.SortTilesets();
            _texturesLoaded = true;
        }

        /// <summary>懒创建 1×1 白色像素（无图集兜底用；随 <see cref="UnloadContentCore"/> 释放）。</summary>
        private Texture2D EnsureFallbackPixel(GraphicsDevice gd)
        {
            if (_fallbackPixel == null || _fallbackPixel.IsDisposed)
            {
                _fallbackPixel = new Texture2D(gd, 1, 1);
                _fallbackPixel.SetData(new[] { Color.White });
            }
            return _fallbackPixel;
        }

        protected override void UnloadContentCore()
        {
            _fallbackPixel?.Dispose();
            _fallbackPixel = null;
            if (_tileMap != null)
            {
                if (_tileMapDataChangedSubscribed)
                {
                    _tileMap.DataChanged -= OnTileMapDataChanged;
                    _tileMapDataChangedSubscribed = false;
                }
                if (_tileMapTileChangedSubscribed)
                {
                    _tileMap.TileChanged -= OnTileMapTileChanged;
                    _tileMapTileChangedSubscribed = false;
                }
            }
            var tileMap = GetTileMap();
            tileMap.ClearTilesets();
            _fromStreamTextures.Clear();
            _texturesLoaded = false;
            // 最后调用，重复执行安全
            UnregisterShadowOccluder();
            base.UnloadContentCore();
        }

        public void Update(GameTime gameTime)
        {
            var tileMap = GetTileMap();
            if (tileMap?.Tilesets.Count == 0) return;
            AdvanceAnimationTime(gameTime);
        }

        private void AdvanceAnimationTime(GameTime gameTime)
        {
            var tileMap = GetTileMap();
            if (tileMap?.Tilesets.Count == 0) return;
            long tick = gameTime.TotalGameTime.Ticks;
            if (tick == _animLastUpdateTick) return;
            _animLastUpdateTick = tick;
            long dtMs = (long)gameTime.ElapsedGameTime.TotalMilliseconds;
            if (dtMs <= 0) return;
            for (int i = 0; i < tileMap.Tilesets.Count; i++) tileMap.Tilesets[i].AnimationTimeMs += dtMs;
        }

        /// <summary>
        /// <b>相机可见格区间</b>（含两端；<c>minX &gt; maxX</c> 表示无可见格）。
        /// <para>
        /// 口径：把视口两角经<b>相机逆矩阵</b>换到"渲染目标/设计空间"，再减节点世界位置、渲染器偏移、
        /// 层偏移、加回居中参考 ⇒ 得到<b>层本地矩形</b>；然后统一交给
        /// <see cref="TileProjection.CellRangeForLocalRect"/> 做<b>保守超集</b>的格区间（三朝向一套逻辑）。
        /// 旧实现对等距/错位各写一套经验公式（错位还漏了奇数行半格位移、边界差一行）。
        /// </para>
        /// </summary>
        public (int minX, int minY, int maxX, int maxY) ComputeVisibleTileRange(ICamera2D? cam, int vpW, int vpH, int layerIndex = 0)
        {
            var tileMap = GetTileMap();
            var data = tileMap?.Data;
            if (data == null) return (0, 0, -1, -1);

            int tw = Math.Max(1, data.TileWidth), th = Math.Max(1, data.TileHeight);
            Vector2 worldPos = MountNode?.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            Vector2 localOffset = Position;

            Vector2 refCenter = Vector2.Zero;
            Vector2 layerOff = Vector2.Zero;
            if (tileMap.Layers.Count > layerIndex)
            {
                refCenter = (data.CenterScope == TileMapCenterScope.WholeMap)
                    ? tileMap.WholeMapCenter
                    : (layerIndex < tileMap.LayerCenters.Count ? tileMap.LayerCenters[layerIndex] : Vector2.Zero);
                layerOff = tileMap.Layers[layerIndex].Data.Offset;
            }

            if (cam == null)
                return (0, 0, data.Width - 1, data.Height - 1);

            // 视口两角在渲染目标空间（虚拟分辨率 / 设计空间）→ 世界：显式逆相机矩阵。
            // 不用 ScreenToWorld——那是窗口像素（含呈现变换）语义。
            // ★ 世界 → 节点本地还要过"逆节点变换"（逆旋转 + 逆缩放）：瓦片的格几何是在
            //   **节点未缩放未旋转的本地空间**里铺的，漏掉逆旋转 ⇒ 节点一转就漏画/多画。
            Matrix inv = cam.GetInverseMatrix();
            float nodeRot = MountNode?.Transform?.GetWorldRotation2D() ?? 0f;
            Vector2 nodeScale = MountNode?.Transform?.GetWorldScale2D() ?? Vector2.One;
            Vector2 ToLocal(Vector2 screenSpace)
            {
                Vector2 world = Vector2.Transform(screenSpace, inv);
                Vector2 local = TileProjection.WorldToNodeLocal(world, worldPos, nodeRot, nodeScale);
                return local - localOffset - layerOff + refCenter;
            }

            Vector2 tl = ToLocal(Vector2.Zero);
            Vector2 br = ToLocal(new Vector2(vpW, vpH));

            // ★ 相机旋转/切变时"轴对齐矩形"不再是可见区域的正确描述：取四角的外接矩形兜住（保守）
            Vector2 tr = ToLocal(new Vector2(vpW, 0f));
            Vector2 bl = ToLocal(new Vector2(0f, vpH));
            float minLX = MathF.Min(MathF.Min(tl.X, br.X), MathF.Min(tr.X, bl.X));
            float maxLX = MathF.Max(MathF.Max(tl.X, br.X), MathF.Max(tr.X, bl.X));
            float minLY = MathF.Min(MathF.Min(tl.Y, br.Y), MathF.Min(tr.Y, bl.Y));
            float maxLY = MathF.Max(MathF.Max(tl.Y, br.Y), MathF.Max(tr.Y, bl.Y));

            var rect = new StoneEngine.Core.RectangleF(minLX, minLY, maxLX - minLX, maxLY - minLY);
            // 正交/等距的反解是仿射的（四角极值即全局极值，pad=0 足够）；错位按行分段 ⇒ 留 1 格余量
            int pad = data.Orientation == TileMapOrientation.Staggered ? 1 : 0;
            var (x0, x1, y0, y1) = TileProjection.CellRangeForLocalRect(data.Orientation, rect,
                data.Width, data.Height, tw, th, pad);
            // ★★ 顺序必须显式写名：TileProjection 返回的是 **(X0, X1, Y0, Y1)**（列区间在前），
            //    而本方法对外是 **(minX, minY, maxX, maxY)** —— 直接 `return TileProjection...` 会把
            //    Y0 当成 minY、X1 当成 maxX，调用方读到 `minY > maxY` ⇒ **整层被剔除、瓦片一帧都不画**
            //    （实际踩过：画面只剩编辑器选中轮廓，因为轮廓不走可见区间）。
            return (minX: x0, minY: y0, maxX: x1, maxY: y1);
        }

        public void SubmitRenderCall(GridRenderContext ctx, GameTime gameTime)
        {
            var tileMap = GetTileMap();
            var data = tileMap?.Data;
            if (tileMap == null || data == null) return;

            DebugDrawnTiles = 0;
            DebugSkippedNoTileset = 0;
            DebugSkippedNoTexture = 0;
            DebugFallbackTiles = 0;
            DebugSkippedLayers = 0;
            DebugTilesetCount = tileMap.Tilesets.Count;
            DebugLastRange = (0, 0, -1, -1);

            // 每帧驱动 chunk 流式调度（Resident 模式为空操作）。
            // 必须先于瓦片集检查：调度属数据层职责——程序化地图（未配瓦片集）同样
            // 依赖它装载块（碰撞/事件组件与 NotifyFrame 驱动的存档调度都不该被渲染配置拦住）。
            tileMap.NotifyFrame(ctx.Camera, ctx.ViewportWidth, ctx.ViewportHeight);

            // ★ 无瓦片集不再整段早退：开启单色兜底时要继续遍历格子画占位块
            //   （否则新建地图/未配 .sepa 时画笔写入的 GID 完全不可见，用户以为"画不上"）。
            if (tileMap.Tilesets.Count == 0 && !FallbackTileRendering) return;

            AdvanceAnimationTime(gameTime);

            // —— 解析本帧逐精灵像素对齐参数 ——
            // 启用条件：显式开关 或 相机 PixelSnap 开启（联动，一个开关管全链路）。
            // 视图须为纯缩放+平移（M12/M21≈0，即 Rotation≈0），M11 即 zoom。
            _snapM11 = float.NaN;
            bool snapEnabled = SpritePixelSnap
                || (ctx.Camera is Camera2D cam2d && cam2d.PixelSnap && MathF.Abs(cam2d.Rotation) < 1e-4f);
            if (snapEnabled && ctx.Camera != null)
            {
                Matrix vm = ctx.Camera.GetViewMatrix();
                if (MathF.Abs(vm.M12) < 1e-4f && MathF.Abs(vm.M21) < 1e-4f && vm.M11 > 1e-4f)
                {
                    _snapM11 = vm.M11;
                    _snapTx = vm.M41;
                    _snapTy = vm.M42;
                }
            }

            int tw = data.TileWidth, th = data.TileHeight;
            Vector2 origin = MountNode?.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            origin += Position;
            SpriteBatch sb = ctx.SpriteBatch;

            for (int li = 0; li < tileMap.Layers.Count; li++)
            {
                var layer = tileMap.Layers[li];
                if (!layer.Data.Visible) continue;
                if ((layer.Mask & TileLayerMask.Render) == 0) continue;
                Color color = Color.White * layer.Data.Opacity;

                var layerOff = layer.Data.Offset;
                Vector2 refCenter = (data.CenterScope == TileMapCenterScope.WholeMap)
                    ? tileMap.WholeMapCenter
                    : (li < tileMap.LayerCenters.Count ? tileMap.LayerCenters[li] : Vector2.Zero);
                Vector2 layerOrigin = new Vector2(origin.X + layerOff.X - refCenter.X, origin.Y + layerOff.Y - refCenter.Y);

                var (minX, minY, maxX, maxY) = ComputeVisibleTileRange(ctx.Camera, ctx.ViewportWidth, ctx.ViewportHeight, li);
                // 节点缩放 ⇒ 一格占更多世界空间：可见范围向外扩（多画几格无害，少画会缺口）
                // ★ 节点缩放时不做精细剔除：可见格区间是按**未缩放**格尺寸算的，缩放后同一区间对应的世界范围
                //   与画面不一致 ⇒ 会漏画（用户实测"缩放后实际区域被错误剔除"）。缩放节点的正确做法是
                //   在缩放后的格空间里重算区间；这里先取**整图**（正确性优先），并给一个尺寸上限避免超大图爆帧。
                var scaleNow = tileMap.Transform?.GetWorldScale2D() ?? Vector2.One;
                bool scaled = MathF.Abs(MathF.Abs(scaleNow.X) - 1f) > 0.0001f
                           || MathF.Abs(MathF.Abs(scaleNow.Y) - 1f) > 0.0001f;
                if (scaled)
                {
                    if ((long)data.Width * data.Height <= 512L * 512L)
                    {
                        minX = 0; minY = 0; maxX = data.Width - 1; maxY = data.Height - 1;
                    }
                    else
                    {
                        int pad = (int)MathF.Ceiling(MathF.Max(MathF.Abs(scaleNow.X), MathF.Abs(scaleNow.Y))) + 2;
                        minX -= pad; minY -= pad; maxX += pad; maxY += pad;
                    }
                }
                if (minX > maxX || minY > maxY) { DebugSkippedLayers++; continue; }
                DebugLastRange = (minX, minY, maxX, maxY);

                var chunked = layer.ChunkedGrid;
                if (chunked != null)
                {
                    // 分块模式：可见区间 → chunk 区间 → 块内夹取后 ushort span 直读（零分配）。
                    // 未装载块（Streaming 模式相机外）按"全空"跳过。
                    int cs = chunked.ChunkSize;
                    int cMinX = minX / cs, cMaxX = maxX / cs;
                    int cMinY = minY / cs, cMaxY = maxY / cs;
                    for (int cy = cMinY; cy <= cMaxY; cy++)
                    for (int cx = cMinX; cx <= cMaxX; cx++)
                    {
                        if (!chunked.TryGetChunkView(cx, cy, out var view)) continue;
                        int lx0 = Math.Max(minX - view.OriginX, 0);
                        int lx1 = Math.Min(maxX - view.OriginX, view.Width - 1);
                        int ly0 = Math.Max(minY - view.OriginY, 0);
                        int ly1 = Math.Min(maxY - view.OriginY, view.Height - 1);
                        for (int ly = ly0; ly <= ly1; ly++)
                        {
                            var row = view.Span.Slice(ly * view.Width + lx0, lx1 - lx0 + 1);
                            int gy = view.OriginY + ly;
                            int gxBase = view.OriginX + lx0;
                            for (int i = 0; i < row.Length; i++)
                            {
                                int gid = row[i];
                                if (gid == 0) continue;
                                DrawTile(sb, tileMap, data, layerOrigin, color, tw, th, gxBase + i, gy, gid, li);
                            }
                        }
                    }
                }
                else
                {
                    // 稠密模式：原逐格循环（行为与升级前一致）
                    for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        int gid = layer[x, y];
                        if (gid == 0) continue;
                        DrawTile(sb, tileMap, data, layerOrigin, color, tw, th, x, y, gid, li);
                    }
                }
            }
        }

        /// <summary>
        /// 绘制单个瓦片（从 SubmitRenderCall 内层循环提取，两模式共用）。
        /// <para>
        /// ★ <paramref name="layerIndex"/> 必须传当前图层：多层瓦片集的 <c>FirstGid</c> 可以相同
        /// （WinForms 导出的"每层一个瓦片集"就是），只有图层自己知道该用哪个瓦片集来解释 GID。
        /// </para>
        /// </summary>
        private void DrawTile(SpriteBatch sb, TileMap tileMap, TileMapData data, Vector2 layerOrigin,
            Color color, int tw, int th, int x, int y, int gid, int layerIndex)
        {
            var ts = tileMap.FindTilesetForGid(layerIndex, gid);
            Texture2D? tex = ts?.GetTileTexture(gid);
            bool fallback = tex == null && FallbackTileRendering;
            if (tex == null)
            {
                if (!fallback)
                {
                    if (ts == null) DebugSkippedNoTileset++;
                    else DebugSkippedNoTexture++;
                    return;
                }
                tex = EnsureFallbackPixel(sb.GraphicsDevice);
                DebugFallbackTiles++;
            }
            DebugDrawnTiles++;
            DebugDrawnTilesTotal++;
            // 关键修复：
            //  · Per-Tile 模式：每张瓦片是独立纹理，源矩形必须使用纹理真实尺寸；
            //    否则 TilesetData.TileWidth（网格大小 64）可能大于实际纹理（16x16），
            //    导致采样越界，出现纹理错位/空白。
            //  · 图集模式：GetSourceRect 按 TilesetData.TileWidth/Height + spacing/margin 切片，正确。
            // 目标矩形 dst 始终使用 TileMapData.TileWidth/Height（网格大小）：
            // SpriteBatch.Draw 会自动将 src 缩放到 dst，完成 16→64 等比例缩放。
            Rectangle src;
            if (fallback)
            {
                // 1×1 白色像素 → 拉伸成整格；颜色由 GID 决定（与编辑器调色板同一张表）
                src = new Rectangle(0, 0, 1, 1);
                color = TileFallbackPalette.ForGid(gid, CustomFallbackColors) * (color.A / 255f);
            }
            else if (ts!.IsPerTileMode)
            {
                src = new Rectangle(0, 0, tex.Width, tex.Height);
            }
            else
            {
                src = ts.GetSourceRect(gid - ts.FirstGid);
            }
            // —— 落点：统一走 TileProjection（三朝向一份公式）——
            // 正交 = 格矩形左上角；等距 = 菱形外接矩形的左上角（锚点左移半个瓦片宽）；
            // 错位 = 行步进 th/2、奇数行右移 tw/2 的格矩形左上角。
            // ★ 绘制顺序 = y 外 x 内（行优先）就是三朝向都成立的画家顺序：
            //   正交/错位按行；等距下"贴图矩形互相重叠"只可能发生在格空间 4 邻域内，
            //   而它们的 (x+y) 恰好相差 1 ⇒ 行优先与"按 x+y 升序"等价（无需额外排序）。
            Vector2 drawPos = TileProjection.CellDrawPosition(data.Orientation, x, y, tw, th);
            float px = layerOrigin.X + drawPos.X;
            float py = layerOrigin.Y + drawPos.Y;

            // ★ 节点缩放：把"层原点 + 格偏移"整体按节点世界缩放变换（与编辑器叠加层/选中轮廓同一约定），
            //   否则节点缩放时轮廓会跟着缩放、而瓦片不动（用户实测反馈）。
            // ★ 节点旋转：同一变换链里再加"绕节点世界原点旋转 θ"——物理体（RigidBody2D 把节点世界旋转
            //   同步给刚体）就是这么摆的；渲染漏掉旋转 ⇒ 画面是平的、碰撞是斜的（实测症状：
            //   角色沿看不见的斜面移动 / 卡住 / 落地高度每次不同）。
            var nodePos = tileMap.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            var nodeScale = tileMap.Transform?.GetWorldScale2D() ?? Vector2.One;
            float nodeRot = tileMap.Transform?.GetWorldRotation2D() ?? 0f;
            float nsx = Math.Abs(nodeScale.X), nsy = Math.Abs(nodeScale.Y);
            if (MathF.Abs(nsx - 1f) > 0.0001f || MathF.Abs(nsy - 1f) > 0.0001f)
            {
                float ox = nodePos.X + (layerOrigin.X - nodePos.X) * nsx;
                float oy = nodePos.Y + (layerOrigin.Y - nodePos.Y) * nsy;
                px = ox + (px - layerOrigin.X) * nsx;
                py = oy + (py - layerOrigin.Y) * nsy;
                tw = Math.Max(1, (int)MathF.Round(tw * nsx));
                th = Math.Max(1, (int)MathF.Round(th * nsy));
            }
            if (MathF.Abs(nodeRot) > 0.0001f)
            {
                // 位置绕节点世界原点旋转 + 精灵自身按同角度旋转（origin = 左上角）⇒
                // 等价于"整个瓦片矩形被 R(θ) 变换"，与场景图/物理体逐点一致。
                var rotated = TileProjection.NodeLocalToWorld(new Vector2(px, py), nodePos, nodeRot,
                    Vector2.One);
                px = rotated.X;
                py = rotated.Y;
                sb.Draw(tex, new Vector2(px, py), src, color, nodeRot, Vector2.Zero,
                        new Vector2(tw / (float)Math.Max(1, src.Width), th / (float)Math.Max(1, src.Height)),
                        SpriteEffects.None, 0f);
                return;
            }
            // —— 逐精灵像素对齐（SpritePixelSnap / 相机 PixelSnap 联动）——
            // 四角分别变换到 RT 像素空间取整后反解回世界空间，用浮点 scale 提交：
            // 保证每个瓦片的左上角与右下边界都稳定落在整数 RT 像素上——
            // 非整数 zoom 时"整数世界坐标 × zoom"本身是半像素，这是相机端
            // PixelSnap（只对齐视图平移项）管不到的最后一段亚像素。
            // zoom=1 且视图平移已整（相机 PixelSnap）时结果与原 dst 完全一致，零额外误差。
            if (!float.IsNaN(_snapM11))
            {
                float z = _snapM11;
                float rx0 = MathF.Round(px * z + _snapTx);
                float ry0 = MathF.Round(py * z + _snapTy);
                float rx1 = MathF.Round((px + tw) * z + _snapTx);
                float ry1 = MathF.Round((py + th) * z + _snapTy);
                float wx = (rx0 - _snapTx) / z;
                float wy = (ry0 - _snapTy) / z;
                float ww = (rx1 - rx0) / z;
                float wh = (ry1 - ry0) / z;
                sb.Draw(tex, new Vector2(wx, wy), src, color, 0f, Vector2.Zero,
                        new Vector2(ww / src.Width, wh / src.Height), SpriteEffects.None, 0f);
                return;
            }

            var dst = new Rectangle((int)MathF.Round(px), (int)MathF.Round(py), tw, th);
            sb.Draw(tex, dst, src, color);
        }

        protected override void Disposing(bool isDisposing)
        {
            // 释放前必须先摘掉 BakeOccluders：否则下一帧 Light2DRenderer 尝试调用
            // 已释放对象的 SubmitShadowOcclusion 会导致 NRE 或访问已释放的 RenderTarget
            UnregisterShadowOccluder();
            UnloadContentCore();
            base.Disposing(isDisposing);
        }
    }
}
