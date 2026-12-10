using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Utils;
using System.Runtime.InteropServices;


namespace StoneEngine
{
    /// <summary>
    /// <see cref="SpriteBatch"/> 的 2D 图元绘制扩展：提供调试/占位常用的几何绘制，
    /// 无需外部资源即可画矩形、填充矩形、线段、折线、圆/椭圆（描边与填充）、圆弧、多边形（描边与填充）、
    /// 曲线（Catmull-Rom 平滑曲线）与贝塞尔曲线（二次/三次/任意阶/连续多段）。
    /// 内部使用懒加载的 1×1 白像素纹理与程序化圆形纹理（<c>_whitePixel</c> / <c>_circleTex</c>）。
    /// 注意：多边形填充使用耳切法三角剖分 + BasicEffect 无纹理绘制。
    /// </summary>
    public static class SpriteBatchExpansion
    {
        private const int MIN_SEGMENTS = 16;
        private const int MAX_SEGMENTS = 1024;
        private static Texture2D? _whitePixel;
        private static Texture2D? _circleTex;

        private static void EnsureWhitePixel(GraphicsDevice gd)
        {
            if (_whitePixel == null || _whitePixel.IsDisposed)
            {
                _whitePixel = new Texture2D(gd, 1, 1);
                _whitePixel.SetData(new[] { Color.White });
            }
        }

        private static void EnsureCircleTex(GraphicsDevice gd, int diameter = 256)
        {
            if (_circleTex != null) return;

            _circleTex = new Texture2D(gd, diameter, diameter);
            Color[] data = new Color[diameter * diameter];
            float r = diameter * 0.5f;
            Vector2 center = new Vector2(r, r);

            for (int y = 0; y < diameter; y++)
            {
                for (int x = 0; x < diameter; x++)
                {
                    float dx = x - center.X;
                    float dy = y - center.Y;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    float alpha = MathHelper.Clamp(1f - (dist - r + 1) / 1f, 0f, 1f);
                    data[y * diameter + x] = Color.White * alpha;
                }
            }
            _circleTex.SetData(data);
        }

        /// <summary>绘制空心矩形边框（四条边）。另有 float/int 分量、<see cref="Rectangle"/>、<see cref="Point"/> 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch（须处于活动批次内）。</param>
        /// <param name="rectangle">矩形。</param>
        /// <param name="color">边框颜色。</param>
        /// <param name="thickness">边框粗细。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawRectangle(this SpriteBatch spriteBatch, RectangleF rectangle, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            EnsureWhitePixel(spriteBatch.GraphicsDevice);

            // 四条边
            var top = new RectangleF(rectangle.X, rectangle.Y, rectangle.Width, thickness);
            var bottom = new RectangleF(rectangle.X, rectangle.Bottom - thickness, rectangle.Width, thickness);
            var left = new RectangleF(rectangle.X, rectangle.Y, thickness, rectangle.Height);
            var right = new RectangleF(rectangle.Right - thickness, rectangle.Y, thickness, rectangle.Height);

            spriteBatch.FillRectangle(top, color, layerDepth);
            spriteBatch.FillRectangle(bottom, color, layerDepth);
            spriteBatch.FillRectangle(left, color, layerDepth);
            spriteBatch.FillRectangle(right, color, layerDepth);
        }

