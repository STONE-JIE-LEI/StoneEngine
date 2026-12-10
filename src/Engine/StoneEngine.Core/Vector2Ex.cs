using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// <see cref="Vector2"/> 的扩展工具集（叉积、分量相减等纯函数）。
    /// 注：本类不含状态，均为无副作用的静态方法。
    /// </summary>
    public static class Vector2Ex
    {
        /// <summary>计算二维向量的叉积标量（a.X·b.Y − a.Y·b.X）。可用于判断转向/共线。</summary>
        /// <param name="a">向量 a。</param>
        /// <param name="b">向量 b。</param>
        /// <returns>叉积标量。</returns>
        public static float Cross(Vector2 a, Vector2 b)
        {
            return a.X * b.Y - a.Y * b.X;
        }

        /// <summary>返回 b − a 的差向量。</summary>
        /// <param name="a">被减数。</param>
        /// <param name="b">减数。</param>
        /// <returns>差向量。</returns>
        public static Vector2 Subtract(Vector2 a, Vector2 b)
        {
            return new Vector2(a.X - b.X, a.Y - b.Y);
        }

        /// <summary>
        /// 设定 X 分量的扩展方法。
        /// </summary>
        /// <param name="value">目标向量。</param>
        /// <param name="x">新的 X 分量。</param>
        public static void SetX(this ref Vector2 value, float x)
        {
            value.X = x;
        }

        /// <summary>
        /// 设定 Y 分量的扩展方法。
        /// </summary>
        /// <param name="value">目标向量。</param>
        /// <param name="y">新的 Y 分量。</param>
        public static void SetY(this ref Vector2 value, float y)
        {
            value.Y = y;
        }

        /// <summary>
        /// 转换为<see cref="Size2F"/>类型，返回一个新的<see cref="Size2F"/>对象
        /// </summary>
        /// <param name="value"><see cref="Vector2"/>类型的值</param>
        /// <returns></returns>
        public static Size2F ToSize2F(this Vector2 value)
        {
            return new Size2F(value.X, value.Y);
        }
    }
}
