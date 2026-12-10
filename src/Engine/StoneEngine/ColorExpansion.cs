using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine
{
    /// <summary>
    /// <see cref="Color"/> 的颜色取反扩展。
    /// </summary>
    public static class ColorExpansion
    {
        /// <summary>
        /// 就地取反颜色的 RGB 分量。
        /// </summary>
        /// <param name="value">目标颜色。</param>
        public static void Inverse(this ref Color value)
        {
            value.R = (byte)(255 - value.R);
            value.G = (byte)(255 - value.G);
            value.B = (byte)(255 - value.B);
        }

        /// <summary>返回 RGB 取反后的新颜色（保留 Alpha）。</summary>
        /// <param name="value">源颜色。</param>
        /// <returns>取反颜色。</returns>
        public static Color ToInverse(this Color value)
        {
            return new Color(255 - value.R, 255 - value.G, 255 - value.B);
        }
    }
}
