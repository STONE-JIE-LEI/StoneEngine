using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Resources;
using StoneEngine.Tilemap.Chunking;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 瓦片地图节点：瓦片地图系统的核心入口。
    /// 
    /// 架构分层：
    /// - Cell (网格单元格结构体)：网格数据层的统一最小单位（坐标 + 值）
    /// - Grid (通用网格数据结构)：以 Cell[] 行优先存储，不包含任何瓦片地图概念
    /// - TileLayer (瓦片图层)：内部持有 Grid，暴露瓦片操作 API
    /// - TilesetCollection / TileLayerCollection：运行期瓦片集 / 图层集合，自带变更通知与查询能力
    /// - TileMap (本类)：持有瓦片地图特定逻辑（瓦片集、图层、居中、坐标转换等）
    /// - TileMapRenderer (瓦片地图渲染组件)：从 TileMap 读取数据进行渲染
    /// 
    /// 设计原则：
    /// - TileMap 是瓦片地图 API 的唯一入口
    /// - 瓦片操作外接到 TileLayer，TileMap 只是代理转发
    /// - 图层集合是唯一真源：TileMap 只往集合里增删，由集合事件驱动同步 TileMapData.Layers、
    ///   居中缓存与公共图层事件，避免"列表 / 数据 / 缓存"三份状态各自为政
    /// - 瓦片地图特有概念（GID、瓦片集、图层、方向、居中）全部在此实现
    /// </summary>
    public sealed partial class TileMap : Node, StoneEngine.Core.IWorldBoundsProvider, StoneEngine.Core.IEditorNodePolicy
    {
        private TileMapRenderer? _renderer;
        private TileMapData? _data;
        private ChunkManager? _chunkManager;
        private string? _saveDirectory;
        private readonly TilesetCollection _tilesets = new();
        private readonly TileLayerCollection _layers = new();
        private readonly List<Vector2> _layerCenters = new();
        private Vector2 _wholeMapCenter = Vector2.Zero;

        /// <summary>
        /// 图层重建期间置 true：集合事件只维护 TileMap 内部并行缓存，
        /// 不回写 <c>_data.Layers</c>、也不转发公共图层事件（避免"数据源 → 集合 → 数据源"回环）。
        /// </summary>
        private bool _suppressLayerSync;

        /// <summary>构造瓦片地图节点并挂接集合变更事件。</summary>
        public TileMap()
        {
            HookLayerEvents();
        }

        /// <inheritdoc />
        public string ViewportMode => StoneEngine.Core.EditorViewportModes.Tilemap;

        /// <inheritdoc />
        public bool IsTransformLocked => false;

        /// <inheritdoc />
        public bool IsComponentLocked(string componentTypeKey) => false;

        /// <summary>
        /// 构造瓦片地图节点并指定 Guid。
        /// <para>
        /// 供存档系统以稳定身份重建实体（<c>Activator.CreateInstance(t, guid)</c>），
        /// 以及场景为需要跨进程保持身份的骨架节点分配确定性 Guid（见 <c>Scene.SkeletonGuid</c>）。
        /// </para>
        /// </summary>
        /// <param name="guid">节点唯一标识；传 <see cref="Guid.Empty"/> 表示自动生成。</param>
        public TileMap(Guid guid) : base(guid)
        {
            HookLayerEvents();
        }

        /// <summary>挂接图层集合变更事件（两个构造函数共用）。</summary>
        private void HookLayerEvents()
        {
            _layers.ItemAdded += OnLayerCollectionItemAdded;
            _layers.ItemRemoved += OnLayerCollectionItemRemoved;
            _layers.ItemReplaced += OnLayerCollectionItemReplaced;
            _layers.ItemMoved += OnLayerCollectionItemMoved;
            _layers.Cleared += OnLayerCollectionCleared;
        }

        /// <summary>
        /// <b>地图数据资产名</b>（Content 相对路径去扩展名，如 <c>maps/level1</c>；对应 <c>.setmx</c> 文件）。
        /// <para>
        /// ★ 这是 TileMap <b>节点自身的固有属性</b>（不是渲染组件的）—— 检查器里显示在「节点属性」区块，
        /// 与组件属性共用同一套读写/撤销/落盘通路（<c>SceneNodeData.Properties</c>）。
        /// </para>
        /// <para>
        /// 编辑器里是「瓦片地图」资源下拉（<see cref="ScenePropertyAssetType.TileMap"/>）；
        /// 装载由 <c>SceneTileMapBinder</c> 负责（文档只存名字，IO 与解析集中在绑定器），
        /// 装载后 <see cref="SetData"/> 到本节点。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "瓦片地图", Label = "地图数据", Order = 0,
            AssetType = ScenePropertyAssetType.TileMap)]
        public string? MapAssetName { get; set; }

        /// <summary>
        /// <b>瓦片编辑模式</b>（编辑器功能入口）。
        /// <para>
        /// 这只是一个"身份标识"方法：真正的实现在编辑器里（<c>SceneActionRegistry</c> 分派到
        /// 编辑器的瓦片编辑会话 + 面板 + 视口叠加层）。运行时调用没有意义，故直接抛。
        /// </para>
        /// <para>与 <c>RigidBody2D.GenerateCollider</c> 同一套约定：<c>Kind = OpenDialog</c> 的动作
        /// <b>必须</b>在编辑器 <c>EditorUi</c> 构造时注册处理器，否则检查器点按钮只会得到"没有已注册的处理器"。</para>
        /// </summary>
        // ★ 刻意**不加** [SceneAction]：检查器的「地图数据」资源下拉右侧已经有「编辑」按钮（AssetEditorRegistry 路由），
        //   再在「操作」里列一个「瓦片编辑模式」是重复入口（用户反馈："显得很多余，可以直接删除"）。
        //   方法保留为公开 API（编辑器以外也能自己挂入口），只是不再进检查器的操作区。
        public void EnterTileEditMode()
            => throw new NotSupportedException(
                "「瓦片编辑模式」是编辑器功能：请由编辑器分派（SceneActionRegistry），不要在运行时调用。");

        private StoneEngine.Core.RectangleF _contentBoundsCache;
        private bool _contentBoundsDirty = true;
        private int _contentBoundsSignature;

        /// <summary>
        /// <b>非空瓦片形状的并集包围盒</b>（本地空间）：可见且带 <see cref="TileLayerMask.Render"/> 的层里，
        /// 所有 <c>GetTile != 0</c> 的<b>格形状</b>（正交/错位 = 格矩形，等距 = 菱形）取并集。
        /// 全空时回退到整图包围盒（否则选中框会退化成一个点）。
        /// <para>缓存：层数/尺寸/<b>朝向</b>/层偏移/掩码/可见性签名变化、或收到 <c>TileChanged</c> 时失效。</para>
        /// </summary>
        public StoneEngine.Core.RectangleF GetLocalContentBounds()
        {
            var data = _data;
            if (data == null || _layers.Count == 0) return GetLocalPickBounds();

            int signature = data.Width * 397 ^ data.Height * 31 ^ data.TileWidth ^ (data.TileHeight << 8)
                ^ ((int)data.Orientation * 13);
            for (int i = 0; i < _layers.Count; i++)
            {
                var ld = _layers[i]?.Data;
                if (ld == null) continue;
                signature = signature * 31 + (ld.Visible ? 1 : 0) + (int)_layers[i].Mask * 7;
                signature = signature * 31 + (int)MathF.Round(ld.OffsetX * 10f);
                signature = signature * 31 + (int)MathF.Round(ld.OffsetY * 10f);
            }
            if (!_contentBoundsDirty && signature == _contentBoundsSignature) return _contentBoundsCache;

            var nodeWorld = Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            bool any = false;
            for (int i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer?.Data == null || !layer.Data.Visible) continue;
                if ((layer.Mask & TileLayerMask.Render) == 0) continue;
                var origin = GetLayerWorldOrigin(i) - nodeWorld
                    + new Vector2(layer.Data.OffsetX, layer.Data.OffsetY);
                for (int y = 0; y < data.Height; y++)
                {
                    for (int x = 0; x < data.Width; x++)
                    {
                        if (GetTile(i, x, y) == 0) continue;
                        // ★ 用"格形状"的外接矩形（等距 = 菱形外接矩形），不是"格索引 × 格尺寸"
                        var b = TileProjection.CellShapeBounds(data.Orientation, x, y,
                            Math.Max(1, data.TileWidth), Math.Max(1, data.TileHeight));
                        if (origin.X + b.X < minX) minX = origin.X + b.X;
                        if (origin.Y + b.Y < minY) minY = origin.Y + b.Y;
                        if (origin.X + b.Right > maxX) maxX = origin.X + b.Right;
                        if (origin.Y + b.Bottom > maxY) maxY = origin.Y + b.Bottom;
                        any = true;
                    }
                }
            }

            _contentBoundsSignature = signature;
            _contentBoundsDirty = false;
            _contentBoundsCache = any
                ? new StoneEngine.Core.RectangleF(minX, minY, maxX - minX, maxY - minY)
                : GetLocalPickBounds();
            return _contentBoundsCache;
        }

        /// <summary>
        /// <b>非空瓦片的轮廓线</b>（本地空间的线段集合）：取所有非空格<b>格形状的边</b>，把两格共用的同一条边抵消
        /// ⇒ 得到的是真正的轮廓（含内部空洞的边界），而不是"非空区域的紧致矩形"。
        /// <para>
        /// ★ 三种朝向统一走 <see cref="TileProjection.CellQuad"/>：正交 = 方格阶梯；等距 = 菱形阶梯
        /// （菱形恰好铺满平面，公共边全抵消）；错位 = 错位矩形（同一行内公共竖边抵消；因行步进是
        /// <c>th/2</c>，相邻两行的格在垂直方向搭接半格 ⇒ 那里不会抵消，会留下一道行缝 —— 这是该排布的
        /// 数学后果，不是缺陷）。
        /// </para>
        /// </summary>
        /// <param name="maxSegments">线段数上限（超限返回空集合，避免超大图每帧生成几十万条线）。</param>
        /// <returns>线段列表（A→B，本地空间；首尾相接顺序不保证）。</returns>
        public List<(Vector2 A, Vector2 B)> GetLocalContentOutline(int maxSegments = 20000)
            => GetLocalContentOutlineCore(TileLayerMask.None, maxSegments);

        /// <summary>
        /// <b>按掩码排除后的非空瓦片轮廓线</b>：与 <see cref="GetLocalContentOutline"/> 同源，
        /// 但跳过"层生效掩码命中 <paramref name="excludeMask"/> 任一位"的图层。
        /// <para>
        /// ★ 典型用途：编辑器给"<b>不参与某功能</b>的层"画独立轮廓（例如非碰撞层的蓝色阶梯轮廓，
        /// 与碰撞体橙色轮廓并存）—— 传入组件的 <c>EffectiveMask</c>
        /// （<b>不要</b>用 <c>HandledMask</c>：回退模式下后者不含 Render ⇒ 排除不掉任何层；
        /// 而 <c>EffectiveMask</c> 在回退模式下并入 Render ⇒ 排除后恰好为空，
        /// 语义正是"看得见的瓦片都参与该功能 ⇒ 没有'非参与'层"）。
        /// </para>
        /// <para>
        /// 为什么必须<b>按掩码生成</b>而不是"事后过滤已返回的线段"：返回值是两格公共边抵消后的
        /// 裸线段，<b>不携带层归属</b>，事后无法判断某条线来自哪层。
        /// </para>
        /// </summary>
        /// <param name="excludeMask">排除掩码（<see cref="TileLayerMask.None"/> = 不排除任何层，
        /// 等价于 <see cref="GetLocalContentOutline"/>）。</param>
        /// <param name="maxSegments">线段数上限（超限返回空集合）。</param>
        public List<(Vector2 A, Vector2 B)> GetLocalContentOutlineExcluding(
            TileLayerMask excludeMask, int maxSegments = 20000)
            => GetLocalContentOutlineCore(excludeMask, maxSegments);

        private List<(Vector2 A, Vector2 B)> GetLocalContentOutlineCore(
            TileLayerMask excludeMask, int maxSegments)
        {
            var data = _data;
            var result = new List<(Vector2, Vector2)>();
            if (data == null || _layers.Count == 0) return result;

            int tw = Math.Max(1, data.TileWidth), th = Math.Max(1, data.TileHeight);
            var nodeWorld = Transform?.GetWorldPosition2D() ?? Vector2.Zero;

            // 无向边 → 出现次数；同一段出现两次（相邻两格各贡献一次）即互相抵消。
            // 键按 1/64 像素量化，避免浮点误差让"同一条边"对不上（等距 hw 可能是 .5）。
            var edges = new Dictionary<(long, long, long, long), int>();
            Span<Vector2> quad = stackalloc Vector2[4];

            for (int i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer?.Data == null || !layer.Data.Visible) continue;
                if ((layer.Mask & TileLayerMask.Render) == 0) continue;
                // ★ 掩码排除（excludeMask = None 时恒不排除）：见 GetLocalContentOutlineExcluding 文档
                if (excludeMask != TileLayerMask.None && (layer.Mask & excludeMask) != 0) continue;
                var origin = GetLayerWorldOrigin(i) - nodeWorld
                    + new Vector2(layer.Data.OffsetX, layer.Data.OffsetY);

                for (int y = 0; y < data.Height; y++)
                {
                    for (int x = 0; x < data.Width; x++)
                    {
                        if (GetTile(i, x, y) == 0) continue;
                        TileProjection.CellQuad(data.Orientation, x, y, tw, th, quad);
                        for (int e = 0; e < 4; e++)
                        {
                            Vector2 a = quad[e] + origin;
                            Vector2 b = quad[(e + 1) & 3] + origin;
                            var key = EdgeKey(a, b);
                            edges[key] = edges.TryGetValue(key, out int c) ? c + 1 : 1;
                        }
                    }
                }
            }

            foreach (var kv in edges)
            {
                if (kv.Value != 1) continue;   // 2 = 被两格共用（内部边）⇒ 抵消；>2 视为退化
                Vector2 a = Unkey(kv.Key, first: true);
                Vector2 b = Unkey(kv.Key, first: false);
                result.Add((a, b));
                if (result.Count > maxSegments) { result.Clear(); return result; }
            }
            return result;

            static (long, long, long, long) EdgeKey(Vector2 a, Vector2 b)
            {
                long ax = (long)MathF.Round(a.X * 64f), ay = (long)MathF.Round(a.Y * 64f);
                long bx = (long)MathF.Round(b.X * 64f), by = (long)MathF.Round(b.Y * 64f);
                // 无向：端点排序，保证同一条边的两种方向得到同一个键
                return (ax < bx || (ax == bx && ay <= by)) ? (ax, ay, bx, by) : (bx, by, ax, ay);
            }

            static Vector2 Unkey((long, long, long, long) k, bool first)
                => first ? new Vector2(k.Item1 / 64f, k.Item2 / 64f) : new Vector2(k.Item3 / 64f, k.Item4 / 64f);
        }
        /// <summary>标记内容轮廓缓存失效（瓦片/图层变化时）。</summary>
        public void InvalidateContentBounds() => _contentBoundsDirty = true;
        /// <summary>渲染层组件</summary>
        public TileMapRenderer Renderer => _renderer!;

        /// <summary>
        /// <b>整张地图的本地空间包围盒</b>（所有可见图层的并集，含渲染器 <see cref="TileMapRenderer.Position"/> 偏移，
        /// <b>不含</b>节点自身的世界位置/缩放）。
        /// <para>
        /// 供编辑器视口拾取/选中框使用（<see cref="StoneEngine.Core.IWorldBoundsProvider"/>）：
        /// TileMap 没有 Sprite，若只按"到节点原点的距离"拾取，用户必须精确点中原点附近才能选中它。
        /// </para>
        /// <para>
        /// 计算口径与渲染一致：以第 0 层原点为基准（<c>GetLayerWorldOrigin</c> 含节点世界位置与居中参考），
        /// 再<b>减去节点世界位置</b>得到本地坐标；范围本身来自 <see cref="TileProjection.GridBounds"/>
        /// （等距会带负 X、错位行步进半格）。
        /// </para>
        /// </summary>
        /// <summary>
        /// <b>精确拾取判据：该本地点落在"真的摆了瓦片"的格子上才可拾取</b>（用户反馈：置空区域不该吃点击）。
        /// <para>
        /// 逐层换算（每层原点含渲染器偏移、层偏移与居中参考；再减节点世界位置得本地坐标），
        /// 命中的层必须可见且带 <see cref="TileLayerMask.Render"/>；格判定走
        /// <see cref="TileProjection.TryLocalToCell"/>（<b>三种朝向都精确</b>：等距按菱形划分，
        /// 错位按"最后绘制者获胜"逐候选，等价于"所见即所选"）。
        /// </para>
        /// </summary>
        /// <param name="localPoint">节点本地空间坐标。</param>
        public bool ContainsLocalPoint(Vector2 localPoint)
        {
            var data = _data;
            if (data == null || _layers.Count == 0) return false;

            int tw = Math.Max(1, data.TileWidth), th = Math.Max(1, data.TileHeight);
            var nodeWorld = Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            for (int i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer?.Data == null || !layer.Data.Visible) continue;
                if ((layer.Mask & TileLayerMask.Render) == 0) continue;
                var origin = GetLayerWorldOrigin(i) - nodeWorld
                    + new Vector2(layer.Data.OffsetX, layer.Data.OffsetY);

                float lx = localPoint.X - origin.X, ly = localPoint.Y - origin.Y;
                // 逐候选（错位最多 2 个）：先看"盖在上面"的格，空则继续看下一候选
                // ⇒ 命中判据与画面一致（该像素上真的画了瓦片）
                Span<(int X, int Y)> cands = stackalloc (int, int)[3];
                int n = TileProjection.CellCandidates(data.Orientation, lx, ly, tw, th, cands);
                for (int k = 0; k < n; k++)
                {
                    var (cx, cy) = cands[k];
                    if ((uint)cx >= (uint)data.Width || (uint)cy >= (uint)data.Height) continue;
                    if (GetTile(i, cx, cy) != 0) return true;
                }
            }
            return false;
        }
        /// <summary>
        /// <b>整图本地空间拾取/选中包围盒</b>（所有可见图层的并集 + 渲染器 <c>Position</c> 偏移 + 层偏移）。
        /// <para>范围来自 <see cref="TileProjection.GridBounds"/> —— 三种朝向统一口径：正交 <c>W·tw × H·th</c>；
        /// 等距是菱形点阵的跨度（<b>左上角为负</b>）；错位行步进 <c>th/2</c>、奇数行右移 <c>tw/2</c>。</para>
        /// </summary>
        public StoneEngine.Core.RectangleF GetLocalPickBounds()
        {
            var data = _data;
            if (data == null || _layers.Count == 0) return StoneEngine.Core.RectangleF.Empty;

            var grid = TileProjection.GridBounds(data.Orientation, data.Width, data.Height,
                Math.Max(1, data.TileWidth), Math.Max(1, data.TileHeight));

            // GetLayerWorldOrigin 的"世界"只叠了节点世界位置（旋转/缩放由渲染矩阵负责）
            // ⇒ 减去节点世界位置即得本地坐标，可直接交给调用方按 Transform 换算。
            var nodeWorld = Transform?.GetWorldPosition2D() ?? Vector2.Zero;

            bool any = false;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer?.Data == null || !layer.Data.Visible) continue;
                var origin = GetLayerWorldOrigin(i) - nodeWorld;
                origin += new Vector2(layer.Data.OffsetX, layer.Data.OffsetY);
                minX = Math.Min(minX, origin.X + grid.X);
                minY = Math.Min(minY, origin.Y + grid.Y);
                maxX = Math.Max(maxX, origin.X + grid.Right);
                maxY = Math.Max(maxY, origin.Y + grid.Bottom);
                any = true;
            }
            if (!any) return StoneEngine.Core.RectangleF.Empty;
            return new StoneEngine.Core.RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>地图数据</summary>
        public TileMapData? Data => _data;

        /// <summary>
        /// 瓦片集集合（运行时）。元素按 FirstGid 升序，增删会触发集合变更通知。
        /// <para>★ 2026-12-01 起为 <c>internal</c>：外部读用
        /// <c>StoneEngine.API.TilemapAPI</c>（<c>Tilesets/TilesetCount/TilesetAt/FindTileset</c>）。
        /// 直接暴露 <c>TilesetCollection</c>（继承 <c>Collection&lt;T&gt;</c>）会绕过
        /// GID ↔ 瓦片集绑定与分块索引维护。</para>
        /// </summary>
        internal TilesetCollection Tilesets => _tilesets;

        /// <summary>
        /// 图层集合（运行时）。集合内顺序即渲染顺序（后者覆盖前者）。
        /// <para>★ 2026-12-01 起为 <c>internal</c>：外部读用
        /// <c>StoneEngine.API.TilemapAPI</c>（<c>Layers/LayerCount/LayerAt/FindLayer</c>）；
        /// 增删图层走 <see cref="AddLayer"/> / <see cref="RemoveLayer"/> / <see cref="MoveLayer"/>
        /// —— 它们会同步碰撞层掩码、事件与绑定关系。</para>
        /// </summary>
        internal TileLayerCollection Layers => _layers;

        /// <summary>整图统一居中参考中心；公开以支持场景代码把瓦片坐标精确对齐到 TileMapRenderer 的像素坐标。</summary>
        public Vector2 WholeMapCenter => _wholeMapCenter;

        /// <summary>各图层独立居中参考中心缓存；与 WholeMapCenter 搭配使用即可复用渲染器的层原点计算。</summary>
        public IReadOnlyList<Vector2> LayerCenters => _layerCenters;

        /// <summary>获取指定图层 (0,0) 瓦片的世界坐标左上角（便于外部把 tile(x,y) → world）。</summary>
        public Vector2 GetLayerWorldOriginPublic(int layerIndex) => GetLayerWorldOrigin(layerIndex);

        /// <summary>瓦片 (tx,ty) → 该图层本地偏移（不含世界偏移）。正交=(x*tw, y*th)；等距/错位按 Orientation 换算。</summary>
        public Vector2 TileToLocalPublic(int x, int y, int layerIndex = 0) => TileToLocal(x, y, layerIndex);

        /// <summary>渲染配置（代理到 TileMapRenderer）</summary>
        public TileMapRenderConfiguration RenderConfiguration
        {
            get => _renderer?.RenderConfiguration ?? new TileMapRenderConfiguration();
            set { if (_renderer != null) _renderer.RenderConfiguration = value; }
        }

        /// <summary>纹理解析器（代理到 TileMapRenderer）</summary>
        public Func<TilesetData, Texture2D?>? TextureResolver
        {
            get => _renderer?.TextureResolver;
            set { if (_renderer != null) _renderer.TextureResolver = value; }
        }

        /// <summary>局部像素偏移（代理到 TileMapRenderer）</summary>
        public Vector2 Position
        {
            get => _renderer?.Position ?? Vector2.Zero;
            set { if (_renderer != null) _renderer.Position = value; }
        }

        /// <summary>数据变化事件</summary>
        public event EventHandler? DataChanged;

        /// <summary>
        /// 分块配置（默认启用，64×64 块，常驻模式）。
        /// <para><see cref="TileChunkingOptions.Enabled"/>=false 时完全回退到稠密 <see cref="Grid"/> 全图行为。</para>
        /// </summary>
        public TileChunkingOptions Chunking { get; set; } = new();

        /// <summary>
        /// 分块模式下是否保留图层数据源（<see cref="TileLayerData.Data"/> / <see cref="TileLayerData.ChunkSource"/>）。
        /// 默认 false = 切片后立即释放消除双份存储；调试时可置 true 保留。
        /// </summary>
        public bool KeepSourceData { get; set; }

        /// <summary>瓦片变化事件</summary>
        public event EventHandler<TileChangedEventArgs>? TileChanged;

        /// <summary>chunk 加载完成事件（转发自 <see cref="ChunkManager"/>）</summary>
        public event EventHandler<ChunkEventArgs>? ChunkLoaded;

        /// <summary>chunk 卸载完成事件（转发自 <see cref="ChunkManager"/>）</summary>
        public event EventHandler<ChunkEventArgs>? ChunkUnloaded;

        /// <summary>图层新增事件</summary>
        public event EventHandler<TileLayerEventArgs>? LayerAdded;

        /// <summary>图层移除事件</summary>
        public event EventHandler<TileLayerEventArgs>? LayerRemoved;

        /// <summary>图层顺序调整事件</summary>
        public event EventHandler<TileLayerMovedEventArgs>? LayerMoved;

        /// <summary>
        /// <b>改朝向</b>（正交 / 等距 / 错位）。格数据（GID 数组）本身不变，只是"格 → 本地坐标"的映射换了。
        /// <para>
        /// 必须走这个 API 而不是直接改 <c>Data.Orientation</c>：居中参考、内容包围盒缓存、
        /// 以及渲染/碰撞产物都依赖朝向，改完要重算并广播 <see cref="DataChanged"/>
        /// （碰撞体等产物组件据此重建；否则会留下按旧朝向摆的碰撞体）。
        /// </para>
        /// </summary>
        /// <param name="orientation">新朝向。</param>
        /// <returns>真的发生了变化返回 true（相同则空操作）。</returns>
        public bool SetOrientation(TileMapOrientation orientation)
        {
            if (_data == null || _data.Orientation == orientation) return false;
            _data.Orientation = orientation;
            RecomputeCenters();
            InvalidateContentBounds();
            DataChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>
        /// 设置地图数据并重建。分块模式下：切片装载 → 挂载调度器（流式则初始卸载等待首帧加载）
        /// → 释放源数据（消除双份存储）→ 应用存档覆盖块。
        /// </summary>
        public void SetData(TileMapData data)
        {
            // 旧分块调度器的异步覆盖块写入先落盘（之后会被新调度器替换，避免新调度器读盘时读到旧内容）。
            _chunkManager?.FlushPendingWrites();
            _data = data ?? throw new ArgumentNullException(nameof(data));
            RebuildLayers();

            if (Chunking.Enabled)
            {
                _chunkManager = new ChunkManager(Chunking);
                _chunkManager.ChunkLoaded += OnChunkManagerChunkLoaded;
                _chunkManager.ChunkUnloaded += OnChunkManagerChunkUnloaded;
                _chunkManager.Attach(this);

                if (_chunkManager.Mode == ChunkingMode.Streaming)
                {
                    // 全图切片后立即卸载：等待首帧 Update 按相机半径加载
                    //（重载来源 = v6 源文件偏移 / 存档覆盖块）
                    _chunkManager.UnloadAll();
                }

                if (_saveDirectory != null)
                    _chunkManager.SetSaveDirectory(_saveDirectory);

                if (!KeepSourceData)
                    ReleaseSourceData();

                // 覆盖块应用：
                // · Resident 模式：分块调度不工作，必须在这里一次性应用，否则覆盖块永远不会生效；
                // · Streaming 模式：跳过 —— LoadChunkInternal 有"覆盖块优先"分支，会随相机半径
                //   按需读取。在此 eager 全量装载会把所有改动块一次性读进内存，与流式省内存的初衷相悖。
                if (_saveDirectory != null && _chunkManager.Mode != ChunkingMode.Streaming)
                    _chunkManager.LoadOverrides();
            }

            InvalidateContentBounds();
            DataChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnChunkManagerChunkLoaded(object? sender, ChunkEventArgs e) =>
            ChunkLoaded?.Invoke(this, e);

        private void OnChunkManagerChunkUnloaded(object? sender, ChunkEventArgs e) =>
            ChunkUnloaded?.Invoke(this, e);

        /// <summary>chunk 调度器（分块模式启用后有值）。</summary>
        public ChunkManager? Chunks => _chunkManager;

        /// <summary>
        /// 每帧通知相机视口（由 <see cref="TileMapRenderer"/> 渲染入口调用，
        /// 驱动 <see cref="ChunkManager"/> 的流式调度）。
        /// </summary>
        public void NotifyFrame(ICamera2D? camera, int viewportWidth, int viewportHeight) =>
            _chunkManager?.Update(camera, viewportWidth, viewportHeight);

        /// <summary>设置世界存档目录（运行时修改的 chunk 覆盖块写入此处）。</summary>
        public void SetSaveDirectory(string? path)
        {
            _saveDirectory = string.IsNullOrWhiteSpace(path) ? null : path;
            _chunkManager?.SetSaveDirectory(_saveDirectory);
        }

        /// <summary>保存所有已装载的脏 chunk 到存档目录（入队后等待全部落盘）。</summary>
        public void Save() => _chunkManager?.Save();

        /// <summary>等待分块覆盖块的异步写入全部完成（无分块调度器或已被替换时为 true）。</summary>
        public bool FlushChunkWrites(int timeoutMs = 10000) => _chunkManager?.FlushPendingWrites(timeoutMs) ?? true;

        /// <summary>保存单个 chunk（异步入队；需要确保落盘请用 <see cref="FlushChunkWrites"/> 或 <see cref="Save"/>）。</summary>
        public void SaveChunk(int layerIndex, int cx, int cy) =>
            _chunkManager?.SaveChunk(layerIndex, cx, cy);

        /// <summary>异步保存单个 chunk：返回的任务在后台写入完成时结束（true=成功）。</summary>
        public Task SaveChunkAsync(int layerIndex, int cx, int cy) =>
            _chunkManager?.SaveChunkAsync(layerIndex, cx, cy) ?? Task.CompletedTask;

        /// <summary>
        /// 释放所有图层的源数据 int[]/ushort[]（分块模式下切片已装载进 ChunkedTileGrid，
        /// 权威数据源不再是 Data.Data；调用后消除双份存储）。
        /// </summary>
        public void ReleaseSourceData()
        {
            foreach (var layer in _layers)
                layer.ReleaseSourceData();
        }

        // ============ 瓦片集管理 ============

        internal void AddTileset(Tileset tileset) => _tilesets.Add(tileset);

        internal void SortTilesets() => _tilesets.SortByFirstGid();

        internal void ClearTilesets() => _tilesets.DisposeAll();

        /// <summary>
        /// <b>重装前摘掉运行时瓦片集</b>（只清集合、<b>不 Dispose</b>）。
        /// 图集纹理由 <c>IResourceManager</c> 持有并可被多处复用，Dispose 会把缓存里的纹理释放掉。
        /// <para>
        /// ★ 为什么必须有这一步：<c>TileMapRenderer.LoadContent</c> 在 <c>DataChanged</c> 时会重装瓦片集，
        /// 而 <c>ClearTilesets()</c> 只出现在 <c>UnloadContent</c> ⇒ 每保存一次（写盘 → 重绑 → SetData → 重装）
        /// 都会把同一批瓦片集<b>再追加一遍</b>，表现为"每保存一次，调色板就多一个"。
        /// </para>
        /// </summary>
        internal void DetachTilesetsForReload() => _tilesets.Clear();

        /// <summary>
        /// 按 GID 查找所属瓦片集（<b>全局</b>查找：忽略图层绑定，按 FirstGid 顺序取第一个覆盖该 GID 的）。
        /// <para>
        /// ★ 多层各自的瓦片集 <c>FirstGid</c> 相同时（WinForms 导出的"每层一个瓦片集"就是），
        /// 全局查找<b>必然错配</b>。渲染/碰撞等"知道自己在哪一层"的调用方请改用
        /// <see cref="FindTilesetForGid(int, int)"/>；本重载只服务于"不知道层"的旧调用方与回退路径。
        /// </para>
        /// </summary>
        /// <param name="gid">全局瓦片 ID。</param>
        public Tileset? FindTilesetForGid(int gid) => _tilesets.FindByGid(gid);

        /// <summary>
        /// <b>按图层解析 GID 所属的瓦片集</b>（图层绑定优先，未绑定/不匹配则回退全局查找）。
        /// <para>
        /// 规则：
        /// <list type="number">
        /// <item>该层 <see cref="TileLayerData.TilesetName"/> 非空且能按名字找到瓦片集，且 GID 落在它的
        ///   <see cref="Tileset.GidInRange"/> 内 ⇒ <b>就是它</b>（这是唯一正确的答案：同一 GID 在不同层
        ///   可以属于不同瓦片集）；</item>
        /// <item>否则（未绑定 / 名字找不到 / GID 越界）⇒ 回退到全局查找 <see cref="FindTilesetForGid(int)"/>，
        ///   保证老资产（.setmx v7 及更早、没有绑定字段）行为不变。</item>
        /// </list>
        /// </para>
        /// </summary>
        /// <param name="layerIndex">图层索引（越界 ⇒ 直接走全局回退）。</param>
        /// <param name="gid">全局瓦片 ID。</param>
        /// <returns>该层该 GID 所属的瓦片集；无法解析返回 null。</returns>
        public Tileset? FindTilesetForGid(int layerIndex, int gid)
        {
            var named = FindBoundTileset(layerIndex);
            if (named != null && named.GidInRange(gid)) return named;
            return FindTilesetForGid(gid);
        }

        /// <summary>
        /// 取该图层<b>显式绑定</b>的瓦片集（<see cref="TileLayerData.TilesetName"/> 按名字解析）。
        /// </summary>
        /// <param name="layerIndex">图层索引。</param>
        /// <returns>绑定的瓦片集；未绑定或名字找不到返回 null。</returns>
        public Tileset? FindBoundTileset(int layerIndex)
        {
            var name = GetLayer(layerIndex)?.Data?.TilesetName;
            return string.IsNullOrEmpty(name) ? null : FindTileset(name!);
        }

        /// <summary>按名称查找瓦片集</summary>
        public Tileset? FindTileset(string name) => _tilesets.FindByName(name);

        // ============ 图层管理 ============

        /// <summary>按索引获取图层</summary>
        public TileLayer? GetLayer(int index) =>
            (uint)index < (uint)_layers.Count ? _layers[index] : null;

        /// <summary>按名称获取图层</summary>
        public TileLayer? GetLayer(string name) => _layers.FindByName(name);

        /// <summary>获取所有包含指定掩码的图层</summary>
        public IReadOnlyList<TileLayer> GetLayersByMask(TileLayerMask mask) => _layers.GetByMask(mask);

        /// <summary>获取第一个碰撞层</summary>
        public TileLayer? GetCollisionLayer() => _layers.FindFirstByMask(TileLayerMask.Collision);

        // ============ 图层运行时操作 ============

        /// <summary>动态添加图层（插入到指定位置；默认追加到末尾）。</summary>
        /// <param name="layerData">图层数据。</param>
        /// <param name="insertAt">插入索引；null 表示追加到末尾。</param>
        /// <returns>新建的运行时图层实例。</returns>
        public TileLayer AddLayer(TileLayerData layerData, int? insertAt = null)
        {
            if (_data == null)
                throw new InvalidOperationException("未设置 TileMapData，无法添加图层。请先调用 SetData。");
            if (layerData == null) throw new ArgumentNullException(nameof(layerData));

            var layer = new TileLayer(layerData, Math.Max(1, _data.TileWidth),
                Chunking.Enabled ? Chunking : null);
            int count = _layers.Count;
            int idx = insertAt.HasValue ? Math.Clamp(insertAt.Value, 0, count) : count;

            // 只写集合；_data.Layers / _layerCenters / LayerAdded 由集合事件处理器统一同步
            _layers.Insert(idx, layer);
            return layer;
        }

        /// <summary>移除指定索引的图层（<c>_data.Layers</c> 由集合事件同步移除）。</summary>
        /// <param name="index">图层索引。</param>
        /// <returns>是否成功移除（越界返回 false）。</returns>
        public bool RemoveLayer(int index)
        {
            if ((uint)index >= (uint)_layers.Count) return false;
            _layers.RemoveAt(index);
            return true;
        }

        /// <summary>
        /// 调整图层顺序。底层走 <see cref="TileLayerCollection.Move(int, int)"/>，
        /// 只抛一次 ItemMoved，<c>_data.Layers</c> / <c>_layerCenters</c> 随之同步。
        /// </summary>
        /// <param name="fromIndex">原位置索引。</param>
        /// <param name="toIndex">目标位置索引。</param>
        /// <returns>是否成功移动。</returns>
        public bool MoveLayer(int fromIndex, int toIndex) => _layers.Move(fromIndex, toIndex);

        // ============ 图层集合事件 → 并行状态同步 ============

        private void OnLayerCollectionItemAdded(object? sender, TileCollectionItemEventArgs<TileLayer> e)
        {
            int idx = Math.Clamp(e.Index, 0, _layerCenters.Count);
            _layerCenters.Insert(idx, Vector2.Zero);
            SubscribeLayerEvents(e.Item);
            if (_suppressLayerSync) return;

            if (_data != null)
                _data.Layers.Insert(Math.Min(idx, _data.Layers.Count), e.Item.Data);
            RecomputeCenters();
            LayerAdded?.Invoke(this, new TileLayerEventArgs(idx, e.Item));
        }

        private void OnLayerCollectionItemRemoved(object? sender, TileCollectionItemEventArgs<TileLayer> e)
        {
            UnsubscribeLayerEvents(e.Item);
            if (e.Index >= 0 && e.Index < _layerCenters.Count)
                _layerCenters.RemoveAt(e.Index);
            if (_suppressLayerSync) return;

            if (_data != null && e.Index >= 0 && e.Index < _data.Layers.Count)
                _data.Layers.RemoveAt(e.Index);
            RecomputeCenters();
            LayerRemoved?.Invoke(this, new TileLayerEventArgs(e.Index, e.Item));
        }

        private void OnLayerCollectionItemReplaced(object? sender, TileCollectionItemReplacedEventArgs<TileLayer> e)
        {
            if (e.OldItem != null) UnsubscribeLayerEvents(e.OldItem);
            SubscribeLayerEvents(e.NewItem);
            if (_suppressLayerSync) return;

            if (_data != null && e.Index >= 0 && e.Index < _data.Layers.Count)
                _data.Layers[e.Index] = e.NewItem.Data;
            RecomputeCenters();
        }

        private void OnLayerCollectionItemMoved(object? sender, TileCollectionItemMovedEventArgs<TileLayer> e)
        {
            if (e.FromIndex >= 0 && e.FromIndex < _layerCenters.Count)
            {
                var center = _layerCenters[e.FromIndex];
                _layerCenters.RemoveAt(e.FromIndex);
                _layerCenters.Insert(Math.Clamp(e.ToIndex, 0, _layerCenters.Count), center);
            }
            if (_suppressLayerSync) return;

            if (_data != null && e.FromIndex >= 0 && e.FromIndex < _data.Layers.Count)
            {
                var ld = _data.Layers[e.FromIndex];
                _data.Layers.RemoveAt(e.FromIndex);
                _data.Layers.Insert(Math.Clamp(e.ToIndex, 0, _data.Layers.Count), ld);
            }
            RecomputeCenters();
            LayerMoved?.Invoke(this, new TileLayerMovedEventArgs(e.FromIndex, e.ToIndex, e.Item));
        }

        private void OnLayerCollectionCleared(object? sender, TileCollectionItemsEventArgs<TileLayer> e)
        {
            foreach (var layer in e.Items)
            {
                if (layer != null) UnsubscribeLayerEvents(layer);
            }
            _layerCenters.Clear();
            // 重建期间 _data.Layers 是数据源，不能清空；外部主动 Clear() 时才同步清掉
            if (!_suppressLayerSync && _data != null)
                _data.Layers.Clear();
        }

        // ============ 瓦片编辑 API（委托给 TileLayer） ============

        /// <summary>获取指定瓦片的 GID</summary>
        public int GetTile(int layerIndex, int x, int y)
        {
            var layer = GetLayer(layerIndex);
            return layer?.GetTile(x, y) ?? 0;
        }

        /// <summary>获取指定瓦片的单元格对象（含坐标与 GID；图层不存在或越界返回该坐标的空单元格）</summary>
        public Cell GetTileCell(int layerIndex, int x, int y)
        {
            var layer = GetLayer(layerIndex);
            return layer?.GetTileCell(x, y) ?? new Cell(x, y);
        }

        // ============ 瓦片碰撞剖面查询 ============

        /// <summary>
        /// 获取指定瓦片的碰撞剖面（斜坡/半砖/单边平台/自定义多边形等形状与材质）。
        /// 瓦片为空、未配置 profile 或图层无效时返回 false —— 等价于默认实心盒语义。
        /// </summary>
        public bool TryGetCollisionProfile(int layerIndex, int x, int y, out TileCollisionProfile? profile)
        {
            return TryGetProfileForGid(layerIndex, GetTile(layerIndex, x, y), out profile);
        }

        /// <summary>
        /// 按 GID 查碰撞剖面（GID → 瓦片集 → 局部 ID → <see cref="TilesetData.TileCollisionProfiles"/>）。
        /// 严格命中瓦片集范围（不做回退映射）；GID 无效或瓦片集无剖面返回 false。
        /// <para>
        /// ★ <b>全局</b>版本：按 FirstGid 顺序取第一个覆盖该 GID 的瓦片集。两层 GID 相同、剖面不同时
        /// 会互串，故"知道层"的调用方必须用 <see cref="TryGetProfileForGid(int, int, out TileCollisionProfile?)"/>。
        /// </para>
        /// </summary>
        public bool TryGetProfileForGid(int gid, out TileCollisionProfile? profile)
        {
            profile = null;
            if (gid <= 0) return false;
            return TryGetProfileInTileset(_tilesets.FindByGid(gid, allowFallback: false), gid, out profile);
        }

        /// <summary>
        /// <b>按图层</b>查碰撞剖面：先按该层绑定的瓦片集解析（<see cref="FindTilesetForGid(int, int)"/>），
        /// 未绑定/越界时回退到全局严格查找。两层同 GID、各自剖面不同时各取各的。
        /// </summary>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="gid">全局瓦片 ID。</param>
        /// <param name="profile">解析出的剖面。</param>
        /// <returns>命中返回 true。</returns>
        public bool TryGetProfileForGid(int layerIndex, int gid, out TileCollisionProfile? profile)
        {
            profile = null;
            if (gid <= 0) return false;
            var named = FindBoundTileset(layerIndex);
            if (named != null && named.GidInRange(gid))
                return TryGetProfileInTileset(named, gid, out profile);
            return TryGetProfileForGid(gid, out profile);
        }

        private static bool TryGetProfileInTileset(Tileset? tileset, int gid, out TileCollisionProfile? profile)
        {
            profile = null;
            var profiles = tileset?.Data.TileCollisionProfiles;
            if (tileset == null || profiles == null) return false;
            return profiles.TryGetValue(gid - tileset.FirstGid, out profile);
        }

        /// <summary>设置单个瓦片</summary>
        public void SetTile(int layerIndex, int x, int y, int gid)
        {
            var layer = GetLayer(layerIndex);
            layer?.SetTile(x, y, gid);
        }

        /// <summary>批量设置瓦片（坐标三元组形式）</summary>
        public void SetTiles(int layerIndex, IEnumerable<(int x, int y, int gid)> tiles)
        {
            var layer = GetLayer(layerIndex);
            layer?.SetTiles(tiles);
        }

        /// <summary>批量设置瓦片（单元格形式）</summary>
        public void SetTiles(int layerIndex, IEnumerable<Cell> cells)
        {
            var layer = GetLayer(layerIndex);
            layer?.SetTiles(cells);
        }

        /// <summary>清除指定瓦片</summary>
        public void ClearTile(int layerIndex, int x, int y)
        {
            var layer = GetLayer(layerIndex);
            layer?.ClearTile(x, y);
        }

        /// <summary>清除矩形区域内所有瓦片</summary>
        public void ClearTiles(int layerIndex, int x, int y, int width, int height)
        {
            var layer = GetLayer(layerIndex);
            layer?.ClearTiles(x, y, width, height);
        }

        /// <summary>矩形区域填充瓦片（边界自动裁剪）</summary>
        public void FillTiles(int layerIndex, int x, int y, int width, int height, int gid)
        {
            var layer = GetLayer(layerIndex);
            layer?.FillTiles(x, y, width, height, gid);
        }

        /// <summary>泛洪填充瓦片（4 方向连通，迭代 BFS，无递归溢出风险）</summary>
        public void FloodFill(int layerIndex, int x, int y, int gid)
        {
            var layer = GetLayer(layerIndex);
            layer?.FloodFill(x, y, gid);
        }

        /// <summary>检查指定瓦片是否可通行</summary>
        public bool IsWalkable(int x, int y, TileLayerMask collisionMask = TileLayerMask.Collision)
        {
            for (int i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if ((layer.Mask & collisionMask) == 0) continue;
                int gid = layer.GetTile(x, y);
                if (gid == 0) continue;
                return false;
            }
            return true;
        }

        // ============ 坐标转换工具 ============

        /// <summary>获取指定图层 (0,0) 瓦片的世界坐标</summary>
        internal Vector2 GetLayerWorldOrigin(int layerIndex)
        {
            if ((uint)layerIndex >= (uint)_layers.Count || _data == null) return Vector2.Zero;
            var layer = _layers[layerIndex];
            var layerOff = layer.Data.Offset;
            Vector2 refCenter = (_data.CenterScope == TileMapCenterScope.WholeMap)
                ? _wholeMapCenter
                : (layerIndex < _layerCenters.Count ? _layerCenters[layerIndex] : Vector2.Zero);
            Vector2 worldPos = Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            return new Vector2(worldPos.X + layerOff.X - refCenter.X,
                               worldPos.Y + layerOff.Y - refCenter.Y);
        }

        /// <summary>
        /// 瓦片坐标 → 图层本地坐标（不含世界偏移）。
        /// <para>★ 语义见 <see cref="TileProjection"/>：正交/错位 = 格矩形左上角，等距 = 菱形的<b>上顶点</b>。</para>
        /// </summary>
        internal Vector2 TileToLocal(int x, int y, int layerIndex = 0)
        {
            if ((uint)layerIndex >= (uint)_layers.Count || _data == null) return Vector2.Zero;
            return TileProjection.CellAnchor(_data.Orientation, x, y,
                Math.Max(1, _data.TileWidth), Math.Max(1, _data.TileHeight));
        }

        /// <summary>
        /// 图层本地坐标 → 瓦片坐标（<b>精确反解</b>；不在图内时返回最靠前的候选格，可能越界）。
        /// <para>需要"必须落在图内"的调用方请用 <see cref="TryLocalToTile"/>。</para>
        /// </summary>
        internal (int x, int y) LocalToTile(float lx, float ly, int layerIndex = 0)
        {
            if ((uint)layerIndex >= (uint)_layers.Count || _data == null) return (0, 0);
            return TileProjection.LocalToCell(_data.Orientation, lx, ly,
                Math.Max(1, _data.TileWidth), Math.Max(1, _data.TileHeight));
        }

        /// <summary>
        /// <b>编辑/拾取用：节点本地点 → 图内格</b>（"所见即所选"）。
        /// <para>
        /// 错位地图的行步进是 <c>th/2</c> 而格高是 <c>th</c> ⇒ 相邻两行在垂直方向搭接半格，
        /// 一个点可能同时落在两行的格里。规则：
        /// </para>
        /// <list type="number">
        /// <item><paramref name="preferNonEmpty"/> = true（画笔/吸管/悬停用）：<b>先看真的画了瓦片的那一格</b>
        ///   （从"后画的"往"先画的"找）—— 点在已画砖块的正中会选中那块砖，而不是它下面被盖住的那行；
        ///   都没有瓦片时退回带划分的默认格（画上去的那一格正好盖住该点）。</item>
        /// <item><paramref name="preferNonEmpty"/> = false（纯数据查询）：直接取带划分的默认格
        ///   （与瓦片数据无关，确定性）。</item>
        /// </list>
        /// </summary>
        /// <param name="nodeLocalPoint">节点本地空间坐标（不含渲染器 <c>Position</c>、未缩放）。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="preferNonEmpty">是否优先返回"有瓦片"的候选格。</param>
        /// <param name="x">输出：列。</param>
        /// <param name="y">输出：行。</param>
        /// <returns>落在图内返回 true；图外返回 false。</returns>
        public bool TryGetCellAtLocal(Vector2 nodeLocalPoint, int layerIndex, bool preferNonEmpty,
            out int x, out int y)
        {
            x = 0; y = 0;
            var data = _data;
            if (data == null || (uint)layerIndex >= (uint)_layers.Count) return false;

            var nodeWorld = Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            var origin = GetLayerWorldOrigin(layerIndex) - nodeWorld
                + new Vector2(_layers[layerIndex].Data.OffsetX, _layers[layerIndex].Data.OffsetY);
            return TryGetCellAtLayerLocal(new Vector2(nodeLocalPoint.X - origin.X, nodeLocalPoint.Y - origin.Y),
                layerIndex, preferNonEmpty, out x, out y);
        }

        /// <summary>
        /// <b>层本地坐标 → 图内格</b>（"所见即所选"，同 <see cref="TryGetCellAtLocal"/>）。
        /// <para>编辑器/叠加层已经在算"层本地"点（<c>世界 − 层原点 − 渲染器偏移</c>）⇒ 用这个重载，
        /// 免得再在"节点本地"与"层本地"两个空间之间来回换算（曾因此整体错位）。</para>
        /// </summary>
        /// <param name="layerLocalPoint">层本地坐标（= 节点本地 − 层原点 − 层偏移）。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="preferNonEmpty">是否优先返回"有瓦片"的候选格。</param>
        /// <param name="x">输出：列。</param>
        /// <param name="y">输出：行。</param>
        /// <returns>落在图内返回 true；图外返回 false。</returns>
        public bool TryGetCellAtLayerLocal(Vector2 layerLocalPoint, int layerIndex, bool preferNonEmpty,
            out int x, out int y)
        {
            x = 0; y = 0;
            var data = _data;
            if (data == null || (uint)layerIndex >= (uint)_layers.Count) return false;

            int tw = Math.Max(1, data.TileWidth), th = Math.Max(1, data.TileHeight);
            Span<(int X, int Y)> cands = stackalloc (int, int)[3];
            int n = TileProjection.CellCandidates(data.Orientation, layerLocalPoint.X, layerLocalPoint.Y,
                tw, th, cands);

            // 第 1 遍（preferNonEmpty）：找"真的画了瓦片"的候选格（从后画的往前）
            if (preferNonEmpty)
            {
                for (int k = 0; k < n; k++)
                {
                    var (cx, cy) = cands[k];
                    if ((uint)cx >= (uint)data.Width || (uint)cy >= (uint)data.Height) continue;
                    if (GetTile(layerIndex, cx, cy) != 0) { x = cx; y = cy; return true; }
                }
            }
            // 第 2 遍：带划分的默认格（第一个落在图内的候选）
            for (int k = 0; k < n; k++)
            {
                var (cx, cy) = cands[k];
                if ((uint)cx >= (uint)data.Width || (uint)cy >= (uint)data.Height) continue;
                x = cx; y = cy;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 图层本地坐标 → 图内瓦片坐标（按"最后绘制者优先"逐候选判定；不在图内返回 false）。
        /// </summary>
        /// <param name="lx">层本地 X。</param>
        /// <param name="ly">层本地 Y。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="x">输出：列。</param>
        /// <param name="y">输出：行。</param>
        public bool TryLocalToTile(float lx, float ly, int layerIndex, out int x, out int y)
        {
            x = 0; y = 0;
            var data = _data;
            if (data == null || (uint)layerIndex >= (uint)_layers.Count) return false;
            return TileProjection.TryLocalToCell(data.Orientation, lx, ly,
                Math.Max(1, data.TileWidth), Math.Max(1, data.TileHeight),
                data.Width, data.Height, out x, out y);
        }

        /// <summary>
        /// 世界坐标 → 瓦片坐标。
        /// <para>★ 错位地图上引擎旧实现漏了奇数行的半格位移（会选错相邻列）—— 现在统一走
        /// <see cref="TileProjection"/> 的精确反解。</para>
        /// </summary>
        public (int x, int y) WorldToTile(Vector2 worldPos, int layerIndex = 0)
        {
            if (_data == null) return (0, 0);
            Vector2 layerOrigin = GetLayerWorldOrigin(layerIndex);
            Vector2 localPos = worldPos - layerOrigin;
            return LocalToTile(localPos.X, localPos.Y, layerIndex);
        }

        /// <summary>
        /// 瓦片坐标 → 世界坐标（返回该格的<b>锚点</b>：正交/错位 = 矩形左上角，等距 = 菱形上顶点）。
        /// </summary>
        public Vector2 TileToWorld(int x, int y, int layerIndex = 0)
        {
            if (_data == null) return Vector2.Zero;
            Vector2 layerOrigin = GetLayerWorldOrigin(layerIndex);
            Vector2 localPos = TileToLocal(x, y, layerIndex);
            return layerOrigin + localPos;
        }

        /// <summary>窗口屏幕坐标（像素）→ 瓦片坐标（经相机 <see cref="ICamera2D.ScreenToWorld"/>，含虚拟分辨率适配）</summary>
        public (int x, int y) ScreenToTile(Vector2 screenPos, ICamera2D cam, int layerIndex = 0)
        {
            Vector2 worldPos = cam.ScreenToWorld(screenPos);
            return WorldToTile(worldPos, layerIndex);
        }

        /// <summary>
        /// 获取瓦片的世界坐标包围盒（= <b>该格形状</b>的外接矩形：正交/错位 = 格矩形，等距 = 菱形外接矩形）。
        /// </summary>
        public Rectangle GetTileWorldBounds(int x, int y, int layerIndex = 0)
        {
            if (_data == null) return Rectangle.Empty;
            var b = TileProjection.CellShapeBounds(_data.Orientation, x, y,
                Math.Max(1, _data.TileWidth), Math.Max(1, _data.TileHeight));
            Vector2 origin = GetLayerWorldOrigin(layerIndex);
            return new Rectangle(
                (int)MathF.Round(origin.X + b.X), (int)MathF.Round(origin.Y + b.Y),
                Math.Max(1, (int)MathF.Round(b.Width)), Math.Max(1, (int)MathF.Round(b.Height)));
        }

        /// <summary>获取指定瓦片的世界坐标位置（= 该格<b>锚点</b>，语义见 <see cref="TileProjection"/>）。</summary>
        public Vector2 GetTileWorldPosition(int x, int y, int layerIndex = 0) => TileToWorld(x, y, layerIndex);

        /// <summary>
        /// 格形状（四角）的世界坐标：正交/错位 = 左上→右上→右下→左下；等距 = 上→右→下→左顶点。
        /// <para>碰撞体/触发器/叠加层要"按格形状精确"时用它（<see cref="GetTileWorldBounds"/> 只是外接矩形）。</para>
        /// </summary>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="layerIndex">图层索引。</param>
        public Vector2[] GetCellQuadWorld(int x, int y, int layerIndex = 0)
        {
            if (_data == null) return Array.Empty<Vector2>();
            Vector2[] quad = TileProjection.CellQuadArray(_data.Orientation, x, y,
                Math.Max(1, _data.TileWidth), Math.Max(1, _data.TileHeight));
            Vector2 origin = GetLayerWorldOrigin(layerIndex);
            // ★ 同 GetCellCenterWorld：世界口径必须过节点变换（缩放 + 旋转），否则地图旋转后
            //   事件区多边形/生成物会留在未旋转的位置。
            var nodeWorld = Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            float rot = Transform?.GetWorldRotation2D() ?? 0f;
            var scale = Transform?.GetWorldScale2D() ?? Vector2.One;
            var scaleAbs = new Vector2(MathF.Abs(scale.X), MathF.Abs(scale.Y));
            for (int i = 0; i < quad.Length; i++)
                quad[i] = TileProjection.NodeLocalToWorld(quad[i] + origin, nodeWorld, rot, scaleAbs);
            return quad;
        }

        /// <summary>格形状的几何中心（世界坐标）：正交/错位 = 格矩形中心，等距 = 菱形中心。</summary>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="layerIndex">图层索引。</param>
        public Vector2 GetCellCenterWorld(int x, int y, int layerIndex = 0)
        {
            if (_data == null) return Vector2.Zero;
            Vector2 local = TileProjection.CellCenter(_data.Orientation, x, y,
                Math.Max(1, _data.TileWidth), Math.Max(1, _data.TileHeight));
            // ★ 要过节点变换（缩放 + 旋转）：这是**世界坐标**口径，供对象生成/事件区/触发器使用，
            //   必须与渲染和物理体（RigidBody2D 同步节点世界旋转）落在同一位置；
            //   漏掉旋转就会出现"地图转了、生成物/触发区还在原位"（与渲染曾漏旋转同一类缺陷）。
            var nodeWorld = Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            float rot = Transform?.GetWorldRotation2D() ?? 0f;
            var scale = Transform?.GetWorldScale2D() ?? Vector2.One;
            var layerWorld = GetLayerWorldOrigin(layerIndex) + local;
            return TileProjection.NodeLocalToWorld(layerWorld, nodeWorld, rot,
                new Vector2(MathF.Abs(scale.X), MathF.Abs(scale.Y)));
        }

        /// <summary>该格形状的归一化顶点 → 世界坐标（碰撞剖面顶点表用；顶点定义在格内 <c>[0,1]²</c>）。</summary>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="normalizedVertices">格内归一化顶点（<c>[0,1]²</c>，Y 向下）。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="dest">输出（长度须 ≥ 顶点数）。</param>
        public void CellVerticesToWorld(int x, int y, ReadOnlySpan<Vector2> normalizedVertices,
            int layerIndex, Span<Vector2> dest)
        {
            if (_data == null) return;
            int tw = Math.Max(1, _data.TileWidth), th = Math.Max(1, _data.TileHeight);
            Vector2 origin = GetLayerWorldOrigin(layerIndex);
            for (int i = 0; i < normalizedVertices.Length && i < dest.Length; i++)
            {
                dest[i] = TileProjection.UnitToLocal(_data.Orientation, x, y,
                    normalizedVertices[i].X, normalizedVertices[i].Y, tw, th) + origin;
            }
        }

        /// <summary>
        /// 指定图层"整图 AABB"（本地空间，见 <see cref="TileProjection.GridBounds"/>）——
        /// 与 <see cref="GetLocalPickBounds"/> 同一口径（后者含渲染器偏移/层偏移）。
        /// </summary>
        /// <param name="layerIndex">图层索引。</param>
        public StoneEngine.Core.RectangleF GetLayerGridBounds(int layerIndex)
        {
            if (_data == null) return StoneEngine.Core.RectangleF.Empty;
            return TileProjection.GridBounds(_data.Orientation, _data.Width, _data.Height,
                Math.Max(1, _data.TileWidth), Math.Max(1, _data.TileHeight));
        }

        // ============ 居中计算 ============

        /// <summary>
        /// <b>重算居中参考中心</b>（<see cref="TileMapCenterReference"/> × <see cref="TileMapCenterScope"/>）。
        /// <para>
        /// ★ 三种朝向统一走 <see cref="TileProjection"/>：<c>LayerGrid</c> = 整图 AABB 的中心
        /// （等距的 AABB 左上角是负的、错位行步进半格 —— 用"格数 × 格尺寸"是错的）；
        /// <c>NonEmptyBounds</c> = 非空格<b>形状</b>并集 AABB 的中心。
        /// </para>
        /// </summary>
        internal void RecomputeCenters()
        {
            _layerCenters.Clear();
            _wholeMapCenter = Vector2.Zero;
            if (_data == null) return;

            int tw = Math.Max(1, _data.TileWidth), th = Math.Max(1, _data.TileHeight);
            bool useNonEmpty = _data.CenterReference == TileMapCenterReference.NonEmptyBounds;

            float uMinX = float.MaxValue, uMinY = float.MaxValue, uMaxX = float.MinValue, uMaxY = float.MinValue;
            bool anyNonEmpty = false;

            foreach (var ld in _data.Layers)
            {
                var grid = TileProjection.GridBounds(_data.Orientation, ld.Width, ld.Height, tw, th);
                Vector2 center = grid.Center;
                if (useNonEmpty)
                {
                    var nb = NonEmptyShapeBounds(ld, _data.Orientation, tw, th, out bool any);
                    if (any)
                    {
                        center = nb.Center;
                        anyNonEmpty = true;
                        if (nb.X < uMinX) uMinX = nb.X;
                        if (nb.Y < uMinY) uMinY = nb.Y;
                        if (nb.Right > uMaxX) uMaxX = nb.Right;
                        if (nb.Bottom > uMaxY) uMaxY = nb.Bottom;
                    }
                }
                _layerCenters.Add(center);
            }

            if (_data.CenterScope == TileMapCenterScope.WholeMap)
            {
                if (useNonEmpty && anyNonEmpty)
                    _wholeMapCenter = new Vector2((uMinX + uMaxX) / 2f, (uMinY + uMaxY) / 2f);
                else
                    _wholeMapCenter = TileProjection.GridBounds(_data.Orientation,
                        _data.Width, _data.Height, tw, th).Center;
            }
        }

        /// <summary>
        /// 非空瓦片<b>格形状</b>的并集包围盒（本地空间，锚点相对）；无非空瓦片时 <paramref name="any"/> = false。
        /// </summary>
        private static StoneEngine.Core.RectangleF NonEmptyShapeBounds(TileLayerData ld,
            TileMapOrientation orientation, int tw, int th, out bool any)
        {
            any = false;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            var data = ld.Data;
            int cols = Math.Max(1, ld.Width), rows = Math.Max(1, ld.Height);
            int n = Math.Min(data.Length, cols * rows);
            for (int i = 0; i < n; i++)
            {
                if (data[i] == 0) continue;
                int x = i % cols, y = i / cols;
                var b = TileProjection.CellShapeBounds(orientation, x, y, tw, th);
                if (b.X < minX) minX = b.X;
                if (b.Y < minY) minY = b.Y;
                if (b.Right > maxX) maxX = b.Right;
                if (b.Bottom > maxY) maxY = b.Bottom;
                any = true;
            }
            return any
                ? new StoneEngine.Core.RectangleF(minX, minY, maxX - minX, maxY - minY)
                : StoneEngine.Core.RectangleF.Empty;
        }

        // ============ 内部方法 ============

        private void SubscribeLayerEvents(TileLayer layer)
        {
            // 使用动态查索引，增删图层后依然正确
            layer.TileChanged += OnLayerTileChanged;
        }

        private void UnsubscribeLayerEvents(TileLayer layer)
        {
            layer.TileChanged -= OnLayerTileChanged;
        }

        private void OnLayerTileChanged(object? sender, TileChangedEventArgs e)
        {
            var layer = sender as TileLayer;
            if (layer == null) return;
            int layerIndex = _layers.IndexOf(layer);
            TileChanged?.Invoke(this, new TileChangedEventArgs(layerIndex, e.X, e.Y, e.OldGid, e.NewGid));
            if (_data?.CenterReference == TileMapCenterReference.NonEmptyBounds)
                RecomputeCenters();
        }

        private void RebuildLayers()
        {
            // 抑制期内：集合事件只维护 _layerCenters 与事件订阅，
            // 不回写 _data.Layers（它此刻正是数据源），也不转发公共图层事件。
            _suppressLayerSync = true;
            try
            {
                foreach (var l in _layers) UnsubscribeLayerEvents(l);
                _layers.Clear();   // 触发 Cleared → 清 _layerCenters 并退订

                if (_data == null) return;

                for (int i = 0; i < _data.Layers.Count; i++)
                {
                    var ld = _data.Layers[i];
                    var layer = new TileLayer(ld, Math.Max(1, _data.TileWidth),
                        Chunking.Enabled ? Chunking : null);
                    _layers.Add(layer);   // 触发 ItemAdded → 订阅 + 维护 _layerCenters
                }
            }
            finally
            {
                _suppressLayerSync = false;
                RecomputeCenters();
            }
        }

        // ============ 更新 ============

        /// <summary>更新动画时间</summary>
        public new void Update(GameTime gameTime)
        {
            _renderer!.Update(gameTime);
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            // ★ 幂等：TileMapRenderer 带 [UniqueComponent(TargetNodeType=typeof(TileMap))]，
            //   在 TileMap 节点上重复 AddComponent 会抛 "Component ... is unique and already exists"。
            //   而"渲染器已存在"是**正常情况**：
            //   · 编辑器把必备组件写进了 .scene.json（检查器要能看见/编辑它，必需）；
            //   · 场景代码/脚本自行 AddComponent<TileMapRenderer>()。
            //   故先取后加 —— 否则从文档装载的 TileMap 节点会在 Initialize 直接炸掉。
            _renderer = Components.Get<TileMapRenderer>() ?? AddComponent<TileMapRenderer>();
        }
    }

    /// <summary>
    /// 瓦片变化事件参数。
    /// </summary>
    public sealed class TileChangedEventArgs : EventArgs
    {
        public int LayerIndex { get; }
        public int X { get; }
        public int Y { get; }
        public int OldGid { get; }
        public int NewGid { get; }

        public TileChangedEventArgs(int layerIndex, int x, int y, int oldGid, int newGid)
        {
            LayerIndex = layerIndex;
            X = x;
            Y = y;
            OldGid = oldGid;
            NewGid = newGid;
        }
    }

    /// <summary>
    /// 图层新增/移除事件参数。
    /// </summary>
    public sealed class TileLayerEventArgs : EventArgs
    {
        public int Index { get; }
        public TileLayer Layer { get; }

        public TileLayerEventArgs(int index, TileLayer layer)
        {
            Index = index;
            Layer = layer ?? throw new ArgumentNullException(nameof(layer));
        }
    }

    /// <summary>
    /// 图层顺序调整事件参数。
    /// </summary>
    public sealed class TileLayerMovedEventArgs : EventArgs
    {
        public int FromIndex { get; }
        public int ToIndex { get; }
        public TileLayer Layer { get; }

        public TileLayerMovedEventArgs(int fromIndex, int toIndex, TileLayer layer)
        {
            FromIndex = fromIndex;
            ToIndex = toIndex;
            Layer = layer ?? throw new ArgumentNullException(nameof(layer));
        }
    }
}
