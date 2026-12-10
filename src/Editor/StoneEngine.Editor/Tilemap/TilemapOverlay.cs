using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Editor.Scenes;
using StoneEngine.Rendering;
using StoneEngine.Tilemap;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>瓦片编辑的视口叠加层</b>：活动层的瓦片网格、地图边界、悬停格 + 笔刷投射（矩形/直线拖拽预览）。
    /// <para>
    /// 只画与渲染器<b>同源</b>的几何：格形状一律取自引擎 <see cref="TileProjection"/>
    /// （经 <see cref="TilemapPaintMath.CellWorldQuad"/>，含渲染器 <c>Position</c> 与节点缩放）
    /// ⇒ 与画面逐像素对齐。三种朝向一套逻辑：
    /// </para>
    /// <list type="bullet">
    /// <item><b>正交</b>：方格网格（合并成 X/Y 两族直线，成本 O(列+行)）；</item>
    /// <item><b>等距</b>：菱形网格 = <b>正交网格在格基下的像</b> ⇒ 同样只有两族直线
    ///   （沿 <c>e1</c> 与 <c>e2</c>），成本 O(列+行)；</item>
    /// <item><b>错位</b>：砖格 —— 每行位移不同，竖线无法跨行合并 ⇒ 成本 O(可见格数)，
    ///   故设 <see cref="MaxGridCells"/> 上限（超出只画行线，避免每帧上万次绘制）。</item>
    /// </list>
    /// <para>
    /// 性能守卫：① 瓦片在屏幕上小于 6px 时不画网格线（否则缩小时糊成一片）；
    /// ② 网格只画相机可见范围内的线；③ 笔刷投射超过 <see cref="MaxGhostCells"/> 格时只画中心格。
    /// </para>
    /// </summary>
    public static class TilemapOverlay
    {
        /// <summary>笔刷投射最多绘制的格数（超过只画中心格，避免大半径笔刷每帧上千次填充）。</summary>
        public const int MaxGhostCells = 1024;

        /// <summary>错位地图网格最多绘制的格数（竖线无法跨行合并；超出只画行线）。</summary>
        public const int MaxGridCells = 4096;

        private static readonly Color LineColor = new(255, 235, 120, 235);
        private static readonly Color FillColor = new(255, 235, 120, 48);
        private static readonly Color MapBorderColor = new(255, 255, 255, 44);
        private static readonly Color GridColor = new(255, 255, 255, 34);

        /// <summary>绘制（由 <c>EditorOverlay.Draw</c> 在选中框之后调用；非瓦片模式直接返回）。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="sb">SpriteBatch。</param>
        /// <param name="scene">编辑场景。</param>
        public static void Draw(EditorApp app, SpriteBatch sb, EditorScene scene)
        {
            var session = app.TileEdit;
            var cam = scene?.EditorCamera;
            if (session == null || cam == null) return;

            var (map, rendererPos) = app.ResolveEditableMap(session.NodeGuid);
            var data = map?.Data;
            if (map == null || data == null) return;

            using var g = DebugDraw.World(sb, cam);
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(1.5f));
            Vector2 origin = TilemapPaintMath.ScaledLayerOrigin(map, rendererPos, session.ActiveLayer);
            float zoom = Math.Max(0.0001f, cam.Zoom);
            bool showTileGrid = app.Flags.ShowTileGrid;

            // —— 地图边界 + 瓦片网格（三朝向统一：格形状来自引擎投影）——
            var (tw, th) = TilemapPaintMath.ScaledTileSize(map);
            DrawMapBorder(g, map, data, origin, tw, th, thick);
            // 瓦片网格是**独立**的一层（视图菜单「显示瓦片编辑网格」单独控制），
            // 背景参考网格在瓦片模式下由 EditorOverlay 自动隐藏 ⇒ 两者不会打架。
            if (showTileGrid && tw * zoom >= 6f && th * zoom >= 6f)
            {
                // ★ 节点旋转时：世界可见矩形 → 逆变换到节点本地取 AABB 再算格区间（否则网格范围会偏）；
                //   无旋转时与旧口径一致（四角 AABB = 原矩形）。
                var range = TilemapPaintMath.NodeRotation(map) == 0f
                    ? TilemapPaintMath.VisibleCellRange(
                        cam.Position, cam.Bounds.Width / zoom, cam.Bounds.Height / zoom, origin,
                        data.Orientation, tw, th, data.Width, data.Height)
                    : TilemapPaintMath.VisibleCellRangeForMap(
                        map, rendererPos, session.ActiveLayer,
                        cam.Position, cam.Bounds.Width / zoom, cam.Bounds.Height / zoom);
                DrawTileGrid(g, map, data, origin, range, tw, th, thick);
            }

            // —— 悬停 / 拖拽预览 ——
            if (session.InStroke && session.PreviewCells.Count > 0)
            {
                foreach (var c in session.PreviewCells)
                    DrawCell(g, map, rendererPos, session.ActiveLayer, c.X, c.Y, FillColor, LineColor, thick);
                return;
            }
            if (session.HoverCell is not (int hx, int hy)) return;

            if (session.Tool is TilePaintTool.Brush or TilePaintTool.Eraser)
            {
                var offsets = TilemapPaintMath.BrushOffsets(session.BrushRadius, session.BrushShape);
                if (offsets.Count <= MaxGhostCells)
                {
                    foreach (var (dx, dy) in offsets)
                        DrawCell(g, map, rendererPos, session.ActiveLayer, hx + dx, hy + dy, FillColor, LineColor, thick);
                }
                else
                {
                    DrawCell(g, map, rendererPos, session.ActiveLayer, hx, hy, FillColor, LineColor, thick);
                }
            }
            else
            {
                DrawCell(g, map, rendererPos, session.ActiveLayer, hx, hy, FillColor, LineColor, thick);
            }
        }

        // ==================== 地图边界 / 网格 ====================

        /// <summary>
        /// <b>地图边界</b>：正交/等距 = 整块网格在格基下的像（<c>[0,cols]×[0,rows]</c> 四条边；
        /// 等距下是一个大平行四边形，也就是菱形阵列的真实外轮廓）；错位 = 整图 AABB（行位移分段，外轮廓
        /// 不是平行四边形，用外接矩形表达"地图范围"）。
        /// <para>★ 端点统一过 <see cref="TilemapPaintMath.RotateAboutNode"/>：节点旋转时边框要跟着转，
        /// 否则"画面转了、边框没转"。旋转后矩形不再是轴对齐矩形 ⇒ 错位分支改用四条线。</para>
        /// </summary>
        private static void DrawMapBorder(DebugDraw g, TileMap map, TileMapData data, Vector2 origin, int tw, int th, float thick)
        {
            if (data.Width <= 0 || data.Height <= 0) return;
            bool rotated = TilemapPaintMath.NodeRotation(map) != 0f;
            Vector2 W(Vector2 p) => TilemapPaintMath.RotateAboutNode(map, p);

            if (data.Orientation == TileMapOrientation.Staggered)
            {
                var b = TileProjection.GridBounds(data.Orientation, data.Width, data.Height, tw, th);
                var p0 = W(new Vector2(origin.X + b.X, origin.Y + b.Y));
                if (!rotated)
                {
                    g.DrawRectangle(new Vector2(origin.X + b.X, origin.Y + b.Y), new Vector2(b.Width, b.Height),
                        MapBorderColor, thick);
                    return;
                }
                var p1 = W(new Vector2(origin.X + b.X + b.Width, origin.Y + b.Y));
                var p2 = W(new Vector2(origin.X + b.X + b.Width, origin.Y + b.Y + b.Height));
                var p3 = W(new Vector2(origin.X + b.X, origin.Y + b.Y + b.Height));
                g.DrawLine(p0, p1, MapBorderColor, thick);
                g.DrawLine(p1, p2, MapBorderColor, thick);
                g.DrawLine(p2, p3, MapBorderColor, thick);
                g.DrawLine(p3, p0, MapBorderColor, thick);
                return;
            }

            Vector2 c00 = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, 0f, 0f, tw, th));
            Vector2 c10 = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, data.Width, 0f, tw, th));
            Vector2 c11 = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, data.Width, data.Height, tw, th));
            Vector2 c01 = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, 0f, data.Height, tw, th));
            g.DrawLine(c00, c10, MapBorderColor, thick);
            g.DrawLine(c10, c11, MapBorderColor, thick);
            g.DrawLine(c11, c01, MapBorderColor, thick);
            g.DrawLine(c01, c00, MapBorderColor, thick);
        }

        /// <summary>
        /// <b>瓦片网格</b>：正交/等距画"格基两族直线"（= 正交网格在格基下的像，O(列+行)）；
        /// 错位逐格画矩形边（<see cref="MaxGridCells"/> 上限内）。端点同样过节点旋转。
        /// </summary>
        private static void DrawTileGrid(DebugDraw g, TileMap map, TileMapData data, Vector2 origin,
            (int X0, int X1, int Y0, int Y1) range, int tw, int th, float thick)
        {
            if (range.X1 < range.X0 || range.Y1 < range.Y0) return;

            if (data.Orientation == TileMapOrientation.Staggered)
            {
                DrawStaggeredGrid(g, map, data, origin, range, tw, th, thick);
                return;
            }

            Vector2 W(Vector2 p) => TilemapPaintMath.RotateAboutNode(map, p);

            // 正交/等距：整块网格 = 格基把 [x0, x1+1] × [y0, y1+1] 映射成平行四边形网格。
            // 沿 e2 的线（i.e. "x = 常数"）与沿 e1 的线（"y = 常数"）各一族。
            float xu0 = range.X0, xu1 = range.X1 + 1;
            float yv0 = range.Y0, yv1 = range.Y1 + 1;
            for (int x = range.X0; x <= range.X1 + 1; x++)
            {
                Vector2 a = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, x, yv0, tw, th));
                Vector2 b = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, x, yv1, tw, th));
                g.DrawLine(a, b, GridColor, thick);
            }
            for (int y = range.Y0; y <= range.Y1 + 1; y++)
            {
                Vector2 a = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, xu0, y, tw, th));
                Vector2 b = W(origin + TileProjection.UnitToLocal(data.Orientation, 0, 0, xu1, y, tw, th));
                g.DrawLine(a, b, GridColor, thick);
            }
        }

        /// <summary>错位网格：每行一条横线（行首→行尾），行内逐格画竖线；格数超上限时只画横线。</summary>
        private static void DrawStaggeredGrid(DebugDraw g, TileMap map, TileMapData data, Vector2 origin,
            (int X0, int X1, int Y0, int Y1) range, int tw, int th, float thick)
        {
            long cellCount = (long)(range.X1 - range.X0 + 1) * (range.Y1 - range.Y0 + 1);
            bool drawVerticals = cellCount <= MaxGridCells;
            Vector2 W(Vector2 p) => TilemapPaintMath.RotateAboutNode(map, p);

            for (int y = range.Y0; y <= range.Y1; y++)
            {
                // 行横线：从本行首格左沿到末格右沿（错位行的左沿含 +tw/2 位移）
                Vector2 left = W(origin + TileProjection.CellAnchor(data.Orientation, range.X0, y, tw, th));
                Vector2 right = W(origin + TileProjection.CellAnchor(data.Orientation, range.X1 + 1, y, tw, th));
                g.DrawLine(left, right, GridColor, thick);

                if (!drawVerticals) continue;
                for (int x = range.X0; x <= range.X1 + 1; x++)
                {
                    Vector2 a = W(origin + TileProjection.CellAnchor(data.Orientation, x, y, tw, th));
                    Vector2 a2 = W(origin + TileProjection.CellAnchor(data.Orientation, x, y, tw, th)
                                   + new Vector2(0f, th));
                    g.DrawLine(a, a2, GridColor, thick);
                }
            }
        }

        /// <summary>
        /// 画一格（悬停 / 笔刷投射 / 拖拽预览）：<b>格形状</b>填充 + 描边。
        /// 等距 = 菱形、错位 = 该格实际占据的矩形（与贴图逐像素对齐），不是外接矩形近似。
        /// </summary>
        private static void DrawCell(DebugDraw g, TileMap map, Vector2 rendererPos, int layer, int x, int y,
            Color fill, Color line, float thick)
        {
            var data = map.Data;
            if (data == null) return;
            if (x < 0 || y < 0 || x >= data.Width || y >= data.Height) return;

            var quad = TilemapPaintMath.CellWorldQuad(map, rendererPos, x, y, layer);
            if (quad.Length < 4) return;
            g.FillPolygon(quad, fill);
            for (int i = 0; i < quad.Length; i++)
                g.DrawLine(quad[i], quad[(i + 1) & 3], line, thick);
        }
    }
}
