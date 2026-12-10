using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Lighting;

namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 点光源：从中心向四周均匀发光的 2D 光源。默认缩放 200×200（等效光半径）。
    /// 点光源为最基础的光源，无需自定义 shader 参数。
    /// </summary>
    public class PointLight : Light2DComponent<Light2DRenderer>
    {
        /// <summary>构造默认点光源（光半径 200）。</summary>
        public PointLight() : base()
        {
            Scale = new Vector2(200, 200);
        }

        /// <summary>点光源无需写入自定义参数。</summary>
        public override void WriteToEffect(EffectArrayParameterCollection parameters, int index) { /*点光源为最基础的光源，无需自定义参数*/ }  
    }
}
