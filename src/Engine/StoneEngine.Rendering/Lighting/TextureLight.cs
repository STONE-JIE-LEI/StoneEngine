using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;

namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 纹理投影光（Gobo 光）：用一张灰度/遮罩纹理作为投影图案的 2D 光源，
    /// 支持投影强度、羽化（边缘柔化）与 UV 缩放/偏移。通过 <see cref="WriteToEffect"/> 写入 shader 数组参数。
    /// </summary>
    public class TextureLight : Light2DComponent<Light2DRenderer>
    {
        private Texture2D _goboTexture;

        /// <summary>投影图案纹理（灰度/RGB，Alpha 作为遮罩）。</summary>
        public Texture2D GoboTexture
        {
            get { return _goboTexture;}
            set
            {
                _goboTexture = value;
            }
        }

        /// <summary>投影强度（默认 1.0）。</summary>
        [SceneProperty]
        public float GoboIntensity { get; set; } = 1.0f;

        /// <summary>投影边缘羽化（0~1，0 为无羽化，默认 0.3）。</summary>
        [SceneProperty]
        public float GoboFeather { get; set; } = 0.3f;

        /// <summary>投影 UV 缩放。</summary>
        [SceneProperty]
        public Vector2 GoboUVScale { get; set; } = Vector2.One;

        /// <summary>投影 UV 偏移。</summary>
        [SceneProperty]
        public Vector2 GoboUVOffset { get; set; } = Vector2.Zero;

        /// <summary>构造纹理投影光；若已设置 GoboTexture 则按纹理尺寸初始化光缩放。</summary>
        public TextureLight() : base()
        {
            if(GoboTexture != null)
            {
                Scale = new Vector2(GoboTexture.Width / 2, GoboTexture.Height / 2);
            }
        }

        /// <summary>把投影参数（强度/羽化/UV 缩放偏移）写入 shader 数组参数。</summary>
        /// <param name="parameters">数组参数集合。</param>
        /// <param name="index">写入下标。</param>
        public override void WriteToEffect(EffectArrayParameterCollection parameters, int index)
        {
            parameters.Get<EffectArrayParameter<Vector4>>("GoboIntensities")[index] = new Vector4(GoboIntensity, 0, 0, 0);
            parameters.Get<EffectArrayParameter<Vector4>>("GoboFeathers")[index] = new Vector4(GoboFeather, 0, 0, 0);
            parameters.Get<EffectArrayParameter<Vector4>>("GoboUVScalesExtra")[index] = new Vector4(GoboUVScale.X, GoboUVScale.Y, 0, 0);
            parameters.Get<EffectArrayParameter<Vector4>>("GoboUVOffsetsExtra")[index] = new Vector4(GoboUVOffset.X, GoboUVOffset.Y, 0, 0);
        }
    }
}
