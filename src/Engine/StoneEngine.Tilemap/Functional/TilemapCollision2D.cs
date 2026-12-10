using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Physics;
using StoneEngine.Tilemap.Chunking;

namespace StoneEngine.Tilemap.Functional;

/// <summary>
/// 瓦片地图碰撞功能组件：把含 <see cref="TileLayerMask.Collision"/> 位的图层的非空瓦片
/// 生成为 <see cref="RigidBody2D"/> 静态碰撞体。
/// <para>
/// 支持三种模式（见 <see cref="CollisionBodyMode"/>）：
/// <see cref="CollisionBodyMode.Union"/>（默认：按连通区域合并成一个大闭环多边形）/
/// <see cref="CollisionBodyMode.Merged"/>（按行合并连续瓦片为长条）/
/// <see cref="CollisionBodyMode.Simple"/>（每瓦片一刚体）。
/// 挂在持有 TileMap 的同一 Node 上即可生效。
/// </para>
/// <para>
/// ★ <see cref="CollisionBodyMode.Union"/> 依赖「格是平面铺砌」（格与格无缝无叠），
/// 故只对<b>正交/等距</b>朝向精确；<b>错位（Staggered）</b>朝向的相邻行在纵向搭接 half 格，
/// 自动回退为 <see cref="CollisionBodyMode.Merged"/>（行内合并对错位逐位精确）并打一条提示。
/// </para>
/// <para>
/// 瓦片碰撞剖面（<see cref="TilesetData.TileCollisionProfiles"/>，键=瓦片局部 ID）：
/// 可为每个瓦片类型配置斜坡（45°/22.5°）、半砖、单边平台、自定义凸多边形与材质覆盖。
/// 剖面瓦片不参与行/区域合并（逐瓦片独立刚体 + 多边形 Fixture）；
/// 无剖面的瓦片等价默认实心盒（参与合并）。
/// </para>
/// <para>
/// 分块感知：分块图层按块 (cx,cy) 局部构建/销毁碰撞体（订阅 TileMap.ChunkLoaded/ChunkUnloaded），
/// 流式调度下只有相机附近块持有碰撞体。合并（行 / 区域）在块边界处截断——
/// 邻块可能未装载，跨块形状会在邻块装载后由各自块内合并补齐，语义正确。
/// 剖面形状完全 tile-local，无跨块问题。
/// </para>
/// </summary>
[UniqueComponent(TargetNodeType = typeof(TileMap))]
public sealed class TileMapCollision2D : TileMapComponent
{
    /// <summary>无剖面瓦片的默认等价剖面（实心盒，材质继承组件默认）。</summary>
    private static readonly TileCollisionProfile DefaultBoxProfile = new() { Shape = TileCollisionShape.Box };

    /// <summary>错位朝向的 Union 回退提示只打一次（每组件实例；分块重建会高频调用，不能每次都打）。</summary>
    private bool _staggeredUnionFallbackWarned;

    /// <summary>错位朝向不支持 Union 区域合并 —— 打一次可见提示（回退行为见 <see cref="BuildRange"/>）。</summary>
    private void WarnStaggeredUnionFallbackOnce()
    {
        if (_staggeredUnionFallbackWarned) return;
        _staggeredUnionFallbackWarned = true;
        DebugLog.Warn("[TileMapCollision2D] 错位（Staggered）朝向的格在纵向互相搭接，无法做区域级 Union 合并，" +
            "已回退为按行合并（Merged）；需要「整片区域一个大多边形」请把地图朝向改为正交或等距。");
    }

    /// <inheritdoc/>
    public override TileLayerMask HandledMask => TileLayerMask.Collision;

    /// <summary>
    /// <b>没有任何图层开启「碰撞」掩码时，退化为用「渲染」掩码的图层生成碰撞体</b>（默认开）。
    /// <para>
    /// 为什么默认开：编辑器里给 TileMap 加上本组件却"什么都不发生"，几乎都是因为图层只勾了「渲染」——
    /// 严格按掩码判定会让用户以为组件坏了。开启后退化为"看得见的瓦片就有碰撞"，符合直觉；
    /// 想严格按掩码工作（例如只在部分层生成碰撞）把它关掉即可。
    /// </para>
    /// </summary>
    [SceneProperty(Category = "TileMapCompetent", Label = "自动回退到渲染图层",
            HoverTip = "没有任何图层开启「碰撞」掩码时，退化为用「渲染」掩码的图层生成碰撞体")]
    public bool FallbackToRenderLayers { get; set; } = true;

