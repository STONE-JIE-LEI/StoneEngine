using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Tilemap;
// ★ 编辑器工程开了 UseWindowsForms ⇒ System.Drawing 也在隐式 using 里，Rectangle/Color 会歧义；
//   按仓库既有惯例用别名显式钉到 MonoGame 类型。
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>瓦片编辑的绘制工具。</summary>
    public enum TilePaintTool
    {
        /// <summary>画笔（带尺寸/形状）。</summary>
        Brush,
        /// <summary>橡皮擦（写入空 GID）。</summary>
        Eraser,
        /// <summary>矩形填充（拖拽框选，按下点到当前点）。</summary>
        Rectangle,
        /// <summary>直线（Bresenham，按下点到当前点）。</summary>
        Line,
        /// <summary>油漆桶（4 向连通洪水填充）。</summary>
        Fill,
        /// <summary>吸管（从画布取 GID 作为当前笔刷）。</summary>
        Eyedropper,
    }

    /// <summary>笔刷形状。</summary>
    public enum TileBrushShape
    {
        /// <summary>方形（切比雪夫半径：边长 2r+1）。</summary>
        Square,
        /// <summary>圆形（欧氏距离裁剪，视觉上更"圆"）。</summary>
        Circle,
    }

    /// <summary>
    /// <b>瓦片编辑的纯几何/纯函数集合</b>：笔刷遮罩、矩形/直线取格、世界↔格换算。
    /// <para>
    /// 刻意不依赖窗口与 GPU（只用到 <see cref="TileMap"/> 的公开数据接口）⇒ 可在 ConsoleVerify 里逐条断言。
    /// </para>
    /// <para>
    /// ★ 世界↔格换算必须与 <c>TileMapRenderer.SubmitRenderCall</c> <b>逐位一致</b>：
    /// 渲染器用的层原点是 <c>节点世界坐标 + TileMapRenderer.Position + 层 Offset − 居中参考</c>，
    /// 而 <c>TileMap.GetLayerWorldOrigin/WorldToTile</c> <b>不含</b> <c>Position</c> ——
    /// 直接用引擎的 <c>WorldToTile</c> 会在设置了渲染器偏移时整体错位，故这里统一走
    /// <see cref="LayerOrigin"/>（= 引擎层原点 + 渲染器偏移）。
    /// </para>
    /// <para>
    /// ★ 反解用本类的 <see cref="LocalToCell"/> 而不是引擎的 <c>TileMap.WorldToTile</c>：
    /// 引擎对 <see cref="TileMapOrientation.Staggered"/> 的反解忽略了奇数行的半格错位
    /// （<c>floor(ly / (th/2))</c>），在错位地图上会选错相邻行；本实现按渲染器的正向公式做精确反解。
    /// </para>
    /// </summary>
    public static class TilemapPaintMath
    {
        /// <summary>笔刷半径上限（宽度 = 2r+1 ≤ 63）。</summary>
        public const int MaxBrushRadius = 31;

        /// <summary>空瓦片 GID（引擎约定：0 = 空）。</summary>
        public const int EmptyGid = 0;

        // ==================== 笔刷 / 取格 ====================

        /// <summary>
        /// 笔刷相对偏移（含中心 <c>(0,0)</c>），<b>行优先稳定顺序</b>。
        /// <para>方形 = 半径内全部格（边长 2r+1）；圆形 = <c>dx²+dy² ≤ r²</c>
        /// （r=0 ⇒ 仅中心 1 格；r=1 ⇒ 十字 5 格；r=2 ⇒ 13 格）。</para>
        /// </summary>
        /// <param name="radius">半径（0..<see cref="MaxBrushRadius"/>，越界自动夹取）。</param>
        /// <param name="shape">形状。</param>
        public static IReadOnlyList<(int Dx, int Dy)> BrushOffsets(int radius, TileBrushShape shape)
        {
            int r = Math.Clamp(radius, 0, MaxBrushRadius);
            var list = new List<(int, int)>((2 * r + 1) * (2 * r + 1));
            int limit = shape == TileBrushShape.Circle ? r * r : int.MaxValue;
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (shape == TileBrushShape.Circle && dx * dx + dy * dy > limit) continue;
                    list.Add((dx, dy));
                }
            }
            return list;
        }

        /// <summary>格是否在地图范围内。</summary>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="mapWidth">地图宽（格）。</param>
        /// <param name="mapHeight">地图高（格）。</param>
        public static bool InBounds(int x, int y, int mapWidth, int mapHeight)
            => x >= 0 && y >= 0 && x < mapWidth && y < mapHeight;

        /// <summary>把格夹到地图范围内；地图为空（宽或高 ≤ 0）返回 null。</summary>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="mapWidth">地图宽（格）。</param>
        /// <param name="mapHeight">地图高（格）。</param>
        public static (int X, int Y)? ClampCell(int x, int y, int mapWidth, int mapHeight)
        {
            if (mapWidth <= 0 || mapHeight <= 0) return null;
            return (Math.Clamp(x, 0, mapWidth - 1), Math.Clamp(y, 0, mapHeight - 1));
        }

        /// <summary>
        /// 两点确定的<b>矩形区域</b>内的格（含端点，顺序为行优先），已裁剪到地图范围。
        /// </summary>
        /// <param name="x0">起点列。</param>
        /// <param name="y0">起点行。</param>
        /// <param name="x1">终点列。</param>
        /// <param name="y1">终点行。</param>
        /// <param name="mapWidth">地图宽（格）。</param>
        /// <param name="mapHeight">地图高（格）。</param>
        public static List<(int X, int Y)> RectCells(int x0, int y0, int x1, int y1, int mapWidth, int mapHeight)
        {
            var list = new List<(int, int)>();
            if (mapWidth <= 0 || mapHeight <= 0) return list;

            int minX = Math.Max(0, Math.Min(x0, x1));
            int maxX = Math.Min(mapWidth - 1, Math.Max(x0, x1));
            int minY = Math.Max(0, Math.Min(y0, y1));
            int maxY = Math.Min(mapHeight - 1, Math.Max(y0, y1));
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                    list.Add((x, y));
            return list;
        }

        /// <summary>
        /// <b>Bresenham 直线</b>上的格（含两端点，已裁剪到地图范围；重复点只出现一次）。
        /// </summary>
        /// <param name="x0">起点列。</param>
        /// <param name="y0">起点行。</param>
        /// <param name="x1">终点列。</param>
        /// <param name="y1">终点行。</param>
        /// <param name="mapWidth">地图宽（格）。</param>
        /// <param name="mapHeight">地图高（格）。</param>
        public static List<(int X, int Y)> LineCells(int x0, int y0, int x1, int y1, int mapWidth, int mapHeight)
        {
            var list = new List<(int, int)>();
            if (mapWidth <= 0 || mapHeight <= 0) return list;

            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            int x = x0, y = y0;
            // 上界：Bresenham 步数 = max(|dx|,|dy|)+1，防脏数据死循环
            int guard = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 2;
            while (guard-- > 0)
            {
                if (InBounds(x, y, mapWidth, mapHeight)) list.Add((x, y));
                if (x == x1 && y == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x += sx; }
                if (e2 <= dx) { err += dx; y += sy; }
            }
            return list;
        }

        // ==================== 世界 ↔ 格（与渲染器逐位一致）====================

        /// <summary>
        /// <b>层的世界原点</b>（不含瓦片自身偏移）：引擎层原点 + <c>TileMapRenderer.Position</c>。
        /// <para>引擎层原点 = 节点世界坐标 + 层 <c>Offset</c> − 居中参考（整图或逐层中心）。</para>
        /// </summary>
        /// <param name="map">运行时瓦片地图（<c>Data</c> 为 null 时返回 (0,0)）。</param>
        /// <param name="rendererPosition">渲染器的局部像素偏移（<c>TileMapRenderer.Position</c>）。</param>
        /// <param name="layerIndex">图层索引。</param>
        public static Vector2 LayerOrigin(TileMap map, Vector2 rendererPosition, int layerIndex)
            => map == null ? rendererPosition : map.GetLayerWorldOriginPublic(layerIndex) + rendererPosition;

        /// <summary>节点世界缩放（取绝对值；无 Transform 时为 1,1）。</summary>
        public static Vector2 NodeScale(TileMap map)
        {
            var s = map?.Transform?.GetWorldScale2D() ?? Vector2.One;
            return new Vector2(MathF.Abs(s.X), MathF.Abs(s.Y));
        }

        /// <summary>节点世界位置。</summary>
        public static Vector2 NodeOrigin(TileMap map)
            => map?.Transform?.GetWorldPosition2D() ?? Vector2.Zero;

        /// <summary>
        /// <b>节点世界旋转</b>（弧度）：与场景图、物理体（<c>RigidBody2D</c> 把节点世界旋转同步给刚体）
        /// 以及渲染器 <c>DrawTile</c> 同一约定。0 = 无旋转。
        /// </summary>
        public static float NodeRotation(TileMap map)
            => map?.Transform?.GetWorldRotation2D() ?? 0f;

        /// <summary>
        /// 把一个<b>世界坐标点</b>按节点旋转绕节点原点旋转（缩放不参与 —— 调用方传进来的点通常已经缩放过）。
        /// 无旋转时原样返回。叠加层手搭的端点（网格线/地图边框）必须过它，否则"画面转了、网格没转"。
        /// </summary>
        public static Vector2 RotateAboutNode(TileMap map, Vector2 world)
        {
            float rot = NodeRotation(map);
            if (rot == 0f) return world;
            return StoneEngine.Tilemap.TileProjection.NodeLocalToWorld(world, NodeOrigin(map), rot, Vector2.One);
        }

        /// <summary>
        /// <b>旋转感知的可见格区间</b>：把世界可见矩形的四角经"逆节点变换"换到节点本地后取 AABB，
        /// 再交给 <see cref="VisibleCellRange"/>（因此用的是<b>未缩放</b>的格尺寸与层原点）。
        /// 无旋转时与旧口径逐位一致（四角 AABB = 原矩形）。
        /// </summary>
        /// <param name="map">运行时瓦片地图。</param>
        /// <param name="rendererPosition">渲染器局部像素偏移。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="cameraPosition">相机世界位置。</param>
        /// <param name="viewWidth">可见世界宽。</param>
        /// <param name="viewHeight">可见世界高。</param>
        public static (int X0, int X1, int Y0, int Y1) VisibleCellRangeForMap(
            TileMap map, Vector2 rendererPosition, int layerIndex,
            Vector2 cameraPosition, float viewWidth, float viewHeight)
        {
            var data = map?.Data;
            if (data == null) return (0, -1, 0, -1);

            float hw = viewWidth * 0.5f, hh = viewHeight * 0.5f;
            var nodePos = NodeOrigin(map);
            float rot = NodeRotation(map);
            var scale = NodeScale(map);

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector2(
                    cameraPosition.X + ((i & 1) == 0 ? -hw : hw),
                    cameraPosition.Y + ((i & 2) == 0 ? -hh : hh));
                var local = StoneEngine.Tilemap.TileProjection.WorldToNodeLocal(corner, nodePos, rot, scale);
                minX = MathF.Min(minX, local.X); maxX = MathF.Max(maxX, local.X);
                minY = MathF.Min(minY, local.Y); maxY = MathF.Max(maxY, local.Y);
            }

            var origin = LayerOrigin(map, rendererPosition, layerIndex);
            return VisibleCellRange(
                new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f), maxX - minX, maxY - minY,
                origin, data.Orientation,
                Math.Max(1, data.TileWidth), Math.Max(1, data.TileHeight), data.Width, data.Height);
        }

        /// <summary>
        /// <b>缩放后的层原点</b>（世界坐标）：<c>nodePos + (LayerOrigin − nodePos) × scale</c> ——
        /// 与渲染器 <c>DrawTile</c> 的缩放约定完全一致（网格叠加层/笔刷预览必须用它，否则缩放后与画面错位）。
        /// </summary>
        public static Vector2 ScaledLayerOrigin(TileMap map, Vector2 rendererPosition, int layerIndex)
        {
            var nodePos = NodeOrigin(map);
            var scale = NodeScale(map);
            var o = LayerOrigin(map, rendererPosition, layerIndex);
            return new Vector2(nodePos.X + (o.X - nodePos.X) * scale.X, nodePos.Y + (o.Y - nodePos.Y) * scale.Y);
        }

        /// <summary>缩放后的单瓦片尺寸（像素，至少 1）。</summary>
        public static (int W, int H) ScaledTileSize(TileMap map)
        {
            var d = map?.Data;
            if (d == null) return (1, 1);
            var s = NodeScale(map);
            return (Math.Max(1, (int)MathF.Round(d.TileWidth * s.X)), Math.Max(1, (int)MathF.Round(d.TileHeight * s.Y)));
        }

        /// <summary>世界坐标 → 未缩放层空间（缩放 + 旋转反解，供 WorldToCell 用）。</summary>
        public static Vector2 UnscaleWorld(TileMap map, Vector2 world)
            => StoneEngine.Tilemap.TileProjection.WorldToNodeLocal(world, NodeOrigin(map), NodeRotation(map), NodeScale(map));

        /// <summary>未缩放层空间 → 世界坐标（缩放正解 + 绕节点原点旋转）。</summary>
        public static Vector2 ScaleWorld(TileMap map, Vector2 layerWorld)
            => StoneEngine.Tilemap.TileProjection.NodeLocalToWorld(layerWorld, NodeOrigin(map), NodeRotation(map), NodeScale(map));

        /// <summary>
        /// <b>相机可见范围内的瓦片格区间</b>（网格绘制用；纯函数，便于无头断言）。
        /// <para>
        /// 关键：世界可见区间必须**整体减去**层原点 <paramref name="origin"/> 才是"层本地格坐标"。
        /// 早期版本把右/下边界误写成 <c>+ origin</c>：在 |origin| 大于半个视口（= 放大到一定程度）时
        /// 区间会**反向** ⇒ <c>x0 &gt; x1</c> ⇒ 竖线全部消失（实测用户反馈"缩放越大网格越丢，直到只剩横线"）。
        /// </para>
        /// </summary>
        /// <param name="cameraPosition">相机世界位置。</param>
        /// <param name="viewWidth">可见世界宽（= 视口宽 / zoom）。</param>
        /// <param name="viewHeight">可见世界高。</param>
        /// <param name="origin">该图层原点（世界坐标，含渲染器偏移与居中参考）。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="mapWidth">地图格宽。</param>
        /// <param name="mapHeight">地图格高。</param>
        /// <returns>含两端的格区间（已夹取到地图范围；保证 X1 ≥ X0、Y1 ≥ Y0）。</returns>
        public static (int X0, int X1, int Y0, int Y1) VisibleCellRange(
            Vector2 cameraPosition, float viewWidth, float viewHeight, Vector2 origin,
            int tileWidth, int tileHeight, int mapWidth, int mapHeight)
            => VisibleCellRange(cameraPosition, viewWidth, viewHeight, origin,
                TileMapOrientation.Orthogonal, tileWidth, tileHeight, mapWidth, mapHeight);

        /// <summary>
        /// <b>三种朝向通用</b>的可见格区间：把世界可见矩形整体减去层原点得到"层本地矩形"，
        /// 再交给引擎 <see cref="TileProjection.CellRangeForLocalRect"/>（保守超集，含两端；空区间 = <c>X1 &lt; X0</c>）。
        /// <para>
        /// ★ 正交下与旧实现逐位等价（反解是仿射的，四角极值即全局极值，无需余量）；
        /// 等距的格索引空间里可见区域是<b>平行四边形</b>，其 AABB 由四角决定 ⇒ 也精确；
        /// 错位按行分段（奇偶位移）⇒ 额外留 1 格余量。<b>不能用"层本地起点 ≥ 0"来夹取</b>：
        /// 等距的层本地 X 本来就是负的，夹到 0 会把左半张图丢掉。
        /// </para>
        /// </summary>
        /// <param name="cameraPosition">相机世界位置。</param>
        /// <param name="viewWidth">可见世界宽（= 视口宽 / zoom）。</param>
        /// <param name="viewHeight">可见世界高。</param>
        /// <param name="origin">该图层原点（世界坐标，含渲染器偏移与居中参考）。</param>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="mapWidth">地图格宽。</param>
        /// <param name="mapHeight">地图格高。</param>
        public static (int X0, int X1, int Y0, int Y1) VisibleCellRange(
            Vector2 cameraPosition, float viewWidth, float viewHeight, Vector2 origin,
            TileMapOrientation orientation, int tileWidth, int tileHeight, int mapWidth, int mapHeight)
        {
            var rect = new StoneEngine.Core.RectangleF(
                cameraPosition.X - viewWidth * 0.5f - origin.X,
                cameraPosition.Y - viewHeight * 0.5f - origin.Y,
                viewWidth, viewHeight);
            int pad = orientation == TileMapOrientation.Staggered ? 1 : 0;
            return TileProjection.CellRangeForLocalRect(orientation, rect,
                mapWidth, mapHeight, Math.Max(1, tileWidth), Math.Max(1, tileHeight), pad);
        }

        /// <summary>
        /// 格 (x,y) 左上角的<b>世界坐标（浮点）</b>。
        /// <para>
        /// ★ 语义由引擎 <see cref="TileProjection"/> 定义：正交/错位 = 格矩形<b>左上角</b>，
        /// 等距 = 菱形的<b>上顶点</b>（菱形不是矩形，"左上角"无从谈起 —— 要矩形请用
        /// <see cref="CellWorldDrawRect"/>）。
        /// </para>
        /// </summary>
        /// <param name="map">运行时瓦片地图。</param>
        /// <param name="rendererPosition">渲染器局部像素偏移。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="layerIndex">图层索引。</param>
        public static Vector2 CellWorldOrigin(TileMap map, Vector2 rendererPosition, int x, int y, int layerIndex)
            => ScaleWorld(map, map.TileToWorld(x, y, layerIndex) + rendererPosition);

        /// <summary>
        /// 格 (x,y) 的<b>世界四边形</b>（已缩放）：正交/错位 = 矩形四角，等距 = 菱形四角。
        /// <para>叠加层高亮 / 笔刷预览 / 选中框一律用它 —— 等距下画矩形会圈进邻居的角。</para>
        /// </summary>
        /// <param name="map">运行时瓦片地图。</param>
        /// <param name="rendererPosition">渲染器局部像素偏移。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="layerIndex">图层索引。</param>
        public static Vector2[] CellWorldQuad(TileMap map, Vector2 rendererPosition, int x, int y, int layerIndex)
        {
            var data = map?.Data;
            if (data == null) return Array.Empty<Vector2>();
            Vector2[] quad = TileProjection.CellQuadArray(data.Orientation, x, y,
                Math.Max(1, data.TileWidth), Math.Max(1, data.TileHeight));
            Vector2 origin = LayerOrigin(map, rendererPosition, layerIndex);
            for (int i = 0; i < quad.Length; i++) quad[i] = ScaleWorld(map, quad[i] + origin);
            return quad;
        }

        /// <summary>
        /// 格 (x,y) 的<b>贴图绘制矩形</b>（世界坐标、已四舍五入，与渲染器 <c>dst</c> 逐像素同口径）。
        /// 等距下它是菱形的外接矩形（= 贴图真正占据的矩形）。
        /// </summary>
        /// <param name="map">运行时瓦片地图。</param>
        /// <param name="rendererPosition">渲染器局部像素偏移。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="layerIndex">图层索引。</param>
        public static Rectangle CellWorldDrawRect(TileMap map, Vector2 rendererPosition, int x, int y, int layerIndex)
        {
            var data = map?.Data;
            if (data == null) return Rectangle.Empty;
            var (tw, th) = ScaledTileSize(map);
            Vector2 p = CellWorldOrigin(map, rendererPosition, x, y, layerIndex);
            var kind = data.Orientation;
            if (kind == TileMapOrientation.Isometric)
                p.X -= tw * 0.5f;                     // 等距：锚点（菱形上顶点）在图片水平中点
            return new Rectangle((int)MathF.Round(p.X), (int)MathF.Round(p.Y), Math.Max(1, tw), Math.Max(1, th));
        }

        /// <summary>
        /// 格 (x,y) 的<b>世界矩形</b>（已四舍五入）。正交/错位下 = 格形状外接矩形；等距下 = 菱形外接矩形
        /// （= 贴图矩形，与 <see cref="CellWorldDrawRect"/> 同值）。
        /// </summary>
        /// <param name="map">运行时瓦片地图。</param>
        /// <param name="rendererPosition">渲染器局部像素偏移。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="layerIndex">图层索引。</param>
        public static Rectangle CellWorldRect(TileMap map, Vector2 rendererPosition, int x, int y, int layerIndex)
            => CellWorldDrawRect(map, rendererPosition, x, y, layerIndex);

        /// <summary>
        /// <b>世界坐标 → 格（编辑用，"所见即所选"）</b>：点在错位地图搭接区时优先返回"真的画了瓦片"的那一格
        /// （<see cref="TileMap.TryGetCellAtLocal"/>），否则退回带划分的默认格；不在图内返回 false。
        /// </summary>
        /// <param name="map">运行时瓦片地图。</param>
        /// <param name="rendererPosition">渲染器局部像素偏移。</param>
        /// <param name="world">世界坐标。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="x">输出：列。</param>
        /// <param name="y">输出：行。</param>
        /// <param name="preferPainted">是否优先"已画瓦片"的格（画笔/吸管/悬停 = true；纯几何查询 = false）。</param>
        /// <returns>地图数据缺失或点在图外时返回 false。</returns>
        public static bool WorldToCell(TileMap map, Vector2 rendererPosition, Vector2 world, int layerIndex,
            out int x, out int y, bool preferPainted = true)
        {
            x = 0; y = 0;
            var data = map?.Data;
            if (data == null) return false;

            // ★ 层本地点直接交给引擎（它按朝向做精确反解 + 错位搭接的"所见即所选"）；
            //   早先误把"未缩放世界坐标"当节点本地坐标传进去 ⇒ 整体偏了一个节点位置。
            Vector2 layerLocal = UnscaleWorld(map, world) - LayerOrigin(map, rendererPosition, layerIndex);
            if (map!.TryGetCellAtLayerLocal(layerLocal, layerIndex, preferPainted, out x, out y)) return true;

            // 图外：仍给出"最近候选格"（调用方自行判界），与旧行为一致
            (x, y) = LocalToCell(data.Orientation, layerLocal.X, layerLocal.Y,
                Math.Max(1, data.TileWidth), Math.Max(1, data.TileHeight));
            return true;
        }

        /// <summary>
        /// <b>层本地坐标 → 格</b>的精确反解。
        /// <para>★ 直接复用引擎 <see cref="TileProjection.LocalToCell"/>（唯一真源）：
        /// 早期引擎的错位反解漏了奇数行半格位移，编辑器只好自己写一份"候选行验证"的副本，
        /// 于是两边长期分叉（引擎 <c>WorldToTile</c> 与编辑器点选给出不同的格）。现在只有一份。</para>
        /// </summary>
        /// <param name="orientation">地图朝向。</param>
        /// <param name="lx">层本地 X。</param>
        /// <param name="ly">层本地 Y。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        public static (int X, int Y) LocalToCell(TileMapOrientation orientation, float lx, float ly,
            int tileWidth, int tileHeight)
            => TileProjection.LocalToCell(orientation, lx, ly, tileWidth, tileHeight);

        // ==================== 策略判定（纯函数）====================

        /// <summary>
        /// 居中模式是否会让<b>绘制移动地图</b>：<c>NonEmptyBounds</c> + <c>WholeMap</c> 时，
        /// 新画的瓦片会改变非空包围盒 ⇒ 整图重新居中（引擎语义）。UI 据此给提示，不改引擎行为。
        /// </summary>
        /// <param name="reference">居中参考。</param>
        /// <param name="scope">居中范围。</param>
        public static bool PaintingShiftsMap(TileMapCenterReference reference, TileMapCenterScope scope)
            => reference == TileMapCenterReference.NonEmptyBounds && scope == TileMapCenterScope.WholeMap;

        /// <summary>该图层是否参与渲染（没有 <c>Render</c> 掩码的层画了也看不见 —— UI 要提示）。</summary>
        /// <param name="mask">图层生效掩码。</param>
        public static bool LayerIsVisibleByMask(TileLayerMask mask) => (mask & TileLayerMask.Render) != 0;
    }
}
