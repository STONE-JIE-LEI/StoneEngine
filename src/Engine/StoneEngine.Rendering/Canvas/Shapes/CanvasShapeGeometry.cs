using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 画布图元的几何辅助（纯函数，可无人值守自检）：
    /// 包围盒、点到线段距离、各类图元的命中判定、文本尺寸估算。
    /// <para>所有坐标均为<b>画布局部空间</b>；容差由调用方换算到同一空间。</para>
    /// </summary>
    public static class CanvasShapeGeometry
    {
        /// <summary>由点集 + 线宽生成包围盒；点集为空返回 <see cref="RectangleF.Empty"/>。</summary>
        /// <param name="points">顶点序列。</param>
        /// <param name="thickness">线宽（外扩半个线宽）。</param>
        public static RectangleF FromPoints(IReadOnlyList<Vector2>? points, float thickness)
        {
            if (points == null || points.Count == 0) return RectangleF.Empty;

            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }

            float pad = thickness > 0f ? thickness * 0.5f : 0f;
            return new RectangleF(minX - pad, minY - pad, maxX - minX + pad * 2f, maxY - minY + pad * 2f);
        }

        /// <summary>矩形四周外扩（负值收缩；宽高不小于 0）。</summary>
        public static RectangleF Inflate(RectangleF rect, float amount)
        {
            float w = Math.Max(0f, rect.Width + amount * 2f);
            float h = Math.Max(0f, rect.Height + amount * 2f);
            return new RectangleF(rect.X - amount, rect.Y - amount, w, h);
        }

        /// <summary>两个包围盒的并集（任一为空则返回另一个）。</summary>
        /// <summary>
        /// 绕 <paramref name="center"/> 旋转一个点（角度制，屏幕坐标顺时针为正）。
        /// 非有限输入原样返回（NaN 不传染）。
        /// </summary>
        public static Vector2 RotatePoint(Vector2 point, Vector2 center, float degrees)
        {
            if (!float.IsFinite(degrees) || !float.IsFinite(point.X) || !float.IsFinite(point.Y)) return point;
            if (MathF.Abs(degrees) <= 0.0001f) return point;

            float rad = degrees * MathF.PI / 180f;
            float cos = MathF.Cos(rad);
            float sin = MathF.Sin(rad);
            float dx = point.X - center.X;
            float dy = point.Y - center.Y;
            return new Vector2(center.X + dx * cos - dy * sin, center.Y + dx * sin + dy * cos);
        }

        /// <summary>矩形绕中心旋转后的<b>轴对齐包围盒</b>（取 4 角的 AABB）。</summary>
        public static RectangleF RotateBounds(RectangleF rect, Vector2 center, float degrees)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return rect;
            if (!float.IsFinite(degrees) || MathF.Abs(degrees) <= 0.0001f) return rect;

            Vector2 p0 = RotatePoint(new Vector2(rect.Left, rect.Top), center, degrees);
            Vector2 p1 = RotatePoint(new Vector2(rect.Right, rect.Top), center, degrees);
            Vector2 p2 = RotatePoint(new Vector2(rect.Right, rect.Bottom), center, degrees);
            Vector2 p3 = RotatePoint(new Vector2(rect.Left, rect.Bottom), center, degrees);

            float minX = MathF.Min(MathF.Min(p0.X, p1.X), MathF.Min(p2.X, p3.X));
            float maxX = MathF.Max(MathF.Max(p0.X, p1.X), MathF.Max(p2.X, p3.X));
            float minY = MathF.Min(MathF.Min(p0.Y, p1.Y), MathF.Min(p2.Y, p3.Y));
            float maxY = MathF.Max(MathF.Max(p0.Y, p1.Y), MathF.Max(p2.Y, p3.Y));
            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        public static RectangleF Union(RectangleF a, RectangleF b)
        {
            if (a.IsEmpty) return b;
            if (b.IsEmpty) return a;
            float x = Math.Min(a.X, b.X);
            float y = Math.Min(a.Y, b.Y);
            float r = Math.Max(a.Right, b.Right);
            float bt = Math.Max(a.Bottom, b.Bottom);
            return new RectangleF(x, y, r - x, bt - y);
        }

        /// <summary>点到线段的最短距离。</summary>
        public static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.LengthSquared();
            if (lenSq <= float.Epsilon) return Vector2.Distance(p, a);
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / lenSq, 0f, 1f);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>矩形命中：填充判定内部，描边判定四条边的距离带。</summary>
        public static bool HitRectangle(Vector2 p, RectangleF rect, bool filled, float thickness, float tolerance)
        {
            if (filled)
            {
                return p.X >= rect.X - tolerance && p.X <= rect.Right + tolerance
                    && p.Y >= rect.Y - tolerance && p.Y <= rect.Bottom + tolerance;
            }

            float band = tolerance + Math.Max(thickness, 1f) * 0.5f;
            // 到最近一条边的距离：先判断是否落在矩形的"扩展外框"内，再算到边的距离
            float dx = Math.Min(Math.Abs(p.X - rect.X), Math.Abs(p.X - rect.Right));
            float dy = Math.Min(Math.Abs(p.Y - rect.Y), Math.Abs(p.Y - rect.Bottom));
            bool insideX = p.X >= rect.X - band && p.X <= rect.Right + band;
            bool insideY = p.Y >= rect.Y - band && p.Y <= rect.Bottom + band;
            if (!insideX || !insideY) return false;
            return dx <= band || dy <= band;
        }

        /// <summary>折线（不闭合）命中：任一线段在距离带内。</summary>
        public static bool HitPolyline(Vector2 p, IReadOnlyList<Vector2>? points, float thickness, float tolerance)
        {
            if (points == null || points.Count == 0) return false;
            if (points.Count == 1) return Vector2.Distance(p, points[0]) <= tolerance + thickness * 0.5f;
            float band = tolerance + Math.Max(thickness, 1f) * 0.5f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                if (DistancePointToSegment(p, points[i], points[i + 1]) <= band) return true;
            }
            return false;
        }

        /// <summary>多边形命中：填充判定内部（射线法）+ 边界容差，描边判定闭合边。</summary>
        public static bool HitPolygon(Vector2 p, IReadOnlyList<Vector2>? points, bool filled, float thickness, float tolerance)
        {
            if (points == null || points.Count < 3) return false;
            float band = tolerance + Math.Max(thickness, 1f) * 0.5f;

            // 边界优先（填充/描边都算命中边缘）
            for (int i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                if (DistancePointToSegment(p, a, b) <= band) return true;
            }
            if (!filled) return false;

            // 射线法（奇偶规则）
            bool inside = false;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                var pi = points[i];
                var pj = points[j];
                if ((pi.Y > p.Y) != (pj.Y > p.Y))
                {
                    float xCross = pi.X + (p.Y - pi.Y) * (pj.X - pi.X) / (pj.Y - pi.Y);
                    if (p.X < xCross) inside = !inside;
                }
            }
            return inside;
        }

        /// <summary>椭圆命中：填充判定隐式方程，描边用参数化采样近似边界距离。</summary>
        public static bool HitEllipse(Vector2 p, Vector2 center, float radiusX, float radiusY,
            bool filled, float thickness, float tolerance)
        {
            float rx = Math.Max(Math.Abs(radiusX), 0.001f);
            float ry = Math.Max(Math.Abs(radiusY), 0.001f);
            float band = tolerance + Math.Max(thickness, 1f) * 0.5f;

            float nx = (p.X - center.X) / rx;
            float ny = (p.Y - center.Y) / ry;
            bool inside = nx * nx + ny * ny <= 1f;
            if (filled) return inside || (!inside && EllipseBoundaryDistance(p, center, rx, ry) <= band);

            return EllipseBoundaryDistance(p, center, rx, ry) <= band;
        }

        /// <summary>点到椭圆边界的近似距离（64 段采样取最小线段距离）。</summary>
        private static float EllipseBoundaryDistance(Vector2 p, Vector2 center, float rx, float ry)
        {
            const int segments = 64;
            float min = float.MaxValue;
            Vector2 prev = new Vector2(center.X + rx, center.Y);
            for (int i = 1; i <= segments; i++)
            {
                float ang = MathF.PI * 2f * i / segments;
                var cur = new Vector2(center.X + rx * MathF.Cos(ang), center.Y + ry * MathF.Sin(ang));
                float d = DistancePointToSegment(p, prev, cur);
                if (d < min) min = d;
                prev = cur;
            }
            return min;
        }

        /// <summary>
        /// 圆弧命中：沿弧采样（按弧长自适应段数），取点到采样折线的最小距离。
        /// </summary>
        /// <param name="p">画布局部坐标。</param>
        /// <param name="center">弧心。</param>
        /// <param name="radiusX">X 半轴。</param>
        /// <param name="radiusY">Y 半轴。</param>
        /// <param name="startAngleDeg">起始角（度）。</param>
        /// <param name="sweepAngleDeg">扫掠角（度，&gt;0 逆时针）。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="tolerance">额外容差。</param>
        public static bool HitArc(Vector2 p, Vector2 center, float radiusX, float radiusY,
            float startAngleDeg, float sweepAngleDeg, float thickness, float tolerance)
        {
            if (MathF.Abs(sweepAngleDeg) < 1e-4f) return false;

            float band = tolerance + Math.Max(thickness, 1f) * 0.5f;
            float rx = MathF.Abs(radiusX);
            float ry = MathF.Abs(radiusY);
            float avg = (rx + ry) * 0.5f;

            float start = startAngleDeg * MathF.PI / 180f;
            float sweep = sweepAngleDeg * MathF.PI / 180f;
            float arcLength = MathF.Abs(sweep) * avg;
            int steps = Math.Clamp((int)(arcLength / 2f), 8, 128);

            Vector2 prev = new(center.X + rx * MathF.Cos(start), center.Y + ry * MathF.Sin(start));
            for (int i = 1; i <= steps; i++)
            {
                float theta = start + sweep * i / steps;
                var cur = new Vector2(center.X + rx * MathF.Cos(theta), center.Y + ry * MathF.Sin(theta));
                if (DistancePointToSegment(p, prev, cur) <= band) return true;
                prev = cur;
            }
            return false;
        }

        /// <summary>
        /// 把一段弧的点追加到列表（角度制）。
        /// <para><paramref name="includeFirst"/> = false 时跳过起点，用于与上一段无缝拼接。</para>
        /// </summary>
        public static void AppendArc(List<Vector2> points, Vector2 center, float radiusX, float radiusY,
            float startDeg, float sweepDeg, int segments, bool includeFirst = true)
        {
            if (points == null || segments < 1) return;

            float startRad = startDeg * MathF.PI / 180f;
            float stepRad = sweepDeg * MathF.PI / 180f / segments;

            for (int i = includeFirst ? 0 : 1; i <= segments; i++)
            {
                float t = startRad + stepRad * i;
                points.Add(new Vector2(
                    center.X + radiusX * MathF.Cos(t),
                    center.Y + radiusY * MathF.Sin(t)));
            }
        }

        /// <summary>生成圆角矩形的闭合轮廓点集（4 段四分之一圆弧，直线由折线自动连接）。</summary>
        public static List<Vector2> BuildRoundedRectOutline(RectangleF rect, float radius, int segmentsPerCorner = 8)
        {
            float r = MathF.Min(radius, MathF.Min(rect.Width, rect.Height) * 0.5f);
            if (r < 0.5f)
            {
                return new List<Vector2>
                {
                    new(rect.Left, rect.Top), new(rect.Right, rect.Top),
                    new(rect.Right, rect.Bottom), new(rect.Left, rect.Bottom),
                };
            }

            int seg = Math.Max(2, segmentsPerCorner);
            var points = new List<Vector2>(seg * 4 + 4);
            AppendArc(points, new Vector2(rect.Right - r, rect.Top + r), r, r, -90f, 90f, seg, true);
            AppendArc(points, new Vector2(rect.Right - r, rect.Bottom - r), r, r, 0f, 90f, seg, false);
            AppendArc(points, new Vector2(rect.Left + r, rect.Bottom - r), r, r, 90f, 90f, seg, false);
            AppendArc(points, new Vector2(rect.Left + r, rect.Top + r), r, r, 180f, 90f, seg, false);
            return points;
        }

        /// <summary>生成扇形/环形切片的闭合轮廓点集（外弧 → 径向 → 内弧反向 → 径向）。</summary>
        public static List<Vector2> BuildSectorOutline(Vector2 center, float radius, float innerRadius,
            float startDeg, float sweepDeg, int segments)
        {
            int seg = Math.Max(3, segments);
            var points = new List<Vector2>(seg * 2 + 4);

            AppendArc(points, center, radius, radius, startDeg, sweepDeg, seg, true);

            if (innerRadius > 0.5f)
            {
                AppendArc(points, center, innerRadius, innerRadius, startDeg + sweepDeg, -sweepDeg, seg, true);
            }
            else
            {
                points.Add(center);
            }
            return points;
        }

        /// <summary>极坐标取点（角度制）。</summary>
        public static Vector2 Polar(Vector2 center, float radius, float angleDeg)
        {
            float rad = angleDeg * MathF.PI / 180f;
            return new Vector2(center.X + radius * MathF.Cos(rad), center.Y + radius * MathF.Sin(rad));
        }

        /// <summary>
        /// 角度是否落在扫掠区间内（支持负扫掠与跨 0°/360°）。
        /// </summary>
        /// <param name="angleRad">待判定角（弧度）。</param>
        /// <param name="startAngleDeg">起始角（度）。</param>
        /// <param name="sweepAngleDeg">扫掠角（度，可负）。</param>
        /// <param name="toleranceRad">角度容差（弧度，按半径换算后的值）。</param>
        public static bool AngleContains(float angleRad, float startAngleDeg, float sweepAngleDeg, float toleranceRad)
        {
            if (MathF.Abs(sweepAngleDeg) < 1e-4f) return false;

            const float TwoPi = MathF.PI * 2f;
            float startRad = startAngleDeg * MathF.PI / 180f;
            float sweepRad = sweepAngleDeg * MathF.PI / 180f;
            float absSweep = MathF.Abs(sweepRad);

            // 相对角归一到 [0, 2π)
            float delta = angleRad - startRad;
            delta -= MathF.Floor(delta / TwoPi) * TwoPi;

            // 负扫掠 = 反向，镜像一下再比
            if (sweepRad < 0f) delta = TwoPi - delta;

            // 命中：落在 [0, |sweep|] 内（含容差），或刚好在起点外侧一个容差内（端点抗抖）
            return delta <= absSweep + toleranceRad || delta >= TwoPi - toleranceRad;
        }

        /// <summary>
        /// 扇形的<b>紧包围盒</b>：只包含扫掠范围内的轴点与两端点。
        /// <para>
        /// 不要用"外接矩形"（<c>center ± radius</c>）——那会让 90° 扇形的包围盒虚胖一倍，
        /// 连带把烘焙区域也撑大（烘焙区域按内容包围盒对称扩展）。
        /// </para>
        /// </summary>
        public static RectangleF SectorBounds(Vector2 center, float radius, float innerRadius,
            float startAngleDeg, float sweepAngleDeg, float thickness, bool filled)
        {
            if (radius <= 0f || MathF.Abs(sweepAngleDeg) < 1e-4f) return RectangleF.Empty;

            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;

            void Include(Vector2 p)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }

            float r = MathF.Abs(radius);
            float ri = MathF.Max(0f, innerRadius);

            Include(Polar(center, r, startAngleDeg));
            Include(Polar(center, r, startAngleDeg + sweepAngleDeg));

            float[] axes = { 0f, 90f, 180f, 270f };
            for (int i = 0; i < axes.Length; i++)
            {
                if (AngleContains(axes[i] * MathF.PI / 180f, startAngleDeg, sweepAngleDeg, 0f))
                    Include(Polar(center, r, axes[i]));
            }

            if (ri > 0.5f)
            {
                Include(Polar(center, ri, startAngleDeg));
                Include(Polar(center, ri, startAngleDeg + sweepAngleDeg));
            }
            else if (filled)
            {
                Include(center);
            }

            float pad = filled ? 0f : MathF.Max(thickness, 1f) * 0.5f;
            return new RectangleF(minX - pad, minY - pad,
                MathF.Max(1f, maxX - minX + pad * 2f), MathF.Max(1f, maxY - minY + pad * 2f));
        }

        /// <summary>
        /// 扇形命中：先判角度区间，再按"实心/环形/描边"分别判半径带。
        /// </summary>
        public static bool HitSector(Vector2 p, Vector2 center, float radius, float innerRadius,
            float startAngleDeg, float sweepAngleDeg, float thickness, bool filled, float tolerance)
        {
            if (radius <= 0f || MathF.Abs(sweepAngleDeg) < 1e-4f) return false;

            float dx = p.X - center.X;
            float dy = p.Y - center.Y;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            float angle = MathF.Atan2(dy, dx);

            // 角度容差换成"弧长容差"：离圆心越近，同样的像素容差对应更大的角度
            float toleranceRad = tolerance / MathF.Max(d, 1f);
            if (!AngleContains(angle, startAngleDeg, sweepAngleDeg, toleranceRad)) return false;

            float r = MathF.Abs(radius);
            float ri = MathF.Max(0f, innerRadius);

            if (filled)
            {
                if (ri <= 0.5f) return d <= r + tolerance;
                return d >= ri - tolerance && d <= r + tolerance;
            }

            float band = tolerance + MathF.Max(thickness, 1f) * 0.5f;
            if (MathF.Abs(d - r) <= band) return true;
            if (ri > 0.5f && MathF.Abs(d - ri) <= band) return true;

            Vector2 startInner = Polar(center, ri, startAngleDeg);
            Vector2 startOuter = Polar(center, r, startAngleDeg);
            Vector2 endInner = Polar(center, ri, startAngleDeg + sweepAngleDeg);
            Vector2 endOuter = Polar(center, r, startAngleDeg + sweepAngleDeg);

            return DistancePointToSegment(p, startInner, startOuter) <= band
                || DistancePointToSegment(p, endInner, endOuter) <= band;
        }

        /// <summary>
        /// 三次贝塞尔命中：按 32 段采样（与绘制段数量级一致），取点到采样折线的最小距离。
        /// </summary>
        /// <param name="p">画布局部坐标。</param>
        /// <param name="controlPoints">控制点（至少 4 个：起点/控1/控2/终点）。</param>
        /// <param name="thickness">线宽。</param>
        /// <param name="tolerance">额外容差。</param>
        public static bool HitBezier(Vector2 p, IReadOnlyList<Vector2>? controlPoints, float thickness, float tolerance)
        {
            if (controlPoints == null || controlPoints.Count < 4) return false;

            float band = tolerance + Math.Max(thickness, 1f) * 0.5f;
            Vector2 p0 = controlPoints[0], p1 = controlPoints[1], p2 = controlPoints[2], p3 = controlPoints[3];

            const int steps = 32;
            Vector2 prev = p0;
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                float u = 1f - t;
                var cur = new Vector2(
                    u * u * u * p0.X + 3f * u * u * t * p1.X + 3f * u * t * t * p2.X + t * t * t * p3.X,
                    u * u * u * p0.Y + 3f * u * u * t * p1.Y + 3f * u * t * t * p2.Y + t * t * t * p3.Y);
                if (DistancePointToSegment(p, prev, cur) <= band) return true;
                prev = cur;
            }
            return false;
        }

        /// <summary>
        /// 文本尺寸估算（不依赖 GPU/字体度量）：ASCII 按 0.55 字宽，非 ASCII 按 1.0 字宽，行高 1.2 倍字号。
        /// 用于包围盒与拾取；真实排版仍由字体决定。
        /// </summary>
        public static Vector2 EstimateTextSize(string? text, float fontSize)
        {
            if (string.IsNullOrEmpty(text)) return new Vector2(fontSize > 0f ? fontSize : 16f, fontSize > 0f ? fontSize : 16f);
            float size = fontSize > 0f ? fontSize : 16f;
            float width = 0f;
            int lines = 1;
            foreach (char c in text)
            {
                if (c == '\n') { lines++; continue; }
                width += c <= 0x7F ? size * 0.55f : size;
            }
            return new Vector2(MathF.Max(width, size * 0.5f), size * 1.2f * lines);
        }
    }
}
