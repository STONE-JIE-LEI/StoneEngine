using Microsoft.Xna.Framework;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;

using Point = Microsoft.Xna.Framework.Point;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// 浮点精度矩形（与 MonoGame <see cref="Microsoft.Xna.Framework.Rectangle"/> 等价，但分量使用 <see cref="float"/>）。
    /// 提供边界/中心点计算、包含测试（<see cref="Contains"/>）、相交测试（<see cref="Intersects"/>）、
    /// 膨胀（<see cref="Inflate"/>）、偏移（<see cref="Offset"/>）与并集（<see cref="Union"/>）等几何运算。
    /// 可作为 2D 世界中的 AABB（轴对齐包围盒）使用。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct RectangleF : IEquatable<RectangleF>
    {
        private static RectangleF emptyRectangle;

        /// <summary>左边缘 X 坐标。</summary>
        [DataMember]
        public float X;

        /// <summary>上边缘 Y 坐标。</summary>
        [DataMember]
        public float Y;

        /// <summary>宽度（非负）。</summary>
        [DataMember]
        public float Width;

        /// <summary>高度（非负）。</summary>
        [DataMember]
        public float Height;

        /// <summary>表示空矩形（所有分量为 0）的单例。</summary>
        public static RectangleF Empty => emptyRectangle;

        /// <summary>左边缘 X 坐标（= <see cref="X"/>）。</summary>
        public float Left => X;

        /// <summary>右边缘 X 坐标（= <see cref="X"/> + <see cref="Width"/>）。</summary>
        public float Right => X + Width;

        /// <summary>上边缘 Y 坐标（= <see cref="Y"/>）。</summary>
        public float Top => Y;

        /// <summary>下边缘 Y 坐标（= <see cref="Y"/> + <see cref="Height"/>）。</summary>
        public float Bottom => Y + Height;

        /// <summary>是否为空矩形（X/Y/Width/Height 全为 0）。</summary>
        public bool IsEmpty
        {
            get
            {
                if (Width == 0 && Height == 0 && X == 0)
                {
                    return Y == 0;
                }

                return false;
            }
        }

        /// <summary>左上角位置（<see cref="X"/>, <see cref="Y"/>）。</summary>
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

        /// <summary>尺寸（<see cref="Width"/>, <see cref="Height"/>）。</summary>
        public Vector2 Size
        {
            get
            {
                return new Vector2(Width, Height);
            }
            set
            {
                Width = value.X;
                Height = value.Y;
            }
        }

        /// <summary>矩形几何中心。</summary>
        public Vector2 Center => new Vector2(X + Width / 2, Y + Height / 2);

        internal string DebugDisplayString => X + "  " + Y + "  " + Width + "  " + Height;

        /// <summary>用左上角与尺寸构造矩形。</summary>
        /// <param name="x">左边缘 X。</param>
        /// <param name="y">上边缘 Y。</param>
        /// <param name="width">宽度。</param>
        /// <param name="height">高度。</param>
        public RectangleF(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        /// <summary>用位置与尺寸向量构造矩形。</summary>
        /// <param name="location">左上角位置。</param>
        /// <param name="size">尺寸。</param>
        public RectangleF(Vector2 location, Vector2 size)
        {
            X = location.X;
            Y = location.Y;
            Width = size.X;
            Height = size.Y;
        }

        public static explicit operator RectangleF(Rectangle value)
        {
            return new RectangleF(value.X, value.Y, value.Width, value.Height);
        }

        public static bool operator ==(RectangleF left, RectangleF right)
        {
            if (left.X == right.X && left.Y == right.Y && left.Width == right.Width)
            {
                return left.Height == right.Height;
            }

            return false;
        }

        public static bool operator !=(RectangleF left, RectangleF right)
        {
            return !(left == right);
        }

        public bool Contains(int x, int y)
        {
            if (X <= x && x < X + Width && Y <= y)
            {
                return y < Y + Height;
            }

            return false;
        }

        public bool Contains(float x, float y)
        {
            if (X <= x && x < X + Width && Y <= y)
            {
                return y < Y + Height;
            }

            return false;
        }

        /// <summary>
        /// 判断点是否落在矩形内（含边界）。另有 <see cref="Vector2"/>、整数分量及 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">待测点。</param>
        /// <returns>在内（含边界）返回 true。</returns>
        public bool Contains(Point value)
        {
            if (X <= value.X && value.X < X + Width && Y <= value.Y)
            {
                return value.Y < Y + Height;
            }

            return false;
        }

        public void Contains(ref Point value, out bool result)
        {
            result = X <= value.X && value.X < X + Width && Y <= value.Y && value.Y < Y + Height;
        }

        public bool Contains(Vector2 value)
        {
            if (X <= value.X && value.X < X + Width && Y <= value.Y)
            {
                return value.Y < Y + Height;
            }

            return false;
        }

        public void Contains(ref Vector2 value, out bool result)
        {
            result = X <= value.X && value.X < X + Width && Y <= value.Y && value.Y < Y + Height;
        }

        public bool Contains(RectangleF value)
        {
            if (X <= value.X && value.X + value.Width <= X + Width && Y <= value.Y)
            {
                return value.Y + value.Height <= Y + Height;
            }

            return false;
        }

        public void Contains(ref RectangleF value, out bool result)
        {
            result = X <= value.X && value.X + value.Width <= X + Width && Y <= value.Y && value.Y + value.Height <= Y + Height;
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is RectangleF)
            {
                return this == (RectangleF)obj;
            }

            return false;
        }

        public bool Equals(RectangleF other)
        {
            return this == other;
        }

        public override int GetHashCode()
        {
            return (((17 * 23 + X.GetHashCode()) * 23 + Y.GetHashCode()) * 23 + Width.GetHashCode()) * 23 + Height.GetHashCode();
        }

        public void Inflate(int horizontalAmount, int verticalAmount)
        {
            X -= horizontalAmount;
            Y -= verticalAmount;
            Width += horizontalAmount * 2;
            Height += verticalAmount * 2;
        }

        /// <summary>
        /// 按指定量向四周膨胀（负值为收缩）。另有整数分量重载。
        /// </summary>
        /// <param name="horizontalAmount">左右各增减的量。</param>
        /// <param name="verticalAmount">上下各增减的量。</param>
        public void Inflate(float horizontalAmount, float verticalAmount)
        {
            X -= horizontalAmount;
            Y -= verticalAmount;
            Width += horizontalAmount * 2;
            Height += verticalAmount * 2;
        }

        /// <summary>
        /// 判断两矩形是否相交（AABB 重叠测试）。另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value">另一矩形。</param>
        /// <returns>相交返回 true。</returns>
        public bool Intersects(RectangleF value)
        {
            if (value.Left < Right && Left < value.Right && value.Top < Bottom)
            {
                return Top < value.Bottom;
            }

            return false;
        }

        public void Intersects(ref RectangleF value, out bool result)
        {
            result = value.Left < Right && Left < value.Right && value.Top < Bottom && Top < value.Bottom;
        }

        public static RectangleF Intersect(RectangleF value1, RectangleF value2)
        {
            Intersect(ref value1, ref value2, out var result);
            return result;
        }

        public static void Intersect(ref RectangleF value1, ref RectangleF value2, out RectangleF result)
        {
            if (value1.Intersects(value2))
            {
                float num = MathF.Min(value1.X + value1.Width, value2.X + value2.Width);
                float num2 = MathF.Max(value1.X, value2.X);
                float num3 = MathF.Max(value1.Y, value2.Y);
                float num4 = MathF.Min(value1.Y + value1.Height, value2.Y + value2.Height);
                result = new RectangleF(num2, num3, num - num2, num4 - num3);
            }
            else
            {
                result = new RectangleF(0.0f, 0.0f, 0.0f, 0.0f);
            }
        }

        public void Offset(int offsetX, int offsetY)
        {
            X += offsetX;
            Y += offsetY;
        }

        /// <summary>
        /// 按偏移量平移矩形（不改变尺寸）。另有 <see cref="Point"/>、<see cref="Vector2"/>、整数分量重载。
        /// </summary>
        /// <param name="offsetX">X 方向偏移。</param>
        /// <param name="offsetY">Y 方向偏移。</param>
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

        public void Offset(Vector2 amount)
        {
            X += amount.X;
            Y += amount.Y;
        }

        public override string ToString()
        {
            return "{X:" + X + " Y:" + Y + " Width:" + Width + " Height:" + Height + "}";
        }

        /// <summary>
        /// 计算包含两个矩形的最小包围矩形（AABB 并集）。另有 <c>ref/out</c> 重载。
        /// </summary>
        /// <param name="value1">矩形 1。</param>
        /// <param name="value2">矩形 2。</param>
        /// <returns>并集包围矩形。</returns>
        public static RectangleF Union(RectangleF value1, RectangleF value2)
        {
            float num = MathF.Min(value1.X, value2.X);
            float num2 = MathF.Min(value1.Y, value2.Y);
            return new RectangleF(num, num2, MathF.Max(value1.Right, value2.Right) - num, MathF.Max(value1.Bottom, value2.Bottom) - num2);
        }

        public static void Union(ref RectangleF value1, ref RectangleF value2, out RectangleF result)
        {
            result = new RectangleF();
            float X = MathF.Min(value1.X, value2.X);
            float Y = MathF.Min(value1.Y, value2.Y);
            float Width = MathF.Max(value1.Right, value2.Right) - result.X;
            float Height = MathF.Max(value1.Bottom, value2.Bottom) - result.Y;
        }

        /// <summary>解构为 (x, y, width, height) 四个分量。</summary>
        /// <param name="x">左边缘 X。</param>
        /// <param name="y">上边缘 Y。</param>
        /// <param name="width">宽度。</param>
        /// <param name="height">高度。</param>
        public void Deconstruct(out float x, out float y, out float width, out float height)
        {
            x = X;
            y = Y;
            width = Width;
            height = Height;
        }
    }
}