    /// <summary>宽松掩码：有「碰撞」层就严格用它；否则并入「渲染」层。</summary>
    public override TileLayerMask EffectiveMask
    {
        get
        {
            if (!FallbackToRenderLayers || TileMap == null) return HandledMask;
            foreach (var layer in TileMap.Layers)
            {
                if ((layer.Mask & HandledMask) != 0) return HandledMask;
            }
            return HandledMask | TileLayerMask.Render;
        }
    }

    /// <inheritdoc/>
    protected override void OnTileChanged(TileChangedEventArgs e)
    {
        // 运行时编辑（放置/破坏瓦片）后必须让碰撞跟着变：
        //  · 分块图层：只重建所在块（Merged 合并在块边界截断，单块重建语义正确）；
        //  · 稠密（常驻整层）图层：即时整层重建 —— 旧实现直接 return，导致"画了瓦片碰撞不变"。
        if (TileMap == null) return;
        var layer = TileMap.GetLayer(e.LayerIndex);
        if (layer == null || (layer.Mask & EffectiveMask) == 0) return;
        if (layer.ChunkedGrid == null) { Rebuild(); return; }

        int cs = layer.ChunkedGrid.ChunkSize;
        RebuildChunk(e.LayerIndex, e.X / cs, e.Y / cs);
    }
    /// <summary>
    /// 碰撞体生成模式（默认 <see cref="CollisionBodyMode.Union"/>：整片连通区域合并成一个大闭环多边形）。
    /// <para>
    /// 需要换成别的形状时，用检查器上的「生成碰撞体」按钮打开对话框选择模式与参数
    /// （对话框把所有可选项一次列全，避免在多个 [SceneProperty] 之间来回找）。
    /// </para>
    /// <para>
    /// ★ <see cref="CollisionBodyMode.Union"/> 只对正交/等距朝向精确（格无缝铺砌）；
    /// 错位（Staggered）朝向自动回退为按行合并并在日志打一条提示。
    /// </para>
    /// </summary>
    [SceneProperty(Category = "TileMapCompetent", Label = "碰撞体生成模式")]
    public CollisionBodyMode BodyMode { get; set; } = CollisionBodyMode.Union;

    /// <summary>
    /// <b>Union 模式专用</b>：是否丢弃边界环上 180° 共线的中间点（默认开）。
    /// <para>
    /// 开启后"一段直墙"只保留两个端点 —— 阶梯形边界的顶点数可减少一半以上（实测 172 → 126），
    /// 物理形状逐位不变（只删共线点）。关闭则保留原始逐格阶梯顶点，仅用于调试与取证对比。
    /// </para>
    /// <para>其它模式忽略此参数（Merged 的长条 / 剖面形状都不走环提取）。</para>
    /// </summary>
    [SceneProperty(Category = "TileMapCompetent", EnabledWhen = "BodyMode == CollisionBodyMode.Union", Label = "合并共线点")]
    public bool MergeCollinearPoints { get; set; } = true;

    /// <summary>碰撞体所属碰撞层（与物理 <see cref="CollisionCategory"/> 对应）。</summary>
    [SceneProperty(Category = "TileMapCompetent", Label = "所属碰撞层")]
    public CollisionCategory CollisionCategories { get; set; } = CollisionCategory.Ground;

    /// <summary>碰撞体能与哪些碰撞层发生碰撞。</summary>
    [SceneProperty(Category = "TileMapCompetent", Label = "参与碰撞层")]
    public CollisionCategory CollidesWith { get; set; } = CollisionCategory.All;

    /// <summary>摩擦系数（0=无摩擦，1=最大摩擦）。剖面可用 <see cref="TileCollisionProfile.Friction"/> 覆盖。</summary>
    [SceneProperty(Category = "TileMapCompetent", Label = "摩擦系数")]
    public float Friction { get; set; } = 0.2f;

    /// <summary>弹性系数（0=无反弹，1=完全弹性）。剖面可用 <see cref="TileCollisionProfile.Restitution"/> 覆盖。</summary>
    [SceneProperty(Category = "TileMapCompetent", Label = "弹性系数")]
    public float Restitution { get; set; } = 0f;

