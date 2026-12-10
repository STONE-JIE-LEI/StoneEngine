using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 运行期瓦片集：纹理 + 网格切片计算。对标 <c>Sprite</c> 的 <c>Texture + SourceRectangle</c> 机制。
    /// <para>两种模式：</para>
    /// <list type="number">
    /// <item>图集模式（Tiled 默认）：<see cref="Texture"/> 单图集 PNG，按 <c>localId = gid - FirstGid</c> 网格切片。</item>
    /// <item>Per-Tile 模式（编辑器 XML 适配）：<see cref="PerTileTextures"/> 非空，每个 ID 独立纹理。</item>
    /// </list>
    /// </summary>
    public sealed class Tileset : IDisposable
    {
        /// <summary>图集模式下的瓦片集纹理；Per-Tile 模式下可 null（或作为 fallback 默认纹理）。</summary>
        public Texture2D? Texture { get; }

        /// <summary>原始瓦片集数据。</summary>
        public TilesetData Data { get; }

        /// <summary>首个全局瓦片 ID（= <see cref="TilesetData.FirstGid"/>）。</summary>
        public int FirstGid => Data.FirstGid;

        /// <summary>末个全局瓦片 ID（= firstgid + tileCount - 1）。</summary>
        public int LastGid => Data.FirstGid + Math.Max(0, Data.TileCount - 1);

        /// <summary>Per-Tile 模式：localTileId → 独立纹理（null/空 = 图集模式）。</summary>
        public Dictionary<int, Texture2D>? PerTileTextures { get; set; }

        /// <summary>是否处于 Per-Tile 模式。</summary>
        public bool IsPerTileMode => Data.PerTileImageUris != null && Data.PerTileImageUris.Count > 0;

        /// <summary>
        /// <b>切片实际使用的列数</b>（图集模式下 <see cref="GetSourceRect"/> 与编辑器调色板必须共用这一个口径）。
        /// <para>
        /// 为什么不能直接用 <see cref="TilesetData.Columns"/>：编辑器 XML 适配层（<c>XmlMapLoader</c>）历史上
        /// 对图集瓦片集写死 <c>Columns = 1</c>，于是 <c>row = localId / 1 = localId</c> —— 一张 2×2 的图集会被
        /// 当成"单列竖排"来切：**渲染出来的瓦片和调色板里看到的那一格不是同一张**
        /// （实测：视口里是石头，面板里同一 GID 显示成泥土）。
        /// </para>
        /// <para>
        /// 规则（最小惊讶，且不动作者显式指定的值）：
        /// <list type="bullet">
        /// <item>作者写了 <c>Columns &gt; 1</c> ⇒ 用它（Tiled / 新版导出都是正确的值）；</item>
        /// <item><c>Columns ≤ 1</c> ⇒ 按图集尺寸推算 <c>(宽 - 2*边距 + 间隔) / (瓦片宽 + 间隔)</c>
        ///   （真正的单列竖排图集推算结果同样是 1，无副作用）。</item>
        /// </list>
        /// </para>
        /// </summary>
        public int EffectiveColumns
        {
            get
            {
                if (IsPerTileMode) return 1;
                int width = Data.ImageWidth > 0 ? Data.ImageWidth : (Texture?.Width ?? 0);
                return ResolveColumns(Data, width);
            }
        }

        /// <summary>
        /// 纯函数版列数决策（无纹理依赖，便于无头断言）：见 <see cref="EffectiveColumns"/> 的规则说明。
        /// </summary>
        /// <param name="data">瓦片集数据。</param>
        /// <param name="textureWidth">图集实际像素宽（未知传 0）。</param>
        public static int ResolveColumns(TilesetData data, int textureWidth)
        {
            if (data == null) return 1;
            if (data.PerTileImageUris != null && data.PerTileImageUris.Count > 0) return 1;
            if (data.Columns > 1) return data.Columns;

            int tw = Math.Max(1, data.TileWidth);
            int sp = Math.Max(0, data.Spacing);
            int mg = Math.Max(0, data.Margin);
            int width = data.ImageWidth > 0 ? data.ImageWidth : textureWidth;
            if (width <= 0) return Math.Max(1, data.Columns);

            int usable = width - 2 * mg + sp;
            int cells = usable / (tw + sp);
            return cells > 1 ? cells : Math.Max(1, data.Columns);
        }

        /// <summary>动画当前时间（毫秒），由 TileMap.SubmitRenderCall 用 gameTime 推进。</summary>
        public long AnimationTimeMs { get; set; }

        /// <summary>根据动画时间解析出实际应显示的 localTileId。无动画则返回传入值。</summary>
        /// <param name="localTileId">瓦片在集内的局部 ID（= gid - firstgid）。</param>
        /// <returns>当前帧应显示的 localTileId。</returns>
        public int ResolveAnimatedLocalId(int localTileId)
        {
            var anims = Data.Animations;
            if (anims == null || anims.Count == 0) return localTileId;
            if (!anims.TryGetValue(localTileId, out var anim) || anim.Frames.Count == 0) return localTileId;
            int total = Math.Max(1, anim.TotalDurationMs);
            long t = AnimationTimeMs - ((AnimationTimeMs / total) * total);  // 正整数版取模，避免负数 AnimationTimeMs 出错
            if (t < 0) t += total;
            // 逐帧消耗 DurationMs。注意：必须用 Max(1, Dur) 保证与 TotalDurationMs 计算时一致（写 TotalDurationMs 时就是 Max(1,..) 累加的）
            int acc = 0;
            for (int i = 0; i < anim.Frames.Count; i++)
            {
                int d = Math.Max(1, anim.Frames[i].DurationMs);
                acc += d;
                if (t < acc) return anim.Frames[i].LocalTileId;
            }
            return anim.Frames[^1].LocalTileId;
        }

        /// <summary>图集模式构造：传入单图集纹理。</summary>
        /// <param name="texture">瓦片集纹理。</param>
        /// <param name="data">瓦片集数据。</param>
        public Tileset(Texture2D texture, TilesetData data)
        {
            Texture = texture ?? throw new ArgumentNullException(nameof(texture));
            Data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>
        /// <b>.sepa 图集区域表</b>（按区域序号排列；非空时 <see cref="GetSourceRect"/> 直接取区域原始矩形，
        /// <b>不再用网格 + 间隔</b> —— 用户明确要求："瓦片集读取 .sepa 时只需要按原始矩形获取，不需要读取分割的间隔"）。
        /// </summary>
        public IReadOnlyList<Rectangle>? AtlasRegions { get; set; }

        /// <summary>是否按 .sepa 区域表取瓦片（而非网格切片）。</summary>
        public bool UsesAtlasRegions => AtlasRegions != null && AtlasRegions.Count > 0;

        /// <summary>Per-Tile 模式构造：仅提供数据，纹理后续通过 <see cref="PerTileTextures"/> 字典填充。</summary>
        /// <param name="data">瓦片集数据（<c>data.PerTileImageUris</c> 应非空）。</param>
        public Tileset(TilesetData data)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            PerTileTextures = new Dictionary<int, Texture2D>();
        }

        /// <summary>该瓦片集是否包含指定全局瓦片 ID（GID）。</summary>
        /// <param name="gid">全局瓦片 ID。</param>
        /// <returns>包含返回 true。</returns>
        public bool ContainsGid(int gid)
        {
            if (gid < FirstGid || gid > LastGid) return false;
            int localId = gid - FirstGid;
            if (IsPerTileMode)
                return PerTileTextures?.ContainsKey(localId) ?? (Data.PerTileImageUris?.ContainsKey(localId) ?? true);
            return true;
        }

        /// <summary>
        /// 按 GID 取得对应纹理用于 SpriteBatch.Draw。
        /// <list type="bullet">
        /// <item>图集模式：直接返回 <see cref="Texture"/>。</item>
        /// <item>Per-Tile 模式：返回 <c>localId</c> 对应独立纹理，失败回退 <see cref="Texture"/>（若存在）。</item>
        /// </list>
        /// </summary>
        /// <summary>
        /// 取某 GID 的绘制纹理；<b>找不到就返回 null</b>（调用方按"跳过该瓦片"处理）。
        /// <para>
        /// ★ 2026-10-11 修正：Per-Tile 模式原本在 localId 不存在时会**回退到字典里的第一张纹理**，
        /// 于是"不存在的 GID"会被画成第一张瓦片（实测用户的地图里只有 1/2/4，编辑器面板却多出一个
        /// "GID 3 = 泥土"）。真相是数据有洞（`PerTileImageUris` 的键是稀疏的），此时正确行为是**不画**，
        /// 而不是随便找一张顶上。
        /// </para>
        /// </summary>
        /// <param name="gid">全局瓦片 ID。</param>
        /// <returns>绘制纹理；图集模式返回整张图集，Per-Tile 模式返回该瓦片的独立纹理，未知 GID 返回 null。</returns>
        public Texture2D? GetTileTexture(int gid)
        {
            int localId = ResolveAnimatedLocalId(gid - FirstGid);
            if (IsPerTileMode)
                return PerTileTextures != null && PerTileTextures.TryGetValue(localId, out var t) ? t : null;
            return Texture;
        }

        /// <summary>
        /// 该 GID 是否落在本瓦片集的<b>GID 区间</b>内（<see cref="FirstGid"/>..<see cref="LastGid"/>）。
        /// <para>
        /// 与 <see cref="HasTile"/> 的分工：<b>区间判定</b>用于"这个 GID 该由哪个瓦片集来解释"
        /// （图层的显式绑定走它 —— Per-Tile 数据允许稀疏，用 <see cref="HasTile"/> 会把"洞"
        /// 误判成本层不含该 GID 从而回退到别的瓦片集，反倒错配）；<b>存在判定</b>用于"面板里该列哪几格"。
        /// </para>
        /// </summary>
        /// <param name="gid">全局瓦片 ID。</param>
        /// <returns>在区间内返回 true。</returns>
        public bool GidInRange(int gid) => gid >= FirstGid && gid <= LastGid;

        /// <summary>该 GID 在本瓦片集里是否真实存在（Per-Tile 稀疏数据用得上）。</summary>
        /// <param name="gid">全局瓦片 ID。</param>
        public bool HasTile(int gid)
        {
            int localId = gid - FirstGid;
            if (localId < 0) return false;
            if (IsPerTileMode)
            {
                // 贴图可能还没装载（无头/未渲染）⇒ 以数据里的 URI 表为准
                return (Data.PerTileImageUris?.ContainsKey(localId) ?? false)
                    || (PerTileTextures?.ContainsKey(localId) ?? false);
            }
            return localId < Math.Max(0, Data.TileCount);
        }

        private int[]? _availableGidsCache;
        private int _availableGidsKey;

        /// <summary>
        /// <b>真实存在的 GID 列表</b>（升序）。
        /// <para>
        /// 图集模式 = <c>FirstGid .. FirstGid+TileCount-1</c> 连续；<b>Per-Tile 模式取数据里的键</b>
        /// （<see cref="TilesetData.PerTileImageUris"/> ∪ 已装载的 <see cref="PerTileTextures"/>）——
        /// 编辑器 XML 允许稀疏 id（用户的图里就是 1/2/4 没有 3），所以"FirstGid ~ LastGid"这种**跨度**
        /// 描述会误导 UI（面板曾显示 "GID 1~4"，让用户去找一个不存在的 3）。调色板/提示一律用本列表。
        /// </para>
        /// </summary>
        public IReadOnlyList<int> AvailableGids
        {
            get
            {
                int key = ((Data.PerTileImageUris?.Count ?? 0) * 397)
                    ^ ((PerTileTextures?.Count ?? 0) * 17)
                    ^ (Data.TileCount * 31)
                    ^ (FirstGid << 8);
                if (_availableGidsCache != null && key == _availableGidsKey) return _availableGidsCache;

                int[] gids;
                if (IsPerTileMode)
                {
                    var keys = new SortedSet<int>();
                    if (Data.PerTileImageUris != null)
                        foreach (var k in Data.PerTileImageUris.Keys) keys.Add(k);
                    if (PerTileTextures != null)
                        foreach (var k in PerTileTextures.Keys) keys.Add(k);
                    if (keys.Count == 0)
                    {
                        // 兜底（既无 URI 也无贴图）：退回连续区间，至少不崩
                        int fallback = Math.Max(0, Data.TileCount);
                        gids = new int[fallback];
                        for (int i = 0; i < fallback; i++) gids[i] = FirstGid + i;
                    }
                    else
                    {
                        gids = new int[keys.Count];
                        int i = 0;
                        foreach (var k in keys) gids[i++] = FirstGid + k;
                    }
                }
                else
                {
                    int count = Math.Max(0, Data.TileCount);
                    gids = new int[count];
                    for (int i = 0; i < count; i++) gids[i] = FirstGid + i;
                }
                _availableGidsCache = gids;
                _availableGidsKey = key;
                return gids;
            }
        }

        /// <summary>
        /// 按 local tile id 计算源矩形（绘制区域）。
        /// <list type="bullet">
        /// <item>图集模式：col = localId % Columns；row = localId / Columns；按 spacing/margin 计算网格切片。</item>
        /// <item>Per-Tile 模式：返回整张图片大小（0,0,tileWidth,tileHeight），即 <see cref="GetTileTexture(int)"/> 返回纹理的整图。</item>
        /// </list>
        /// </summary>
        /// <param name="localTileId">瓦片在集内的局部 ID（= gid - firstgid）。</param>
        /// <returns>源矩形。</returns>
        public Rectangle GetSourceRect(int localTileId)
        {
            localTileId = ResolveAnimatedLocalId(localTileId);
            if (IsPerTileMode)
            {
                int tw = Math.Max(1, Data.TileWidth);
                int th = Math.Max(1, Data.TileHeight);
                return new Rectangle(0, 0, tw, th);
            }
            // ★ .sepa 图集：直接返回该区域的原始矩形（与分割数据一一对应，不参与网格/间隔计算）
            if (AtlasRegions is { Count: > 0 } regions)
            {
                if (localTileId >= 0 && localTileId < regions.Count) return regions[localTileId];
                return Rectangle.Empty;   // 越界 ⇒ 空（渲染器按"无源"跳过，而不是画错一格）
            }
            int columns = EffectiveColumns;
            int col = localTileId % columns;
            int row = localTileId / columns;
            int x = Data.Margin + col * (Data.TileWidth + Data.Spacing);
            int y = Data.Margin + row * (Data.TileHeight + Data.Spacing);
            return new Rectangle(x, y, Data.TileWidth, Data.TileHeight);
        }

        /// <summary>释放所有纹理：图集模式释放 <see cref="Texture"/>；Per-Tile 模式释放字典内每张纹理。</summary>
        public void Dispose()
        {
            Texture?.Dispose();
            if (PerTileTextures != null)
            {
                foreach (var kv in PerTileTextures) kv.Value?.Dispose();
                PerTileTextures.Clear();
            }
        }
    }
}
