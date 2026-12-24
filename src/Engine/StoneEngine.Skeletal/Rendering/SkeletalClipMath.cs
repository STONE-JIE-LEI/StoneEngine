using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// P3a-2b Clipping 纯 CPU 几何工具：mask 多边形三角化（凸→顶点 0 的三角扇；凹简单多边形→ear clipping；失败回退扇）。
    /// 全部无 GPU 依赖，可无头断言。多边形为简单多边形（不自交）；退化/自交结果未定义。
    /// </summary>
    public static class SkeletalClipMath
    {
        /// <summary>有符号面积的 2 倍（x_i*y_{i+1}−x_{i+1}*y_i 之和；>0 = 数学 CCW/屏幕 y 向下时为视觉顺时针）。</summary>
        public static float SignedArea2(Vector2[] verts, int count = -1)
        {
            int n = count < 0 || count > verts.Length ? verts.Length : count;
            if (n < 3) return 0f;
            float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = verts[i], b = verts[(i + 1) % n];
                sum += a.X * b.Y - b.X * a.Y;
            }
            return sum;
        }

        /// <summary>凸性（允许共线）：所有边叉积同号（或 0）。退化/自交返回 false。</summary>
        public static bool IsConvex(Vector2[] verts, int count = -1)
        {
            int n = count < 0 || count > verts.Length ? verts.Length : count;
            if (n < 3) return false;
            int sign = 0;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = verts[i], b = verts[(i + 1) % n], c = verts[(i + 2) % n];
                float cr = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                if (MathF.Abs(cr) <= 1e-6f) continue;
                int s = cr > 0f ? 1 : -1;
                if (sign == 0) sign = s;
                else if (s != sign) return false;
            }
            return sign != 0;
        }

        /// <summary>
        /// 三角化简单多边形，返回 0 基顶点下标（长度 = 3*(n−2)，至少 3 点 n≥3）。
        /// 凸多边形：固定从顶点 0 的三角扇 <c>(0,i,i+1) i=1..n−2</c>（quad → [0,1,2,0,2,3]）；
        /// 凹多边形：ear clipping（按有符号面积归一为 CCW 后找耳，输出原顶点下标）；无法完成时回退顶点 0 扇。
        /// </summary>
        public static int[] TriangulatePolygon(Vector2[] verts, int count = -1)
        {
            int n = count < 0 || count > verts.Length ? verts.Length : count;
            if (n < 3) return Array.Empty<int>();
            if (IsConvex(verts, n)) return Fan(verts, n);

            var idx = new List<int>(n);
            for (int i = 0; i < n; i++) idx.Add(i);
            if (SignedArea2(verts, n) < 0f) idx.Reverse(); // 转成 CCW 处理（仍输出原下标）
            var tris = new List<int>((n - 2) * 3);
            int guard = 0;
            while (idx.Count > 3 && guard++ < n * n)
            {
                bool earFound = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int i0 = idx[(i + idx.Count - 1) % idx.Count];
                    int i1 = idx[i];
                    int i2 = idx[(i + 1) % idx.Count];
                    Vector2 a = verts[i0], b = verts[i1], c = verts[i2];
                    float cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                    if (cross <= 1e-6f) continue;
                    bool contains = false;
                    for (int j = 0; j < idx.Count; j++)
                    {
                        int pj = idx[j];
                        if (pj == i0 || pj == i1 || pj == i2) continue;
                        if (PointInTriangle(verts[pj], a, b, c)) { contains = true; break; }
                    }
                    if (contains) continue;
                    tris.Add(i0); tris.Add(i1); tris.Add(i2);
                    idx.RemoveAt(i);
                    earFound = true;
                    break;
                }
                if (!earFound) break;
            }
            if (idx.Count == 3) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
            if (tris.Count != (n - 2) * 3) return Fan(verts, n); // 退化/自交/共线等 → 确定性回退
            return tris.ToArray();
        }

        private static int[] Fan(Vector2[] verts, int n)
        {
            var tris = new int[(n - 2) * 3];
            int k = 0;
            for (int i = 1; i <= n - 2; i++) { tris[k++] = 0; tris[k++] = i; tris[k++] = i + 1; }
            return tris;
        }

        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.X - b.X) * (a.Y - b.Y) - (a.X - b.X) * (p.Y - b.Y);
            float d2 = (p.X - c.X) * (b.Y - c.Y) - (b.X - c.X) * (p.Y - c.Y);
            float d3 = (p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y);
            bool hasNeg = d1 < -1e-6f || d2 < -1e-6f || d3 < -1e-6f;
            bool hasPos = d1 > 1e-6f || d2 > 1e-6f || d3 > 1e-6f;
            return !(hasNeg && hasPos); // 含边界视为内部（避免在边上做耳）
        }
    }
}
