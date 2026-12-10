using System;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// <b>瓦片朝向的投影数学（唯一真源）</b>：定义"格 ↔ 层本地坐标"的正解、精确反解、格形状与整图范围。
    /// <para>
    /// 三种朝向都跑在<b>同一个正交投影相机矩阵</b>下（<c>view = 缩放 + 平移</c>，无透视、无旋转）；
    /// 朝向只是<b>格 → 本地坐标</b>的一个仿射映射，不做任何风格化处理（没有高度偏移、没有描边、
    /// 没有假阴影 —— 纯数学）。
    /// </para>
    /// <para>
    /// <b>约定（写死，别在别处再写第二份）</b>
    /// <list type="number">
    /// <item><b>正交</b> <see cref="TileMapOrientation.Orthogonal"/>：格 = <c>tw × th</c> 轴对齐矩形，
    ///   锚点 = 矩形<b>左上角</b>；基向量 <c>e1=(tw,0)</c>、<c>e2=(0,th)</c>。</item>
    /// <item><b>等距</b> <see cref="TileMapOrientation.Isometric"/>：格 = <c>tw × th</c> 外接矩形的内接<b>菱形</b>
    ///   （横向间距 <c>tw/2</c>、纵向间距 <c>th/2</c>，允许任意比例 —— 经典 2:1 只是 <c>th = tw/2</c> 的特例）。
    ///   锚点 = 菱形的<b>上顶点</b>；基向量 <c>e1=(tw/2, th/2)</c>（指右顶点）、<c>e2=(-tw/2, th/2)</c>（指左顶点）。
    ///   ★ 菱形是"单位正方形 <c>[0,1]²</c> 在格基下的像"⇒ 菱形与菱形<b>恰好铺满平面、互不重叠</b>，
    ///   故反解就是同一个仿射映射的逆 + 取整（无需任何容差/近似）。
    ///   ★ 贴图是 <c>tw × th</c> 的轴对齐图片，菱形是它的内接形 ⇒ 绘制矩形 = 锚点<b>左移 tw/2</b>
    ///   （见 <see cref="CellDrawPosition"/>）。早期实现把贴图左上角直接放在锚点上 ⇒ 画面比数学格
    ///   右偏半个瓦片宽，渲染与拾取差半格。</item>
    /// <item><b>错位</b> <see cref="TileMapOrientation.Staggered"/>：行步进 <c>th/2</c>、奇数行右移 <c>tw/2</c>
    ///   （= Tiled 的 <c>staggeraxis=y / staggerindex=odd / hexsidelength=0</c>；本引擎不暴露这三项，
    ///   约定固定为此）。锚点 = 贴图矩形<b>左上角</b>；基向量 <c>e1=(tw,0)</c>、<c>e2=(0,th)</c>。
    ///   ★ 因为行步进是 <c>th/2</c> 而格高是 <c>th</c>，<b>相邻两行在垂直方向相互搭接 half 格</b>
    ///   （这是该排布的数学后果，不是风格化）⇒ 一个点可能同时落在两行的格里。
    ///   归属规则 = <b>"最后绘制的格获胜"</b>（绘制按行升序 ⇒ 行号大的后画、盖在上面）：
    ///   即"<b>所见即所选</b>"，也是渲染顺序的严格逆。见 <see cref="CellCandidates"/>。</item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>单位契约</b>：本类所有输入输出坐标都是<b>层本地像素</b>（= 世界坐标 − 层原点，层原点含
    /// 节点世界位置 / 层 Offset / 居中参考 / 渲染器偏移 —— 由调用方负责）。<c>x/y</c> 是<b>格索引</b>
    /// （可为负、可越界：格索引空间是无限的规则点阵，是否在地图内由调用方按 <c>cols/rows</c> 判断）。
    /// 所有方法都是纯函数（无状态、不依赖 GPU/场景），故可在 ConsoleVerify 里逐条断言。
    /// </para>
    /// </summary>
    public static class TileProjection
    {
        /// <summary>格数/尺寸的防御性下限（0 或负会退化成除零）。</summary>
        private static int Safe(int v) => v < 1 ? 1 : v;

        /// <summary>半格宽（= <c>TileWidth / 2</c>，等距的横向步进）。</summary>
        public static float HalfWidth(int tileWidth) => Safe(tileWidth) / 2f;

        /// <summary>半格高（= <c>TileHeight / 2</c>，等距的纵向步进 / 错位的行步进）。</summary>
        public static float HalfHeight(int tileHeight) => Safe(tileHeight) / 2f;

        // ==================== 正解：格 → 层本地 ====================

        /// <summary>
        /// <b>格的锚点</b>（层本地像素）：正交/错位 = 矩形左上角；等距 = 菱形的<b>上顶点</b>。
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列（可为负）。</param>
        /// <param name="y">行（可为负）。</param>
        /// <param name="tileWidth">单瓦片宽（像素）。</param>
        /// <param name="tileHeight">单瓦片高（像素）。</param>
        public static Vector2 CellAnchor(TileMapOrientation orientation, int x, int y, int tileWidth, int tileHeight)
        {
            float hw = HalfWidth(tileWidth), hh = HalfHeight(tileHeight);
            switch (orientation)
            {
                case TileMapOrientation.Isometric:
                    return new Vector2((x - y) * hw, (x + y) * hh);
                case TileMapOrientation.Staggered:
                    return new Vector2(x * Safe(tileWidth) + ((y & 1) != 0 ? hw : 0f), y * hh);
                default:
                    return new Vector2(x * Safe(tileWidth), y * Safe(tileHeight));
            }
        }

        /// <summary>
        /// <b>格基向量</b>：格形状 = <c>锚点 + u·E1 + v·E2</c>，其中 <c>(u,v) ∈ [0,1]²</c>。
        /// <para>
        /// 这套基同时定义了"格形状"与"格内归一化坐标"：碰撞剖面顶点表（<c>[0,1]²</c> 里的
        /// 盒/斜坡/半砖）就是按这套基映射到世界的 —— 等距下斜坡自然变成斜排的菱形内接形。
        /// </para>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="e1">输出：u 方向基（u=1 的顶点相对锚点）。</param>
        /// <param name="e2">输出：v 方向基（v=1 的顶点相对锚点）。</param>
        public static void CellBasis(TileMapOrientation orientation, int tileWidth, int tileHeight,
            out Vector2 e1, out Vector2 e2)
        {
            int tw = Safe(tileWidth), th = Safe(tileHeight);
            float hw = tw / 2f, hh = th / 2f;
            switch (orientation)
            {
                case TileMapOrientation.Isometric:
                    // 单位正方形 → 菱形：右顶点 (u=1,v=0)、左顶点 (u=0,v=1)、下顶点 (u=1,v=1)
                    e1 = new Vector2(hw, hh);
                    e2 = new Vector2(-hw, hh);
                    break;
                default:
                    // 正交 / 错位：格形状就是 tw × th 矩形（错位只是行步进与奇偶平移不同）
                    e1 = new Vector2(tw, 0f);
                    e2 = new Vector2(0f, th);
                    break;
            }
        }

        /// <summary>格内归一化坐标 <c>(u,v) ∈ [0,1]²</c> → 层本地像素（= <c>锚点 + u·E1 + v·E2</c>）。</summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="u">格内横向归一化坐标（0 = 左上/上顶点一侧）。</param>
        /// <param name="v">格内纵向归一化坐标。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static Vector2 UnitToLocal(TileMapOrientation orientation, int x, int y, float u, float v,
            int tileWidth, int tileHeight)
        {
            Vector2 a = CellAnchor(orientation, x, y, tileWidth, tileHeight);
            CellBasis(orientation, tileWidth, tileHeight, out var e1, out var e2);
            return new Vector2(a.X + u * e1.X + v * e2.X, a.Y + u * e1.Y + v * e2.Y);
        }

        // ==================== 反解：层本地 → 格 ====================

        /// <summary>
        /// <b>精确反解（连续格坐标）</b>：层本地 → 格索引空间的浮点坐标（<c>floor</c> 之前的值）。
        /// <para>
        /// 正交/等距下这是正向映射的严格逆（等距 = 解 2×2 线性方程组）；错位下取"最后绘制者"那一行的
        /// 连续坐标（见 <see cref="CellCandidates"/>）。供"可见格区间"这类需要<b>保守超集</b>的调用方使用。
        /// </para>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="lx">层本地 X。</param>
        /// <param name="ly">层本地 Y。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static Vector2 LocalToCellContinuous(TileMapOrientation orientation, float lx, float ly,
            int tileWidth, int tileHeight)
        {
            int tw = Safe(tileWidth), th = Safe(tileHeight);
            switch (orientation)
            {
                case TileMapOrientation.Isometric:
                {
                    float hw = tw / 2f, hh = th / 2f;
                    return new Vector2((lx / hw + ly / hh) / 2f, (ly / hh - lx / hw) / 2f);
                }
                case TileMapOrientation.Staggered:
                {
                    float hh = th / 2f, hw = tw / 2f;
                    int row = (int)MathF.Floor(ly / hh);
                    float shift = (row & 1) != 0 ? hw : 0f;
                    return new Vector2((lx - shift) / tw, ly / hh);
                }
                default:
                    return new Vector2(lx / tw, ly / th);
            }
        }

        /// <summary>
        /// <b>格候选（按"最后绘制者优先"排序）</b>：返回所有"贴图/格形状包含该点"的格，最多的在最前。
        /// <para>
        /// 正交/等距恰好 1 个（形状铺满平面）；错位因为行步进是 <c>th/2</c> 而格高是 <c>th</c>，
        /// 相邻两行垂直搭接 ⇒ 最多 2 个候选，按行号从大到小（= 后画的先）排列。
        /// </para>
        /// <para>
        /// ★ 调用方若要"地图内的格"，必须<b>逐个候选</b>判断是否在 <c>[0,cols)×[0,rows)</c> 内 ——
        /// 错位地图奇数行左侧那半格属于<b>列 -1</b>（地图外），跳过它才是用户看见的那一格。
        /// </para>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="lx">层本地 X。</param>
        /// <param name="ly">层本地 Y。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="dest">候选输出缓冲（建议长度 ≥ 3）。</param>
        /// <returns>写入的候选个数（≥ 1）。</returns>
        public static int CellCandidates(TileMapOrientation orientation, float lx, float ly,
            int tileWidth, int tileHeight, Span<(int X, int Y)> dest)
        {
            if (dest.Length == 0) return 0;
            int tw = Safe(tileWidth), th = Safe(tileHeight);
            switch (orientation)
            {
                case TileMapOrientation.Isometric:
                {
                    Vector2 c = LocalToCellContinuous(TileMapOrientation.Isometric, lx, ly, tw, th);
                    dest[0] = ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y));
                    return 1;
                }
                case TileMapOrientation.Staggered:
                {
                    float hh = th / 2f, hw = tw / 2f;
                    int rowTop = (int)MathF.Floor(ly / hh);
                    int n = 0;
                    // 行号从大到小：rect 覆盖区间是 [r·hh, r·hh + th) = [r·hh, (r+2)·hh)，最多 2 行命中
                    for (int r = rowTop; r > rowTop - 3 && n < dest.Length; r--)
                    {
                        float top = r * hh;
                        if (ly < top || ly >= top + th) break;
                        float shift = (r & 1) != 0 ? hw : 0f;
                        dest[n++] = ((int)MathF.Floor((lx - shift) / tw), r);
                    }
                    if (n == 0)
                    {
                        dest[0] = ((int)MathF.Floor(lx / tw), rowTop);   // 兜底：理论上不可达
                        n = 1;
                    }
                    return n;
                }
                default:
                    dest[0] = ((int)MathF.Floor(lx / tw), (int)MathF.Floor(ly / th));
                    return 1;
            }
        }

        /// <summary>
        /// <b>精确反解</b>：层本地 → 格（"最后绘制者获胜"的那一格；可能在地图外，索引可为负）。
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="lx">层本地 X。</param>
        /// <param name="ly">层本地 Y。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static (int X, int Y) LocalToCell(TileMapOrientation orientation, float lx, float ly,
            int tileWidth, int tileHeight)
        {
            Span<(int X, int Y)> buf = stackalloc (int, int)[3];
            int n = CellCandidates(orientation, lx, ly, tileWidth, tileHeight, buf);
            return n > 0 ? buf[0] : (0, 0);
        }

        /// <summary>
        /// <b>精确反解（限定在地图内）</b>：按"最后绘制者优先"逐候选判断，返回第一个落在
        /// <c>[0,cols)×[0,rows)</c> 内的格；都不在则返回 false（该点不属于本图）。
        /// <para>绘制/拾取都用它 —— 这样"错位地图奇数行左侧半格"会被正确归属到上一行的格，
        /// 而不是落到地图外的列 -1。</para>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="lx">层本地 X。</param>
        /// <param name="ly">层本地 Y。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="cols">地图格宽。</param>
        /// <param name="rows">地图格高。</param>
        /// <param name="x">输出：列。</param>
        /// <param name="y">输出：行。</param>
        public static bool TryLocalToCell(TileMapOrientation orientation, float lx, float ly,
            int tileWidth, int tileHeight, int cols, int rows, out int x, out int y)
        {
            Span<(int X, int Y)> buf = stackalloc (int, int)[3];
            int n = CellCandidates(orientation, lx, ly, tileWidth, tileHeight, buf);
            for (int i = 0; i < n; i++)
            {
                var (cx, cy) = buf[i];
                if ((uint)cx < (uint)cols && (uint)cy < (uint)rows)
                {
                    x = cx; y = cy;
                    return true;
                }
            }
            x = 0; y = 0;
            return false;
        }

        // ==================== 格形状 / 绘制矩形 / 中心 ====================

        /// <summary>
        /// <b>格形状的四角</b>（层本地像素），顺序 = <c>(u,v)</c> 的 <c>(0,0) → (1,0) → (1,1) → (0,1)</c>：
        /// 正交/错位 = 左上 → 右上 → 右下 → 左下；等距 = 上 → 右 → 下 → 左顶点。
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="dest">输出缓冲（长度须 ≥ 4）。</param>
        public static void CellQuad(TileMapOrientation orientation, int x, int y,
            int tileWidth, int tileHeight, Span<Vector2> dest)
        {
            dest[0] = UnitToLocal(orientation, x, y, 0f, 0f, tileWidth, tileHeight);
            dest[1] = UnitToLocal(orientation, x, y, 1f, 0f, tileWidth, tileHeight);
            dest[2] = UnitToLocal(orientation, x, y, 1f, 1f, tileWidth, tileHeight);
            dest[3] = UnitToLocal(orientation, x, y, 0f, 1f, tileWidth, tileHeight);
        }

        /// <summary>格形状四角（<see cref="CellQuad"/> 的分配版；热路径请用 Span 重载）。</summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static Vector2[] CellQuadArray(TileMapOrientation orientation, int x, int y,
            int tileWidth, int tileHeight)
        {
            var quad = new Vector2[4];
            CellQuad(orientation, x, y, tileWidth, tileHeight, quad);
            return quad;
        }

        /// <summary>格形状的层本地<b>轴对齐包围盒</b>（等距 = 菱形外接矩形；错位/正交 = 格矩形）。</summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static RectangleF CellShapeBounds(TileMapOrientation orientation, int x, int y,
            int tileWidth, int tileHeight)
        {
            Span<Vector2> q = stackalloc Vector2[4];
            CellQuad(orientation, x, y, tileWidth, tileHeight, q);
            float minX = MathF.Min(MathF.Min(q[0].X, q[1].X), MathF.Min(q[2].X, q[3].X));
            float maxX = MathF.Max(MathF.Max(q[0].X, q[1].X), MathF.Max(q[2].X, q[3].X));
            float minY = MathF.Min(MathF.Min(q[0].Y, q[1].Y), MathF.Min(q[2].Y, q[3].Y));
            float maxY = MathF.Max(MathF.Max(q[0].Y, q[1].Y), MathF.Max(q[2].Y, q[3].Y));
            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>格形状的<b>几何中心</b>（层本地像素）：等距 = 菱形中心，正交/错位 = 矩形中心。</summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static Vector2 CellCenter(TileMapOrientation orientation, int x, int y,
            int tileWidth, int tileHeight)
        {
            var b = CellShapeBounds(orientation, x, y, tileWidth, tileHeight);
            return b.Center;
        }

        /// <summary>
        /// <b>贴图绘制位置</b>（层本地像素，未取整）：贴图是 <c>tw × th</c> 的轴对齐图片，本值就是它的左上角。
        /// <list type="bullet">
        /// <item>正交/错位：= 锚点（矩形左上角）；</item>
        /// <item>等距：= 锚点左移 <c>tw/2</c> —— 菱形是图片的内接形，其<b>上顶点</b>在图片水平中点，
        ///   故图片左上角必须在锚点左侧半个瓦片宽处。否则画面比数学格右偏半格（与拾取/反解差半格）。</item>
        /// </list>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static Vector2 CellDrawPosition(TileMapOrientation orientation, int x, int y,
            int tileWidth, int tileHeight)
        {
            Vector2 a = CellAnchor(orientation, x, y, tileWidth, tileHeight);
            if (orientation == TileMapOrientation.Isometric)
                a.X -= HalfWidth(tileWidth);
            return a;
        }

        /// <summary>贴图绘制矩形（<see cref="CellDrawPosition"/> 四舍五入到整数像素；尺寸恒为 <c>tw × th</c>）。</summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static Rectangle CellDrawRect(TileMapOrientation orientation, int x, int y,
            int tileWidth, int tileHeight)
        {
            Vector2 p = CellDrawPosition(orientation, x, y, tileWidth, tileHeight);
            return new Rectangle((int)MathF.Round(p.X), (int)MathF.Round(p.Y), Safe(tileWidth), Safe(tileHeight));
        }

        // ==================== 整图范围 ====================

        /// <summary>
        /// <b>整图（<c>cols × rows</c> 格）的层本地轴对齐包围盒</b>：所有格形状的并集的外接矩形。
        /// <para>
        /// 这是"居中参考 / 拾取包围盒 / 地图边框 / 内容为空时的轮廓回退"的<b>唯一来源</b>：
        /// 正交 = <c>(0,0,cols·tw,rows·th)</c>；等距 = 菱形点阵的跨度（左上角会是<b>负</b>的，
        /// 宽高 ≈ <c>(cols+rows)</c> 级别）；错位 = 行步进 <c>th/2</c> 且奇数行右移 <c>tw/2</c>。
        /// </para>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="cols">格宽（≤0 ⇒ 空矩形）。</param>
        /// <param name="rows">格高（≤0 ⇒ 空矩形）。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static RectangleF GridBounds(TileMapOrientation orientation, int cols, int rows,
            int tileWidth, int tileHeight)
        {
            if (cols <= 0 || rows <= 0) return RectangleF.Empty;
            int tw = Safe(tileWidth), th = Safe(tileHeight);
            float hw = tw / 2f, hh = th / 2f;
            switch (orientation)
            {
                case TileMapOrientation.Isometric:
                {
                    // 锚点 = (x−y)·hw, (x+y)·hh；菱形相对锚点横跨 [−hw, +hw]、纵向 [0, th]
                    // ⇒ minX 取 (x−y) 最小者 (0, rows−1)、maxX 取最大者 (cols−1, 0)
                    float minX = -(rows - 1) * hw - hw;
                    float maxX = (cols - 1) * hw + hw;
                    float maxY = (cols - 1 + rows - 1) * hh + th;
                    return new RectangleF(minX, 0f, maxX - minX, maxY);
                }
                case TileMapOrientation.Staggered:
                {
                    // 形状 = tw × th 矩形；行 r 的左上角 = (x·tw + 奇偶位移, r·hh)
                    float width = (cols - 1) * (float)tw + tw + (rows >= 2 ? hw : 0f);
                    float height = (rows - 1) * hh + th;
                    return new RectangleF(0f, 0f, width, height);
                }
                default:
                    return new RectangleF(0f, 0f, cols * (float)tw, rows * (float)th);
            }
        }

        /// <summary>
        /// <b>可见格区间</b>：给定层本地矩形，返回与之相交的格索引区间（含两端，已夹取到地图范围）。
        /// <para>
        /// 判据：取矩形四角做<b>连续反解</b>再取 min/max —— 正交/等距下反解是仿射的，四角极值即全局极值；
        /// 错位下反解按行分段（奇偶位移），故额外留 <paramref name="pad"/> 格余量（默认 1）。
        /// 这是<b>保守超集</b>：只多不少（多画几格无害，少画会缺口）。
        /// </para>
        /// <para>★ 空区间约定：<c>X1 &lt; X0</c>（或 <c>Y1 &lt; Y0</c>）表示"完全没有可见格"，
        /// 调用方的 <c>for (x = X0; x &lt;= X1; x++)</c> 自然不执行。</para>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="localRect">可见区域（层本地像素）。</param>
        /// <param name="cols">地图格宽。</param>
        /// <param name="rows">地图格高。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="pad">额外余量（格；错位建议 ≥1）。</param>
        public static (int X0, int X1, int Y0, int Y1) CellRangeForLocalRect(TileMapOrientation orientation,
            RectangleF localRect, int cols, int rows, int tileWidth, int tileHeight, int pad = 1)
        {
            if (cols <= 0 || rows <= 0) return (0, -1, 0, -1);
            int tw = Safe(tileWidth), th = Safe(tileHeight);

            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                float px = (i == 1 || i == 2) ? localRect.Right : localRect.Left;
                float py = (i >= 2) ? localRect.Bottom : localRect.Top;
                Vector2 c = LocalToCellContinuous(orientation, px, py, tw, th);
                if (c.X < minU) minU = c.X;
                if (c.X > maxU) maxU = c.X;
                if (c.Y < minV) minV = c.Y;
                if (c.Y > maxV) maxV = c.Y;
            }

            int x0 = (int)MathF.Floor(minU) - pad;
            int x1 = (int)MathF.Ceiling(maxU) - 1 + pad;
            int y0 = (int)MathF.Floor(minV) - pad;
            int y1 = (int)MathF.Ceiling(maxV) - 1 + pad;

            // 完全在图外 ⇒ 空区间（约定：X1 < X0 即空，循环体自然不执行）
            if (x1 < 0 || x0 > cols - 1 || y1 < 0 || y0 > rows - 1) return (0, -1, 0, -1);

            x0 = Math.Max(0, x0);
            x1 = Math.Min(cols - 1, x1);
            y0 = Math.Max(0, y0);
            y1 = Math.Min(rows - 1, y1);
            if (x1 < x0) x1 = x0 - 1;
            if (y1 < y0) y1 = y0 - 1;
            return (x0, x1, y0, y1);
        }

        // ==================== 节点世界变换（缩放 + 旋转）====================
        // ★ 为什么放在这里：瓦片地图的"格几何"与"节点变换"必须**只有一份约定**。
        //   渲染、可见区间剔除、阴影遮挡、编辑器叠加层/拾取、以及物理体（RigidBody2D 把节点的
        //   世界旋转同步给刚体）全部依赖它 —— 任何一处漏掉旋转，就会出现
        //   "画面是平的、碰撞是斜的"（实测：TileMap 节点转 −15° 后，角色沿看不见的斜面移动、
        //   卡住、落地高度每次不同）。约定与场景图/XNA 行向量矩阵一致：
        //   v' = nodeWorld + R(θ) · ((v − nodeWorld) ⊙ scale)，θ 取 Transform.GetWorldRotation2D()。

        /// <summary>
        /// <b>节点本地点 → 世界坐标</b>：先按节点世界缩放，再绕<b>节点世界原点</b>旋转 θ。
        /// </summary>
        /// <param name="local">节点本地坐标（未缩放、未旋转）。</param>
        /// <param name="nodeWorld">节点世界位置。</param>
        /// <param name="rotationRad">节点世界旋转（弧度）。</param>
        /// <param name="scale">节点世界缩放（分量取绝对值语义由调用方决定）。</param>
        public static Vector2 NodeLocalToWorld(Vector2 local, Vector2 nodeWorld, float rotationRad, Vector2 scale)
        {
            float x = (local.X - nodeWorld.X) * scale.X;
            float y = (local.Y - nodeWorld.Y) * scale.Y;
            if (rotationRad != 0f)
            {
                float c = MathF.Cos(rotationRad), s = MathF.Sin(rotationRad);
                (x, y) = (x * c - y * s, x * s + y * c);
            }
            return new Vector2(nodeWorld.X + x, nodeWorld.Y + y);
        }

        /// <summary>
        /// <b>世界坐标 → 节点本地</b>（<see cref="NodeLocalToWorld"/> 的精确逆）：
        /// 先反向旋转，再逐分量除缩放。缩放分量为 0 时按 1 处理（与编辑器既有口径一致）。
        /// </summary>
        /// <param name="world">世界坐标。</param>
        /// <param name="nodeWorld">节点世界位置。</param>
        /// <param name="rotationRad">节点世界旋转（弧度）。</param>
        /// <param name="scale">节点世界缩放。</param>
        public static Vector2 WorldToNodeLocal(Vector2 world, Vector2 nodeWorld, float rotationRad, Vector2 scale)
        {
            float x = world.X - nodeWorld.X;
            float y = world.Y - nodeWorld.Y;
            if (rotationRad != 0f)
            {
                float c = MathF.Cos(-rotationRad), s = MathF.Sin(-rotationRad);
                (x, y) = (x * c - y * s, x * s + y * c);
            }
            float sx = MathF.Abs(scale.X) < 0.0001f ? 1f : scale.X;
            float sy = MathF.Abs(scale.Y) < 0.0001f ? 1f : scale.Y;
            return new Vector2(nodeWorld.X + x / sx, nodeWorld.Y + y / sy);
        }

        /// <summary>把一整组点按节点变换映射到世界（阴影遮挡多边形等用；就地写入）。</summary>
        /// <param name="points">点数组（就地改写）。</param>
        /// <param name="nodeWorld">节点世界位置。</param>
        /// <param name="rotationRad">节点世界旋转（弧度）。</param>
        /// <param name="scale">节点世界缩放。</param>
        public static void NodeLocalToWorldInPlace(Vector2[] points, Vector2 nodeWorld, float rotationRad, Vector2 scale)
        {
            if (points == null) return;
            for (int i = 0; i < points.Length; i++)
                points[i] = NodeLocalToWorld(points[i], nodeWorld, rotationRad, scale);
        }
    }
}