        public static void DrawRectangle(this SpriteBatch spriteBatch, float x, float y, float width, float height, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            spriteBatch.DrawRectangle(new RectangleF(x, y, width, height), color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawRectangle(this SpriteBatch spriteBatch, Vector2 location, Vector2 size, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            spriteBatch.DrawRectangle(new RectangleF(location, size), color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawRectangle(this SpriteBatch spriteBatch, Rectangle rectangle, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawRectangle((RectangleF)rectangle, color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawRectangle(this SpriteBatch spriteBatch, int x, int y, int width, int height, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawRectangle(new RectangleF(x, y, width, height), color, thickness: thickness);
        }

        public static void DrawRectangle(this SpriteBatch spriteBatch, Point location, Point size, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawRectangle(new RectangleF(location.ToVector2(), size.ToVector2()), color, thickness: thickness);
        }

        /// <summary>填充实心矩形。另有 float/int 分量、<see cref="Rectangle"/>、<see cref="Point"/> 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="rectangle">矩形。</param>
        /// <param name="color">填充颜色。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void FillRectangle(this SpriteBatch spriteBatch, RectangleF rectangle, Color color, float layerDepth = 0)
        {
            EnsureWhitePixel(spriteBatch.GraphicsDevice);
            spriteBatch.Draw(_whitePixel, rectangle.Location, null, color, 0f, Vector2.Zero, rectangle.Size, SpriteEffects.None, layerDepth);
        }

        public static void FillRectangle(this SpriteBatch spriteBatch, float x, float y, float width, float height, Color color, float layerDepth = 0)
        {
            spriteBatch.FillRectangle(new RectangleF(x, y, width, height), color, layerDepth: layerDepth);
        }

        public static void FillRectangle(this SpriteBatch spriteBatch, Vector2 location, Vector2 size, Color color, float layerDepth = 0)
        {
            spriteBatch.FillRectangle(new RectangleF(location, size), color, layerDepth: layerDepth);
        }

        public static void FillRectangle(this SpriteBatch spriteBatch, Rectangle rectangle, Color color, int layerDepth = 0)
        {
            spriteBatch.FillRectangle((RectangleF)rectangle, color, layerDepth: layerDepth);
        }

        public static void FillRectangle(this SpriteBatch spriteBatch, int x, int y, int width, int height, Color color, float layerDepth = 0)
        {
            spriteBatch.FillRectangle(new RectangleF(x, y, width, height), color, layerDepth: layerDepth);
        }

        public static void FillRectangle(this SpriteBatch spriteBatch, Point location, Point size, Color color, float layerDepth = 0)
        {
            spriteBatch.FillRectangle(new RectangleF(location.ToVector2(), size.ToVector2()), color, layerDepth: layerDepth);
        }

        // ==================== 圆角矩形（GUI 外观效果） ====================

        /// <summary>
        /// 填充圆角矩形：中心矩形 + 四角圆纹理象限。圆角使用程序化圆形纹理的 alpha 边缘，
        /// 支持半透明颜色；不改变 SpriteBatch 的批次状态。
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch（须处于活动批次内）。</param>
        /// <param name="rectangle">外接矩形。</param>
        /// <param name="radius">圆角半径（像素；自动收敛到短边一半）。</param>
        /// <param name="color">填充色。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void FillRoundedRectangle(this SpriteBatch spriteBatch, RectangleF rectangle,
            float radius, Color color, float layerDepth = 0)
        {
            if (rectangle.Width <= 0 || rectangle.Height <= 0) return;
            float r = MathF.Min(radius, MathF.Min(rectangle.Width, rectangle.Height) * 0.5f);
            if (r < 1f)
            {
                spriteBatch.FillRectangle(rectangle, color, layerDepth);
                return;
            }

            EnsureCircleTex(spriteBatch.GraphicsDevice);
            float x = rectangle.X, y = rectangle.Y;
            float w = rectangle.Width, h = rectangle.Height;

            // 中心与左右/上下直边（四角由圆纹理绘制，避免把方角填出来）。
            spriteBatch.FillRectangle(x + r, y, w - 2f * r, h, color, layerDepth);
            spriteBatch.FillRectangle(x, y + r, r, h - 2f * r, color, layerDepth);
            spriteBatch.FillRectangle(x + w - r, y + r, r, h - 2f * r, color, layerDepth);

            const int half = 128; // _circleTex 为 256×256
            float scale = r / half;
            var src = new Rectangle(0, 0, half, half);
            spriteBatch.Draw(_circleTex, new Vector2(x, y), src, color,
                0f, Vector2.Zero, scale, SpriteEffects.None, layerDepth);
            src.X = half;
            spriteBatch.Draw(_circleTex, new Vector2(x + w - r, y), src, color,
                0f, Vector2.Zero, scale, SpriteEffects.None, layerDepth);
            src.Y = half;
            spriteBatch.Draw(_circleTex, new Vector2(x + w - r, y + h - r), src, color,
                0f, Vector2.Zero, scale, SpriteEffects.None, layerDepth);
            src.X = 0;
            spriteBatch.Draw(_circleTex, new Vector2(x, y + h - r), src, color,
                0f, Vector2.Zero, scale, SpriteEffects.None, layerDepth);
        }

        /// <summary>填充圆角矩形（整数矩形重载）。</summary>
        public static void FillRoundedRectangle(this SpriteBatch spriteBatch, Rectangle rectangle,
            float radius, Color color, float layerDepth = 0)
            => spriteBatch.FillRoundedRectangle((RectangleF)rectangle, radius, color, layerDepth);

        /// <summary>绘制圆角矩形边框（整数矩形重载）。</summary>
        public static void DrawRoundedRectangle(this SpriteBatch spriteBatch, Rectangle rectangle,
            float radius, Color color, float thickness = 1f, float layerDepth = 0)
            => spriteBatch.DrawRoundedRectangle((RectangleF)rectangle, radius, color, thickness, layerDepth);

        /// <summary>
        /// 绘制圆角矩形边框：四条直边 + 四个圆弧（圆弧按线宽内缩，笔画落在矩形内）。
        /// </summary>
        public static void DrawRoundedRectangle(this SpriteBatch spriteBatch, RectangleF rectangle,
            float radius, Color color, float thickness = 1f, float layerDepth = 0)
        {
            if (rectangle.Width <= 0 || rectangle.Height <= 0 || thickness <= 0f) return;
            float r = MathF.Min(radius, MathF.Min(rectangle.Width, rectangle.Height) * 0.5f);
            if (r < 1f)
            {
                spriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);
                return;
            }

            float x = rectangle.X, y = rectangle.Y;
            float w = rectangle.Width, h = rectangle.Height;
            float half = thickness * 0.5f;
            float arcRadius = MathF.Max(0.5f, r - half);

            spriteBatch.DrawLine(x + r, y + half, x + w - r, y + half, color, thickness, layerDepth);
            spriteBatch.DrawLine(x + r, y + h - half, x + w - r, y + h - half, color, thickness, layerDepth);
            spriteBatch.DrawLine(x + half, y + r, x + half, y + h - r, color, thickness, layerDepth);
            spriteBatch.DrawLine(x + w - half, y + r, x + w - half, y + h - r, color, thickness, layerDepth);

            spriteBatch.DrawArc(new Vector2(x + r, y + r), new Vector2(arcRadius, arcRadius),
                180f, 90f, color, thickness, layerDepth);
            spriteBatch.DrawArc(new Vector2(x + w - r, y + r), new Vector2(arcRadius, arcRadius),
                270f, 90f, color, thickness, layerDepth);
            spriteBatch.DrawArc(new Vector2(x + w - r, y + h - r), new Vector2(arcRadius, arcRadius),
                0f, 90f, color, thickness, layerDepth);
            spriteBatch.DrawArc(new Vector2(x + r, y + h - r), new Vector2(arcRadius, arcRadius),
                90f, 90f, color, thickness, layerDepth);
        }

        public static void DrawLine(this SpriteBatch spriteBatch, float x1, float y1, float x2, float y2, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawLine(new Vector2(x1, y1), new Vector2(x2, y2), color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制线段（旋转缩放 1×1 纹理实现）。另有 float/int 分量、<see cref="Point"/> 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="start">起点。</param>
        /// <param name="end">终点。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawLine(this SpriteBatch spriteBatch, Vector2 start, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0, bool centered = false)
        {
            EnsureWhitePixel(spriteBatch.GraphicsDevice);

            float angle = (float)Math.Atan2(end.Y - start.Y, end.X - start.X);
            float length = Vector2.Distance(start, end);

            // ★ centered = true：origin 取 (0, thickness/2)，让线宽沿路径**居中**分布。
            //   旧的 origin=(0,0) 让整个线宽偏向一侧 ⇒ 端点处 quad 的角伸出 thickness，
            //   折线接头的顶点就会多出一块方块/尖刺（实测反馈"多边形连接点没有削减闭合"）。
            //   默认 false 保持既有调用方视觉不变（网格/Gizmo 多为 1px 线，但仍不擅改）。
            // 注意：SpriteBatch.Draw 的 origin 是**纹素**单位，会先乘 scale 再平移。
            // 1×1 白像素 ⇒ 取 0.5（半个纹素），乘 thickness 后正好偏移 thickness/2，线宽才真正居中。
            // （若写 thickness*0.5f，会被再乘一次 thickness，粗线直接偏出好几倍。）
            Vector2 origin = centered ? new Vector2(0f, 0.5f) : Vector2.Zero;
            spriteBatch.Draw(_whitePixel, start, null, color, angle, origin, new Vector2(length, thickness), SpriteEffects.None, layerDepth);
        }

        public static void DrawLine(this SpriteBatch spriteBatch, int x1, int y1, int x2, int y2, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawLine(new Vector2(x1, y1), new Vector2(x2, y2), color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawLine(this SpriteBatch spriteBatch, Point start, Point end, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawLine(start.ToVector2(), end.ToVector2(), color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制折线（依次连接点列；不足 2 点无操作）。另有 <see cref="Point"/>[] 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="points">点列。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawLines(this SpriteBatch spriteBatch, Vector2[] points, Color color, float thickness = 1f, float layerDepth = 0)
        {
            for(int i = 0; i < points.Length - 1; i++)
            {
                Vector2 start = points[i], end = points[i + 1];
                DrawLine(spriteBatch, start, end, color, thickness: thickness, layerDepth: layerDepth);
            }
        }

        public static void DrawLines(this SpriteBatch spriteBatch, Point[] points, Color color, float thickness = 1f, float layerDepth = 0)
        {
            for (int i = 0; i < points.Length - 1; i++)
            {
                Point start = points[i], end = points[i + 1];
                DrawLine(spriteBatch, start.ToVector2(), end.ToVector2(), color, thickness: thickness, layerDepth: layerDepth);
            }
        }

        #region 曲线绘制

        /// <summary>
        /// 绘制平滑曲线（Catmull-Rom 基样条，曲线依次平滑穿过所有点）。
        /// <paramref name="tension"/> 控制弯曲程度：0 = 退化为折线（纯直线段），0.5 = 标准 Catmull-Rom（默认），1 = 最松。
        /// 段数按相邻点弦长自适应离散。另有 <see cref="Point"/>[] 重载。
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch（须处于活动批次内）。</param>
        /// <param name="points">曲线途经点列（至少 2 个点，不足 2 点无操作）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="tension">张力系数（0~1，默认 0.5）。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawCurve(this SpriteBatch spriteBatch, Vector2[] points, Color color, float tension = 0.5f, float thickness = 1f, float layerDepth = 0)
        {
            if (points == null || points.Length < 2) return;
            if (points.Length == 2)
            {
                DrawLine(spriteBatch, points[0], points[1], color, thickness: thickness, layerDepth: layerDepth);
                return;
            }

            EnsureWhitePixel(spriteBatch.GraphicsDevice);
            tension = MathHelper.Clamp(tension, 0f, 1f);

            for (int i = 0; i < points.Length - 1; i++)
            {
                // 端点处复制相邻点补足 Catmull-Rom 的前后控制点
                Vector2 p0 = i == 0 ? points[0] : points[i - 1];
                Vector2 p1 = points[i];
                Vector2 p2 = points[i + 1];
                Vector2 p3 = i == points.Length - 2 ? points[points.Length - 1] : points[i + 2];

                // 用弦长估算本段弧长 → 自适应段数
                float approxLen = Vector2.Distance(p1, p2) + tension * 0.5f * (Vector2.Distance(p2, p0) + Vector2.Distance(p3, p1));
                int steps = (int)MathF.Ceiling(approxLen / 2f);
                steps = Math.Clamp(steps, MIN_SEGMENTS, MAX_SEGMENTS);
                float dt = 1f / steps;

                Vector2 prev = p1;
                for (int s = 1; s <= steps; s++)
                {
                    Vector2 next = CatmullRomPoint(p0, p1, p2, p3, tension, s * dt);
                    spriteBatch.DrawLine(prev, next, color, thickness: thickness, layerDepth: layerDepth);
                    prev = next;
                }
            }
        }

        /// <summary>绘制平滑曲线（Catmull-Rom 基样条）。另有 <see cref="Vector2"/>[] 重载。</summary>
        public static void DrawCurve(this SpriteBatch spriteBatch, Point[] points, Color color, float tension = 0.5f, float thickness = 1f, float layerDepth = 0)
        {
            if (points == null) return;
            spriteBatch.DrawCurve(Array.ConvertAll(points, p => p.ToVector2()), color, tension, thickness, layerDepth);
        }

        /// <summary>绘制二次贝塞尔曲线（起点 + 1 控制点 + 终点）。另有 <see cref="Point"/> 重载与任意阶 <see cref="Vector2"/>[] 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch（须处于活动批次内）。</param>
        /// <param name="start">起点。</param>
        /// <param name="control">控制点。</param>
        /// <param name="end">终点。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawBezier(this SpriteBatch spriteBatch, Vector2 start, Vector2 control, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawBezier(new[] { start, control, end }, color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制二次贝塞尔曲线（分量版）。</summary>
        public static void DrawBezier(this SpriteBatch spriteBatch, float x0, float y0, float x1, float y1, float x2, float y2, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawBezier(new Vector2(x0, y0), new Vector2(x1, y1), new Vector2(x2, y2), color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制三次贝塞尔曲线（起点 + 2 控制点 + 终点）。另有 <see cref="Point"/> 重载与任意阶 <see cref="Vector2"/>[] 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch（须处于活动批次内）。</param>
        /// <param name="start">起点。</param>
        /// <param name="control1">控制点 1。</param>
        /// <param name="control2">控制点 2。</param>
        /// <param name="end">终点。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawBezier(this SpriteBatch spriteBatch, Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawBezier(new[] { start, control1, control2, end }, color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制三次贝塞尔曲线（分量版）。</summary>
        public static void DrawBezier(this SpriteBatch spriteBatch, float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawBezier(new Vector2(x0, y0), new Vector2(x1, y1), new Vector2(x2, y2), new Vector2(x3, y3), color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制三次贝塞尔曲线（<see cref="Point"/> 版）。</summary>
        public static void DrawBezier(this SpriteBatch spriteBatch, Point start, Point control1, Point control2, Point end, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawBezier(start.ToVector2(), control1.ToVector2(), control2.ToVector2(), end.ToVector2(), color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制二次贝塞尔曲线（<see cref="Point"/> 版）。</summary>
        public static void DrawBezier(this SpriteBatch spriteBatch, Point start, Point control, Point end, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawBezier(start.ToVector2(), control.ToVector2(), end.ToVector2(), color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>
        /// 绘制任意阶贝塞尔曲线（de Casteljau 递推求值，控制点数 ≥ 2；2 点退化为线段，不足 2 点无操作）。
        /// 段数按控制多边形周长自适应离散。
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch（须处于活动批次内）。</param>
        /// <param name="controlPoints">控制点列（[0] 为起点，[n-1] 为终点，中间为控制点）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawBezier(this SpriteBatch spriteBatch, Vector2[] controlPoints, Color color, float thickness = 1f, float layerDepth = 0)
        {
            if (controlPoints == null || controlPoints.Length < 2) return;
            if (controlPoints.Length == 2)
            {
                DrawLine(spriteBatch, controlPoints[0], controlPoints[1], color, thickness: thickness, layerDepth: layerDepth);
                return;
            }

            EnsureWhitePixel(spriteBatch.GraphicsDevice);

            // 控制多边形周长 ≥ 曲线弧长，除以 2 做折中估计 → 自适应段数
            float polyLen = 0f;
            for (int i = 1; i < controlPoints.Length; i++)
                polyLen += Vector2.Distance(controlPoints[i - 1], controlPoints[i]);
            int steps = (int)MathF.Ceiling(polyLen / 4f);
            steps = Math.Clamp(steps, MIN_SEGMENTS, MAX_SEGMENTS);
            float dt = 1f / steps;

            Vector2 prev = controlPoints[0];
            for (int s = 1; s <= steps; s++)
            {
                Vector2 next = DeCasteljauPoint(controlPoints, s * dt);
                spriteBatch.DrawLine(prev, next, color, thickness: thickness, layerDepth: layerDepth);
                prev = next;
            }
        }

        /// <summary>
        /// 绘制连续多段三次贝塞尔曲线（GDI+ <c>DrawBeziers</c> 风格）：
        /// 首点为整条曲线起点，之后每 3 点为一组（控制点 1、控制点 2、段终点），前一段终点自动作为下一段起点。
        /// 要求 <c>(点数 - 1) % 3 == 0</c> 且点数 ≥ 4，否则无操作。
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch（须处于活动批次内）。</param>
        /// <param name="points">点列（1 起点 + 3k 组控制点/终点）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawBeziers(this SpriteBatch spriteBatch, Vector2[] points, Color color, float thickness = 1f, float layerDepth = 0)
        {
            if (points == null || points.Length < 4 || (points.Length - 1) % 3 != 0) return;

            for (int i = 0; i + 3 < points.Length; i += 3)
            {
                spriteBatch.DrawBezier(points[i], points[i + 1], points[i + 2], points[i + 3], color, thickness: thickness, layerDepth: layerDepth);
            }
        }

        /// <summary>绘制连续多段三次贝塞尔曲线（<see cref="Point"/>[] 版）。</summary>
        public static void DrawBeziers(this SpriteBatch spriteBatch, Point[] points, Color color, float thickness = 1f, float layerDepth = 0)
        {
            if (points == null) return;
            spriteBatch.DrawBeziers(Array.ConvertAll(points, p => p.ToVector2()), color, thickness, layerDepth);
        }

        /// <summary>Catmull-Rom（Cardinal 变体）基样条求值：t ∈ [0,1]，从 p1 到 p2，p0/p3 为邻接控制点。</summary>
        private static Vector2 CatmullRomPoint(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float tension, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;

            // 切线（Cardinal 形式）：m = tension × (相邻点差)
            Vector2 m1 = tension * (p2 - p0);
            Vector2 m2 = tension * (p3 - p1);

            // Hermite 基函数
            float h00 = 2f * t3 - 3f * t2 + 1f;
            float h10 = t3 - 2f * t2 + t;
            float h01 = -2f * t3 + 3f * t2;
            float h11 = t3 - t2;

            return h00 * p1 + h10 * m1 + h01 * p2 + h11 * m2;
        }

        /// <summary>de Casteljau 递推求任意阶贝塞尔曲线上 t 处的点。</summary>
        private static Vector2 DeCasteljauPoint(Vector2[] controlPoints, float t)
        {
            Span<Vector2> work = controlPoints.Length <= 32
                ? stackalloc Vector2[controlPoints.Length]
                : new Vector2[controlPoints.Length];
            controlPoints.CopyTo(work);

            int level = work.Length - 1;
            while (level > 0)
            {
                for (int i = 0; i < level; i++)
                    work[i] += t * (work[i + 1] - work[i]);
                level--;
            }
            return work[0];
        }

        #endregion

        /// <summary>绘制空心圆（按段数离散为折线）。另有 <see cref="Circle"/>、分量与 <see cref="Point"/> 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="circle">圆。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="segments">离散段数。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawCircle(this SpriteBatch spriteBatch, CircleF circle, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
        {
            EnsureWhitePixel(spriteBatch.GraphicsDevice);
            float step = MathHelper.TwoPi / segments;
            Vector2 prev = circle.Center + circle.Radius * new Vector2(MathF.Cos(0), MathF.Sin(0));
            for (int i = 1; i <= segments; i++)
            {
                float theta = i * step;
                Vector2 next = circle.Center + circle.Radius * new Vector2(MathF.Cos(theta), MathF.Sin(theta));
                spriteBatch.DrawLine(prev, next, color, thickness, layerDepth);
                prev = next;
            }
        }

        public static void DrawCircle(this SpriteBatch spriteBatch, float x, float y, float radius, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
        {
            spriteBatch.DrawCircle(new Vector2(x, y), radius, color, thickness, segments, layerDepth);
        }

        public static void DrawCircle(this SpriteBatch spriteBatch, Vector2 center, float radius, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
        {
            spriteBatch.DrawCircle(new CircleF(center, radius), color, thickness, segments, layerDepth);
        }

        public static void DrawCircle(this SpriteBatch spriteBatch, Circle circle, Color color, int thickness = 1, int segments = 32, float layerDepth = 0)
        {
            spriteBatch.DrawCircle((CircleF)circle, color, thickness: thickness, segments: segments, layerDepth: layerDepth);
        }

        public static void DrawCircle(this SpriteBatch spriteBatch, int x, int y, int radius, Color color, int thickness = 1, int segments = 32, float layerDepth = 0)
        {
            spriteBatch.DrawCircle(new CircleF(x, y, radius), color, thickness: thickness, segments: segments, layerDepth: layerDepth);
        }

        public static void DrawCircle(this SpriteBatch spriteBatch, Point center, int radius, Color color, int thickness = 1, int segments = 32, float layerDepth = 0)
        {
            spriteBatch.DrawCircle(new CircleF(center.ToVector2(), radius), color, thickness: thickness, segments: segments, layerDepth: layerDepth);
        }

        /// <summary>填充实心圆（程序化圆形纹理缩放绘制）。另有 <see cref="Circle"/>、分量与 <see cref="Point"/> 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="circle">圆。</param>
        /// <param name="color">填充颜色。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void FillCircle(this SpriteBatch spriteBatch, CircleF circle, Color color, float layerDepth = 0)
        {
            EnsureCircleTex(spriteBatch.GraphicsDevice);
            float scale = circle.Radius / (_circleTex.Width * 0.5f);
            spriteBatch.Draw(_circleTex, circle.Center, null, color, 0f, new Vector2(_circleTex.Width * 0.5f), scale, SpriteEffects.None, layerDepth);
        }

        public static void FillCircle(this SpriteBatch spriteBatch, float x, float y, float radius, Color color, float layerDepth = 0)
        {
            spriteBatch.FillCircle(new CircleF(x, y, radius), color, layerDepth: layerDepth);
        }

        public static void FillCircle(this SpriteBatch spriteBatch, Vector2 center, float radius, Color color, float layerDepth = 0)
        {
            spriteBatch.FillCircle(new CircleF(center, radius), color, layerDepth);
        }

        public static void FillCircle(this SpriteBatch spriteBatch, Circle circle, Color color, float layerDepth = 0)
        {
            spriteBatch.FillCircle((CircleF)circle, color, layerDepth);
        }

        public static void FillCircle(this SpriteBatch spriteBatch, int x, int y, int radius, Color color, float layerDepth = 0)
        {
            spriteBatch.FillCircle(new CircleF(x, y, radius), color, layerDepth);
        }

        public static void FillCircle(this SpriteBatch spriteBatch, Point center, int radius, Color color, float layerDepth = 0)
        {
            spriteBatch.FillCircle(new Circle(center, radius), color, layerDepth: layerDepth);
        }

        public static void DrawArc(this SpriteBatch spriteBatch, float x, float y, float width, float height, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawArc(new Vector2(x, y), new Vector2(width, height), startAngle, sweepAngle, color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制圆弧（中心 + 半轴尺寸 + 起始角/扫掠角，角度制）。另有 int/分量/<see cref="Rectangle"/> 重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="center">弧心。</param>
        /// <param name="size">X/Y 半轴。</param>
        /// <param name="startAngle">起始角（角度制）。</param>
        /// <param name="sweepAngle">扫掠角（角度制，&gt;0 逆时针）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawArc(this SpriteBatch spriteBatch, Vector2 center, Vector2 size, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0, int segmentsOverride = 0)
        {
            if (sweepAngle < 1E-6F) return;
            EnsureWhitePixel(spriteBatch.GraphicsDevice);   //确保空纹理能顺利加载
            startAngle = MathHelper.ToRadians(startAngle);
            sweepAngle = MathHelper.ToRadians(sweepAngle);
            float avgRadius = (size.X + size.Y) / 2f;
            float arcLength = avgRadius * MathF.Abs(sweepAngle);
            // segmentsOverride > 0 时直接用它（画布按画质档位要求更高细分）；0 = 旧行为（每 2px 一段）
            int steps = segmentsOverride > 0
                ? Math.Clamp(segmentsOverride, MIN_SEGMENTS, MAX_SEGMENTS)
                : (int)(arcLength / 2f);
            steps = (int)MathF.Max(steps, MIN_SEGMENTS);
            steps = (int)MathF.Min(steps, MAX_SEGMENTS);
            float delta = sweepAngle / steps;
            Vector2[] points = new Vector2[steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                float theta = startAngle + i * delta; // 直接累加，可能超出 2π，但没关系
                float x = size.X * MathF.Cos(theta);
                float y = size.Y * MathF.Sin(theta);
                points[i] = center + new Vector2(x, y);
            }
            for (int i = 0; i < steps; i++)
            {
                spriteBatch.DrawLine(points[i], points[i + 1], color, thickness, layerDepth);
            }
        }

        public static void DrawArc(this SpriteBatch spriteBatch, int x, int y, int width, int height, int startAngle, int sweepAngle, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawArc(new Vector2(x, y), new Vector2(width, height), startAngle, sweepAngle, color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawArc(this SpriteBatch spriteBatch, Point center, Point size, int startAngle, int sweepAngle, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawArc(center.ToVector2(), size.ToVector2(), startAngle, sweepAngle, color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawArc(this SpriteBatch spriteBatch, RectangleF exteriorRectangle, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
        {
            spriteBatch.DrawArc(exteriorRectangle.Location, exteriorRectangle.Size, startAngle, sweepAngle, color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawArc(this SpriteBatch spriteBatch, Rectangle exteriorRectangle, int startAngle, int sweepAngle, Color color, int thickness = 1, float layerDepth = 0)
        {
            spriteBatch.DrawArc(exteriorRectangle.Location.ToVector2(), exteriorRectangle.Size.ToVector2(), startAngle, sweepAngle, color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>绘制空心椭圆（中点椭圆算法，四个象限对称绘制）。另有 <see cref="Ellipse"/>、分量重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="ellipse">椭圆。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽（椭圆算法为像素级，粗细仅近似）。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawEllipse(this SpriteBatch spriteBatch, EllipseF ellipse, Color color, float thickness = 1f, float layerDepth = 0)
        {
            int xc = (int)ellipse.X;
            int yc = (int)ellipse.Y;
            int a = (int)ellipse.MajorAxis;
            int b = (int)ellipse.MinorAxis;
            if (a <= 0 || b <= 0) return;
            int x = 0, y = b;
            Int128 a2 = a * a;
            Int128 b2 = b * b;

            //区域1的初始决策参数
            Int128 p1 = b2 - a2 * b + a2 / 4;

            //区域1循环：斜率绝对值 < 1
            while (2 * b2 * x <= 2 * a2 * y)
            {               
                DrawPixel(spriteBatch, xc + x, yc + y, color, layerDepth: layerDepth);
                DrawPixel(spriteBatch, xc - x, yc + y, color, layerDepth: layerDepth);
                DrawPixel(spriteBatch, xc + x, yc - y, color, layerDepth: layerDepth);
                DrawPixel(spriteBatch, xc - x, yc - y, color, layerDepth: layerDepth);
                x++;
                if (p1 < 0)
                {
                    //选择(x+1, y)
                    p1 += 2 * b2 * x + b2;
                }
                else 
                {
                    //选择(x+1, y-1)
                    y--;
                    p1 += 2 * b2 * x + b2 - 2 * a2 * y;
                }
            }

            //区域2初始化（此时x，y是离开区域1时的最后点）
            Int128 p2 = b2 * (int)(x * x + x + 0.25f) + a2 * (y * y - 2 * y + 1) - a2 * b2;

            // 区域2循环：斜率绝对值 >= 1
            while (y >= 0)
            {
                DrawPixel(spriteBatch, xc + x, yc + y, color, layerDepth: layerDepth);
                DrawPixel(spriteBatch, xc - x, yc + y, color, layerDepth: layerDepth);
                DrawPixel(spriteBatch, xc + x, yc - y, color, layerDepth: layerDepth);
                DrawPixel(spriteBatch, xc - x, yc - y, color, layerDepth: layerDepth);
                y--;
                if (p2 < 0)
                {
                    // 选择 (x, y-1)
                    x++;
                    p2 += 2 * b2 * x + b2 - 2 * a2 * y + a2;
                }
                else
                {
                    // 选择 (x+1, y-1)
                    p2 += -2 * a2 * y + a2;
                }
            }
        }

        public static void DrawEllipse(this SpriteBatch spriteBatch, float x, float y, float radiusX, float radiusY, Color color, float thickness = 1f, float layerDepth = 0)
        {
            DrawEllipse(spriteBatch, new EllipseF(x, y, radiusX, radiusY), color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawEllipse(this SpriteBatch spriteBatch, Ellipse ellipse, Color color, int thickness = 1, float layerDepth = 0)
        {
            DrawEllipse(spriteBatch, (EllipseF)ellipse, color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawEllipse(this SpriteBatch spriteBatch, int x, int y, int radiusX, int radiusY, Color color, int thickness = 1, float layerDepth = 0)
        {
            DrawEllipse(spriteBatch, new Ellipse(x, y, radiusX, radiusY), color, thickness: thickness, layerDepth: layerDepth);
        }

        /// <summary>填充实心椭圆（逐行水平扫描线填充）。另有 <see cref="Ellipse"/>、分量重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="ellipse">椭圆。</param>
        /// <param name="color">填充颜色。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void FillEllipse(this SpriteBatch spriteBatch, EllipseF ellipse, Color color, float layerDepth = 0)
        {
            FillEllipse(spriteBatch, ellipse.X, ellipse.Y, ellipse.MajorAxis, ellipse.MinorAxis, color, layerDepth: layerDepth);
        }

        public static void FillEllipse(this SpriteBatch spriteBatch, float x, float y, float a, float b, Color color, float layerDepth = 0)
        {
            if (a <= 0 || b <= 0) return;
            x = MathF.Ceiling(x);
            y = MathF.Ceiling(y);
            a = MathF.Ceiling(a);
            b = MathF.Ceiling(b);
            for (int py = (int)(y - b); py <= y + b; py++)
            {
                int dy = (int)(py - y);
                double t = (double)dy / b;          // -1..1
                double xOffset = a * Math.Sqrt(1 - t * t);
                int x1 = (int)(x - xOffset + 0.5);
                int x2 = (int)(x + xOffset + 0.5);
                if (x1 <= x2)
                {
                    DrawLine(spriteBatch, x1, py, x2, py, color);
                }
            }
        }

        public static void FillEllipse(this SpriteBatch spriteBatch, Ellipse ellipse, Color color, float layerDepth = 0)
        {
            FillEllipse(spriteBatch, ellipse.X, ellipse.Y, ellipse.MajorAxis, ellipse.MinorAxis, color, layerDepth: layerDepth);
        }

        public static void FillEllipse(this SpriteBatch spriteBatch, int x, int y, int a, int b, Color color, float layerDepth = 0)
        {
            if (a <= 0 || b <= 0) return;

            for (int py = y - b; py <= y + b; py++)
            {
                int dy = py - y;
                double t = (double)dy / b;          // -1..1
                double xOffset = a * Math.Sqrt(1 - t * t);
                int x1 = (int)(x - xOffset + 0.5);
                int x2 = (int)(x + xOffset + 0.5);
                if (x1 <= x2)
                {
                    DrawLine(spriteBatch, x1, py, x2, py, color);
                }
            }
        }

        /// <summary>绘制多边形边框（按顶点顺序闭合连线）。另有 <see cref="Polygon"/>、点列重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="polygon">多边形。</param>
        /// <param name="color">颜色。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void DrawPolygon(this SpriteBatch spriteBatch, PolygonF polygon, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            DrawPolygon(spriteBatch, polygon.Vertices, color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawPolygon(this SpriteBatch spriteBatch, IEnumerable<Vector2> vertices, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            DrawPolygon(spriteBatch, vertices.ToArray(), color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawPolygon(this SpriteBatch spriteBatch, Vector2[] vertices, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            if (vertices.Length < 3) return;

            for (int i = 0; i < vertices.Length; i++)
            {
                Vector2 p1 = vertices[i];
                Vector2 p2 = vertices[(i + 1) % vertices.Length];
                DrawLine(spriteBatch, p1, p2, color, thickness: thickness, layerDepth: layerDepth);
            }
        }

        public static void DrawPolygon(this SpriteBatch spriteBatch, Polygon polygon, Color color, int thickness = 1, float layerDepth = 0)
        {
            DrawPolygon(spriteBatch, polygon.Vertices, color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawPolygon(this SpriteBatch spriteBatch, IEnumerable<Point> vertices, Color color, int thickness = 1, float layerDepth = 0)
        {
            DrawPolygon(spriteBatch, vertices.ToArray(), color, thickness: thickness, layerDepth: layerDepth);
        }

        public static void DrawPolygon(this SpriteBatch spriteBatch, Point[] vertices, Color color, int thickness = 1, float layerDepth = 0)
        {
            if (vertices.Length < 3) return;

            for (int i = 0; i < vertices.Length; i++)
            {
                Point p1 = vertices[i];
                Point p2 = vertices[(i + 1) % vertices.Length];
                DrawLine(spriteBatch, p1, p2, color, thickness: thickness, layerDepth: layerDepth);
            }
        }

        /// <summary>填充实心多边形（耳切法三角剖分 + 无纹理三角形绘制；自动校正绕向）。另有 <see cref="Polygon"/>、点列重载。</summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="polygon">多边形（至少 3 顶点）。</param>
        /// <param name="color">填充颜色。</param>
        /// <param name="layerDepth">图层深度。</param>
        public static void FillPolygon(this SpriteBatch spriteBatch, PolygonF polygon, Color color, float layerDepth = 0)
        {
            if (polygon.VertexCount < 3) return;

            var triangles = Triangulate(polygon);
            foreach (var tri in triangles)
            {
                DrawTriangle(spriteBatch, tri.Item1, tri.Item2, tri.Item3, color);
            }
        }

        public static void FillPolygon(this SpriteBatch spriteBatch, Vector2[] vertices, Color color, float layerDepth = 0)
        {
            FillPolygon(spriteBatch, new PolygonF(vertices), color, layerDepth: layerDepth);
        }

        public static void FillPolygon(this SpriteBatch spriteBatch, IEnumerable<Vector2> vertices, Color color, float layerDepth = 0)
        {
            FillPolygon(spriteBatch, new PolygonF(vertices), color, layerDepth: layerDepth);
        }

        public static void FillPolygon(this SpriteBatch spriteBatch, Polygon polygon, Color color, float layerDepth = 0)
        {
            FillPolygon(spriteBatch, (PolygonF)polygon, color, layerDepth: layerDepth);
        }

        public static void FillPolygon(this SpriteBatch spriteBatch, Point[] vertices, Color color, float layerDepth = 0)
        {
            FillPolygon(spriteBatch, new Polygon(vertices), color, layerDepth: layerDepth);
        }

        public static void FillPolygon(this SpriteBatch spriteBatch, IEnumerable<Point> vertices, Color color, float layerDepth = 0)
        {
            FillPolygon(spriteBatch, new Polygon(vertices), color, layerDepth: layerDepth);
        }

        /// <summary>
        /// 一次性提交一组三角形（<b>单次 draw call</b>）：供扇形/环形切片等"顶点可预先算好"的填充使用。
        /// <para>
        /// 与 <see cref="FillPolygon(PolygonF, Color, float)"/> 的区别：后者每个三角形一次
        /// <c>DrawUserPrimitives</c> + 一次 <c>new BasicEffect</c>（64 边扇形 ≈ 62 次 draw + 62 个 effect）；
        /// 这里是 1 次提交 + 共享 effect，扇形的成本从"随边数线性"降到"常数"。
        /// </para>
        /// <para>
        /// <b>不含批级矩阵</b>（<c>BasicEffect</c> 不吃 <c>SpriteBatch.Begin</c> 的矩阵）——
        /// 调用方必须先把顶点变换到目标空间（<c>CanvasDrawContext</c> 已代为完成）。
        /// </para>
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch。</param>
        /// <param name="triangleVertices">三角形顶点（每 3 个一组，长度必须是 3 的倍数）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="layerDepth">图层深度（BasicEffect 路径不参与深度排序，仅保持签名一致）。</param>
        public static void FillTriangles(this SpriteBatch spriteBatch, Vector2[]? triangleVertices,
            Color color, float layerDepth = 0)
        {
            if (triangleVertices == null) return;
            int triangleCount = triangleVertices.Length / 3;
            if (triangleCount <= 0) return;

            GraphicsDevice gd = spriteBatch.GraphicsDevice;
            var vertices = new VertexPositionColor[triangleCount * 3];
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = new VertexPositionColor(new Vector3(triangleVertices[i], 0f), color);

            BasicEffect effect = GetSharedTriangleEffect(gd);

            // 顶点绕向由调用方决定（扇形/环形按固定规则生成），统一关剔除避免背面丢失
            RasterizerState previous = gd.RasterizerState;
            gd.RasterizerState = RasterizerState.CullNone;
            try
            {
                effect.CurrentTechnique.Passes[0].Apply();
                gd.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, triangleCount);
            }
            finally
            {
                gd.RasterizerState = previous;
            }
        }

        [ThreadStatic] private static BasicEffect? _sharedTriangleEffect;
        [ThreadStatic] private static int _sharedTriangleVpW;
        [ThreadStatic] private static int _sharedTriangleVpH;

        /// <summary>
        /// 共享的无纹理 <see cref="BasicEffect"/>（投影矩阵仅在视口尺寸变化时重建）。
        /// <para>为什么缓存：多边形填充每三角形 <c>new BasicEffect</c> 是既有性能债；
        /// 新代码不该继续复制这个模式。</para>
        /// </summary>
        private static BasicEffect GetSharedTriangleEffect(GraphicsDevice gd)
        {
            int w = gd.Viewport.Width;
            int h = gd.Viewport.Height;
            if (_sharedTriangleEffect == null
                || !ReferenceEquals(_sharedTriangleEffect.GraphicsDevice, gd)
                || _sharedTriangleVpW != w || _sharedTriangleVpH != h)
            {
                _sharedTriangleEffect?.Dispose();
                _sharedTriangleEffect = new BasicEffect(gd)
                {
                    VertexColorEnabled = true,
                    TextureEnabled = false,
                    LightingEnabled = false,
                    View = Matrix.Identity,
                    World = Matrix.Identity,
                    Projection = Matrix.CreateOrthographicOffCenter(0, w, h, 0, -1, 1),
                };
                _sharedTriangleVpW = w;
                _sharedTriangleVpH = h;
            }
            return _sharedTriangleEffect;
        }

        /// <summary>用 BasicEffect 无纹理绘制一个三角形（供多边形填充内部使用）。</summary>
        private static void DrawTriangle(SpriteBatch spriteBatch, Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            VertexPositionColor[] vertices = new VertexPositionColor[]
            {
                new VertexPositionColor(new Vector3(a, 0), color),
                new VertexPositionColor(new Vector3(b, 0), color),
                new VertexPositionColor(new Vector3(c, 0), color)
            };
            BasicEffect effect = new BasicEffect(spriteBatch.GraphicsDevice);
            effect.VertexColorEnabled = true;
            effect.Projection = Matrix.CreateOrthographicOffCenter(0, spriteBatch.GraphicsDevice.Viewport.Width, spriteBatch.GraphicsDevice.Viewport.Height, 0, -1, 1);
            effect.CurrentTechnique.Passes[0].Apply();
            spriteBatch.GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, 1);
        }

        /// <summary>耳切法三角剖分：把多边形分解为三角形列表（供填充用；要求顶点可构成简单多边形）。</summary>
        /// <param name="polygon">源多边形。</param>
        /// <returns>三角形（顶点三元组）列表。</returns>
        private static List<ValueTuple<Vector2, Vector2, Vector2>> Triangulate(PolygonF polygon)
        {
            var result = new List<(Vector2, Vector2, Vector2)>();
            var vertices = polygon.Vertices.ToList();  // 可变列表
            int n = vertices.Count;
            if (n < 3) return result;

            // 确保顶点顺序为逆时针（耳切法要求逆时针）
            if (!polygon.IsCounterClockwise)
                vertices.Reverse();

            int[] indices = Enumerable.Range(0, n).ToArray();
            int indexCount = n;

            while (indexCount > 3)
            {
                bool earFound = false;
                for (int i = 0; i < indexCount; i++)
                {
                    int prev = indices[(i + indexCount - 1) % indexCount];
                    int curr = indices[i];
                    int next = indices[(i + 1) % indexCount];

                    Vector2 a = vertices[prev];
                    Vector2 b = vertices[curr];
                    Vector2 c = vertices[next];

                    // 检查是否为凸顶点（耳尖）
                    if (IsConvex(a, b, c))
                    {
                        
                        bool isEar = true;
                        // 检查三角形内是否包含其他顶点
                        for (int j = 0; j < indexCount; j++)
                        {
                            int other = indices[j];
                            if (other == prev || other == curr || other == next) continue;
                            if (PointInTriangle(vertices[other], a, b, c))
                            {
                                isEar = false;
                                break;
                            }
                        }
                        if (isEar)
                        {
                            result.Add((a, b, c));
                            // 移除当前顶点
                            for (int k = i; k < indexCount - 1; k++)
                                indices[k] = indices[k + 1];
                            indexCount--;
                            earFound = true;
                            break;
                        }
                    }
                }
                if (!earFound) // 理论上不可能，但防止死循环
                    break;
            }
            // 最后三个顶点
            result.Add((vertices[indices[0]], vertices[indices[1]], vertices[indices[2]]));
            return result;
        }

        /// <summary>判断 a→b→c 是否构成凸转角（用于耳尖判定）。</summary>
        private static bool IsConvex(Vector2 a, Vector2 b, Vector2 c)
        {
            return Vector2Ex.Cross(b - a, c - b) >= 0;
        }

        /// <summary>判断点 p 是否在三角形 abc 内（含边界，同向符号法）。</summary>
        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float sign1 = Vector2Ex.Cross(b - a, p - a);
            float sign2 = Vector2Ex.Cross(c - b, p - b);
            float sign3 = Vector2Ex.Cross(a - c, p - c);
            return (sign1 >= 0 && sign2 >= 0 && sign3 >= 0) || (sign1 <= 0 && sign2 <= 0 && sign3 <= 0);
        }

        /// <summary>
        /// 利用椭圆对称性，一次绘制四个象限的点。
        /// </summary>
        private static void PlotEllipsePoints(SpriteBatch spriteBatch, Vector2 center, int x, int y, Color color, float layerDepth)
        {
            // 注意：x, y 是相对于椭圆中心的偏移（非负）
            DrawPixel(spriteBatch, center.X + x, center.Y + y, color, layerDepth);
            DrawPixel(spriteBatch, center.X - x, center.Y + y, color, layerDepth);
            DrawPixel(spriteBatch, center.X + x, center.Y - y, color, layerDepth);
            DrawPixel(spriteBatch, center.X - x, center.Y - y, color, layerDepth);
        }

        /// <summary>
        /// 在指定坐标绘制一个像素点（使用 1x1 纹理）。
        /// </summary>
        private static void DrawPixel(SpriteBatch spriteBatch, float x, float y, Color color, float layerDepth)
        {
            EnsureWhitePixel(spriteBatch.GraphicsDevice);
            // 四舍五入到最近整数，避免像素偏移
            int ix = (int)MathF.Round(x);
            int iy = (int)MathF.Round(y);
            spriteBatch.Draw(_whitePixel, new Vector2(ix, iy), null, color, 0f, Vector2.Zero, 1f, SpriteEffects.None, layerDepth);
        }
    }
}
