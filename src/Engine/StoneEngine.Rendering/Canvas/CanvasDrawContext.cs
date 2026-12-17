using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;
using System.Text;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 画布绘制上下文：继承 <see cref="BasicRenderContext"/>，作为 Canvas 内容的绘制 API 载体。
    /// 全量转发 <see cref="SpriteBatchExpansion"/> 的图元绘制（矩形/线/折线/圆/椭圆/圆弧/多边形）
    /// 与曲线绘制（DrawCurve/DrawBezier/DrawBeziers），并补充文本绘制（经 <see cref="IFont"/> 抽象）。
    /// 所有坐标均为画布局部坐标，批级变换矩阵（节点 Transform × 相机视图）由 <see cref="CanvasRenderer"/>
    /// 在 <see cref="SpriteBatch.Begin"/> 时统一注入，绘制方无需关心坐标模式。
    /// 注意：FillPolygon 因上游 <see cref="SpriteBatchExpansion"/> 的 BasicEffect 三角形路径不读取
    /// SpriteBatch 批级矩阵，此处对顶点做 CPU 预变换兜底。
    /// </summary>
    public class CanvasDrawContext : BasicRenderContext
    {
        /// <summary>画质档位（由 CanvasRenderer / Bake 每画布注入）。</summary>
        public CanvasQualityPreset Quality { get; internal set; } = CanvasQualityPreset.Medium;

        /// <summary>
        /// 圆的细分段数：显式值优先，否则按半径与档位自适应。
        /// <para>Medium 下 <c>r×1.2</c>（钳 32..192），大半径不再出现多边形感；Low 固定 32（旧行为）。</para>
        /// </summary>
        public int EffectiveSegments(int explicitSegments, float radius)
            => Canvas.ComputeSegments(Quality, radius, explicitSegments);

        /// <summary>圆弧细分：0 表示走旧默认（每 2px 一段），Medium 下按半径给更高的段数。</summary>
        private int ArcSegments(Vector2 size)
        {
            if (Quality == CanvasQualityPreset.Low) return 0;   // 0 = 用 SpriteBatchExpansion 的旧默认（每 2px 一段）
            float radius = (MathF.Abs(size.X) + MathF.Abs(size.Y)) * 0.5f;
            return Canvas.ComputeSegments(Quality, radius);
        }

        /// <summary>批级变换矩阵（由 CanvasRenderer 每画布注入）。</summary>
        internal Matrix Transform { get; set; } = Matrix.Identity;

        internal CanvasDrawContext(SpriteBatch spriteBatch) : base(spriteBatch) { }

        /// <summary>
        /// 九宫格绘制（与 GUI / Sprite 共用 <see cref="NineSliceDrawer"/> 的切片规则）。
        /// </summary>
        /// <returns>true = 按九宫格画；false = 已降级为整图拉伸。</returns>
        public bool DrawNineSlice(Microsoft.Xna.Framework.Graphics.Texture2D texture,
            StoneEngine.Core.RectangleF destination, NineSliceBorder border, Color color,
            NineSliceCenterMode centerMode = NineSliceCenterMode.Stretch,
            Microsoft.Xna.Framework.Rectangle? source = null, float layerDepth = 0f)
        {
            var dest = new Microsoft.Xna.Framework.Rectangle(
                (int)MathF.Round(destination.X), (int)MathF.Round(destination.Y),
                Math.Max(1, (int)MathF.Round(destination.Width)), Math.Max(1, (int)MathF.Round(destination.Height)));
            return NineSliceDrawer.Draw(SpriteBatch, texture, dest, border, color, centerMode, source, layerDepth);
        }

        /// <summary>
        /// 批次变换覆盖钩子（图元级旋转用）：传 <c>null</c> = 恢复批级矩阵。
        /// <para>
        /// 由 <see cref="CanvasRenderer"/> 注入"End → Begin(本地矩阵 × 批级矩阵)"。
        /// 走这条路而不是逐图元预变换，是因为 13 种图元的绘制原语（矩形/圆/弧/文本/纹理…）
        /// 全部依赖 SpriteBatch 的批矩阵 —— 只换矩阵就能一次覆盖全部类型。
        /// </para>
        /// </summary>
        internal Action<Matrix?>? BatchTransformOverride;

        /// <summary>设置/清除图元的本地附加变换（内部：只由 <see cref="Canvas.SubmitShapes"/> 调用）。</summary>
        internal void SetLocalTransform(Matrix? local) => BatchTransformOverride?.Invoke(local);

        // ====== 矩形 ======

        /// <summary>绘制空心矩形边框。签名与语义同 <see cref="SpriteBatchExpansion.DrawRectangle(RectangleF, Color, float, float)"/>。</summary>
        public void DrawRectangle(RectangleF rectangle, Color color, float thickness = 1.0f, float layerDepth = 0)
            => SpriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);

        /// <summary>绘制空心矩形边框（float 分量版）。</summary>
        public void DrawRectangle(float x, float y, float width, float height, Color color, float thickness = 1.0f, float layerDepth = 0)
            => SpriteBatch.DrawRectangle(x, y, width, height, color, thickness, layerDepth);

        /// <summary>绘制空心矩形边框（<see cref="Vector2"/> 位置/尺寸版）。</summary>
        public void DrawRectangle(Vector2 location, Vector2 size, Color color, float thickness = 1.0f, float layerDepth = 0)
            => SpriteBatch.DrawRectangle(location, size, color, thickness, layerDepth);

        /// <summary>绘制空心矩形边框（<see cref="Rectangle"/> 版）。</summary>
        public void DrawRectangle(Rectangle rectangle, Color color, int thickness = 1, float layerDepth = 0)
            => SpriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);

        /// <summary>绘制空心矩形边框（int 分量版）。</summary>
        public void DrawRectangle(int x, int y, int width, int height, Color color, int thickness = 1, float layerDepth = 0)
            => SpriteBatch.DrawRectangle(x, y, width, height, color, thickness, layerDepth);

        /// <summary>绘制空心矩形边框（<see cref="Point"/> 版）。</summary>
        public void DrawRectangle(Point location, Point size, Color color, int thickness = 1, float layerDepth = 0)
            => SpriteBatch.DrawRectangle(location, size, color, thickness, layerDepth);

        /// <summary>填充实心矩形。签名与语义同 <see cref="SpriteBatchExpansion.FillRectangle(RectangleF, Color, float)"/>。</summary>
        public void FillRectangle(RectangleF rectangle, Color color, float layerDepth = 0)
            => SpriteBatch.FillRectangle(rectangle, color, layerDepth);

        /// <summary>填充实心矩形（float 分量版）。</summary>
        public void FillRectangle(float x, float y, float width, float height, Color color, float layerDepth = 0)
            => SpriteBatch.FillRectangle(x, y, width, height, color, layerDepth);

        /// <summary>填充实心矩形（<see cref="Vector2"/> 位置/尺寸版）。</summary>
        public void FillRectangle(Vector2 location, Vector2 size, Color color, float layerDepth = 0)
            => SpriteBatch.FillRectangle(location, size, color, layerDepth);

        /// <summary>填充实心矩形（<see cref="Rectangle"/> 版；上游 Rectangle 重载的 layerDepth 为 int，故统一转 <see cref="RectangleF"/> 提交）。</summary>
        public void FillRectangle(Rectangle rectangle, Color color, float layerDepth = 0)
            => SpriteBatch.FillRectangle((RectangleF)rectangle, color, layerDepth);

        /// <summary>填充实心矩形（int 分量版）。</summary>
        public void FillRectangle(int x, int y, int width, int height, Color color, float layerDepth = 0)
            => SpriteBatch.FillRectangle(x, y, width, height, color, layerDepth);

        /// <summary>填充实心矩形（<see cref="Point"/> 版）。</summary>
        public void FillRectangle(Point location, Point size, Color color, float layerDepth = 0)
            => SpriteBatch.FillRectangle(location, size, color, layerDepth);

        // ====== 线 / 折线 ======

        /// <summary>绘制线段。签名与语义同 <see cref="SpriteBatchExpansion.DrawLine(Vector2, Vector2, Color, float, float)"/>。</summary>
        public void DrawLine(Vector2 start, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawLine(start, end, color, thickness, layerDepth, centered: true);

        /// <summary>绘制线段（float 分量版）。</summary>
        public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawLine(x1, y1, x2, y2, color, thickness, layerDepth);

        /// <summary>绘制线段（<see cref="Point"/> 版；上游 Point 重载的 thickness 为 int，故转 <see cref="Vector2"/> 提交以支持浮点线宽）。</summary>
        public void DrawLine(Point start, Point end, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawLine(start.ToVector2(), end.ToVector2(), color, thickness, layerDepth);

        /// <summary>绘制折线（依次连接点列，不闭合）。签名与语义同 <see cref="SpriteBatchExpansion.DrawLines(Vector2[], Color, float, float)"/>。</summary>
        public void DrawLines(Vector2[] points, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawLines(points, color, thickness, layerDepth);

        /// <summary>绘制折线（<see cref="Point"/>[] 版）。</summary>
        public void DrawLines(Point[] points, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawLines(points, color, thickness, layerDepth);

        // ====== 圆 ======

        /// <summary>绘制空心圆。签名与语义同 <see cref="SpriteBatchExpansion.DrawCircle(CircleF, Color, float, int, float)"/>。</summary>
        public void DrawCircle(CircleF circle, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
            => SpriteBatch.DrawCircle(circle, color, thickness, segments, layerDepth);

        /// <summary>绘制空心圆（<see cref="Vector2"/> 圆心版）。</summary>
        public void DrawCircle(Vector2 center, float radius, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
            => SpriteBatch.DrawCircle(center, radius, color, thickness, segments, layerDepth);

        /// <summary>绘制空心圆（float 分量版）。</summary>
        public void DrawCircle(float x, float y, float radius, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
            => SpriteBatch.DrawCircle(x, y, radius, color, thickness, segments, layerDepth);

        /// <summary>填充实心圆。签名与语义同 <see cref="SpriteBatchExpansion.FillCircle(CircleF, Color, float)"/>。</summary>
        public void FillCircle(CircleF circle, Color color, float layerDepth = 0)
            => SpriteBatch.FillCircle(circle, color, layerDepth);

        /// <summary>填充实心圆（<see cref="Vector2"/> 圆心版）。</summary>
        public void FillCircle(Vector2 center, float radius, Color color, float layerDepth = 0)
            => SpriteBatch.FillCircle(center, radius, color, layerDepth);

        /// <summary>填充实心圆（float 分量版）。</summary>
        public void FillCircle(float x, float y, float radius, Color color, float layerDepth = 0)
            => SpriteBatch.FillCircle(x, y, radius, color, layerDepth);

        // ====== 折线 / 轮廓（带接头补齐）======

        /// <summary>
        /// 绘制折线或闭合轮廓：逐段画线，并在<b>每个顶点补一个填充圆</b>作为接头。
        /// <para>
        /// <b>为什么必须补</b>：每段线是独立的旋转 quad，相邻段只在"中心点"重合；
        /// 折角外侧两块 quad 覆盖不到 ⇒ 露出楔形缺口（用户看到的"夹角/连接处折断"）。
        /// 补一个直径 = 线宽的圆即可填满缺口 —— 这是 round-join 的廉价实现，
        /// 无需计算 miter 交点，也不会像 miter 那样在锐角处戳出长尖。
        /// </para>
        /// <para>
        /// 代价：每条折线多 N 次 <c>FillCircle</c>（预渲染圆纹理，1 次 Draw/点）。
        /// Low 档不补（保持旧行为，会有缺口）。
        /// </para>
        /// </summary>
        /// <param name="points">顶点序列。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="closed">是否闭合（最后一点连回第一点）。</param>
        /// <param name="layerDepth">图层深度。</param>
        public void DrawPolyline(IReadOnlyList<Vector2>? points, Color color, float thickness,
            bool closed, float layerDepth = 0)
        {
            if (points == null || points.Count < 2 || thickness <= 0f) return;

            int segments = closed ? points.Count : points.Count - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = points[i];
                Vector2 b = points[(i + 1) % points.Count];
                SpriteBatch.DrawLine(a, b, color, thickness, layerDepth, centered: true);
            }

            if (Quality == CanvasQualityPreset.Low) return;

            float radius = thickness * 0.5f;
            if (radius <= 0.05f) return;

            // ★ 只补"尖角"，不补"缓弯"：
            //   圆/椭圆/弧的相邻段夹角只有 5~12°，每段都是直线 quad，缺口本身 < 1px；
            //   若每个顶点都补圆点，32~64 个 1px 圆沿圆周排列 ⇒ **齿轮边缘**（实测）。
            //   真正需要补的是折线/多边形的锐角与直角（夹角大，缺口明显）。
            const float JoinThresholdRad = 25f * MathF.PI / 180f;

            var joinTriangles = new List<Vector2>();
            int count = points.Count;
            float half = radius;

            for (int i = 0; i < count; i++)
            {
                // 开放折线的两个端点：不补。
                // 端帽（round-cap）会让线段末端看起来"多出一个填充圆点"（实测反馈），
                // 而用户要的是"接头连续"，不是"圆头端点"。
                if (!closed && (i == 0 || i == count - 1)) continue;

                Vector2 prev = points[(i - 1 + count) % count];
                Vector2 cur = points[i];
                Vector2 next = points[(i + 1) % count];

                Vector2 d1 = cur - prev;
                Vector2 d2 = next - cur;
                float len1 = d1.Length();
                float len2 = d2.Length();
                if (len1 < 1e-4f || len2 < 1e-4f) continue;
                d1 /= len1;
                d2 /= len2;

                // 转角（0 = 共线直行）。夹角不足阈值视为缓弯，缺口可忽略。
                float dot = Math.Clamp(Vector2.Dot(d1, d2), -1f, 1f);
                if (MathF.Acos(dot) < JoinThresholdRad) continue;

                // 转弯方向：叉积符号决定外侧在哪一边
                float cross = d1.X * d2.Y - d1.Y * d2.X;
                if (MathF.Abs(cross) < 1e-6f) continue;

                // 两条边指向"外侧"的法线。
                // 屏幕坐标 Y 向下：cross > 0（视觉逆时针转）时外侧在左边 = (d.Y, -d.X)。
                // 之前写反成 (-d.Y, d.X) 会让 bisector 指内侧、miter 三角补到尖角反面（实测：顶点仍缺口）。
                Vector2 n1 = cross > 0f ? new Vector2(d1.Y, -d1.X) : new Vector2(-d1.Y, d1.X);
                Vector2 n2 = cross > 0f ? new Vector2(d2.Y, -d2.X) : new Vector2(-d2.Y, d2.X);

                // 两段 quad 在顶点处的两个外角
                Vector2 p1 = cur + n1 * half;
                Vector2 p2 = cur + n2 * half;

                // ★ miter join：把尖角延长到两条外侧边线的交点。
                //   缺口真正的大小是 half / sin(θ/2)（θ = 夹角），**不是** half：
                //   60° 的角缺口是 2×half，只补到 half 会留下"最后一小块"（实测反馈）。
                //   交点 = 顶点沿"外侧角平分线"前进 half / cos(法线夹角/2)。
                Vector2 bisector = n1 + n2;
                float bisectorLen = bisector.Length();
                if (bisectorLen < 1e-4f) continue;   // 折返 180°，无法定外侧
                bisector /= bisectorLen;

                float cosHalf = Vector2.Dot(n1, bisector);
                if (cosHalf < 1e-4f) continue;

                float miterLength = half / cosHalf;
                const float MiterLimit = 4f;   // 超过 4×half 的极锐角退化为 bevel（避免长尖刺）

                if (miterLength > half * MiterLimit)
                {
                    // bevel：只连两外角，尖角被斜切
                    joinTriangles.Add(Vector2.Transform(p1, Transform));
                    joinTriangles.Add(Vector2.Transform(cur, Transform));
                    joinTriangles.Add(Vector2.Transform(p2, Transform));
                }
                else
                {
                    // miter：三角形 (p1, 交点, p2) 正好补满尖角
                    Vector2 tip = cur + bisector * miterLength;
                    joinTriangles.Add(Vector2.Transform(p1, Transform));
                    joinTriangles.Add(Vector2.Transform(tip, Transform));
                    joinTriangles.Add(Vector2.Transform(p2, Transform));
                }
            }

            if (joinTriangles.Count == 0) return;

            var vertices = joinTriangles.ToArray();
            RunOutsideBatch(() => SpriteBatch.FillTriangles(vertices, color, layerDepth));
        }

        /// <summary>矩阵的平均缩放（用于把局部半径换算到目标空间）。</summary>
        private static float ScaleOf(Matrix m)
        {
            float sx = MathF.Sqrt(m.M11 * m.M11 + m.M12 * m.M12);
            float sy = MathF.Sqrt(m.M21 * m.M21 + m.M22 * m.M22);
            return (sx + sy) * 0.5f;
        }

        // ====== 圆弧 / 椭圆 ======

        /// <summary>绘制圆弧（角度制）。签名与语义同 <see cref="SpriteBatchExpansion.DrawArc(Vector2, Vector2, float, float, Color, float, float)"/>。</summary>
        public void DrawArc(Vector2 center, Vector2 size, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawArc(center, size, startAngle, sweepAngle, color, thickness, layerDepth, ArcSegments(size));

        /// <summary>绘制圆弧（float 分量版）。</summary>
        public void DrawArc(float x, float y, float width, float height, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawArc(x, y, width, height, startAngle, sweepAngle, color, thickness, layerDepth);

        /// <summary>绘制圆弧（外接矩形版）。</summary>
        public void DrawArc(RectangleF exteriorRectangle, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawArc(exteriorRectangle, startAngle, sweepAngle, color, thickness, layerDepth);

        // ====== 扇形 / 环形切片 ======

        /// <summary>
        /// 填充扇形（<paramref name="innerRadius"/> &gt; 0 时为环形切片，即"甜甜圈的一角"）。
        /// <para>
        /// <b>单次 draw call</b>：顶点在 CPU 侧算好后一次性提交（详见 <see cref="SpriteBatchExpansion.FillTriangles"/>）。
        /// 与"用多边形拼扇形"的区别是数量级的：64 边扇形从 62 次 draw + 62 个 BasicEffect 降到 1 次 + 1 个共享 effect。
        /// </para>
        /// <para>
        /// 顶点在这里完成<b>批级矩阵的 CPU 预变换</b>（<c>BasicEffect</c> 不吃 <c>SpriteBatch.Begin</c> 的矩阵），
        /// 因此非均匀缩放下的形状也正确——不像走 SpriteBatch 的图元那样只能靠矩阵近似。
        /// </para>
        /// </summary>
        /// <param name="center">圆心（局部/目标空间，随 <see cref="Transform"/> 变换）。</param>
        /// <param name="radius">外半径。</param>
        /// <param name="innerRadius">内半径（0 = 实心扇形）。</param>
        /// <param name="startAngleDeg">起始角（度，&gt;0 逆时针）。</param>
        /// <param name="sweepAngleDeg">扫掠角（度，可负）。</param>
        /// <param name="color">填充色。</param>
        /// <param name="segments">分段数（0 = 按弧长自动，钳 8..256）。</param>
        /// <param name="layerDepth">图层深度。</param>
        public void FillSector(Vector2 center, float radius, float innerRadius,
            float startAngleDeg, float sweepAngleDeg, Color color, int segments = 0, float layerDepth = 0)
        {
            Vector2[]? vertices = BuildSectorTriangles(center, radius, innerRadius,
                startAngleDeg, sweepAngleDeg, segments, Transform);
            if (vertices == null) return;

            RunOutsideBatch(() => SpriteBatch.FillTriangles(vertices, color, layerDepth));
        }

        /// <summary>描边扇形（外弧 + 内弧 + 两条径向边）。</summary>
        /// <param name="center">圆心。</param>
        /// <param name="radius">外半径。</param>
        /// <param name="innerRadius">内半径（0 = 从圆心画起）。</param>
        /// <param name="startAngleDeg">起始角（度）。</param>
        /// <param name="sweepAngleDeg">扫掠角（度）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public void DrawSector(Vector2 center, float radius, float innerRadius,
            float startAngleDeg, float sweepAngleDeg, Color color, float thickness = 1f, float layerDepth = 0)
        {
            if (radius <= 0f || MathF.Abs(sweepAngleDeg) < 1e-4f) return;

            DrawArc(center, new Vector2(radius), startAngleDeg, sweepAngleDeg, color, thickness, layerDepth);
            if (innerRadius > 0.5f)
                DrawArc(center, new Vector2(innerRadius), startAngleDeg, sweepAngleDeg, color, thickness, layerDepth);

            float startRad = startAngleDeg * MathF.PI / 180f;
            float endRad = (startAngleDeg + sweepAngleDeg) * MathF.PI / 180f;
            float inner = innerRadius > 0.5f ? innerRadius : 0f;

            DrawLine(Polar(center, inner, startRad), Polar(center, radius, startRad), color, thickness, layerDepth);
            DrawLine(Polar(center, inner, endRad), Polar(center, radius, endRad), color, thickness, layerDepth);
        }

        /// <summary>极坐标取点。</summary>
        private static Vector2 Polar(Vector2 center, float radius, float radians)
            => new(center.X + radius * MathF.Cos(radians), center.Y + radius * MathF.Sin(radians));

        /// <summary>
        /// 生成扇形的三角形顶点表（每 3 个一组），并按 <paramref name="transform"/> 做 CPU 预变换。
        /// </summary>
        private static Vector2[]? BuildSectorTriangles(Vector2 center, float radius, float innerRadius,
            float startAngleDeg, float sweepAngleDeg, int segments, Matrix transform)
        {
            if (radius <= 0f || MathF.Abs(sweepAngleDeg) < 1e-4f) return null;

            int seg = segments > 0
                ? Math.Clamp(segments, 3, 512)
                : Math.Clamp((int)(MathF.Abs(sweepAngleDeg) * MathF.PI / 180f * radius / 3f), 8, 256);

            bool ring = innerRadius > 0.5f;
            var vertices = new Vector2[seg * (ring ? 6 : 3)];

            float startRad = startAngleDeg * MathF.PI / 180f;
            float stepRad = sweepAngleDeg * MathF.PI / 180f / seg;

            int vi = 0;
            for (int i = 0; i < seg; i++)
            {
                float t0 = startRad + stepRad * i;
                float t1 = startRad + stepRad * (i + 1);

                Vector2 outer0 = Polar(center, radius, t0);
                Vector2 outer1 = Polar(center, radius, t1);

                if (ring)
                {
                    Vector2 inner0 = Polar(center, innerRadius, t0);
                    Vector2 inner1 = Polar(center, innerRadius, t1);

                    vertices[vi++] = inner0; vertices[vi++] = outer0; vertices[vi++] = outer1;
                    vertices[vi++] = inner0; vertices[vi++] = outer1; vertices[vi++] = inner1;
                }
                else
                {
                    vertices[vi++] = center; vertices[vi++] = outer0; vertices[vi++] = outer1;
                }
            }

            if (transform != Matrix.Identity)
            {
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i] = Vector2.Transform(vertices[i], transform);
            }
            return vertices;
        }

        /// <summary>
        /// 填充椭圆（<b>三角扇</b>，与扇形同一条高性能路径）。
        /// <para>
        /// 为什么不用 <c>SpriteBatchExpansion.FillEllipse</c>：那是<b>软件逐行光栅化</b>
        /// （<c>Ceiling</c> + <c>(int)</c> 取整，每行一个离散宽度），边缘天然是阶梯，
        /// MSAA 与线性采样都救不了 —— 这是"椭圆看起来像像素画"的根因。
        /// 改成三角扇后是 GPU 光栅化，MSAA 才能生效。
        /// </para>
        /// </summary>
        public void FillEllipseFan(Vector2 center, float radiusX, float radiusY, Color color,
            int segments = 0, float layerDepth = 0)
        {
            if (radiusX <= 0f || radiusY <= 0f) return;

            int seg = Canvas.ComputeSegments(Quality, MathF.Max(radiusX, radiusY), segments);

            var vertices = new Vector2[seg * 3];
            const float TwoPi = MathF.PI * 2f;
            int vi = 0;
            for (int i = 0; i < seg; i++)
            {
                float t0 = TwoPi * i / seg;
                float t1 = TwoPi * (i + 1) / seg;
                vertices[vi++] = Vector2.Transform(center, Transform);
                vertices[vi++] = Vector2.Transform(
                    new Vector2(center.X + radiusX * MathF.Cos(t0), center.Y + radiusY * MathF.Sin(t0)), Transform);
                vertices[vi++] = Vector2.Transform(
                    new Vector2(center.X + radiusX * MathF.Cos(t1), center.Y + radiusY * MathF.Sin(t1)), Transform);
            }

            RunOutsideBatch(() => SpriteBatch.FillTriangles(vertices, color, layerDepth));
        }

        /// <summary>绘制空心椭圆。签名与语义同 <see cref="SpriteBatchExpansion.DrawEllipse(EllipseF, Color, float, float)"/>。</summary>
        public void DrawEllipse(EllipseF ellipse, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawEllipse(ellipse, color, thickness, layerDepth);

        /// <summary>绘制空心椭圆（float 分量版）。</summary>
        public void DrawEllipse(float x, float y, float radiusX, float radiusY, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawEllipse(x, y, radiusX, radiusY, color, thickness, layerDepth);

        /// <summary>填充实心椭圆。签名与语义同 <see cref="SpriteBatchExpansion.FillEllipse(EllipseF, Color, float)"/>。</summary>
        public void FillEllipse(EllipseF ellipse, Color color, float layerDepth = 0)
            => SpriteBatch.FillEllipse(ellipse, color, layerDepth);

        /// <summary>填充实心椭圆（float 分量版）。</summary>
        public void FillEllipse(float x, float y, float a, float b, Color color, float layerDepth = 0)
            => SpriteBatch.FillEllipse(x, y, a, b, color, layerDepth);

        // ====== 多边形 ======

        /// <summary>绘制多边形边框（按顶点顺序闭合连线）。签名与语义同 <see cref="SpriteBatchExpansion.DrawPolygon(Vector2[], Color, float, float)"/>。</summary>
        public void DrawPolygon(Vector2[] vertices, Color color, float thickness = 1.0f, float layerDepth = 0)
            => SpriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);

        /// <summary>绘制多边形边框（点列版）。</summary>
        public void DrawPolygon(IEnumerable<Vector2> vertices, Color color, float thickness = 1.0f, float layerDepth = 0)
            => SpriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);

        /// <summary>绘制多边形边框（<see cref="PolygonF"/> 版）。</summary>
        public void DrawPolygon(PolygonF polygon, Color color, float thickness = 1.0f, float layerDepth = 0)
            => SpriteBatch.DrawPolygon(polygon, color, thickness, layerDepth);

        /// <summary>
        /// 填充实心多边形（耳切法三角剖分）。
        /// 注意：上游 <see cref="SpriteBatchExpansion.FillPolygon"/> 的三角形走 BasicEffect 直接绘制，
        /// 不读取 SpriteBatch 批级矩阵，因此此处先对顶点做 CPU 预变换（乘 <see cref="Transform"/>）再提交，
        /// 以保证多边形与世界空间/屏幕空间的变换语义一致。
        /// </summary>
        public void FillPolygon(IEnumerable<Vector2> vertices, Color color, float layerDepth = 0)
        {
            if (vertices == null) return;
            var transformed = new List<Vector2>();
            foreach (var v in vertices)
                transformed.Add(Vector2.Transform(v, Transform));

            // ★ 必须在批次外执行：`DrawUserPrimitives` 与 `SpriteBatch.Begin/End` 混用会破坏
            //   SpriteBatch 的顶点缓冲与批次状态，**之后的所有图元都会错位**
            //   （实测：加了多边形/扇形之后，后续图元整体偏移到左上角）。
            RunOutsideBatch(() => SpriteBatch.FillPolygon(transformed, color, layerDepth));
        }

        /// <summary>
        /// 在"批次之外"执行一次 <c>DrawUserPrimitives</c> 类调用，结束后按原参数重开批次。
        /// <para>
        /// <b>为什么必须这样做</b>：<c>GraphicsDevice.DrawUserPrimitives</c> 不受 SpriteBatch 管理，
        /// 在 <c>Begin</c>/<c>End</c> 之间调用会让 SpriteBatch 内部状态（顶点指针、批次计数）与
        /// GPU 实际状态失配 —— 表现为"其后的图元全部画错位置"。
        /// </para>
        /// <para>
        /// ⚠ <c>Begin</c> 的参数必须与 <c>CanvasRenderer.RenderOne</c> / <c>Canvas.Bake</c> 保持一致
        /// （Immediate + AlphaBlend + DefaultSampler + CullNone + 本上下文矩阵）。改那两处请同步改这里。
        /// </para>
        /// </summary>
        private void RunOutsideBatch(Action draw)
        {
            SpriteBatch.End();
            try
            {
                draw();
            }
            finally
            {
                SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied,
                    SpriteRenderConfiguration.DefaultSamplerState, DepthStencilState.None,
                    SpriteRenderConfiguration.EffectiveRasterizerState, null, Transform);
            }
        }

        /// <summary>填充实心多边形（<see cref="PolygonF"/> 版，内部同样做 CPU 预变换）。</summary>
        public void FillPolygon(PolygonF polygon, Color color, float layerDepth = 0)
        {
            if (polygon == null) return;
            FillPolygon(polygon.Vertices, color, layerDepth);
        }

        /// <summary>填充实心多边形（数组版，内部同样做 CPU 预变换）。</summary>
        public void FillPolygon(Vector2[] vertices, Color color, float layerDepth = 0)
            => FillPolygon((IEnumerable<Vector2>)vertices, color, layerDepth);

        // ====== 曲线 ======

        /// <summary>绘制平滑曲线（Catmull-Rom 基样条，平滑穿过所有点；tension 0=直线，0.5=标准，1=最松）。签名与语义同 <see cref="SpriteBatchExpansion.DrawCurve(Vector2[], Color, float, float, float)"/>。</summary>
        public void DrawCurve(Vector2[] points, Color color, float tension = 0.5f, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawCurve(points, color, tension, thickness, layerDepth);

        /// <summary>绘制平滑曲线（<see cref="Point"/>[] 版）。</summary>
        public void DrawCurve(Point[] points, Color color, float tension = 0.5f, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawCurve(points, color, tension, thickness, layerDepth);

        /// <summary>绘制二次贝塞尔曲线（起点 + 1 控制点 + 终点）。签名与语义同 <see cref="SpriteBatchExpansion.DrawBezier(Vector2, Vector2, Vector2, Color, float, float)"/>。</summary>
        public void DrawBezier(Vector2 start, Vector2 control, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawBezier(start, control, end, color, thickness, layerDepth);

        /// <summary>绘制三次贝塞尔曲线（起点 + 2 控制点 + 终点）。签名与语义同 <see cref="SpriteBatchExpansion.DrawBezier(Vector2, Vector2, Vector2, Vector2, Color, float, float)"/>。</summary>
        public void DrawBezier(Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawBezier(start, control1, control2, end, color, thickness, layerDepth);

        /// <summary>绘制任意阶贝塞尔曲线（de Casteljau 求值，控制点 ≥ 2）。签名与语义同 <see cref="SpriteBatchExpansion.DrawBezier(Vector2[], Color, float, float)"/>。</summary>
        public void DrawBezier(Vector2[] controlPoints, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawBezier(controlPoints, color, thickness, layerDepth);

        /// <summary>绘制连续多段三次贝塞尔曲线（首点 + 每 3 点一组）。签名与语义同 <see cref="SpriteBatchExpansion.DrawBeziers(Vector2[], Color, float, float)"/>。</summary>
        public void DrawBeziers(Vector2[] points, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawBeziers(points, color, thickness, layerDepth);

        /// <summary>绘制连续多段三次贝塞尔曲线（<see cref="Point"/>[] 版）。</summary>
        public void DrawBeziers(Point[] points, Color color, float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawBeziers(points, color, thickness, layerDepth);

        // ====== 圆角矩形 ======

        /// <summary>绘制圆角矩形边框（半径自动收敛到短边一半）。</summary>
        public void DrawRoundedRectangle(RectangleF rectangle, float radius, Color color,
            float thickness = 1f, float layerDepth = 0)
            => SpriteBatch.DrawRoundedRectangle(rectangle, radius, color, thickness, layerDepth);

        /// <summary>填充圆角矩形。</summary>
        public void FillRoundedRectangle(RectangleF rectangle, float radius, Color color, float layerDepth = 0)
            => SpriteBatch.FillRoundedRectangle(rectangle, radius, color, layerDepth);

        // ====== 纹理 ======

        /// <summary>
        /// 在目标矩形内绘制纹理（可旋转/翻转/染色）。
        /// <para>
        /// 走 <c>SpriteBatch.Draw</c>，因此<b>受批级变换矩阵影响</b>（与其它图元一致）；
        /// 与 <see cref="FillPolygon(IEnumerable{Vector2}, Color, float)"/> 需要 CPU 预变换不同，这里无需额外处理。
        /// </para>
        /// </summary>
        /// <param name="texture">纹理（null 时由调用方画占位）。</param>
        /// <param name="destination">目标矩形（画布局部坐标）。</param>
        /// <param name="sourceRectangle">源矩形（null = 整张）。</param>
        /// <param name="color">染色（白 = 原色）。</param>
        /// <param name="rotation">旋转（弧度，绕 <paramref name="origin"/>）。</param>
        /// <param name="origin">旋转原点（相对目标矩形左上角）。</param>
        /// <param name="effects">水平/垂直翻转。</param>
        /// <param name="layerDepth">图层深度。</param>
        public void DrawTexture(Texture2D texture, RectangleF destination, Rectangle? sourceRectangle,
            Color color, float rotation, Vector2 origin, SpriteEffects effects, float layerDepth = 0)
        {
            if (texture == null || destination.Width <= 0f || destination.Height <= 0f) return;
            var dest = new Rectangle(
                (int)MathF.Round(destination.X), (int)MathF.Round(destination.Y),
                Math.Max(1, (int)MathF.Round(destination.Width)), Math.Max(1, (int)MathF.Round(destination.Height)));
            SpriteBatch.Draw(texture, dest, sourceRectangle, color, rotation, origin, effects, layerDepth);
        }

        /// <summary>在目标矩形内绘制纹理（无旋转/翻转的最简版）。</summary>
        public void DrawTexture(Texture2D texture, RectangleF destination, Rectangle? sourceRectangle,
            Color color, float layerDepth = 0)
            => DrawTexture(texture, destination, sourceRectangle, color, 0f, Vector2.Zero, SpriteEffects.None, layerDepth);

        // ====== 文本 ======

        /// <summary>绘制文本（经 <see cref="IFont"/> 抽象，转发至当前 SpriteBatch）。</summary>
        /// <param name="font">字体实例。</param>
        /// <param name="text">文本内容（显式 '\n' 换行）。</param>
        /// <param name="position">绘制位置（画布局部坐标）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="layerDepth">图层深度。</param>
        public void DrawString(IFont font, string text, Vector2 position, Color color, float layerDepth = 0)
            => font.DrawString(SpriteBatch, text, position, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, layerDepth);

        /// <summary>绘制文本（完整参数版）。</summary>
        public void DrawString(IFont font, string text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
            => font.DrawString(SpriteBatch, text, position, color, rotation, origin, scale, effects, layerDepth);

        /// <summary>绘制文本（<see cref="StringBuilder"/> 版）。</summary>
        public void DrawString(IFont font, StringBuilder text, Vector2 position, Color color, float layerDepth = 0)
            => font.DrawString(SpriteBatch, text, position, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, layerDepth);
    }
}
