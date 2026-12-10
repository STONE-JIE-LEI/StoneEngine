using Microsoft.Xna.Framework;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Point = Microsoft.Xna.Framework.Point;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// 整数圆（圆心 + 半径）。提供边界框（<see cref="GetBounds"/>）、相交（<see cref="Intersects"/>）、
    /// 包含（<see cref="Contains"/>）、膨胀（<see cref="Inflate"/>）、偏移（<see cref="Offset"/>）、缩放（<see cref="Scale"/>）
    /// 与到点的距离（<see cref="DistanceTo"/>）等几何运算。可作为 2D 圆形碰撞体 / 触发区使用。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct Circle : IEquatable<Circle>
    {
        /// <summary>空圆单例（圆心半径均为 0）。</summary>
        public static readonly Circle Empty;

        /// <summary>圆心 X 坐标。</summary>
        [DataMember]
        public int X;

        /// <summary>圆心 Y 坐标。</summary>
        [DataMember]
        public int Y;

        /// <summary>半径（非负，整数）。</summary>
        [DataMember]
        public int Radius;

        /// <summary>直径（= 半径 × 2）。</summary>
        public int Diameter => Radius * 2;

        /// <summary>最左 X 坐标（= X − Radius）。</summary>
        public int Left => X - Radius;

        /// <summary>最右 X 坐标（= X + Radius）。</summary>
        public int Right => X + Radius;

        /// <summary>最上 Y 坐标（= Y − Radius）。</summary>
        public int Top => Y - Radius;

        /// <summary>最下 Y 坐标（= Y + Radius）。</summary>
        public int Bottom => Y + Radius;

        /// <summary>圆心位置。</summary>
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

        /// <summary>圆心（与 <see cref="Location"/> 相同）。</summary>
        public Point Center => new Point(X, Y);

        internal string DebugDisplayString => X + " " + Y + " " + Radius;

        static Circle()
        {
            Empty = new Circle();
        }

        /// <summary>用圆心坐标与半径构造。</summary>
        /// <param name="x">圆心 X。</param>
        /// <param name="y">圆心 Y。</param>
        /// <param name="radius">半径。</param>
        public Circle(int x, int y, int radius)
        {
            X = x;
            Y = y;
            Radius = radius;
        }

        /// <summary>用圆心点与半径构造。</summary>
        /// <param name="center">圆心。</param>
        /// <param name="radius">半径。</param>
        public Circle(Point center, int radius)
        {
            X = center.X;
            Y = center.Y;
            Radius = radius;
        }

        public static bool operator ==(Circle left, Circle right)
        {
            if (left.X == right.X && left.Y == right.Y)
            {
                return left.Radius == right.Radius;
            }

            return false;
        }

        public static bool operator !=(Circle left, Circle right)
        {
            return !(left == right);
        }

        /// <summary>
        /// 判断两圆是否相交（圆心距介于 |r1−r2| 与 r1+r2 之间）。另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">另一圆。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(Circle value)
        {
            var (dSq, sumRSq, diffRSq) = GetSquaredDistances(this, value);
            return dSq < sumRSq && dSq > diffRSq; // 圆心距介于 |r1 - r2| 和 r1 + r2 之间
        }

        public void Intersects(ref Circle value, out bool result)
        {
            var (dSq, sumRSq, diffRSq) = GetSquaredDistances(this, value);
            result = dSq < sumRSq && dSq > diffRSq;
        }

        /// <summary>
        /// 判断 <paramref name="value"/> 是否完全被本圆包含（圆心距 &lt; |R−r|，或同心且本圆更大）。另有 <c>ref</c> 重载。
        /// </summary>
        /// <param name="value">另一圆。</param>
        /// <returns>被包含返回 true。</returns>
        public bool Contains(Circle value)
        {
            var (dSq, _, diffRSq) = GetSquaredDistances(this, value);
            return dSq < diffRSq || (dSq == 0 && Radius > value.Radius); // 内含或同心且半径大
        }

        public void Contains(ref Circle value, ref bool result)
        {
            var (dSq, _, diffRSq) = GetSquaredDistances(this, value);
            result = dSq < diffRSq || (dSq == 0 && Radius > value.Radius);
        }

        public bool Contains(Point value)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            int pX = value.X;
            int pY = value.Y;
            int dx = pX - cX;
            int dy = pY - cY;
            int dir = dx * dx + dy * dy;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref Point value, out bool result)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            int pX = value.X;
            int pY = value.Y;
            int dx = pX - cX;
            int dy = pY - cY;
            int dir = dx * dx + dy * dy;
            result = dir <= r * r;
        }

        public bool Contains(int x, int y)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            int pX = x;
            int pY = y;
            int dx = pX - cX;
            int dy = pY - cY;
            int dir = dx * dx + dy * dy;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref int x, ref int y, out bool result)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            int pX = x;
            int pY = y;
            int dx = pX - cX;
            int dy = pY - cY;
            int dir = (int)(dx * dx + dy * dy);
            result = dir <= r * r;
        }

        public bool Contains(Vector2 value)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            float pX = value.X;
            float pY = value.Y;
            float dx = pX - cX;
            float dy = pY - cY;
            float dir = dx * dx + dy * dy;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref Vector2 value, out bool result)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            float pX = value.X;
            float pY = value.Y;
            float dx = pX - cX;
            float dy = pY - cY;
            float dir = dx * dx + dy * dy;
            result = dir <= r * r;
        }

        public bool Contains(float x, float y)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            float pX = x;
            float pY = y;
            float dx = pX - cX;
            float dy = pY - cY;
            float dir = dx * dx + dy * dy;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref float x, ref float y, out bool result)
        {
            int cX = Center.X;
            int cY = Center.Y;
            int r = Radius;
            float pX = x;
            float pY = y;
            float dx = pX - cX;
            float dy = pY - cY;
            float dir = dx * dx + dy * dy;
            result = dir <= r * r;
        }

        private static (long dSq, long sumRSq, long diffRSq) GetSquaredDistances(Circle a, Circle b)
        {
            int dx = a.X - b.X;
            int dy = a.Y - b.Y;
            long dSq = (long)dx * dx + (long)dy * dy;
            long sumR = a.Radius + b.Radius;
            long diffR = Math.Abs(a.Radius - b.Radius); // 绝对值，便于内含判断
            return (dSq, sumR * sumR, diffR * diffR);
        }

        /// <summary>
        /// 按增量改变半径（膨胀/收缩）。另有 (deltaX, deltaY, deltaRadius) 与整数分量重载。
        /// </summary>
        /// <param name="deltaRadius">半径增量（可为负）。</param>
        public void Inflate(float deltaRadius)
        {
            Radius += (int)deltaRadius;
        }

        public void Inflate(int deltaRadius)
        {
            Radius += (int)deltaRadius;
        }

        public void Inflate(float deltaX, float deltaY, float deltaRadius)
        {
            X += (int)deltaX;
            Y += (int)deltaY;
            Radius += (int)deltaRadius;
        }

        public void Inflate(int deltaX, int deltaY, int deltaRadius)
        {
            X += deltaX;
            Y += deltaY;
            Radius += deltaRadius;
        }

        /// <summary>
        /// 按向量平移圆心（分量取整）。另有 float / <see cref="Point"/> / 整数分量重载。
        /// </summary>
        /// <param name="amount">偏移向量。</param>
        public void Offset(Vector2 amount)
        {
            X += (int)amount.X;
            Y += (int)amount.Y;
        }

        public void Offset(float offsetX, float offsetY)
        {
            X += (int)offsetX;
            Y += (int)offsetY;
        }

        public void Offset(Point amount)
        {
            X += amount.X;
            Y += amount.Y;
        }

        public void Offset(int offsetX, int offsetY)
        {
            X += offsetX;
            Y += offsetY;
        }

        /// <summary>
        /// 按整数因子等比缩放半径。另有 float 重载。
        /// </summary>
        /// <param name="scale">缩放因子。</param>
        public void Scale(int scale)
        {
            Radius = Radius * scale;
        }

        public void Scale(float scale)
        {
            Radius = (int)(Radius * scale);
        }

        /// <summary>
        /// 返回圆心到指定点的最近距离（点到圆边缘的距离，圆内为 0）。另有 <see cref="Vector2"/>、整数分量及平方距离重载。
        /// </summary>
        /// <param name="value">目标点。</param>
        /// <returns>距离（≥0）。</returns>
        public int DistanceTo(Point value)
        {
            int dX = X - value.X;
            int dY = Y - value.Y;
            return (int)MathF.Sqrt(dX * dX + dY * dY);
        }

        public int DistanceTo(int x, int y)
        {
            int dX = x;
            int dY = y;
            return (int)MathF.Sqrt(dX * dX + dY * dY);
        }

        public int DistanceTo(Vector2 value)
        {
            float dX = X - value.X;
            float dY = Y - value.Y;
            return (int)MathF.Sqrt(dX * dX + dY * dY);
        }

        public int DistanceTo(float x, float y)
        {
            float dX = X - x;
            float dY = Y - y;
            return (int)MathF.Sqrt(dX * dX + dY * dY);
        }

        public int DistanceToSquared(Point value)
        {
            int dX = X - value.X;
            int dY = Y - value.Y;
            return dX * dX + dY * dY;
        }

        public int DistanceToSquared(int x, int y)
        {
            int dX = x;
            int dY = y;
            return dX * dX + dY * dY;
        }

        public int DistanceToSquared(Vector2 value)
        {
            float dX = X - value.X;
            float dY = Y - value.Y;
            return (int)(dX * dX + dY * dY);
        }

        public int DistanceToSquared(float x, float y)
        {
            float dX = X - x;
            float dY = Y - y;
            return (int)(dX * dX + dY * dY);
        }

        /// <summary>返回恰好包围本圆的整数 <see cref="Rectangle"/>（AABB）。</summary>
        /// <returns>外接矩形。</returns>
        public Rectangle GetBounds()
        {
            return new Rectangle(X - Radius, Y - Radius, Diameter, Diameter);
        }

        /// <summary>转换为等半径的 <see cref="Ellipse"/>（圆是椭圆的特例）。</summary>
        /// <returns>对应椭圆。</returns>
        public Ellipse ToEllipse()
        {
            return new Ellipse(X, Y, Radius, Radius);
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is Circle)
            {
                return this == (Circle)obj;
            }

            return false;
        }

        public bool Equals(Circle other)
        {
            return this == other;
        }

        public override int GetHashCode()
        {
            return ((17 * 23 + X.GetHashCode()) * 23 + Y.GetHashCode()) * 23 + Radius.GetHashCode();
        }

        /// <summary>解构为 (x, y, radius)。</summary>
        /// <param name="x">圆心 X。</param>
        /// <param name="y">圆心 Y。</param>
        /// <param name="radius">半径。</param>
        public void Deconstruct(out int x, out int y, out int radius)
        {
            x = X;
            y = Y;
            radius = Radius;
        }
    }
}
