using System;

namespace StoneEngine.Utils
{
    /// <summary>
    /// <see cref="float"/> 精度的数学扩展工具集合，提供角度归一化与常见几何计算（与 <see cref="MathEx"/> 对应，但使用单精度浮点）。
    /// </summary>
    public static class MathFEx
    {
        /// <summary>半径为 1 的整圆周长（2π，单精度）。用于弧度制下的角度归一化取模基准。</summary>
        public const float TWO_PI = 6.28318548F;

        /// <summary>
        /// 计算二维向量的斜边长度，即直角边 x、y 的欧氏长度 √(x² + y²)。
        /// </summary>
        /// <param name="x">第一条直角边（或向量的 X 分量）。</param>
        /// <param name="y">第二条直角边（或向量的 Y 分量）。</param>
        /// <returns>向量的长度。</returns>
        public static float Hypot(float x, float y)
        {
            return MathF.Sqrt(x * x + y * y);
        }

        /// <summary>
        /// 将弧度角归一化到 [0, 2π) 区间。
        /// </summary>
        /// <param name="angle">原始弧度角（可为任意正负值）。</param>
        /// <returns>归一化后的弧度角，范围 [0, 2π)。</returns>
        public static float NormalizeAngle(float angle)
        {
            angle = angle % TWO_PI;
            if (angle < 0) angle += TWO_PI;
            return angle;
        }
    }
}