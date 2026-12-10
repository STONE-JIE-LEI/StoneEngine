using Microsoft.Xna.Framework;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Point = Microsoft.Xna.Framework.Point;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// 浮点圆（圆心 + 半径），<see cref="Circle"/> 的浮点精度版本。提供与 <see cref="Circle"/> 一致的
    /// 相交 / 包含 / 膨胀 / 偏移 / 缩放 / 距离运算，以及到 <see cref="EllipseF"/> 的转换。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct CircleF : IEquatable<CircleF>
    {
        /// <summary>空圆单例（圆心半径均为 0）。</summary>
        public static readonly CircleF Empty;

        /// <summary>圆心 X 坐标。</summary>
        [DataMember]
        public float X;

        /// <summary>圆心 Y 坐标。</summary>
        [DataMember]
        public float Y;

        /// <summary>半径（非负，浮点）。</summary>
        [DataMember]
        public float Radius;

        /// <summary>直径（= 半径 × 2）。</summary>
        public float Diameter => Radius * 2;

        /// <summary>最左 X 坐标（= X − Radius）。</summary>
        public float Left => X - Radius;

        /// <summary>最右 X 坐标（= X + Radius）。</summary>
        public float Right => X + Radius;

        /// <summary>最上 Y 坐标（= Y − Radius）。</summary>
        public float Top => Y - Radius;

        /// <summary>最下 Y 坐标（= Y + Radius）。</summary>
        public float Bottom => Y + Radius;

        /// <summary>圆心位置。</summary>
        public Vector2 Location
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

        /// <summary>圆心。</summary>
        public Vector2 Center => new Vector2(X, Y);

        internal string DebugDisplayString => X + " " + Y + " " + Radius;

        static CircleF()
        {
            Empty = new CircleF();
        }

        /// <summary>用圆心坐标与半径构造。</summary>
        /// <param name="x">圆心 X。</param>
        /// <param name="y">圆心 Y。</param>
        /// <param name="radius">半径。</param>
        public CircleF(float x, float y, float radius)
        {
            X = x;
            Y = y;
            Radius = radius;
        }

        /// <summary>用圆心点与半径构造。</summary>
        /// <param name="center">圆心。</param>
        /// <param name="raduis">半径。</param>
        public CircleF(Vector2 center, float raduis)
        {
            X = center.X;
            Y = center.Y;
            Radius = raduis;
        }

        public static explicit operator CircleF(Circle value)
        {
            return new CircleF(value.X, value.Y, value.Radius);
        }

        public static bool operator ==(CircleF left, CircleF right)
        {
            if (left.X == right.X && left.Y == right.Y)
            {
                return left.Radius == right.Radius;
            }

            return false;
        }

        public static bool operator !=(CircleF left, CircleF right)
        {
            return !(left == right);
        }

        /// <summary>
        /// 判断两圆是否相交（圆心距介于 |r1−r2| 与 r1+r2 之间）。另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">另一圆。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(CircleF value)
        {
            var (dSq, sumRSq, diffRSq) = GetSquaredDistances(this, value);
            return dSq < sumRSq && dSq > diffRSq; // 圆心距介于 |r1 - r2| 和 r1 + r2 之间
        }

        public void Intersects(ref CircleF value, out bool result)
        {
            var (dSq, sumRSq, diffRSq) = GetSquaredDistances(this, value);
            result = dSq < sumRSq && dSq > diffRSq;
        }

        /// <summary>
        /// 判断 <paramref name="value"/> 是否完全被本圆包含。另有 <c>ref</c> 重载。
        /// </summary>
        /// <param name="value">另一圆。</param>
        /// <returns>被包含返回 true。</returns>
        public bool Contains(CircleF value)
        {
            var (dSq, _, diffRSq) = GetSquaredDistances(this, value);
            return dSq < diffRSq || (dSq == 0 && Radius > value.Radius); // 内含或同心且半径大
        }

        public void Contains(ref CircleF value, ref bool result)
        {
            var (dSq, _, diffRSq) = GetSquaredDistances(this, value);
            result = dSq < diffRSq || (dSq == 0 && Radius > value.Radius);
        }

        public bool Contains(Point value)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            int pX = value.X;
            int pY = value.Y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref Point value, out bool result)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            int pX = value.X;
            int pY = value.Y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            result = dir <= r * r;
        }

        public bool Contains(int x, int y)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            int pX = x;
            int pY = y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref int x, ref int y, out bool result)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            int pX = x;
            int pY = y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            result = dir <= r * r;
        }

        public bool Contains(Vector2 value)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            float pX = value.X;
            float pY = value.Y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref Vector2 value, out bool result)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            float pX = value.X;
            float pY = value.Y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            result = dir <= r * r;
        }

        public bool Contains(float x, float y)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            float pX = x;
            float pY = y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            if (dir <= r * r)
            {
                return true;
            }
            return false;
        }

        public void Contains(ref float x, ref float y, out bool result)
        {
            float cX = Center.X;
            float cY = Center.Y;
            float r = Radius;
            float pX = x;
            float pY = y;
            float dX = pX - cX;
            float dY = pY - cY;
            float dir = dX * dX + dY * dY;
            result = dir <= r * r;
        }

        private static (float dSq, float sumRSq, float diffRSq) GetSquaredDistances(CircleF a, CircleF b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dSq = (float)dx * dx + (float)dy * dy;
            float sumR = a.Radius + b.Radius;
            float diffR = MathF.Abs(a.Radius - b.Radius); // 绝对值，便于内含判断
            return (dSq, sumR * sumR, diffR * diffR);
        }

        /// <summary>
        /// 返回半径增减后的新圆（不修改自身）。另有 (deltaX, deltaY, deltaRadius) 与整数分量重载。
        /// </summary>
        /// <param name="deltaRadius">半径增量。</param>
        /// <returns>新圆。</returns>
        public CircleF Inflate(float deltaRadius)
        {
            return new CircleF(X, Y, Radius + deltaRadius);
        }

        public CircleF Inflate(int deltaRadius)
        {
            return new CircleF(X, Y, Radius + deltaRadius);
        }

        public CircleF Inflate(float deltaX, float deltaY, float deltaRadius)
        {
            return new CircleF(X + deltaX, Y + deltaY, Radius + deltaRadius);
        }

        public CircleF Inflate(int deltaX, int deltaY, int deltaRadius)
        {
            return new CircleF(X + deltaX, Y + deltaY, Radius + deltaRadius);
        }

        /// <summary>
        /// 按向量平移圆心（原地修改）。另有 float / <see cref="Point"/> / 整数分量重载。
        /// </summary>
        /// <param name="amount">偏移向量。</param>
        public void Offset(Vector2 amount)
        {
            X += amount.X;
            Y += amount.Y;
        }

        public void Offset(float offsetX, float offsetY)
        {
            X += offsetX;
            Y += offsetY;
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

        public void Scale(int scale)
        {
            Radius = Radius * scale;
        }

        /// <summary>
        /// 按浮点因子等比缩放半径（原地修改）。另有整数重载。
        /// </summary>
        /// <param name="scale">缩放因子。</param>
        public void Scale(float scale)
        {
            Radius = Radius * scale;
        }

        /// <summary>
        /// 返回圆心到指定点的最近距离（点到圆边缘的距离，圆内为 0）。另有 <see cref="Vector2"/>、整数分量及平方距离重载。
        /// </summary>
        /// <param name="value">目标点。</param>
        /// <returns>距离（≥0）。</returns>
        public float DistanceTo(Point value)
        {
            float dX = X - value.X;
            float dY = Y - value.Y;
            return MathF.Sqrt(dX * dX + dY * dY);
        }

        public float DistanceTo(int x, int y)
        {
            float dX = x;
            float dY = y;
            return MathF.Sqrt(dX * dX + dY * dY);
        }

        public float DistanceTo(Vector2 value)
        {
            float dX = X - value.X;
            float dY = Y - value.Y;
            return MathF.Sqrt(dX * dX + dY * dY);
        }

        public float DistanceTo(float x, float y)
        {
            float dX = X - x;
            float dY = Y - y;
            return MathF.Sqrt(dX * dX + dY * dY);
        }

        public float DistanceToSquared(Point value)
        {
            float dX = X - value.X;
            float dY = Y - value.Y;
            return dX * dX + dY * dY;
        }

        public float DistanceToSquared(int x, int y)
        {
            float dX = x;
            float dY = y;
            return dX * dX + dY * dY;
        }

        public float DistanceToSquared(Vector2 value)
        {
            float dX = X - value.X;
            float dY = Y - value.Y;
            return dX * dX + dY * dY;
        }

        public float DistanceToSquared(float x, float y)
        {
            float dX = X - x;
            float dY = Y - y;
            return dX * dX + dY * dY;
        }

        /// <summary>返回恰好包围本圆的浮点 <see cref="RectangleF"/>（AABB）。</summary>
        /// <returns>外接矩形。</returns>
        public RectangleF GetBounds()
        {
            return new RectangleF(X - Radius, Y - Radius, Diameter, Diameter);
        }

        /// <summary>转换为等半径的 <see cref="EllipseF"/>。</summary>
        /// <returns>对应椭圆。</returns>
        public EllipseF EllipseF()
        {
            return new EllipseF(X, Y, Radius, Radius);
        }

        /// <summary>转换为等半径的整数 <see cref="Ellipse"/>（向下取整分量）。</summary>
        /// <returns>对应椭圆。</returns>
        public Ellipse ToEllipse()
        {
            return new Ellipse((int)X, (int)Y, (int)Radius, (int)Radius);
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is CircleF)
            {
                return this == (CircleF)obj;
            }

            return false;
        }

        public bool Equals(CircleF other)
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
        public void Deconstruct(out float x, out float y, out float radius)
        {
            x = X;
            y = Y;
            radius = Radius;
        }
    }
}
