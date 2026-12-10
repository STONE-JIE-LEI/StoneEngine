using Microsoft.Xna.Framework;
using StoneEngine.Utils;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Point = Microsoft.Xna.Framework.Point;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// 浮点椭圆（中心 + 两半轴），<see cref="Ellipse"/> 的浮点精度版本。几何属性与运算与
    /// <see cref="Ellipse"/> 一致（相交 / 包含 / 偏移 / 缩放 / 距离），并提供到 <see cref="PolygonF"/> 的离散化。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct EllipseF : IEquatable<EllipseF>
    {
        /// <summary>空椭圆单例（中心半轴均为 0）。</summary>
        public static readonly EllipseF Empty;

        /// <summary>中心 X 坐标。</summary>
        [DataMember]
        public float X;

        /// <summary>中心 Y 坐标。</summary>
        [DataMember]
        public float Y;

        /// <summary>X 方向半轴长。</summary>
        [DataMember]
        public float RadiusX;

        /// <summary>Y 方向半轴长。</summary>
        [DataMember]
        public float RadiusY;

        /// <summary>宽度（= RadiusX × 2）。</summary>
        public float Width => RadiusX * 2;

        /// <summary>高度（= RadiusY × 2）。</summary>
        public float Height => RadiusY * 2;

        /// <summary>最左 X（= X − RadiusX）。</summary>
        public float Left => X - RadiusX;

        /// <summary>最右 X（= X + RadiusX）。</summary>
        public float Right => X + RadiusX;

        /// <summary>最上 Y（= Y − RadiusY）。</summary>
        public float Top => Y - RadiusY;

        /// <summary>最下 Y（= Y + RadiusY）。</summary>
        public float Bottom => Y + RadiusY;

        /// <summary>长轴长度（= max(RadiusX, RadiusY)）。</summary>
        public float MajorAxis => MathF.Max(RadiusX, RadiusY);

        /// <summary>短轴长度（= min(RadiusX, RadiusY)）。</summary>
        public float MinorAxis => MathF.Min(RadiusX, RadiusY);

        /// <summary>焦距 c（满足 c² = |a² − b²|，a/b 为半轴；退化为圆时为 0）。</summary>
        public float FocalLength
        {
            get
            {
                float diff = MajorAxis * MajorAxis - MinorAxis * MinorAxis;
                return diff > 0 ? MathF.Sqrt(diff) : 0;
            }
        }

        /// <summary>离心率 e = c / a（0 为圆，趋近 1 为极扁）。</summary>
        public float Eccentricity => FocalLength / MajorAxis;

        /// <summary>正焦点位置（长轴沿 X 时在 X+FocalLength，沿 Y 时在 Y+FocalLength，否则为圆心）。</summary>
        public Vector2 PositiveFocus
        {
            get
            {
                if (RadiusX > RadiusY)
                {
                    return new Vector2(X + FocalLength, Y);
                }
                else if (RadiusY > RadiusX)
                {
                    return new Vector2(X, Y + FocalLength);
                }
                return Center;
            }
        }

        /// <summary>负焦点位置（与 <see cref="PositiveFocus"/> 关于中心对称）。</summary>
        public Vector2 NegativeFocus
        {
            get
            {
                if (RadiusX > RadiusY)
                {
                    return new Vector2(X - FocalLength, Y);
                }
                else if (RadiusY > RadiusX)
                {
                    return new Vector2(X, Y - FocalLength);
                }
                return Center;
            }
        }

        /// <summary>四个轴顶点（右/左/上/下）。</summary>
        public Vector2[] Vertices
        {
            get
            {
                return new Vector2[]
                {
                    new Vector2(X + RadiusX, Y),     // 右顶点
                    new Vector2(X - RadiusX, Y),     // 左顶点
                    new Vector2(X, Y + RadiusY),     // 上顶点
                    new Vector2(X, Y - RadiusY)      // 下顶点
                };
            }
        }

        /// <summary>中心位置（拼写历史遗留成员，等价于 <see cref="Center"/>，建议改用 <see cref="Center"/>）。</summary>
        public Vector2 Loaction
        {
            get
            {
                return new Vector2(X, Y);
            }
            set
            {
                X = value.X;
                Y = value.Y;
            }
        }

        /// <summary>中心。</summary>
        public Vector2 Center => new Vector2(X, Y);

        /// <summary>是否为圆（两半轴相等）。</summary>
        public bool IsCircle => RadiusX == RadiusY;

        static EllipseF()
        {
            Empty = new EllipseF();
        }

        /// <summary>用中心坐标与两半轴构造。</summary>
        /// <param name="x">中心 X。</param>
        /// <param name="y">中心 Y。</param>
        /// <param name="radiusX">X 半轴。</param>
        /// <param name="radiusY">Y 半轴。</param>
        public EllipseF(float x, float y, float radiusX, float radiusY)
        {
            X = x;
            Y = y;
            RadiusX = radiusX;
            RadiusY = radiusY;
        }

        /// <summary>用中心点（<see cref="Vector2"/>）与两半轴构造。</summary>
        /// <param name="center">中心。</param>
        /// <param name="radiusX">X 半轴。</param>
        /// <param name="radiusY">Y 半轴。</param>
        public EllipseF(Vector2 center, float radiusX, float radiusY)
        {
            X = center.X;
            Y = center.Y;
            RadiusX = radiusX;
            RadiusY = radiusY;
        }

        /// <summary>用中心点（<see cref="Vector2"/>）与轴长度点（X/Y 即两半轴）构造。</summary>
        /// <param name="center">中心。</param>
        /// <param name="axisLength">轴长度点（X/Y 分量分别作为 RadiusX/RadiusY）。</param>
        public EllipseF(Vector2 center, Vector2 axisLength)
        {
            X = center.X;
            Y = center.Y;
            RadiusX = axisLength.X;
            RadiusY = axisLength.Y;
        }

        internal string DebugDisplayString => X + " " + Y + " " + RadiusX + " " + RadiusY;

        /// <summary>
        /// 判断两椭圆是否相交（先边界框快速排除，再多边形近似相交 + 互含/顶点包含校验）。另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">另一椭圆。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(EllipseF value)
        {
            if (!this.GetBounds().Intersects(value.GetBounds()))
                return false;

            const int SEGMENTS = 128;
            var poly1 = this.ToPolygon(SEGMENTS);
            var poly2 = value.ToPolygon(SEGMENTS);

            if (poly1.Intersects(poly2))
                return true;
            if (this.Contains(value.X, value.Y) || value.Contains(this.X, this.Y))
                return true;
            if (Contains(poly2.Vertices[0].X, poly2.Vertices[0].Y) || value.Contains(poly1.Vertices[0].X, poly1.Vertices[0].Y))
                return true;

            return false;
        }

        public void Intersects(ref EllipseF value, out bool result)
        {
            if (!this.GetBounds().Intersects(value.GetBounds()))
            {
                result = false;
                return;
            }

            const int SEGMENTS = 128;
            var poly1 = this.ToPolygon(SEGMENTS);
            var poly2 = value.ToPolygon(SEGMENTS);

            if (poly1.Intersects(poly2))
            {
                result = true;
                return;
            }
            if (this.Contains(value.X, value.Y) || value.Contains(this.X, this.Y))
            {
                result = true;
                return;
            }
            if (Contains(poly2.Vertices[0].X, poly2.Vertices[0].Y) ||
                value.Contains(poly1.Vertices[0].X, poly1.Vertices[0].Y))
            {
                result = true;
                return;
            }

            result = false;
        }

        /// <summary>
        /// 判断点是否落在椭圆内（标准方程 x²/a² + y²/b² ≤ 1，含边界，以中心为原点）。另有整数分量、<see cref="Vector2"/> 及 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">待测点。</param>
        /// <returns>在内返回 true。</returns>
        public bool Contains(Point value)
        {
            float x = value.X;
            float y = value.Y;

            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            if (dir <= 1f)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref Point value, out bool result)
        {
            float x = value.X;
            float y = value.Y;

            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            result = dir <= 1f;
        }

        public bool Contains(int x, int y)
        {
            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            if (dir <= 1f)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref int x, ref int y, out bool result)
        {
            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            result = dir <= 1f;
        }

        public bool Contains(Vector2 value)
        {
            float x = value.X;
            float y = value.Y;

            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            if (dir <= 1f)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref Vector2 value, out bool result)
        {
            float x = value.X;
            float y = value.Y;

            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            result = dir <= 1f;
        }

        public bool Contains(float x, float y)
        {
            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            if (dir <= 1f)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref float x, ref float y, out bool result)
        {
            float dir = (x * x) / (MajorAxis * MajorAxis) + (y * y) / (MinorAxis * MinorAxis);
            result = dir <= 1f;
        }

        public void Offset(int offsetX, int offsetY)
        {
            X += offsetX;
            Y += offsetY;
        }

        public void Offset(Point amount)
        {
            X += amount.X;
            Y += amount.Y;
        }

        /// <summary>
        /// 按偏移量平移椭圆中心（不改变半轴）。另有 <see cref="Point"/>、<see cref="Vector2"/>、整数分量重载。
        /// </summary>
        /// <param name="offsetX">X 方向偏移。</param>
        /// <param name="offsetY">Y 方向偏移。</param>
        public void Offset(float offsetX, float offsetY)
        {
            X += offsetX;
            Y += offsetY;
        }

        public void Offset(Vector2 amount)
        {
            X += amount.X;
            Y += amount.Y;
        }

        public void Scale(int scaleX, int scaleY)
        {
            RadiusX *= scaleX;
            RadiusY *= scaleY;
        }

        public void Scale(int scale)
        {
            RadiusX *= scale;
            RadiusY *= scale;
        }

        public void Scale(Point amount)
        {
            RadiusX *= amount.X;
            RadiusY *= amount.Y;
        }

        /// <summary>
        /// 按 (scaleX, scaleY) 分别缩放两半轴（原地修改）。另有单因子 / <see cref="Point"/> / <see cref="Vector2"/> / 整数重载。
        /// </summary>
        /// <param name="scaleX">X 半轴缩放因子。</param>
        /// <param name="scaleY">Y 半轴缩放因子。</param>
        public void Scale(float scaleX, float scaleY)
        {
            RadiusX *= scaleX;
            RadiusY *= scaleY;
        }

        public void Scale(float scale)
        {
            RadiusX *= scale;
            RadiusY *= scale;
        }

        public void Scale(Vector2 amount)
        {
            RadiusX *= amount.X;
            RadiusY *= amount.Y;
        }

        /// <summary>
        /// 返回中心到指定点的最近距离（圆退化时用 |dist−a|，否则牛顿迭代求最近点）。另有 <see cref="Point"/>、<see cref="Vector2"/> 及
        /// 带符号 <see cref="DistanceToSigned"/> 重载（椭圆内为负、外为正）。
        /// </summary>
        /// <param name="x">目标点 X。</param>
        /// <param name="y">目标点 Y。</param>
        /// <returns>距离（≥0）。</returns>
        public float DistanceTo(int x, int y)
        {
            float dX = x - Center.X;
            float dY = y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return MathF.Abs(dist);
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return dist;
        }

        public float DistanceTo(Point value)
        {
            float dX = value.X - Center.X;
            float dY = value.Y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return MathF.Abs(dist);
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return dist;
        }

        public float DistanceTo(float x, float y)
        {
            float dX = x - Center.X;
            float dY = y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return MathF.Abs(dist);
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return dist;
        }

        public float DistanceTo(Vector2 value)
        {
            float dX = value.X - Center.X;
            float dY = value.Y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return MathF.Abs(dist);
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return dist;
        }

        public float DistanceToSigned(int x, int y)
        {
            float dX = x - Center.X;
            float dY = y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return dist;
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -dist : dist;
        }

        public float DistanceToSigned(Point value)
        {
            float dX = value.X - Center.X;
            float dY = value.Y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return dist;
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -dist : dist;
        }

        public float DistanceToSigned(float x, float y)
        {
            float dX = x - Center.X;
            float dY = y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return (int)dist;
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -dist : dist;
        }

        public float DistanceToSigned(Vector2 value)
        {
            float dX = value.X - Center.X;
            float dY = value.Y - Center.Y;
            float a = MajorAxis;
            float b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return (int)dist;
            }
            float t = MathF.Atan2(dY, dX);
            for (int i = 0; i <= 20; i++)
            {
                float cT = MathF.Cos(t);
                float sT = MathF.Sin(t);

                float g = a * dX * sT - b * dY * cT - (a * a - b * b) * sT * cT;
                float gPrime = a * dX * cT + b * dY * sT - (a * a - b * b) * (cT * cT - sT * sT);

                if (MathF.Abs(gPrime) < 1E-12F) break;
                float tNew = t - g / gPrime;
                tNew = tNew % (2 * MathF.PI);
                if (MathF.Abs(tNew - t) < 1E-12F)
                {
                    t = tNew;
                    break;
                }
                t = tNew;
            }
            float closestX = a * MathF.Cos(t);
            float closestY = b * MathF.Sin(t);
            dist = MathFEx.Hypot(dX - closestX, dY - closestY);
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -dist : dist;
        }

        /// <summary>返回恰好包围本椭圆的浮点 <see cref="RectangleF"/>（AABB）。</summary>
        /// <returns>外接矩形。</returns>
        public RectangleF GetBounds()
        {
            return new RectangleF(X - RadiusX, Y - RadiusY, Width, Height);
        }

        /// <summary>将椭圆按指定段数离散为多边形近似（用于相交/包含测试）。</summary>
        /// <param name="segments">边数（采样点数量）。</param>
        /// <returns>近似多边形。</returns>
        public PolygonF ToPolygon(int segments)
        {
            var points = new List<Vector2>(segments);
            float step = 2.0f * MathF.PI / segments;
            for (int i = 0; i < segments; i++)
            {
                float angle = i * step;
                float px = X + RadiusX * MathF.Cos(angle);
                float py = Y + RadiusY * MathF.Sin(angle);
                points.Add(new Vector2(px, py));
            }
            return new PolygonF(points.ToArray());
        }

        public static explicit operator EllipseF(Ellipse value)
        {
            return new EllipseF(value.X, value.Y, value.RadiusX, value.RadiusY);
        }

        public static bool operator ==(EllipseF left, EllipseF right)
        {
            if (left.X == right.X && left.Y == right.Y && left.RadiusX == right.RadiusX)
            {
                return left.RadiusY == right.RadiusY;
            }
            return false;
        }

        public static bool operator !=(EllipseF left, EllipseF right)
        {
            return !(left == right);
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is EllipseF)
            {
                return this == (EllipseF)obj;
            }
            return false;
        }

        public bool Equals(EllipseF other)
        {
            return this == other;
        }

        public override int GetHashCode()
        {
            return (((17 * 23 + X.GetHashCode()) * 23 + Y.GetHashCode()) * 23 + RadiusX.GetHashCode()) * 23 + RadiusY.GetHashCode();
        }

        /// <summary>解构为 (x, y, radiusX, radiusY)。</summary>
        /// <param name="x">中心 X。</param>
        /// <param name="y">中心 Y。</param>
        /// <param name="radiusX">X 半轴。</param>
        /// <param name="radiusY">Y 半轴。</param>
        public void Deconstruct(out float x, out float y, out float radiusX, out float radiusY)
        {
            x = X;
            y = Y;
            radiusX = RadiusX;
            radiusY = RadiusY;
        }
    }
}
