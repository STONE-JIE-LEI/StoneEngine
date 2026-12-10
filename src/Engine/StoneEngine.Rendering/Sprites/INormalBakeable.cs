using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Sprites
{
    /// <summary>
    /// 法线烘焙对象：一个能把自身的切线空间法线图烘焙到屏幕空间 NormalRT 的物件。
    /// 实现此接口的组件在 OnEnable 时自动注册到 <see cref="NormalBakeRegistry"/>，
    /// Light2DRenderer 将在每帧打光前自动遍历注册表，把各物件的 NormalMap
    /// 按与 Albedo 绘制参数完全一致的方式画到屏幕空间法线 RT。
    /// </summary>
    public interface INormalBakeable
    {
        /// <summary>切线空间法线图（RGB = (N+1)/2，蓝底 128,128,255 表示无法线）。为 null 时该对象被跳过。</summary>
        Texture2D NormalMap { get; }

        /// <summary>是否可见（不可见时不会被烘焙到 NormalRT）。</summary>
        bool Visible { get; }

        /// <summary>
        /// 返回该对象的绘制参数（与 Albedo 绘制 SubmitRenderCall 使用的 dest / pos / scale
        /// / origin / sourceRect / rot / effects / depth 完全一致），确保法线不与 Albedo 错位。
        /// </summary>
        NormalBakeDrawParams GetDrawParams();
    }

    /// <summary>
    /// 法线烘焙绘制参数。等价于 Sprite.SubmitRenderCall 内部两条路径的参数合并：
    /// 要么走 DestRect（SpriteBatch.Draw 的 Rectangle 重载），要么走 Pos + Scale（Vector2 重载）。
    /// </summary>
    public struct NormalBakeDrawParams
    {
        /// <summary>优先：已计算好的屏幕空间目标矩形（含 world-transform + size mode）。为 null 走 Pos+Scale。</summary>
        public Rectangle? DestRect;

        /// <summary>回退：世界空间绘制位置（与 Sprite.WorldPosition 等价）。</summary>
        public Vector2 Pos;

        /// <summary>回退：世界空间缩放（与 Sprite.WorldScale 等价）。</summary>
        public Vector2 Scale;

        /// <summary>源矩形（可为 null，整张贴图）。</summary>
        public Rectangle? SourceRect;

        /// <summary>绘制原点（在源矩形坐标系内的偏移）。</summary>
        public Vector2 Origin;

        /// <summary>世界旋转弧度。</summary>
        public float Rotation;

        /// <summary>水平/垂直翻转。</summary>
        public SpriteEffects Effects;

        /// <summary>深度（用于 SpriteBatch 排序，通常 0）。</summary>
        public float Depth;
    }
}
