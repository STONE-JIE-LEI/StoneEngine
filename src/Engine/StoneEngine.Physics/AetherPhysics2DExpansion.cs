using Microsoft.Xna.Framework;

namespace StoneEngine.Physics
{
    /// <summary>
    /// Aether.Physics2D 与 XNA/MonoGame 向量类型之间的换算扩展。
    /// 引擎物理世界以「米」为内部单位，游戏逻辑以「像素」为单位，
    /// 换算比例由 <see cref="PhysicsController.PixelsPerMeter"/>（默认 100）统一控制。
    /// </summary>
    public static class AetherPhysics2DExpansion
    {
        /// <summary>
        /// 将 Aether 位置向量转换为 XNA 向量，并做米→像素单位缩放（用于位置/位移等有量纲向量）。
        /// </summary>
        /// <param name="vec2">Aether 位置向量（米）。</param>
        /// <returns>像素坐标向量。</returns>
        public static Vector2 ToXna(this nkast.Aether.Physics2D.Common.Vector2 vec2)
        {
            return new Vector2(vec2.X * PhysicsController.PixelsPerMeter, vec2.Y * PhysicsController.PixelsPerMeter);
        }

        /// <summary>
        /// 将 Aether 向量转换为 XNA 向量但不做单位缩放——用于法线、方向等无量纲向量的类型转换。
        /// </summary>
        /// <param name="vec2">Aether 向量。</param>
        /// <returns>等值 XNA 向量（不缩放）。</returns>
        public static Vector2 ToXnaDir(this nkast.Aether.Physics2D.Common.Vector2 vec2)
        {
            return new Vector2(vec2.X, vec2.Y);
        }

        /// <summary>
        /// 对 Aether 向量做归一化（返回单位向量）。零向量（长度 < 1e-12）返回零向量，避免除零产生 NaN。
        /// </summary>
        /// <param name="vec2">源向量。</param>
        /// <returns>同方向单位向量；零向量输入返回零向量。</returns>
        public static nkast.Aether.Physics2D.Common.Vector2 ToNormalize(this nkast.Aether.Physics2D.Common.Vector2 vec2)
        {
            float num = (float)Math.Sqrt(vec2.X * vec2.X + vec2.Y * vec2.Y);
            // 零向量保护：避免 1/0 产生 NaN/Infinity
            if (num < 1E-12f)
            {
                return new nkast.Aether.Physics2D.Common.Vector2(0f, 0f);
            }
            float num2 = 1f / num;
            float nX = vec2.X * num2;
            float nY = vec2.Y * num2;
            return new nkast.Aether.Physics2D.Common.Vector2(nX, nY);
        }

        /// <summary>像素长度 → 米（除以 <see cref="PhysicsController.PixelsPerMeter"/>）。</summary>
        /// <param name="pixels">像素值。</param>
        /// <returns>米值。</returns>
        public static float ToMeter(this float pixels)
        {
            return pixels * PhysicsController.MetersPerPixel;
        }

        /// <summary>米长度 → 像素（乘以 <see cref="PhysicsController.PixelsPerMeter"/>）。</summary>
        /// <param name="meters">米值。</param>
        /// <returns>像素值。</returns>
        public static float ToPixel(this float meters)
        {
            return meters * PhysicsController.PixelsPerMeter;
        }

        /// <summary>
        /// 将 XNA 像素坐标向量转换为 Aether 物理坐标（米）。
        /// </summary>
        /// <param name="vec2">XNA 像素向量。</param>
        /// <returns>Aether 米坐标向量。</returns>
        public static nkast.Aether.Physics2D.Common.Vector2 ToPhysics(this Vector2 vec2)
        {
            // XNA 像素坐标 → 物理米坐标：两边都除以 PixelsPerMeter（乘以 MetersPerPixel）
            return new nkast.Aether.Physics2D.Common.Vector2(
                vec2.X * PhysicsController.MetersPerPixel,
                vec2.Y * PhysicsController.MetersPerPixel);
        }
    }
}
