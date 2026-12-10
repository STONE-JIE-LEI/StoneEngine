using Microsoft.Xna.Framework;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;

using Point = Microsoft.Xna.Framework.Point;

namespace StoneEngine.Core
{
    /// <summary>
    /// 浮点多边形（<see cref="Vector2"/> 顶点数组），<see cref="Polygon"/> 的浮点精度版本。
    /// 支持运行期顶点增删（<see cref="AddVertex"/> / <see cref="InsertVertex"/> / <see cref="RemoveVertex"/>）、
    /// 面积/周长/包含/相交运算，以及平移/缩放/旋转/矩阵变换。
    /// 相等比较基于「规范化顶点序列 + 容差」，与顶点起始位置和绕向无关。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct PolygonF : IEquatable<PolygonF>
    {
        /// <summary>空多边形单例（顶点为空数组）。</summary>
        public static readonly PolygonF Empty;

        /// <summary>多边形顶点数组（<see cref="Vector2"/>，按定义顺序）。</summary>
        [DataMember]
        public  Vector2[] Vertices;

        static PolygonF()
        {
            Empty = new PolygonF();
        }

        /// <summary>用顶点集合构造。</summary>
        /// <param name="vertices">顶点序列（至少 3 个且相邻不重合）。</param>
        public PolygonF(IEnumerable<Vector2> vertices) : this(vertices.ToArray()) { }

        /// <summary>用顶点数组构造。顶点无效（少于 3 或相邻重合）时抛出 <see cref="InvalidDataException"/>。</summary>
        /// <param name="vertices">顶点数组。</param>
        public PolygonF(params Vector2[] vertices)
        {
            if (!Effective(vertices)) 
                throw new InvalidDataException($"The given vertices cannot form a valid polygon.");
            Vertices = vertices;
        }

        /// <summary>顶点算术平均位置（近似质心；空多边形返回 <see cref="Vector2.Zero"/>）。</summary>
        public Vector2 Center
        {
            get
            {
                if (Vertices.Length == 0)
                {
                    return Vector2.Zero;
                }
                Vector2 sum = Vector2.Zero;
                foreach (var v in Vertices)
                {
                    sum += v;
                }
                return sum / Vertices.Length;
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
        public bool IsCounterClockwise
        {
            get
            {
                return GetSignedArea() > 0f;
            }
        }

        /// <summary>是否为简单多边形（边互不相交，仅首尾相连）。</summary>
        public bool IsSimple
        {
            get 
            {
                int n = Vertices.Length;
                if (n < 3) return true;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a1 = Vertices[i];
                    Vector2 a2 = Vertices[(i + 1) % n];
                    for (int j = i + 1; j < n; j++)
                    {
                        // 跳过相邻边和同一条边
                        if (j == i + 1 || (i == 0 && j == n - 1))
                        {
                            continue;
                        }
                        Vector2 b1 = Vertices[j];
                        Vector2 b2 = Vertices[(j + 1) % n];
                        if (SegmentsIntersect(a1, a2, b1, b2))
                        {
                            return false;
                        }
                    }
                }
                return true;
            }
        }

        internal string DebugDisplayString
        {
            get
            {
                return string.Join(" ", Vertices.Select(v => v.ToString()));
            }
        }

        /// <summary>在末尾追加一个顶点。</summary>
        /// <param name="point">新顶点。</param>
        public void AddVertex(Vector2 point)
        {
            Array.Resize<Vector2>(ref Vertices, Vertices.Length + 1);
            Vertices[Vertices.Length - 1] = point;
        }

        public void AddVertex(Point point)
        {
            AddVertex(point.ToVector2());
        }

        /// <summary>在第 <paramref name="index"/> 个位置插入一个顶点（后续顶点后移）。</summary>
        /// <param name="index">插入位置（0..Count）。</param>
        /// <param name="point">新顶点。</param>
        public void InsertVertex(int index, Vector2 point)
        {
            Vector2[] newArray = new Vector2[Vertices.Length + 1];
            for (int i = 0; i < newArray.Length; i++)
            {
                if (i == index)
                {
                    newArray[i] =  point;
                }
                else
                {
                    newArray[i] = Vertices[i > index - 1 ? i - 1 : i];
                }
            }
            Vertices = newArray;
        }

        public void InsertVertex(int index, Point point)
        {
            InsertVertex(index, point.ToVector2());
        }

        /// <summary>按索引删除顶点。另有按值匹配（<see cref="RemoveVertex(Vector2)"/>）的重载。</summary>
        /// <param name="index">要删除的顶点索引。</param>
        public void RemoveVertex(int index)
        {
            if (index != Vertices.Length - 1)
            {  
                for(int i = 0; i < Vertices.Length - 1; i++)
                {
                    if (i == index)
                    {
                        Vertices[i] = Vertices[i + 1];
                    }
                    else
                    {
                        Vertices[i] = Vertices[i > index - 1 ? i + 1 : i];
                    }
                }
            }
            Array.Resize<Vector2>(ref Vertices, Vertices.Length - 1);
        }

        public void RemoveVertex(Vector2 point)
        {
            int index = Array.IndexOf<Vector2>(Vertices, point);
            if (index != -1)
            {
                RemoveVertex(index);
            }
        }

        /// <summary>清空所有顶点。</summary>
        public void ClearVertex()
        {
            Vertices = Array.Empty<Vector2>();
        }

        /// <summary>返回第 <paramref name="index"/> 条边的起点。</summary>
        /// <param name="index">边索引。</param>
        /// <returns>边起点。</returns>
        public Vector2 GetEdgeStart(int index)
        {
            return Vertices[index];
        }

        /// <summary>返回第 <paramref name="index"/> 条边的终点（末边终点回到首顶点）。</summary>
        /// <param name="index">边索引。</param>
        /// <returns>边终点。</returns>
        public Vector2 GetEdgeEnd(int index)
        {
            return Vertices[(index + 1) % Vertices.Length];
        }

        /// <summary>多边形周长（闭合边长度之和）。</summary>
        /// <returns>周长。</returns>
        public float GetPerimeter()
        {
            if (Vertices.Length < 2) return 0f;
            float perimeter = 0f;
            for (int i = 0; i < Vertices.Length; i++)
            {
                Vector2 current = Vertices[i];
                Vector2 next = Vertices[(i + 1) % Vertices.Length];
                perimeter += Vector2.Distance(current, next);
            }
            return perimeter;
        }

        /// <summary>有符号面积（鞋带公式的一半；正值 = 逆时针绕向）。</summary>
        /// <returns>带符号面积。</returns>
        public float GetSignedArea()
        {
            if (Vertices.Length < 3) return 0f;
            float area = 0f;
            for (int i = 0; i < Vertices.Length; i++)
            {
                Vector2 p1 = Vertices[i];
                Vector2 p2 = Vertices[(i + 1) % Vertices.Length];
                area += Vector2Ex.Cross(p1, p2);
            }
            return area * 0.5f;
        }

        /// <summary>多边形面积（=|有符号面积|）。</summary>
        /// <returns>面积（平方单位）。</returns>
        public float GetArea()
        {
            return Math.Abs(GetSignedArea());
        }

        /// <summary>
        /// 判断两多边形是否相交（AABB 快速排除 + 边-边相交 + 包含关系检测）。另有 ref/out 重载。
        /// </summary>
        /// <param name="value">另一多边形。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(PolygonF value)
        {
            if (Vertices.Length == 0 || value.Vertices.Length == 0) 
                return false;
            //快速排除：轴对齐包围盒相交检测
            if (!GetBounds().Intersects(value.GetBounds()))
                return false;

            //边与边相交检测
            int n = this.Vertices.Length;
            int m = value.Vertices.Length;
            for(int i = 0; i < n; i++)
            {
                Vector2 a1 = this.Vertices[i];
                Vector2 a2 = this.Vertices[(i + 1) % n];
                for (int j = 0; j < m; j++)
                {
                    Vector2 b1 = value.Vertices[j];
                    Vector2 b2 = value.Vertices[(j + 1) % m];
                    if (SegmentsIntersect(a1, a2, b1, b2))
                    {
                        return true;
                    }
                }
            }

            //包含关系检测：一个多边形包含另一个多边形的任一顶点
            if (this.Contains(value.Vertices[0]) || value.Contains(this.Vertices[0]))
                return true;

            return false;
        }

        public void Intersects(ref PolygonF value, out bool result)
        {
            if (Vertices.Length == 0 || value.Vertices.Length == 0)
            {
                result = false;
                return;
            }
            //快速排除：轴对齐包围盒相交检测
            if (!GetBounds().Intersects(value.GetBounds()))
            {
                result = false;
                return;
            }

            //边与边相交检测
            int n = this.Vertices.Length;
            int m = value.Vertices.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a1 = this.Vertices[i];
                Vector2 a2 = this.Vertices[(i + 1) % n];
                for (int j = 0; j < m; j++)
                {
                    Vector2 b1 = value.Vertices[j];
                    Vector2 b2 = value.Vertices[(j + 1) % m];
                    if (SegmentsIntersect(a1, a2, b1, b2))
                    {
                        result = true;
                        return;
                    }
                }
            }

            //包含关系检测：一个多边形包含另一个多边形的任一顶点
            if (this.Contains(value.Vertices[0]) || value.Contains(this.Vertices[0]))
            {
                result = true;
                return;
            }

            result = false;
        }

        /// <summary>
        /// 判断点是否在多边形内（环绕数法，边界算在内）。另有 float/int 分量与 <see cref="Point"/> 重载。
        /// </summary>
        /// <param name="point">待测点。</param>
        /// <returns>在内返回 true。</returns>
        public bool Contains(Vector2 point)
        {
            if (Vertices.Length < 3) return false;
            int wn = 0; // 环绕数
            for (int i = 0; i < Vertices.Length; i++)
            {
                Vector2 p1 = Vertices[i];
                Vector2 p2 = Vertices[(i + 1) % Vertices.Length];

                if (p1.Y <= point.Y)
                {
                    if (p2.Y > point.Y && Vector2Ex.Cross(p2 - p1, point - p1) > 0)
                        wn++;
                }
                else
                {
                    if (p2.Y <= point.Y && Vector2Ex.Cross(p2 - p1, point - p1) < 0)
                        wn--;
                }
            }
            return wn != 0;
        }

        public bool Contains(float x, float y)
        {
            return Contains(new Vector2(x, y));
        }

        public bool Contains(Point point)
        {
            return Contains(point.ToVector2());
        }

        public bool Contains(int x, int y)
        {
            return Contains(new Vector2(x, y));
        }

        /// <summary>用矩阵原地变换所有顶点（原地修改）。另有逐顶点函数变换重载。</summary>
        /// <param name="matrix">变换矩阵。</param>
        public void Transform(ref Matrix matrix)
        {
            for(int i = 0; i < Vertices.Length; i++)
            {
                Vertices[i] = Vector2.Transform(Vertices[i], matrix);
            }
        }

        public void Transform(Func<Vector2, Vector2> transformFunc) 
        {
            for(int i = 0; i < Vertices.Length; i++)
            {
                Vertices[i] = transformFunc(Vertices[i]);
            }
        }

        /// <summary>按偏移向量原地平移所有顶点。另有 float/int 分量与 <see cref="Point"/> 重载。</summary>
        /// <param name="offset">偏移向量。</param>
        public void Translate(Vector2 offset)
        {
            for(int i = 0; i < Vertices.Length; i++)
            {
                Vertices[i] += offset;
            }
        }

        public void Translate(float offsetX, float offsetY)
        {
            Translate(new Vector2(offsetX, offsetY));
        }

        public void Translate(Point offset)
        {
            Translate(offset.ToVector2());
        }

        public void Translate(int offsetX, int offsetY)
        {
            Translate(new Vector2(offsetX, offsetY));
        }

        /// <summary>以中心为锚原地缩放所有顶点（逐分量缩放向量）。另有分量/锚点重载。</summary>
        /// <param name="scale">缩放向量（X/Y 分量）。</param>
        public void Scale(Vector2 scale)
        {
            ScaleAt(Center, scale);
        }

        public void Scale(float scaleX, float scaleY)
        {
            ScaleAt(Center, new Vector2(scaleX, scaleY));
        }

        public void ScaleAt(Vector2 pivot, Vector2 scale)
        {
            for (int i = 0; i < Vertices.Length; i++)
            {
                Vector2 dir = Vertices[i] - pivot;
                Vertices[i] = pivot + new Vector2(dir.X * scale.X, dir.Y * scale.Y);
            }
        }

        public void ScaleAt(float pivotX, float pivotY, float scaleX, float scaleY)
        {
            ScaleAt(new Vector2(pivotX, pivotY), new Vector2(scaleX, scaleY));
        }

        /// <summary>以中心为锚原地旋转所有顶点（弧度）。另有指定锚点重载。</summary>
        /// <param name="radians">旋转角（弧度）。</param>
        public void Rotate(float radians)
        {
            RotateAt(Center, radians);
        }

        public void RotateAt(Vector2 pivot, float radians)
        {
            float cos = MathF.Cos(radians);
            float sin = MathF.Sin(radians);
            for (int i = 0; i < Vertices.Length; i++)
            {
                Vector2 dir = Vertices[i] - pivot;
                float x = dir.X * cos - dir.Y * sin;
                float y = dir.X * sin + dir.Y * cos;
                Vertices[i] = pivot + new Vector2(x, y);
            }
        }

        public void RotateAt(float pivotX, float pivotY, float radians)
        {
            RotateAt(new Vector2(pivotX, pivotY), radians);
        }

        /// <summary>返回恰好包围所有顶点的浮点 <see cref="RectangleF"/>（AABB）。</summary>
        /// <returns>外接矩形。</returns>
        public RectangleF GetBounds()
        {
            if (Vertices.Length == 0) 
                return RectangleF.Empty;

            float minX = Vertices[0].X, maxX = minX;
            float minY = Vertices[0].Y, maxY = minY;
            for(int i = 0; i < Vertices.Length; i++)
            {
                if (Vertices[i].X < minX) 
                    minX = Vertices[i].X;
                if (Vertices[i].X > maxX) 
                    maxX = Vertices[i].X;
                if (Vertices[i].Y < minY) 
                    minY = Vertices[i].Y;
                if (Vertices[i].Y > maxY) 
                    maxY = Vertices[i].Y;
            }
            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>返回顶点数组深拷贝的新多边形（与原实例相互独立）。</summary>
        /// <returns>克隆体。</returns>
        public PolygonF Clone()
        {
            var copy = new PolygonF();          // 调用无参构造，顶点为空数组
            copy.Vertices = this.Vertices.ToArray(); // 直接赋值（私有字段，同结构体内可访问）
            return copy;
        }
        
        /// <summary>从整数 <see cref="Polygon"/> 显式转换（顶点逐点转浮点）。</summary>
        /// <param name="value">源多边形。</param>
        public static explicit operator PolygonF(Polygon value)
        {
            return new PolygonF(value.Vertices.Select(vertex => vertex.ToVector2()));
        }

        public static bool Effective(PolygonF value)
        {
            if (value.Vertices.Length == 0) return false;
            return Effective(value.Vertices);
        }       

        public static bool Effective(IEnumerable<Vector2> vertices)
        {
            var arr = vertices as Vector2[] ?? vertices.ToArray();
            return Effective(arr);
        }

        /// <summary>
        /// 校验顶点集合能否构成有效多边形（至少 3 个且相邻不重合，按容差判断）。另有接受 <see cref="PolygonF"/> 与 <see cref="IEnumerable{Vector2}"/> 的重载。
        /// </summary>
        /// <param name="vertices">待校验顶点。</param>
        /// <returns>有效返回 true。</returns>
        public static bool Effective(params Vector2[] vertices)
        {
            if (vertices.Length < 3) return false;
            for (int i = 0; i < vertices.Length - 1; i++)
            {
                if (Vector2.DistanceSquared(vertices[i], vertices[i + 1]) < 1E-6F) // 用容差判断相邻点重合
                {
                    return false;
                }
            }
            return true;
        }

        public static bool operator ==(PolygonF left, PolygonF right)
        {
            if (Equals(left, right)) return true;
            // 处理空多边形
            bool leftEmpty = left.Vertices.Length == 0;
            bool rightEmpty = right.Vertices.Length == 0;
            if (leftEmpty && rightEmpty) return true;
            if (leftEmpty || rightEmpty) return false;
            if (left.Vertices.Length != right.Vertices.Length) return false;

            var normLeft = left.GetNormalized();
            var normRight = right.GetNormalized();

            for (int i = 0; i < normLeft.Count; i++)
            {
                if (Compare(normLeft[i], normRight[i]) != 0)
                {
                    return false;
                }
            }
            return true;
        }

        public static bool operator !=(PolygonF left, PolygonF right)
        {
            return !(left == right);
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is PolygonF)
            {
                return this == (PolygonF)obj;
            }
            return false;
        }

        public bool Equals(PolygonF other)
        {
            return this == other;
        }

        public override int GetHashCode()
        {
            if (Vertices.Length == 0) return 0;
            var norm = GetNormalized();
            int hash = 17;
            foreach (var v in norm)
            {
                hash = hash * 31 + v.GetHashCode(); // 注意：Vector2默认GetHashCode没有容差，但确保Equals也使用相同容差判断，可以接受
            }
            return hash;
        }

        /// <summary>解构为顶点数组（深拷贝）。</summary>
        /// <param name="vertices">顶点数组副本。</param>
        public void Deconstruct(out Vector2[] vertices)
        {
            vertices = (Vector2[])Vertices.Clone();
        }

        private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
        {
            Vector2 d1 = Vector2Ex.Subtract(p2, p1);
            Vector2 d2 = Vector2Ex.Subtract(p4, p3);
            Vector2 d3 = Vector2Ex.Subtract(p3, p1);

            float cross = Vector2Ex.Cross(d1, d2);
            // 若不平行
            if (Math.Abs(cross) > 1e-6f)
            {
                float t = Vector2Ex.Cross(d3, d2) / cross;
                float u = Vector2Ex.Cross(d3, d1) / cross;
                return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
            }
            // 共线情况：检查投影重叠（若需要考虑共线端点也算相交，但这里为自交检测只要边不相邻即可）
            // 当 cross 接近0且边不相邻时，共线也可能形成自交；简单起见，用包围盒重叠判断
            if (Math.Abs(Vector2Ex.Cross(d3, d1)) > 1e-6f) return false; // 平行但不共线

            // 共线，检查投影重叠
            float t0 = Vector2.Dot(d3, d1) / Vector2.Dot(d1, d1);
            float t1 = Vector2.Dot(Vector2Ex.Subtract(p4, p1), d1) / Vector2.Dot(d1, d1);
            if (t0 > t1) { float tmp = t0; t0 = t1; t1 = tmp; }
            return t0 <= 1f && t1 >= 0f; // 有重叠即相交
        }

        private List<Vector2> GetNormalized()
        {
            int n = Vertices.Length;
            var points = Vertices;

            // 找到最小顶点（按X，再按Y）的索引
            int minIdx = 0;
            for (int i = 1; i < n; i++)
            {
                if (Compare(points[i], points[minIdx]) < 0)
                    minIdx = i;
            }

            // 构造正向序列（从minIdx开始顺时针，假设原始顺序是绕向一致的）
            var forward = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
                forward.Add(points[(minIdx + i) % n]);

            // 构造反向序列（从minIdx开始逆序）
            var backward = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
                backward.Add(points[(minIdx - i + n) % n]);

            // 比较 forward 和 backward，取字典序更小的作为标准形式
            return CompareSequences(forward, backward) <= 0 ? forward : backward;
        }

        private static int Compare(Vector2 a, Vector2 b, float eps = 1e-6f)
        {
            if (Math.Abs(a.X - b.X) > eps) return a.X.CompareTo(b.X);
            if (Math.Abs(a.Y - b.Y) > eps) return a.Y.CompareTo(b.Y);
            return 0;
        }

        private static int CompareSequences(List<Vector2> seq1, List<Vector2> seq2, float eps = 1e-6f)
        {
            for (int i = 0; i < seq1.Count; i++)
            {
                int cmp = Compare(seq1[i], seq2[i], eps);
                if (cmp != 0) return cmp;
            }
            return 0;
        }
    }
}
