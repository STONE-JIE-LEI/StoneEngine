using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
// ★ Core 开了 UseWindowsForms ⇒ System.Drawing 也在隐式 using 里，Rectangle/Color 会歧义；
//   按仓库既有惯例（Circle.cs / EngineGame.cs）用别名显式钉到 MonoGame 类型。
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// <b>碰撞体轮廓生成纯算法</b>（无 GPU / 无窗口依赖，全部可无头断言）。
    /// <para>
    /// 真实轮廓管线：
    /// <c>ComputeAlphaOutline</c>（alpha 阈值 + 跳段扫描）
    /// → <c>ConvexHull</c>（Andrew 单调链）
    /// → <c>SimplifyRdp</c>（闭合多边形抽稀）
    /// → <c>Normalize</c>（去退化）
    /// → <c>CenterOnOrigin</c>（按 pivot 对齐到图形原点）。
    /// </para>
    /// <para>
    /// ★ 为什么强制<b>凸化</b>：物理侧的多边形夹具要求顶点<b>凸、不可自交</b>（凹形状需拆成多个刚体），
    /// 因此"逐像素轮廓"在本管线里一律先取凸包；不做凹多边形化。
    /// </para>
    /// <para>
    /// 坐标系约定：<see cref="ComputeAlphaOutline"/> 输出<b>区域内局部坐标</b>（左上角为原点，单位像素），
    /// 与 <c>SepaAtlasUtils.TrimOpaque</c> 的 alpha 判定口径一致（<c>A &gt; threshold</c>），
    /// 便于两条路径交叉验证。
    /// </para>
    /// </summary>
    public static class ColliderOutline
    {
        /// <summary>
        /// alpha 阈值 + <b>跳段扫描</b>提取不透明区域边界点（每行只取每个不透明连续段的左右端点，
        /// 而不是逐像素描边 ⇒ 点数与不透明像素数无关）。
        /// </summary>
        /// <param name="pixels">整张纹理的行主序像素（<c>Texture2D.GetData&lt;Color&gt;</c> 结果）。</param>
        /// <param name="texW">纹理宽度（像素）。</param>
        /// <param name="texH">纹理高度（像素）。</param>
        /// <param name="region">目标区域（纹素坐标；会被裁到纹理范围内）。</param>
        /// <param name="alphaThreshold">alpha 阈值（<c>A &gt; threshold</c> 视为不透明）。</param>
        /// <returns>区域内局部坐标下的边界点（空列表 = 全透明或区域非法）。</returns>
        public static List<Vector2> ComputeAlphaOutline(
            Color[] pixels, int texW, int texH, Rectangle region, int alphaThreshold)
        {
            var result = new List<Vector2>();
            if (pixels == null || pixels.Length == 0 || texW <= 0 || texH <= 0) return result;
            if (region.Width <= 0 || region.Height <= 0) return result;

            int x0 = Math.Max(0, region.X);
            int y0 = Math.Max(0, region.Y);
            int x1 = Math.Min(region.X + region.Width, texW);
            int y1 = Math.Min(region.Y + region.Height, texH);
            if (x1 <= x0 || y1 <= y0) return result;

            for (int y = y0; y < y1; y++)
            {
                int row = y * texW;
                if (row + x1 > pixels.Length) break;

                int runStart = -1;
                for (int x = x0; x <= x1; x++)
                {
                    bool opaque = x < x1 && pixels[row + x].A > alphaThreshold;
                    if (opaque)
                    {
                        if (runStart < 0) runStart = x;
                    }
                    else if (runStart >= 0)
                    {
                        // 段 [runStart, x-1]：取左右端点（局部坐标）
                        result.Add(new Vector2(runStart - region.X, y - region.Y));
                        result.Add(new Vector2((x - 1) - region.X, y - region.Y));
                        runStart = -1;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// <b>Andrew 单调链凸包</b>。返回按 X 升序起点、Y 递增方向的顶点（屏幕 Y 向下时视觉为顺时针）。
        /// 共线中间点被剔除；全部共线时返回首尾两点；空 / 单点输入不抛异常。
        /// </summary>
        /// <param name="points">候选点（可含重复与内部点）。</param>
        public static List<Vector2> ConvexHull(IReadOnlyList<Vector2> points)
        {
            var result = new List<Vector2>();
            if (points == null || points.Count == 0) return result;

            var sorted = new List<Vector2>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (float.IsNaN(p.X) || float.IsNaN(p.Y)) continue;   // 非法点直接丢弃，避免污染排序
                sorted.Add(p);
            }
            if (sorted.Count == 0) return result;
            if (sorted.Count <= 2) return DeDuplicate(sorted);

            sorted.Sort((a, b) =>
            {
                int c = a.X.CompareTo(b.X);
                return c != 0 ? c : a.Y.CompareTo(b.Y);
            });
            sorted = DeDuplicate(sorted);

            var lower = new List<Vector2>();
            foreach (var p in sorted)
            {
                while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0f) lower.RemoveAt(lower.Count - 1);
                lower.Add(p);
            }

            var upper = new List<Vector2>();
            for (int i = sorted.Count - 1; i >= 0; i--)
            {
                var p = sorted[i];
                while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0f) upper.RemoveAt(upper.Count - 1);
                upper.Add(p);
            }

            lower.RemoveAt(lower.Count - 1);   // 首尾重复
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower;                       // 全部共线 ⇒ lower/upper 各留 2 点，结果为 2 点
        }

        /// <summary>
        /// <b>Ramer–Douglas–Peucker 抽稀</b>（闭合多边形：首尾相连后按开放折线处理）。
        /// </summary>
        /// <param name="points">多边形顶点（不自动闭合）。</param>
        /// <param name="epsilon">容差（像素）；&lt;= 0 时不抽稀。</param>
        public static List<Vector2> SimplifyRdp(IReadOnlyList<Vector2> points, float epsilon)
        {
            var result = new List<Vector2>();
            if (points == null || points.Count <= 2 || epsilon <= 0f) return DeDuplicate(points);

            // 闭合：末点追加首点，让"回到起点"那一段也参与简化
            var chain = new List<Vector2>(points.Count + 1);
            for (int i = 0; i < points.Count; i++) chain.Add(points[i]);
            chain.Add(points[0]);

            var keep = new bool[chain.Count];
            keep[0] = keep[^1] = true;
            SimplifyStep(chain, 0, chain.Count - 1, epsilon, keep);

            for (int i = 0; i < chain.Count - 1; i++)   // 不取补上的闭合点
            {
                if (keep[i]) result.Add(chain[i]);
            }
            return result;
        }

        private static void SimplifyStep(List<Vector2> chain, int first, int last, float epsilon, bool[] keep)
        {
            if (last <= first + 1) return;

            var a = chain[first];
            var b = chain[last];
            double maxDist = -1;
            int maxIndex = -1;
            for (int i = first + 1; i < last; i++)
            {
                double d = PerpendicularDistance(chain[i], a, b);
                if (d > maxDist) { maxDist = d; maxIndex = i; }
            }
            if (maxIndex < 0 || maxDist <= epsilon) return;

            keep[maxIndex] = true;
            SimplifyStep(chain, first, maxIndex, epsilon, keep);
            SimplifyStep(chain, maxIndex, last, epsilon, keep);
        }

        /// <summary>
        /// <b>去退化</b>：剔除相邻重复点（含首尾环绕重复），并保证相邻边长 ≥ <paramref name="minEdgePixels"/>
        /// ——Aether 的 <c>CreatePolygon</c> 对零长边 / 重复顶点敏感。
        /// </summary>
        /// <param name="points">顶点序列。</param>
        /// <param name="minEdgePixels">最小边长（像素）；&lt;= 0 时只去重复点。</param>
        public static List<Vector2> Normalize(IReadOnlyList<Vector2> points, float minEdgePixels = 1f)
        {
            var result = new List<Vector2>();
            if (points == null || points.Count == 0) return result;

            float minEdgeSq = minEdgePixels > 0f ? minEdgePixels * minEdgePixels : 0f;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (result.Count > 0)
                {
                    var last = result[^1];
                    float dx = p.X - last.X, dy = p.Y - last.Y;
                    if (dx * dx + dy * dy <= minEdgeSq) continue;      // 重复或过近
                }
                result.Add(p);
            }
            // 环绕重复：最后一个点与第一个点重合 ⇒ 去掉尾点
            while (result.Count >= 2)
            {
                var first = result[0];
                var tail = result[^1];
                float dx = tail.X - first.X, dy = tail.Y - first.Y;
                if (dx * dx + dy * dy <= minEdgeSq) result.RemoveAt(result.Count - 1);
                else break;
            }
            return result;
        }

        /// <summary>
        /// 把<b>区域内局部坐标</b>的顶点转换到「以图形原点为中心」的坐标系（像素）。
        /// </summary>
        /// <param name="points">区域内局部坐标顶点。</param>
        /// <param name="srcRect">目标区域（提供位置与尺寸）。</param>
        /// <param name="pivot">图形锚点（0~1；与 <c>Sprite.Pivot</c> 同语义）。</param>
        public static List<Vector2> CenterOnOrigin(
            IReadOnlyList<Vector2> points, Rectangle srcRect, Vector2 pivot)
        {
            var result = new List<Vector2>();
            if (points == null) return result;
            var origin = new Vector2(srcRect.X + srcRect.Width * pivot.X, srcRect.Y + srcRect.Height * pivot.Y);
            for (int i = 0; i < points.Count; i++) result.Add(points[i] - origin);
            return result;
        }

        /// <summary>顶点包围盒（空输入返回 <see cref="RectangleF.Empty"/>）。</summary>
        /// <param name="points">顶点。</param>
        public static RectangleF BoundsOf(IReadOnlyList<Vector2> points)
        {
            if (points == null || points.Count == 0) return RectangleF.Empty;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>射线法点内测试（边界视为内部）。</summary>
        /// <param name="p">测试点。</param>
        /// <param name="poly">多边形顶点（至少 3 个）。</param>
        public static bool PointInPolygon(Vector2 p, IReadOnlyList<Vector2> poly)
        {
            if (poly == null || poly.Count < 3) return false;
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var a = poly[i];
                var b = poly[j];
                if (IsOnSegment(p, a, b)) return true;      // 边界
                bool straddles = (a.Y > p.Y) != (b.Y > p.Y);
                if (straddles && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>
        /// <b>凸多边形内切圆近似</b>：圆心取面积加权重心，半径取"重心到各边的最小距离"。
        /// 用于「轮廓 → 圆碰撞体」路径。
        /// </summary>
        /// <param name="poly">凸多边形顶点（至少 3 个）。</param>
        public static (Vector2 center, float radius) InscribedCircle(IReadOnlyList<Vector2> poly)
        {
            if (poly == null || poly.Count == 0) return (Vector2.Zero, 0f);
            if (poly.Count < 3)
            {
                var c = Vector2.Zero;
                for (int i = 0; i < poly.Count; i++) c += poly[i];
                return (c / poly.Count, poly.Count == 1 ? 0f : Vector2.Distance(poly[0], poly[1]) * 0.5f);
            }

            double area2 = 0;          // 有向面积的两倍
            double cx = 0, cy = 0;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                double cross = (double)poly[j].X * poly[i].Y - (double)poly[i].X * poly[j].Y;
                area2 += cross;
                cx += (poly[j].X + poly[i].X) * cross;
                cy += (poly[j].Y + poly[i].Y) * cross;
            }
            var center = Math.Abs(area2) < 1e-9
                ? Average(poly)
                : new Vector2((float)(cx / (3 * area2)), (float)(cy / (3 * area2)));

            float radius = float.MaxValue;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                float d = (float)PerpendicularDistance(center, poly[j], poly[i]);
                if (d < radius) radius = d;
            }
            return (center, radius <= 0f ? 0f : radius);
        }

        /// <summary>多边形有向面积的两倍（鞋带公式；符号表示绕向）。</summary>
        /// <param name="poly">顶点（至少 3 个）。</param>
        public static double SignedDoubleArea(IReadOnlyList<Vector2> poly)
        {
            if (poly == null || poly.Count < 3) return 0;
            double sum = 0;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                sum += (double)poly[j].X * poly[i].Y - (double)poly[i].X * poly[j].Y;
            return sum;
        }

        /// <summary>多边形面积（绝对值，鞋带公式）。</summary>
        /// <param name="poly">顶点（至少 3 个）。</param>
        public static float PolygonArea(IReadOnlyList<Vector2> poly) => (float)Math.Abs(SignedDoubleArea(poly) * 0.5);

        // ==================== 内部工具 ====================

        private static float Cross(Vector2 o, Vector2 a, Vector2 b)
            => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

        private static double PerpendicularDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-12) return Vector2.Distance(p, a);
            double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
            t = Math.Clamp(t, 0.0, 1.0);
            double cx = a.X + t * dx, cy = a.Y + t * dy;
            return Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
        }

        private static bool IsOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            const float eps = 1e-4f;
            if (Math.Abs(Cross(a, b, p)) > eps) return false;
            return p.X >= Math.Min(a.X, b.X) - eps && p.X <= Math.Max(a.X, b.X) + eps
                && p.Y >= Math.Min(a.Y, b.Y) - eps && p.Y <= Math.Max(a.Y, b.Y) + eps;
        }

        private static Vector2 Average(IReadOnlyList<Vector2> points)
        {
            var sum = Vector2.Zero;
            for (int i = 0; i < points.Count; i++) sum += points[i];
            return sum / points.Count;
        }

        private static List<Vector2> DeDuplicate(IReadOnlyList<Vector2> points)
        {
            var result = new List<Vector2>();
            if (points == null) return result;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (result.Count > 0 && result[^1] == p) continue;
                result.Add(p);
            }
            return result;
        }
    }
}