    /// <summary>
    /// <b>编辑功能入口：生成碰撞体</b>（打开对话框，见 <see cref="SceneActionKind.OpenDialog"/>）。
    /// <para>
    /// 方法体<b>不执行</b>逻辑 —— 它是"编辑功能"的身份标识：对话框负责收集
    /// <see cref="BodyMode"/> / <see cref="MergeCollinearPoints"/> / 碰撞层与材质，
    /// 由编辑器以<b>一次</b> <c>SetProperties</c> 写回（= 一个撤销单元），随后重建产物。
    /// </para>
    /// <para>
    /// ★ 为什么需要它：属性面板改 <see cref="BodyMode"/> 只是"改了参数"——产物是**构建期**生成的，
    /// 引擎侧没有任何自动重建；这个入口把"换形状"收敛成一次明确的"选参数 + 重建"动作
    /// （同时避免用户在多个 [SceneProperty] 之间来回找）。
    /// </para>
    /// </summary>
    [SceneAction(
        Label = "生成碰撞体",
        Order = 10,
        Kind = SceneActionKind.OpenDialog,
        Description = "选择 BodyMode（逐格 / 按行合并 / 区域合并）与共线简化、碰撞层与材质，一次重建全部碰撞产物")]
    public void GenerateCollider()
        => throw new NotSupportedException(
            "「生成碰撞体」是编辑器对话框承载的编辑功能，请勿直接调用；引擎侧请用 Rebuild()。");

    /// <inheritdoc/>
    protected override void OnApplyToLayer(int layerIndex, TileLayer layer)
    {
        if (TileMap?.Data == null) return;
        BuildRange(layerIndex, layer, 0, 0, layer.Data.Width, layer.Data.Height);
    }

    /// <inheritdoc/>
    protected override void OnApplyToChunk(int layerIndex, TileLayer layer, int cx, int cy)
    {
        var grid = layer.ChunkedGrid;
        if (grid == null) return;
        int x0 = cx * grid.ChunkSize, y0 = cy * grid.ChunkSize;
        BuildRange(layerIndex, layer, x0, y0, grid.ChunkWidth(cx), grid.ChunkHeight(cy));
    }

    /// <summary>为图层指定矩形范围（瓦片坐标）生成碰撞体。整层与单块两条路径共用。</summary>
    private void BuildRange(int layerIndex, TileLayer layer, int x0, int y0, int width, int height)
    {
        if (TileMap == null || TileMap.Data == null || MountNode == null) return;

        int tw = TileMap.Data.TileWidth;
        int th = TileMap.Data.TileHeight;
        if (tw <= 0 || th <= 0) return;

        var layerOrigin = TileMap.GetLayerWorldOrigin(layerIndex);
        var parentWorld = MountNode.Transform.GetWorldPosition2D();
        int x1 = x0 + width, y1 = y0 + height;

        var data = TileMap.Data;
        var orientation = data.Orientation;
        // ★ 格形状与格中心统一走 TileProjection（三种朝向唯一真源）：
        //   正交/错位 = tw×th 矩形；等距 = 菱形（锚点是菱形上顶点，中心 = 外接矩形中心）。
        Vector2 CellCenterWorld(int x, int y) =>
            TileProjection.CellCenter(orientation, x, y, tw, th) + layerOrigin - parentWorld;

        if (BodyMode == CollisionBodyMode.Simple)
        {
            // Simple：每非空瓦片一刚体（盒或多边形）
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int gid = layer[x, y];
                if (gid == 0) continue;
                var profile = ResolveProfile(layerIndex, gid);
                if (profile.Shape == TileCollisionShape.None) continue;
                var center = CellCenterWorld(x, y);
                if (profile.Shape == TileCollisionShape.Box)
                    CreateBodyNode(center, tw, th);
                else
                    CreateShapedBodyNode(center, profile, tw, th, layerIndex, x, y);
            }
            return;
        }

