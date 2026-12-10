using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering.Lighting
{
    /// <summary>光照衰减类型（决定光强随距离的衰减曲线）。</summary>
    public enum LightAttenuationType
    {
        /// <summary>无衰减（光强恒定）。</summary>
        None = 0,
        /// <summary>自适应衰减（按场景自动调整）。</summary>
        Adaptive = 1,
        /// <summary>线性衰减。</summary>
        Linear = 2,
        /// <summary>SmoothStep 平滑衰减。</summary>
        SmoothStep = 3,
        /// <summary>平方衰减（更接近物理）。</summary>
        Quadratic = 4
    }

    /// <summary>
    /// 2D 光源契约：描述一盏灯的颜色、照度（lux）、强度、色温与衰减类型，
    /// 并可通过 <see cref="WriteToEffect"/> 把光照数据写入 shader 数组参数。
    /// 实现类（<see cref="PointLight"/> / <see cref="SpotLight"/> / <see cref="DirectionalLight"/> / <see cref="TextureLight"/>）由 <see cref="Light2DComponent"/> 挂载到节点。
    /// </summary>
    public interface ILight2D : IRenderable<IRenderer>
    {
        /// <summary>灯的颜色（叠加色调）。</summary>
        Color Color { get; set; }

        /// <summary>最终颜色（色温与照度换算后的合成色）。</summary>
        Color FinalColor { get; }

        /// <summary>照度（lux，物理光照强度）。</summary>
        float Illumination { get; }

        /// <summary>强度（0~1 归一化强度，与 <see cref="Illumination"/> 相关）。</summary>
        float Intensity { get; }

        /// <summary>色温（开尔文）。</summary>
        float ColorTemperature { get; }

        /// <summary>衰减类型。</summary>
        public LightAttenuationType AttenuationType { get; set; }

        /// <summary>
        /// 是否投射动态阴影（被 <see cref="Shadows.ShadowCasterRegistry"/> 中的遮挡体遮挡）。
        /// 实际生效还取决于 <see cref="Light2DRenderer.ShadowQuality"/> 与阴影灯数量上限。
        /// </summary>
        bool CastsShadow { get; }

        /// <summary>阴影不透明度（0 = 阴影不衰减该光源贡献，1 = 阴影区域内该光源贡献完全消失）。</summary>
        float ShadowStrength { get; }

        /// <summary>
        /// 阴影密度/吸收率（0 = 遮挡体不吸收光，1 = 每层遮挡体完全吸收；用于"越深的遮挡体越暗"的透光率累积。
        /// 薄墙/前排遮挡体只挡一部分光，多层墙体依次衰减直到完全黑暗）。
        /// </summary>
        float ShadowDensity { get; }

        /// <summary>
        /// 半影柔度（0 = 硬阴影，1 = 最软；相对光源屏幕半径/平行光步进距离的比例，
        /// 在光源一侧扇形展开采样形成面积光半影带）。
        /// </summary>
        float ShadowSoftness { get; }

        /// <summary>设置照度（lux）。</summary>
        /// <param name="lux">照度值。</param>
        void SetIllumination(float lux);

        /// <summary>设置色温（开尔文）。</summary>
        /// <param name="kelvin">色温值。</param>
        void SetColorTemperature(float kelvin);

        /// <summary>把光照参数写入 effect 的数组参数集合。</summary>
        /// <param name="parameters">数组参数集合。</param>
        /// <param name="index">写入下标。</param>
        void WriteToEffect(EffectArrayParameterCollection parameters, int index);   
    }

    /// <summary>
    /// 带<b>局部变换</b>的 2D 光源契约（<see cref="PointLight"/> / <see cref="SpotLight"/> / <see cref="TextureLight"/>）。
    /// <para>
    /// 存在意义：局部变换（Position/Rotation/Scale）定义在泛型基类
    /// <see cref="Light2DComponent{T}"/> 上而非 <see cref="ILight2D"/> 接口上，
    /// 导致存档参与者无法经 <see cref="ILight2D"/> 统一读写这些字段。
    /// 本接口提供一个非泛型视图，供存档等横切逻辑使用。
    /// </para>
    /// <para><see cref="DirectionalLight"/> 无位置概念，不实现本接口。</para>
    /// </summary>
    public interface IPositionalLight2D
    {
        /// <summary>本地位置。</summary>
        Vector2 Position { get; set; }

        /// <summary>本地旋转（弧度）。</summary>
        float Rotation { get; set; }

        /// <summary>本地缩放（对点光即光半径）。</summary>
        Vector2 Scale { get; set; }
    }
}
