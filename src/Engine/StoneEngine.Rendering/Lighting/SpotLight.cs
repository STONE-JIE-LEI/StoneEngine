using Microsoft.Xna.Framework;
using StoneEngine.Core;


namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 聚光源：带内角/外角锥形范围的 2D 光源（内角内光强最大，外角处衰减到 0）。
    /// 默认缩放 400×200，内角 15°、外角 45°（弧度存储）。
    /// 通过 <see cref="WriteToEffect"/> 把内外角余弦写入 shader 数组参数。
    /// </summary>
    public class SpotLight : Light2DComponent<Light2DRenderer>
    {
        /// <summary>内角（弧度）：该角度内光强满值。</summary>
        [SceneProperty]
        public float InnerAngle { get; set; }

        /// <summary>外角（弧度）：该角度外无光照。</summary>
        [SceneProperty]
        public float OuterAngle { get; set; }

        /// <summary>聚光灯使用自适应衰减。</summary>
        public override LightAttenuationType AttenuationType { get { return LightAttenuationType.Adaptive; } }

        /// <summary>构造默认聚光灯（400×200，内角 15°，外角 45°）。</summary>
        public SpotLight()
        {
            Scale = new Vector2(400f, 200f);
            InnerAngle = MathUtil.DegToRad * 15f;
            OuterAngle = MathUtil.DegToRad * 45f;
        }

        /// <summary>把内外角余弦写入 shader 数组参数（OuterAngles / InnerAngles）。</summary>
        /// <param name="parameters">数组参数集合。</param>
        /// <param name="index">写入下标。</param>
        public override void WriteToEffect(EffectArrayParameterCollection parameters, int index)
        {
            parameters.Get<EffectArrayParameter<Vector4>>("OuterAngles")[index] = new Vector4(MathF.Cos(OuterAngle), 0, 0, 0);
            parameters.Get<EffectArrayParameter<Vector4>>("InnerAngles")[index] = new Vector4(MathF.Cos(InnerAngle), 0, 0, 0);
        }
    }
}
