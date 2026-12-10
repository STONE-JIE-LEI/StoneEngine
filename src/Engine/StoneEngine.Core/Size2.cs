using Microsoft.Xna.Framework;
using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Point = Microsoft.Xna.Framework.Point;

namespace StoneEngine.Core
{
    /// <summary>
    /// 整数尺寸（宽/高）。提供算术运算符、相等比较、到 <see cref="Point"/> 的转换与解构。
    /// 常用于像素级 UI 布局、纹理尺寸等。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct Size2 : IEquatable<Size2>
    {
        /// <summary>零尺寸单例（Width=Height=0）。</summary>
        public static readonly Size2 Zero;

        /// <summary>宽度（像素，整数）。</summary>
        [DataMember]
        public int Width;

        /// <summary>高度（像素，整数）。</summary>
        [DataMember]
        public int Height;

        internal string DebugDisplayString => Width + " " + Height;

        /// <summary>用宽高构造。</summary>
        /// <param name="width">宽度。</param>
        /// <param name="height">高度。</param>
        public Size2(int width, int height)
        {
            Width = width;
            Height = height;
        }

        /// <summary>用单一值同时作为宽高构造（正方形）。</summary>
        /// <param name="value">宽与高。</param>
        public Size2(int value)
        {
            Width = value;
            Height = value;
        }

        /// <summary>两尺寸相加（分量相加）。</summary>
        public static Size2 operator +(Size2 value1, Size2 value2)
        {
            return new Size2(value1.Width + value2.Width, value1.Height + value2.Height);
        }

        /// <summary>两尺寸相减（分量相减）。</summary>
        public static Size2 operator -(Size2 value1, Size2 value2)
        {
            return new Size2(value1.Width - value2.Width, value1.Height - value2.Height);
        }

        /// <summary>两尺寸逐分量相乘。</summary>
        public static Size2 operator *(Size2 value1, Size2 value2)
        {
            return new Size2(value1.Width * value2.Width, value1.Height * value2.Height);
        }

        /// <summary>尺寸按整数标量缩放。</summary>
        public static Size2 operator *(Size2 value, int scalar)
        {
            return new Size2(value.Width * scalar, value.Height * scalar);
        }

        /// <summary>尺寸按整数标量缩放（标量在前）。</summary>
        public static Size2 operator *(int scalar, Size2 value)
        {
            return value * scalar;
        }

        /// <summary>两尺寸逐分量相除。</summary>
        public static Size2 operator /(Size2 source, Size2 divisor)
        {
            return new Size2(source.Width / divisor.Width, source.Height / divisor.Height);
        }

        /// <summary>尺寸按整数标量相除。</summary>
        public static Size2 operator /(Size2 source, int divisor)
        {
            return new Size2(source.Width / divisor, source.Height / divisor);
        }

        /// <summary>相等比较。</summary>
        public static bool operator ==(Size2 left, Size2 right)
        {
            return left.Equals(right);
        }

        /// <summary>不等比较。</summary>
        public static bool operator !=(Size2 left, Size2 right)
        {
            return !left.Equals(right);
        }

        /// <summary>与另一尺寸比较相等（宽高均相等）。</summary>
        public bool Equals(Size2 other)
        {
            if (Width == other.Width)
            {
               return Height == other.Height;
            }
            return false;
        }

        /// <inheritdoc/>
        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is Size2)
            {
                return Equals((Size2)obj);
            }

            return false;
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return (17 * 23 + Width.GetHashCode()) * 23 + Height.GetHashCode();
        }

        /// <summary>转换为 <see cref="Point"/>（Width→X, Height→Y）。</summary>
        /// <returns>对应点。</returns>
        public Point ToPoint()
        {
            return new Point(Width, Height);
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return "{Width:" + Width + " Height:" + Height + "}";
        }

        /// <summary>解构为 (width, height)。</summary>
        /// <param name="width">宽度。</param>
        /// <param name="height">高度。</param>
        public void Deconstruct(out int width, out int height)
        {
            width = Width;
            height = Height;
        }
    }
}
