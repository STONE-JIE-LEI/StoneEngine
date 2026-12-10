using Microsoft.Xna.Framework;
using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Point = Microsoft.Xna.Framework.Point;

namespace StoneEngine.Core
{
    /// <summary>
    /// 浮点尺寸（宽/高）。提供算术运算符、与 <see cref="Size2"/> 的显式转换、到 <see cref="Vector2"/> 的转换与解构。
    /// 常用于需要亚像素精度的布局或缩放计算。
    /// </summary>
    [DataContract]
    [DebuggerDisplay("{DebugDisplayString,nq}")]
    public struct Size2F : IEquatable<Size2F>
    {
        /// <summary>零尺寸单例（Width=Height=0）。</summary>
        public static readonly Size2F Zero;

        /// <summary>宽度。</summary>
        [DataMember]
        public float Width;

        /// <summary>高度。</summary>
        [DataMember]
        public float Height;

        internal string DebugDisplayString => Width + " " + Height;

        /// <summary>用宽高构造。</summary>
        /// <param name="width">宽度。</param>
        /// <param name="height">高度。</param>
        public Size2F(float width, float height)
        {
            Width = width;
            Height = height;
        }

        /// <summary>用单一值同时作为宽高构造（正方形）。</summary>
        /// <param name="value">宽与高。</param>
        public Size2F(float value)
        {
            Width = value;
            Height = value;
        }

        /// <summary>从整数 <see cref="Size2"/> 显式转换。</summary>
        public static explicit operator Size2F(Size2 value)
        {
            return new Size2F(value.Width, value.Height);
        }

        /// <summary>两尺寸相加（分量相加）。</summary>
        public static Size2F operator +(Size2F value1, Size2F value2)
        {
            return new Size2F(value1.Width + value2.Width, value1.Height + value2.Height);
        }

        /// <summary>两尺寸相减（分量相减）。</summary>
        public static Size2F operator -(Size2F value1, Size2F value2)
        {
            return new Size2F(value1.Width - value2.Width, value1.Height - value2.Height);
        }

        /// <summary>两尺寸逐分量相乘。</summary>
        public static Size2F operator *(Size2F value1, Size2F value2)
        {
            return new Size2F(value1.Width * value2.Width, value1.Height * value2.Height);
        }

        /// <summary>尺寸按浮点标量缩放。</summary>
        public static Size2F operator *(Size2F value, float scalar)
        {
            return new Size2F(value.Width * scalar, value.Height * scalar);
        }

        /// <summary>尺寸按浮点标量缩放（标量在前）。</summary>
        public static Size2F operator *(float scalar, Size2F value)
        {
            return value * scalar;
        }

        /// <summary>两尺寸逐分量相除。</summary>
        public static Size2F operator /(Size2F source, Size2F divisor)
        {
            return new Size2F(source.Width / divisor.Width, source.Height / divisor.Height);
        }

        /// <summary>尺寸按浮点标量相除。</summary>
        public static Size2F operator /(Size2F source, float divisor)
        {
            return new Size2F(source.Width / divisor, source.Height / divisor);
        }

        /// <summary>相等比较。</summary>
        public static bool operator ==(Size2F left, Size2F right)
        {
            return Equals(left, right);
        }

        /// <summary>不等比较。</summary>
        public static bool operator !=(Size2F left, Size2F right)
        {
            return !Equals(left, right);
        }

        /// <summary>与另一尺寸比较相等（宽高均相等）。</summary>
        public bool Equals(Size2F other)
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
            if (obj is Size2F)
            {
                return Equals((Size2F)obj);
            }
            return false;
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return (17 * 23 + Width.GetHashCode()) * 23 + Height.GetHashCode();
        }

        /// <summary>转换为 <see cref="Vector2"/>（Width→X, Height→Y）。</summary>
        /// <returns>对应向量。</returns>
        public Vector2 ToVector2()
        {
            return new Vector2(Width, Height);
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return "{Width:" + Width + " Height:" + Height + "}";
        }

        /// <summary>解构为 (width, height)。</summary>
        /// <param name="width">宽度。</param>
        /// <param name="height">高度。</param>
        public void Deconstruct(out float width, out float height)
        {
            width = Width;
            height = Height;
        }
    }
}