        if (BodyMode == CollisionBodyMode.Union)
        {
            // ★ 错位（Staggered）例外：行步进是 th/2、格高是 th ⇒ 相邻两行在垂直方向搭接 half 格，
            //   格不是平面铺砌（只有正交/等距才是）⇒ 边界环提取出的"格轮廓"≠ 瓦片矩形的真实并集
            //   （精确并集需要多边形布尔运算）。错位下回退到下面的 Merged 路径
            //   （行内游程合并对错位逐位精确：同一行的格首尾相接），首次回退打一条可见提示。
            if (orientation == TileMapOrientation.Staggered)
            {
                WarnStaggeredUnionFallbackOnce();
            }
            else
            {
                BuildUnionRange(layerIndex, layer, x0, y0, x1, y1, tw, th, layerOrigin, parentWorld,
                    orientation, CellCenterWorld);
                return;
            }
        }

        // Merged：按行合并 Box 瓦片为长条；剖面瓦片独立生成并打断游程（不可跨形状合并）
        // （错位朝向的 Union 也落到这里 —— 见上方 Union 分支的例外说明）
        for (int y = y0; y < y1; y++)
        {
            int runStart = -1;
            for (int x = x0; x <= x1; x++)
            {
                int gid = x < x1 ? layer[x, y] : 0;
                bool mergeable = gid != 0 && ResolveProfile(layerIndex, gid).Shape == TileCollisionShape.Box;

                if (mergeable)
                {
                    if (runStart < 0) runStart = x;
                    continue;
                }

                // 游程结束（空瓦片/剖面瓦片/范围末端）：先结算已积累的 Box 长条
                if (runStart >= 0)
                {
                    int len = x - runStart;
                    if (orientation == TileMapOrientation.Isometric)
                    {
                        // ★ 等距：沿 +X 的相邻格在屏幕上是**斜向对角**，合并成水平长条会横穿多颗菱形
                        //   ⇒ 用"格空间矩形 [runStart,runStart+len]×[y,y+1] 在格基下的像"（平行四边形）精确合并。
                        CreateRunPolygonBodyNode(runStart, y, len, layerIndex, tw, th, layerOrigin, parentWorld);
                    }
                    else
                    {
                        // 正交/错位：同一行的格矩形首尾相接，合并就是一段 <c>len*tw × th</c> 的长条
                        var center = CellCenterWorld(runStart, y);
                        center.X += (len - 1) * tw * 0.5f;
                        CreateBodyNode(center, len * tw, th);
                    }
                    runStart = -1;
                }

                // 剖面瓦片：独立 shaped 刚体
                if (gid != 0)
                {
                    var profile = ResolveProfile(layerIndex, gid);
                    if (profile.Shape != TileCollisionShape.None)
                        CreateShapedBodyNode(CellCenterWorld(x, y), profile, tw, th, layerIndex, x, y);
                }
            }
        }
    }

    /// <summary>
    /// <b>Union 模式</b>：把范围内「默认实心盒」瓦片按<b>连通区域</b>合并成尽可能少的大多边形
    /// （<see cref="TileRegionOutline"/> 提取边界闭环；<b>每个环一个静态链刚体</b>）。
    /// <para>
    /// 与 <see cref="CollisionBodyMode.Merged"/> 的关系：Merged 只能在<b>单行</b>内合并（长条），
    /// Union 跨行合并到"整片区域一个多边形" ⇒ 刚体数更少，且拐角处轮廓是连续折线（不被长条之间的缝切成锯齿）。
    /// </para>
    /// <para>
    /// 剖面瓦片（斜坡/半砖/平台/自定义）<b>不参与合并</b>，逐格独立生成（与 Merged 一致）——
    /// 它们的形状不是"格"的并集，混进区域合并会破坏剖面语义。
    /// </para>
    /// <para>
    /// 分块图层按块调用 ⇒ 范围 = 块 ⇒ 环在块边界处自然截断；<see cref="TileProjection"/> 的格基映射
    /// 与块无关，故相邻块各自的环沿同一条块边界精确相接（静态-静态不产生接触，物理与视觉都无缝）。
    /// </para>
    /// <para>
    /// ★ <b>前提</b>：格必须是<b>平面铺砌</b>（格与格无缝无叠）——只有正交/等距满足
    /// （正交 = 矩形铺砌；等距 = 菱形恰好铺满平面，见 <see cref="TileProjection"/>）。
    /// 错位（Staggered）的相邻行纵向搭接 half 格，调用方（<see cref="BuildRange"/>）已在进入前
    /// 回退为按行合并，本方法不会被以错位朝向调用。
    /// </para>
    /// </summary>
    /// <param name="layerIndex">图层索引。</param>
    /// <param name="layer">目标图层。</param>
    /// <param name="x0">范围起始列（含）。</param>
    /// <param name="y0">范围起始行（含）。</param>
    /// <param name="x1">范围结束列（不含）。</param>
    /// <param name="y1">范围结束行（不含）。</param>
    /// <param name="tw">瓦片像素宽。</param>
    /// <param name="th">瓦片像素高。</param>
    /// <param name="layerOrigin">图层世界原点偏移。</param>
    /// <param name="parentWorld">TileMap 节点世界位置（节点局部坐标换算用）。</param>
    /// <param name="orientation">地图朝向。</param>
    /// <param name="cellCenter">格中心 → 节点局部（复用 <see cref="BuildRange"/> 的同一份公式）。</param>
    private void BuildUnionRange(int layerIndex, TileLayer layer, int x0, int y0, int x1, int y1,
        int tw, int th, Vector2 layerOrigin, Vector2 parentWorld, TileMapOrientation orientation,
        Func<int, int, Vector2> cellCenter)
    {
        bool SolidCell(int x, int y)
        {
            int gid = layer[x, y];
            if (gid == 0) return false;
            return ResolveProfile(layerIndex, gid).Shape == TileCollisionShape.Box;
        }

        var loops = TileRegionOutline.Build(x0, y0, x1, y1, SolidCell, MergeCollinearPoints);
        for (int li = 0; li < loops.Count; li++)
        {
            var loop = loops[li];
            if (loop.Count < 3) continue;

            // 格点 → 层本地（格基唯一真源 TileProjection：正交/等距/错位同一公式，
            //   anchor(0,0) = 原点 ⇒ 直接用绝对格点坐标即可）
            var verts = new Vector2[loop.Count];
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < loop.Count; i++)
            {
                var (u, v) = loop[i];
                var p = TileProjection.UnitToLocal(orientation, 0, 0, u, v, tw, th);
                verts[i] = p;
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }

            // ★ RigidBody2D 的顶点是"相对挂载节点"的 ⇒ 节点放到环的包围盒中心、顶点随之下移，
            //   这样 gizmo / 检查器显示的中心与形状一致（与 Box/Circle/剖面三条路径同约定）。
            var center = new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
            for (int i = 0; i < verts.Length; i++) verts[i] -= center;

            CreateLoopBodyNode(center + layerOrigin - parentWorld, verts);
        }

        // 剖面瓦片：逐格独立（与 Merged 的"打断游程后独立生成"同语义）
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int gid = layer[x, y];
            if (gid == 0) continue;
            var profile = ResolveProfile(layerIndex, gid);
            if (profile.Shape == TileCollisionShape.None || profile.Shape == TileCollisionShape.Box) continue;
            CreateShapedBodyNode(cellCenter(x, y), profile, tw, th, layerIndex, x, y);
        }
    }

    /// <summary>
    /// 创建一个挂 <see cref="RigidBody2D"/> 静态<b>闭环链</b>碰撞体的子节点（Union 模式的大多边形）。
    /// </summary>
    /// <param name="localPos">相对 TileMap 节点的局部坐标（= 环包围盒中心）。</param>
    /// <param name="verts">相对该中心的顶点表（像素；可为凹形；绕向由 <see cref="TileRegionOutline"/> 保证）。</param>
    private void CreateLoopBodyNode(Vector2 localPos, Vector2[] verts)
    {
        var node = CreateChildNode("tile_collision", localPos);
        var rb = new RigidBody2D()
            .AsStatic()
            .WithLoop(verts)
            .SetCollisionLayers(CollisionCategories, CollidesWith)
            .SetMaterial(Restitution, Friction);
        node.Components.Add(rb);
    }

    /// <summary>
    /// <b>等距的 Merged 长条</b>：把 <c>[x0, x0+len] × [y, y+1]</c> 这段格空间（<c>len</c> 个菱形）在格基下
    /// 映射成<b>平行四边形</b>刚体 —— 这才是这排瓦片真正的并集（菱形沿 e1 方向首尾相接铺满该平行四边形）。
    /// </summary>
    private void CreateRunPolygonBodyNode(int x0, int y, int len, int layerIndex, int tw, int th,
        Vector2 layerOrigin, Vector2 parentWorld)
    {
        var data = TileMap!.Data!;
        Span<Vector2> verts = stackalloc Vector2[4];
        // 格空间 (u,v) ∈ [0,len]×[0,1] 的四角 → 层本地
        TileProjection.CellBasis(data.Orientation, tw, th, out var e1, out var e2);
        Vector2 a = TileProjection.CellAnchor(data.Orientation, x0, y, tw, th);
        verts[0] = a;
        verts[1] = a + e1 * len;
        verts[2] = a + e1 * len + e2;
        verts[3] = a + e2;
        for (int i = 0; i < verts.Length; i++)
            verts[i] += layerOrigin - parentWorld;

        var node = CreateChildNode("tile_collision", TileProjection.CellCenter(data.Orientation, x0, y, tw, th)
            + layerOrigin - parentWorld + e1 * ((len - 1) * 0.5f));
        var rb = new RigidBody2D()
            .AsStatic()
            .WithPolygon(verts.ToArray())
            .SetCollisionLayers(CollisionCategories, CollidesWith)
            .SetMaterial(Restitution, Friction);
        node.Components.Add(rb);
    }

    /// <summary>
    /// 解析某格瓦片的碰撞剖面（<b>按图层</b>：两层同 GID、剖面不同时各取各的）。无剖面 ⇒ 默认实心盒。
    /// </summary>
    private TileCollisionProfile ResolveProfile(int layerIndex, int gid)
    {
        if (gid > 0 && TileMap != null && TileMap.TryGetProfileForGid(layerIndex, gid, out var p) && p != null)
            return p;
        return DefaultBoxProfile;
    }

    /// <summary>创建一个挂载 RigidBody2D 静态盒碰撞体的子节点（默认实心盒路径）。</summary>
    /// <param name="localPos">相对 TileMap 节点的局部坐标（= 瓦片中心世界坐标 - 父世界坐标）。</param>
    /// <param name="width">碰撞体宽（像素）。</param>
    /// <param name="height">碰撞体高（像素）。</param>
    private void CreateBodyNode(Vector2 localPos, float width, float height)
    {
        var node = CreateChildNode("tile_collision", localPos);
        var rb = new RigidBody2D()
            .AsStatic()
            .WithBox(width, height)
            .SetCollisionLayers(CollisionCategories, CollidesWith)
            .SetMaterial(Restitution, Friction);
        node.Components.Add(rb);
    }

    /// <summary>创建剖面瓦片的静态多边形碰撞体（斜坡/半砖/平台/自定义多边形）。</summary>
    /// <param name="localPos">相对 TileMap 节点的局部坐标（格形状中心）。</param>
    /// <param name="profile">瓦片碰撞剖面（形状/单边/材质覆盖）。</param>
    /// <param name="tw">瓦片像素宽。</param>
    /// <param name="th">瓦片像素高。</param>
    /// <param name="layerIndex">图层索引（取朝向与层原点）。</param>
    /// <param name="cellX">格列（按格基映射顶点用）。</param>
    /// <param name="cellY">格行。</param>
    private void CreateShapedBodyNode(Vector2 localPos, TileCollisionProfile profile, int tw, int th,
        int layerIndex = 0, int cellX = 0, int cellY = 0)
    {
        var data = TileMap?.Data;
        var orientation = data?.Orientation ?? TileMapOrientation.Orthogonal;
        var verts = BuildShapeVertices(profile, tw, th, orientation, cellX, cellY, layerIndex);
        var node = CreateChildNode("tile_collision", localPos);
        var rb = new RigidBody2D()
            .AsStatic()
            .WithPolygon(verts)
            .SetCollisionLayers(CollisionCategories, CollidesWith)
            .SetMaterial(profile.Restitution ?? Restitution, profile.Friction ?? Friction);
        if (profile.OneWay || profile.Shape == TileCollisionShape.Platform)
            rb.WithOneWay();
        node.Components.Add(rb);
    }

    /// <summary>
    /// 剖面 → <b>相对格形状中心</b>的像素顶点表。
    /// <para>
    /// ★ 顶点表定义在"格内归一化坐标 <c>[0,1]²</c>"里，再经<b>格基</b>（<see cref="TileProjection.UnitToLocal"/>）
    /// 映射到层本地：正交/错位 = <c>(u·tw, v·th)</c>（与旧行为逐位一致），等距 = 菱形基
    /// <c>(u·(tw/2,th/2) + v·(−tw/2,th/2))</c> ⇒ 盒变菱形、斜坡/半砖按菱形的边斜排 —— 数学精确，不是风格化。
    /// </para>
    /// <para>自定义形状（<see cref="TileCollisionProfile.Vertices"/>）同样是"格内归一化坐标"，故一并按格基映射。</para>
    /// </summary>
    /// <param name="profile">瓦片碰撞剖面。</param>
    /// <param name="tw">瓦片像素宽。</param>
    /// <param name="th">瓦片像素高。</param>
    /// <param name="orientation">地图朝向。</param>
    /// <param name="cellX">格列（格基是"格内相对坐标"，故这里只用朝向；参数保留以便将来按格微调）。</param>
    /// <param name="cellY">格行。</param>
    /// <param name="layerIndex">图层索引。</param>
    internal static Vector2[] BuildShapeVertices(TileCollisionProfile profile, int tw, int th,
        TileMapOrientation orientation = TileMapOrientation.Orthogonal,
        int cellX = 0, int cellY = 0, int layerIndex = 0)
    {
        // 归一化坐标顶点表（Y-down，实心区域，绕向不限——Aether CreatePolygon 自动凸化/定绕向）
        Vector2[] norm = profile.Shape switch
        {
            // 实心盒
            TileCollisionShape.Box => new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
            // 下半砖
            TileCollisionShape.HalfSlab => new[] { new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 1), new Vector2(0, 1) },
            // 单边平台：顶部 1/4 薄板
            TileCollisionShape.Platform => new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 0.25f), new Vector2(0, 0.25f) },
            // 45° 斜坡（向右上升：表面边 (0,1)→(1,0)，实心右下）
            TileCollisionShape.Slope45UpR => new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) },
            // 45° 斜坡（向左上升：表面边 (1,1)→(0,0)，实心左下）
            TileCollisionShape.Slope45UpL => new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0) },
            // 22.5° 缓坡低半块（向右上升：表面边 (0,1)→(1,0.5)）
            TileCollisionShape.Slope22UpR_Low => new[] { new Vector2(0, 1), new Vector2(1, 0.5f), new Vector2(1, 1) },
            // 22.5° 缓坡高半块（向右上升：表面边 (0,0.5)→(1,0)）
            TileCollisionShape.Slope22UpR_High => new[] { new Vector2(0, 0.5f), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
            // 22.5° 缓坡低半块（向左上升：表面边 (1,1)→(0,0.5)）
            TileCollisionShape.Slope22UpL_Low => new[] { new Vector2(1, 1), new Vector2(0, 0.5f), new Vector2(0, 1) },
            // 22.5° 缓坡高半块（向左上升：表面边 (1,0.5)→(0,0)）
            TileCollisionShape.Slope22UpL_High => new[] { new Vector2(1, 0.5f), new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1) },
            // 自定义：profile.Vertices（限凸多边形）；非法回退实心盒
            TileCollisionShape.Custom when profile.Vertices is { Length: >= 3 } => profile.Vertices,
            _ => new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
        };

        var result = new Vector2[norm.Length];
        if (orientation == TileMapOrientation.Orthogonal)
        {
            // 正交（绝大多数情况）：与旧行为逐位一致（顶点相对格中心）
            for (int i = 0; i < norm.Length; i++)
                result[i] = new Vector2((norm[i].X - 0.5f) * tw, (norm[i].Y - 0.5f) * th);
            return result;
        }

        // 等距/错位：先按格基映射到"格形状"坐标，再减去格形状中心 ⇒ 得"相对中心"的顶点表
        Vector2 center = TileProjection.CellCenter(orientation, cellX, cellY, tw, th);
        for (int i = 0; i < norm.Length; i++)
        {
            Vector2 local = TileProjection.UnitToLocal(orientation, cellX, cellY, norm[i].X, norm[i].Y, tw, th);
            result[i] = local - center;
        }
        return result;
    }
}
