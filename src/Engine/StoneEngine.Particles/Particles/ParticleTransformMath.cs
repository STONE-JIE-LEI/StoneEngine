using Microsoft.Xna.Framework;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子渲染变换的纯函数：只把节点的<b>缩放/旋转</b>应用到粒子的尺寸与朝向，
    /// <b>不改变粒子的世界位置</b>。
    /// <para>
    /// 位置必须保持发射器模拟出来的世界坐标：粒子离开原点后应留在原地（鼠标拖尾/爆炸飞散都是
    /// 靠这个）；如果渲染时再按节点/Position 重定位，所有粒子会被"钉"在原点附近，尾迹会粘成一团。
    /// </para>
    /// <para>
    /// 非均匀缩放用 <c>(|sx| + |sy|) / 2</c> 统一作用到粒子尺寸（SpriteBatch 的 scale 是标量）；
    /// 纯函数便于 ConsoleVerify 无图形设备断言。
    /// </para>
    /// </summary>
    public static class ParticleTransformMath
    {
        /// <summary>把节点世界缩放/旋转作用到粒子尺寸/朝向，位置原样返回。</summary>
        /// <param name="position">粒子世界模拟位置（原样输出）。</param>
        /// <param name="size">粒子当前尺寸（像素宽）。</param>
        /// <param name="rotation">粒子当前旋转（弧度）。</param>
        /// <param name="worldScale">节点世界缩放。</param>
        /// <param name="worldRotation">节点世界旋转（弧度）。</param>
        /// <returns>绘制位置 / 绘制旋转 / 绘制尺寸。</returns>
        public static (Vector2 Position, float Rotation, float Size) Apply(
            Vector2 position,
            float size,
            float rotation,
            Vector2 worldScale,
            float worldRotation)
        {
            float uniformScale = (Math.Abs(worldScale.X) + Math.Abs(worldScale.Y)) * 0.5f;
            return (position, rotation + worldRotation, size * uniformScale);
        }
    }
}
