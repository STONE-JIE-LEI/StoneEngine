using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Sprites
{
    /// <summary>
    /// 自发光烘焙对象：能把自身的切线空间自发光贴图烘焙到屏幕空间 EmissiveRT 的物件。
    /// 实现此接口的组件在 OnEnable 时自动注册到 <see cref="EmissiveBakeRegistry"/>，
    /// Light2DRenderer 每帧在打光前自动遍历注册表，把各物件的 EmissiveMap
    /// 按与 Albedo 绘制参数完全一致的方式画到屏幕空间自发光 RT，
    /// Shader 在光照计算完成后加色叠加自发光颜色。
    /// </summary>
    public interface IEmissiveBakeable
    {
        /// <summary>切线空间自发光图（RGB = 直接发光颜色，黑色=不发光）。为 null 时该对象被跳过。</summary>
        Texture2D EmissiveMap { get; }

        /// <summary>是否可见（不可见时不会被烘焙到 EmissiveRT）。</summary>
        bool Visible { get; }

        /// <summary>
        /// 返回该对象的绘制参数（与 Albedo 绘制 SubmitRenderCall 使用的 dest / pos / scale
        /// / origin / sourceRect / rot / effects / depth 完全一致），确保自发光不与 Albedo 错位。
        /// </summary>
        NormalBakeDrawParams GetDrawParams();
    }
}
