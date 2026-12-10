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
    /// 整数椭圆（中心 + 两半轴）。提供边界框（<see cref="GetBounds"/>）、几何属性（长轴/短轴/焦距/离心率/焦点/顶点）、
    /// 相交（<see cref="Intersects"/>）、包含（<see cref="Contains"/>）、偏移（<see cref="Offset"/>）、缩放（<see cref="Scale"/>）
    /// 与到点的距离（<see cref="DistanceTo"/>）。圆是其特例（<see cref="IsCircle"/>）。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct Ellipse : IEquatable<Ellipse>
    {
        /// <summary>空椭圆单例（中心半轴均为 0）。</summary>
        public static readonly Ellipse Empty;

        /// <summary>中心 X 坐标。</summary>
        [DataMember]
        public int X;

        /// <summary>中心 Y 坐标。</summary>
        [DataMember]
        public int Y;

        /// <summary>X 方向半轴长。</summary>
        [DataMember]
        public int RadiusX;

        /// <summary>Y 方向半轴长。</summary>
        [DataMember]
        public int RadiusY;

        /// <summary>宽度（= RadiusX × 2）。</summary>
        public int Width => RadiusX * 2;

        /// <summary>高度（= RadiusY × 2）。</summary>
        public int Height => RadiusY * 2;

        /// <summary>最左 X（= X − RadiusX）。</summary>
        public int Left => X - RadiusX;

        /// <summary>最右 X（= X + RadiusX）。</summary>
        public int Right => X + RadiusX;

        /// <summary>最上 Y（= Y − RadiusY）。</summary>
        public int Top => Y - RadiusY;

        /// <summary>最下 Y（= Y + RadiusY）。</summary>
        public int Bottom => Y + RadiusY;

        /// <summary>长轴长度（= max(RadiusX, RadiusY) 的两倍……此处取半轴较大者，详见实现）。</summary>
        public int MajorAxis => (int)MathF.Max(RadiusX, RadiusY);

        /// <summary>短轴长度（= min(RadiusX, RadiusY)）。</summary>
        public int MinorAxis => (int)MathF.Min(RadiusX, RadiusY);

        /// <summary>焦距 c（满足 c² = |a² − b²|，a/b 为半轴；退化为圆时为 0）。</summary>
        public int FocalLength
        {
            get
            {
                float diff = MajorAxis * MajorAxis - MinorAxis * MinorAxis;
                return diff > 0 ? (int)MathF.Sqrt(diff) : 0;
            }
        }

        /// <summary>离心率 e = c / a（0 为圆，趋近 1 为极扁）。</summary>
        public float Eccentricity => (float)FocalLength / MajorAxis;

        /// <summary>正焦点位置（长轴沿 X 时在 X+FocalLength，沿 Y 时在 Y+FocalLength，否则为圆心）。</summary>
        public Point PositiveFocus
        {
            get
            {
                if (RadiusX > RadiusY)
                {
                    return new Point(X + FocalLength, Y);
                }
                else if (RadiusY > RadiusX)
                {
                    return new Point(X, Y + FocalLength);
                }
                return Center;
            }
        }

        /// <summary>负焦点位置（与 <see cref="PositiveFocus"/> 关于中心对称）。</summary>
        public Point NegativeFocus
        {
            get
            {
                if (RadiusX > RadiusY)
                {
                    return new Point(X - FocalLength, Y);
                }
                else if (RadiusY > RadiusX)
                {
                    return new Point(X, Y - FocalLength);
                }
                return Center;
            }
        }

        /// <summary>四个轴顶点（右/左/上/下）。</summary>
        public Point[] Vertices
        {
            get
            {
                return new Point[]
                {
                    new Point(X + RadiusX, Y),     // 右顶点
                    new Point(X - RadiusX, Y),     // 左顶点
                    new Point(X, Y + RadiusY),     // 上顶点
                    new Point(X, Y - RadiusY)      // 下顶点
                };
            }
        }

        /// <summary>中心位置。</summary>
        public Point Location
        {
            get
            {
                return new Point(X, Y);
            }
            set
            {
                X = value.X;
                Y = value.Y;
            }
        }

        /// <summary>中心。</summary>
        public Point Center => new Point(X, Y);

        /// <summary>是否为圆（两半轴相等）。</summary>
        public bool IsCircle => RadiusX == RadiusY;

        static Ellipse()
        {
            Empty = new Ellipse();
        }

        /// <summary>用中心坐标与两半轴构造。</summary>
        /// <param name="x">中心 X。</param>
        /// <param name="y">中心 Y。</param>
        /// <param name="radiusX">X 半轴。</param>
        /// <param name="radiusY">Y 半轴。</param>
        public Ellipse(int x, int y, int radiusX, int radiusY)
        {
            X = x;
            Y = y;
            RadiusX = radiusX;
            RadiusY = radiusY;
        }

        /// <summary>用中心点（<see cref="Point"/>）与两半轴构造。</summary>
        /// <param name="center">中心。</param>
        /// <param name="radiusX">X 半轴。</param>
        /// <param name="radiusY">Y 半轴。</param>
        public Ellipse(Point center, int radiusX, int radiusY)
        {
            X = center.X;
            Y = center.Y;
            RadiusX = radiusX;
            RadiusY = radiusY;
        }

        /// <summary>用中心点（<see cref="Point"/>）与轴长度点（X/Y 即两半轴）构造。</summary>
        /// <param name="center">中心。</param>
        /// <param name="axisLength">轴长度点（X/Y 分量分别作为 RadiusX/RadiusY）。</param>
        public Ellipse(Point center, Point axisLength)
        {
            X = center.X;
            Y = center.Y;
            RadiusX = axisLength.X;
            RadiusY = axisLength.Y;
        }

        internal string DebugDisplayString => X + " " + Y + " " + RadiusX + " " + RadiusY;

        /// <summary>
        /// 判断两椭圆是否相交。先用边界框快速排除，再对多边形近似做相交测试并校验互含/顶点包含。另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">另一椭圆。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(Ellipse value)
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

        public void Intersects(ref Ellipse value, out bool result)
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
        /// 判断点是否落在椭圆内（标准方程 x²/a² + y²/b² ≤ 1，含边界）。另有整数分量、<see cref="Vector2"/> 及 <c>ref/out</c> 重载。
        /// 注：内部以整数除法近似实现。
        /// </summary>
        /// <param name="value">待测点。</param>
        /// <returns>在内返回 true。</returns>
        public bool Contains(Point value)
        {
            int x = value.X;
            int y = value.Y;
            int dX = x - X;
            int dY = y - Y;

            int dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
            if (dir <= 1f)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref Point value, out bool result)
        {
            int x = value.X;
            int y = value.Y;
            int dX = x - X;
            int dY = y - Y;

            int dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
            result = dir <= 1f;
        }

        public bool Contains(int x, int y)
        {
            int dX = x - X;
            int dY = y - Y;

            int dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
            if (dir <= 1f)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref int x, ref int y, out bool result)
        {
            int dX = x - X;
            int dY = y - Y;

            int dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
            result = dir <= 1f;
        }

        public bool Contains(Vector2 value)
        {
            float x = value.X;
            float y = value.Y;

            float dX = x - X;
            float dY = y - Y;

            float dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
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

            float dX = x - X;
            float dY = y - Y;

            float dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
            result = dir <= 1f;
        }

        public bool Contains(float x, float y)
        {
            float dX = x - X;
            float dY = y - Y;

            float dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
            if (dir <= 1f)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref float x, ref float y, out bool result)
        {
            float dX = x - X;
            float dY = y - Y;

            float dir = dX * dX / (RadiusX * RadiusX) + dY * dY / (RadiusY * RadiusY);
            result = dir <= 1f;
        }

        /// <summary>
        /// 按偏移量平移椭圆中心（不改变半轴）。另有 <see cref="Point"/>、<see cref="Vector2"/>、浮点分量重载。
        /// </summary>
        /// <param name="offsetX">X 方向偏移。</param>
        /// <param name="offsetY">Y 方向偏移。</param>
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

        public void Offset(float offsetX, float offsetY)
        {
            X += (int)offsetX;
            Y += (int)offsetY;
        }

        public void Offset(Vector2 amount)
        {
            X += (int)amount.X;
            Y += (int)amount.Y;
        }

        /// <summary>
        /// 按 (scaleX, scaleY) 分别缩放两半轴（原地修改）。另有单因子 / <see cref="Point"/> / <see cref="Vector2"/> / 浮点重载。
        /// </summary>
        /// <param name="scaleX">X 半轴缩放因子。</param>
        /// <param name="scaleY">Y 半轴缩放因子。</param>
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

        public void Scale(float scaleX, float scaleY)
        {
            RadiusX = (int)(RadiusX * scaleX);
            RadiusY = (int)(RadiusY * scaleY);
        }

        public void Scale(float scale)
        {
            RadiusX = (int)(RadiusX * scale);
            RadiusY = (int)(RadiusY * scale);
        }

        public void Scale(Vector2 amount)
        {
            RadiusX = (int)(RadiusX * amount.X);
            RadiusY = (int)(RadiusY * amount.Y);
        }

        /// <summary>
        /// 返回中心到指定点的最近距离（圆退化时用 |dist−a|，否则牛顿迭代求最近点）。另有 <see cref="Point"/>、<see cref="Vector2"/> 及
        /// 带符号 <see cref="DistanceToSigned"/> 重载（椭圆内为负、外为正）。
        /// </summary>
        /// <param name="x">目标点 X。</param>
        /// <param name="y">目标点 Y。</param>
        /// <returns>距离（≥0）。</returns>
        public int DistanceTo(int x, int y)
        {
            int dX = x - Center.X;
            int dY = y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return (int)MathF.Abs(dist);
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
            return (int)dist;
        }

        public int DistanceTo(Point value)
        {
            int dX = value.X - Center.X;
            int dY = value.Y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return (int)MathF.Abs(dist);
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
            return (int)dist;
        }

        public int DistanceTo(float x, float y)
        {
            int dX = (int)x - Center.X;
            int dY = (int)y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return (int)MathF.Abs(dist);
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
            return (int)dist;
        }

        public int DistanceTo(Vector2 value)
        {
            int dX = (int)value.X - Center.X;
            int dY = (int)value.Y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
            float dist;
            if (MathF.Abs(a - b) < 1E-12F)
            {
                dist = MathFEx.Hypot(dX, dY) - a;
                return (int)MathF.Abs(dist);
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
            return (int)dist;
        }

        public int DistanceToSigned(int x, int y)
        {
            int dX = x - Center.X;
            int dY = y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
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
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -(int)dist : (int)dist;
        }

        public int DistanceToSigned(Point value)
        {
            int dX = value.X - Center.X;
            int dY = value.Y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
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
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -(int)dist : (int)dist;
        }

        public int DistanceToSigned(float x, float y)
        {
            int dX = (int)x - Center.X;
            int dY = (int)y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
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
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -(int)dist : (int)dist;
        }

        public int DistanceToSigned(Vector2 value)
        {
            int dX = (int)value.X - Center.X;
            int dY = (int)value.Y - Center.Y;
            int a = MajorAxis;
            int b = MinorAxis;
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
            return (dX * dX) / (a * a) + (dY * dY) / (b * b) < 1 ? -(int)dist : (int)dist;
        }

        /// <summary>返回恰好包围本椭圆的整数 <see cref="Rectangle"/>（AABB）。</summary>
        /// <returns>外接矩形。</returns>
        public Rectangle GetBounds()
        {
            return new Rectangle(X - RadiusX, Y - RadiusY, Width, Height);
        }

        /// <summary>将椭圆按指定段数离散为多边形近似（用于相交/包含测试）。</summary>
        /// <param name="segments">边数（采样点数量）。</param>
        /// <returns>近似多边形。</returns>
        public Polygon ToPolygon(int segments)
        {
            var points = new List<Point>(segments);
            int step = (int)(2.0f * MathF.PI / segments);
            for (int i = 0; i < segments; i++)
            {
                int angle = i * step;
                int px = (int)(X + RadiusX * MathF.Cos(angle));
                int py = (int)(Y + RadiusY * MathF.Sin(angle));
                points.Add(new Point(px, py));
            }
            return new Polygon(points.ToArray());
        }

        public static bool operator ==(Ellipse left, Ellipse right)
        {
            if (left.X == right.X && left.Y == right.Y && left.RadiusX == right.RadiusX)
            {
                return left.RadiusY == right.RadiusY;
            }
            return false;
        }

        public static bool operator !=(Ellipse left, Ellipse right)
        {
            return !(left == right);
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is Ellipse)
            {
                return this == (Ellipse)obj;
            }
            return false;
        }

        public bool Equals(Ellipse other)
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
        public void Deconstruct(out int x, out int y, out int radiusX, out int radiusY)
        {
            x = X;
            y = Y;
            radiusX = RadiusX;
            radiusY = RadiusY;
        }
    }
}
