using Microsoft.Xna;
using Microsoft.Xna.Framework;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Point = Microsoft.Xna.Framework.Point;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// 整数多边形（顶点数组）。提供面积（<see cref="GetArea"/>）、有符号面积（<see cref="GetSignedArea2X"/>）、
    /// 点包含（<see cref="Contains"/>）、多边形相交（<see cref="Intersects"/>）、边界框（<see cref="GetBounds"/>）、
    /// 平移/缩放/旋转/任意变换等运算，以及简单性（<see cref="IsSimple"/>）与绕向（<see cref="IsCounterClockwise"/>）判定。
    /// 顶点按定义顺序排列（首尾不相连，闭合边由末点到首点自动形成）。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct Polygon : IEquatable<Polygon>
    {
        /// <summary>空多边形单例（顶点为空数组）。</summary>
        public static readonly Polygon Empty;

        /// <summary>多边形顶点数组（按定义顺序，相邻不重合）。</summary>
        [DataMember]
        public Point[] Vertices;

        /// <summary>顶点算术平均位置（近似质心；空多边形返回 <see cref="Point.Zero"/>）。</summary>
        public Point Center
        {
            get
            {
                if (Vertices.Length == 0) return Point.Zero;
                int sumX = 0, sumY = 0;
                foreach (var p in Vertices)
                {
                    sumX += p.X;
                    sumY += p.Y;
                }
                return new Point(sumX / Vertices.Length, sumY / Vertices.Length);
            }
        }

        /// <summary>顶点数量。</summary>
        public int VertexCount
        {
            get
            {
                return Vertices.Length;
            }
        }

        /// <summary>边数量（= 顶点数量）。</summary>
        public int EdgeCount
        {
            get
            {
                return Vertices.Length;
            }
        }

        /// <summary>是否逆时针绕向（有符号面积 &gt; 0）。</summary>
        public bool IsCounterClockwise => GetSignedArea2X() > 0;

        /// <summary>是否为简单多边形（边互不相交，仅首尾相连）。</summary>
        public bool IsSimple
        {
            get
            {
                int n = Vertices.Length;
                if (n < 3) return true;
                for (int i = 0; i < n; i++)
                {
                    Point a1 = Vertices[i];
                    Point a2 = Vertices[(i + 1) % n];
                    for (int j = i + 1; j < n; j++)
                    {
                        // 跳过相邻边
                        if (j == i + 1 || (i == 0 && j == n - 1))
                            continue;
                        Point b1 = Vertices[j];
                        Point b2 = Vertices[(j + 1) % n];
                        if (SegmentsIntersect(a1, a2, b1, b2))
                            return false;
                    }
                }
                return true;
            }
        }

        internal string DebugDisplayString => string.Join(" ", Vertices.Select(v => v.ToString()));

        static Polygon()
        {
            Empty = new Polygon();
        }

        /// <summary>用顶点集合构造。</summary>
        /// <param name="vertices">顶点序列（至少 3 个且相邻不重合）。</param>
        public Polygon(IEnumerable<Point> vertices) : this(vertices.ToArray()) { }

        /// <summary>用顶点数组构造。顶点无效（少于 3 或相邻重合）时抛出 <see cref="InvalidDataException"/>。</summary>
        /// <param name="vertices">顶点数组。</param>
        public Polygon(params Point[] vertices)
        {
            if(!Effective(vertices))
                throw new InvalidDataException("The given vertices cannot form a valid polygon.");
            Vertices = vertices;
        }

        /// <summary>有符号面积的 2 倍（鞋带公式；正值 = 逆时针绕向，long 防溢出）。</summary>
        /// <returns>有符号面积 ×2。</returns>
        public long GetSignedArea2X()
        {
            if (Vertices.Length < 3) return 0;
            long area2 = 0;
            int n = Vertices.Length;
            for (int i = 0; i < n; i++)
            {
                var p1 = Vertices[i];
                var p2 = Vertices[(i + 1) % n];
                area2 += (long)p1.X * p2.Y - (long)p1.Y * p2.X;
            }
            return area2;
        }

        /// <summary>面积的绝对值 ×2（= |<see cref="GetSignedArea2X"/>|）。</summary>
        /// <returns>面积 ×2（非负）。</returns>
        public long GetArea2X() => Math.Abs(GetSignedArea2X());

        /// <summary>多边形面积（= |有符号面积| / 2，double）。</summary>
        /// <returns>面积（平方单位）。</returns>
        public double GetArea() => GetSignedArea2X() / 2.0;

        /// <summary>
        /// 判断点是否在多边形内（射线法，边界算在内）。另有整数分量重载。
        /// </summary>
        /// <param name="point">待测点。</param>
        /// <returns>在内返回 true。</returns>
        public bool Contains(Point point)
        {
            if (Vertices.Length < 3) return false;
            bool inside = false;
            int n = Vertices.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Point vi = Vertices[i];
                Point vj = Vertices[j];
                // 检查射线是否穿过边
                if (((vi.Y > point.Y) != (vj.Y > point.Y)) &&
                    (point.X < (vj.X - vi.X) * (point.Y - vi.Y) / (double)(vj.Y - vi.Y) + vi.X))
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>判断坐标点是否在多边形内。</summary>
        /// <param name="x">X 坐标。</param>
        /// <param name="y">Y 坐标。</param>
        /// <returns>在内返回 true。</returns>
        public bool Contains(int x, int y) => Contains(new Point(x, y));

        /// <summary>多边形周长（闭合边长度之和）。</summary>
        /// <returns>周长。</returns>
        public float GetPerimeter()
        {
            if (Vertices.Length < 2) return 0f;
            float perimeter = 0f;
            for (int i = 0; i < Vertices.Length; i++)
            {
                var p1 = Vertices[i];
                var p2 = Vertices[(i + 1) % Vertices.Length];
                perimeter += Vector2.Distance(p1.ToVector2(), p2.ToVector2());
            }
            return perimeter;
        }


        /// <summary>返回恰好包围所有顶点的整数 <see cref="Rectangle"/>（AABB）。</summary>
        /// <returns>外接矩形。</returns>
        public Rectangle GetBounds()
        {
            if (Vertices.Length == 0) return Rectangle.Empty;
            int minX = Vertices[0].X, maxX = minX;
            int minY = Vertices[0].Y, maxY = minY;
            for (int i = 1; i < Vertices.Length; i++)
            {
                if (Vertices[i].X < minX) minX = Vertices[i].X;
                if (Vertices[i].X > maxX) maxX = Vertices[i].X;
                if (Vertices[i].Y < minY) minY = Vertices[i].Y;
                if (Vertices[i].Y > maxY) maxY = Vertices[i].Y;
            }
            return new Rectangle(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>
        /// 判断两多边形是否相交（AABB 快速排除 + 边-边相交 + 包含关系检测）。
        /// </summary>
        /// <param name="other">另一多边形。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(Polygon other)
        {
            if (Vertices.Length == 0 || other.Vertices.Length == 0) return false;

            // 快速 AABB 排除
            if (!GetBounds().Intersects(other.GetBounds())) return false;

            // 边-边相交检测
            int n = Vertices.Length, m = other.Vertices.Length;
            for (int i = 0; i < n; i++)
            {
                Point a1 = Vertices[i];
                Point a2 = Vertices[(i + 1) % n];
                for (int j = 0; j < m; j++)
                {
                    Point b1 = other.Vertices[j];
                    Point b2 = other.Vertices[(j + 1) % m];
                    if (SegmentsIntersect(a1, a2, b1, b2))
                        return true;
                }
            }

            // 包含关系检查（一个顶点在另一个内部）
            if (Contains(other.Vertices[0]) || other.Contains(Vertices[0]))
                return true;

            return false;
        }

        /// <summary>返回平移指定偏移后的新多边形（不修改自身）。</summary>
        /// <param name="dx">X 偏移。</param>
        /// <param name="dy">Y 偏移。</param>
        /// <returns>新多边形。</returns>
        public Polygon Translate(int dx, int dy)
        {
            var newVerts = Vertices.Select(p => new Point(p.X + dx, p.Y + dy)).ToArray();
            return new Polygon(newVerts);
        }

        /// <summary>返回按正整数因子等比缩放（以原点为锚）的新多边形。</summary>
        /// <param name="factor">缩放因子（必须 &gt; 0）。</param>
        /// <returns>新多边形。</returns>
        public Polygon Scale(int factor)
        {
            if (factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor), "Scale factor must be positive.");
            var newVerts = Vertices.Select(p => new Point(p.X * factor, p.Y * factor)).ToArray();
            return new Polygon(newVerts);
        }

        /// <summary>返回以 <paramref name="pivot"/> 为锚按 (scaleX, scaleY) 缩放后的新多边形。</summary>
        /// <param name="pivot">缩放锚点。</param>
        /// <param name="scaleX">X 缩放因子。</param>
        /// <param name="scaleY">Y 缩放因子。</param>
        /// <returns>新多边形。</returns>
        public Polygon ScaleAt(Vector2 pivot, float scaleX, float scaleY)
        {
            var newVerts = new Point[Vertices.Length];
            for (int i = 0; i < Vertices.Length; i++)
            {
                Vector2 dir = Vertices[i].ToVector2() - pivot;
                Vector2 scaled = pivot + new Vector2(dir.X * scaleX, dir.Y * scaleY);
                newVerts[i] = new Point((int)Math.Round(scaled.X), (int)Math.Round(scaled.Y));
            }
            return new Polygon(newVerts);
        }

        /// <summary>返回绕原点旋转 90°×<paramref name="times"/> 后的新多边形（保持绕向）。</summary>
        /// <param name="times">旋转次数（每次 90°，自动取模 4）。</param>
        /// <returns>新多边形。</returns>
        public Polygon Rotate90(int times)
        {
            times = ((times % 4) + 4) % 4;
            if (times == 0) return this;

            var newVerts = new Point[Vertices.Length];
            for (int i = 0; i < Vertices.Length; i++)
            {
                int x = Vertices[i].X;
                int y = Vertices[i].Y;
                switch (times)
                {
                    case 1: newVerts[i] = new Point(y, -x); break;
                    case 2: newVerts[i] = new Point(-x, -y); break;
                    case 3: newVerts[i] = new Point(-y, x); break;
                }
            }
            // 旋转后顶点相对顺序不变，无需重排
            return new Polygon(newVerts);
        }

        /// <summary>返回经任意逐顶点变换函数映射后的新多边形。</summary>
        /// <param name="func">顶点变换函数。</param>
        /// <returns>新多边形。</returns>
        public Polygon Transform(Func<Point, Point> func)
        {
            var newVerts = Vertices.Select(func).ToArray();
            return new Polygon(newVerts);
        }

        /// <summary>返回顶点数组深拷贝的新多边形（与原实例相互独立）。</summary>
        /// <returns>克隆体。</returns>
        public Polygon Clone()
        {
            var copy = new Polygon();
            copy.Vertices = this.Vertices.ToArray();
            return copy;
        }

        /// <summary>校验 <see cref="Polygon"/> 是否有效（顶点非空且可构成多边形）。</summary>
        /// <param name="value">待校验多边形。</param>
        /// <returns>有效返回 true。</returns>
        public static bool Effective(Polygon value)
        {
            if (value.Vertices.Length == 0) return false;
            return Effective(value.Vertices);
        }

        /// <summary>校验顶点序列是否有效（至少 3 个且相邻不重合）。</summary>
        /// <param name="vertices">待校验顶点序列。</param>
        /// <returns>有效返回 true。</returns>
        public static bool Effective(IEnumerable<Point> vertices)
        {
            var arr = vertices as Point[] ?? vertices.ToArray();
            return Effective(arr);
        }

        /// <summary>
        /// 校验顶点数组是否有效：至少 3 个顶点且相邻不重合。
        /// </summary>
        /// <param name="vertices">待校验顶点。</param>
        /// <returns>有效返回 true。</returns>
        public static bool Effective(params Point[] vertices)
        {
            if (vertices.Length < 3) return false;
            for (int i = 0; i < vertices.Length - 1; i++)
            {
                if (vertices[i] == vertices[i + 1])
                    return false;
            }
            return true;
        }

        /// <summary>不等比较。</summary>
        public static bool operator !=(Polygon left, Polygon right)
        {
            return !(left == right);
        }

        /// <summary>相等比较（顶点序列逐位相等，含同一数组引用短路）。</summary>
        public static bool operator ==(Polygon left, Polygon right)
        {
            if (left.Vertices == right.Vertices) return true;
            if (left.Vertices.Length != right.Vertices.Length) return false;
            for (int i = 0; i < left.Vertices.Length; i++)
            {
                if (left.Vertices[i] != right.Vertices[i])
                    return false;
            }
            return true;
        }

        /// <summary>与另一多边形比较相等。</summary>
        public bool Equals(Polygon other)
        {
            return this == other;
        }

        /// <inheritdoc/>
        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is Polygon)
            {
                return this == (Polygon)obj;
            }
            return false;
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            HashCode hash = new HashCode();
            foreach (var v in Vertices)
            {
                hash.Add(v);
            }
            return hash.ToHashCode();
        }

        private static bool SegmentsIntersect(Point p1, Point p2, Point p3, Point p4)
        {
            int o1 = Orientation(p1, p2, p3);
            int o2 = Orientation(p1, p2, p4);
            int o3 = Orientation(p3, p4, p1);
            int o4 = Orientation(p3, p4, p2);

            if (o1 != o2 && o3 != o4) return true;
            // 共线特判（端点落在另一线段上）
            return (o1 == 0 && OnSegment(p1, p3, p2)) ||
                   (o2 == 0 && OnSegment(p1, p4, p2)) ||
                   (o3 == 0 && OnSegment(p3, p1, p4)) ||
                   (o4 == 0 && OnSegment(p3, p2, p4));
        }

        private static int Orientation(Point a, Point b, Point c)
        {
            long val = (long)(b.X - a.X) * (c.Y - a.Y) - (long)(b.Y - a.Y) * (c.X - a.X);
            return val > 0 ? 1 : val < 0 ? -1 : 0;
        }

        private static bool OnSegment(Point p, Point q, Point r)
        {
            return q.X <= Math.Max(p.X, r.X) && q.X >= Math.Min(p.X, r.X) &&
                   q.Y <= Math.Max(p.Y, r.Y) && q.Y >= Math.Min(p.Y, r.Y);
        }
    }
}
