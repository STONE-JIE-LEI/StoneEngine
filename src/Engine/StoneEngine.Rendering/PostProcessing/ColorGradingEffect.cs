using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 调色效果（Color Grading，程序化、无需 LUT 资产）：
    /// 单 Pass 依次应用 <b>曝光 → 对比度 → 饱和度 → 色调 → 暗角</b>。
    /// <para>
    /// 顺序上排在 Bloom 之后（<see cref="DefaultOrder"/> = 200），因此对"已叠加泛光"的结果统一调色，
    /// 泛光也会被一并染色——这与物理直觉一致。
    /// </para>
    /// 本效果<b>自持</b>全部参数与自己的着色器，不依赖也不感知 Bloom 的存在。
    /// </summary>
    public sealed class ColorGradingEffect : PostProcessingEffect
    {
        /// <summary>默认渲染顺序：在 Bloom(100) 之后统一调色。</summary>
        public const int DefaultOrder = 200;

        private Effect _effect;

        /// <summary>曝光（整体亮度乘子，1 = 不变）。</summary>
        public float Exposure { get; set; } = 1.0f;

        /// <summary>对比度（围绕 0.5 中点的拉伸，1 = 不变）。</summary>
        public float Contrast { get; set; } = 1.05f;

        /// <summary>饱和度（0 = 灰度，1 = 不变）。</summary>
        public float Saturation { get; set; } = 1.0f;

        /// <summary>色调（逐通道乘色，White = 不变）。</summary>
        public Color TintColor { get; set; } = Color.White;

        /// <summary>暗角强度（0 = 无，1 = 强）。</summary>
        public float Vignette { get; set; } = 0.3f;

        /// <summary>构造一个 Color Grading 效果（默认启用、顺序 200）。</summary>
        public ColorGradingEffect() : base("Color Grading", DefaultOrder) { }

        /// <summary>把全部参数恢复到出厂值（"中性"）。</summary>
        public void Reset()
        {
            Exposure = 1.0f;
            Contrast = 1.0f;
            Saturation = 1.0f;
            TintColor = Color.White;
            Vignette = 0.0f;
        }

        /// <summary>加载 colorgrade.mgfxo。</summary>
        /// <param name="context">后处理上下文。</param>
        protected override void OnLoadCore(PostProcessingContext context)
        {
            _effect = context.Game.LoadEffectFromFile(
                "res://StoneEngine.Rendering/StoneEngine.Rendering.shaders_sources.colorgrade.mgfxo",
                context.GraphicsDevice);
        }

        /// <summary>执行调色：Source →（调色）→ Destination。</summary>
        /// <param name="context">后处理上下文。</param>
        public override void Render(PostProcessingContext context)
        {
            _effect.CurrentTechnique = _effect.Techniques["ColorGrade"];
            _effect.Parameters["SceneTex"]?.SetValue(context.Source);
            _effect.Parameters["GradeParams"]?.SetValue(
                new Vector4(Exposure, Contrast, Saturation, Vignette));
            _effect.Parameters["TintColor"]?.SetValue(TintColor.ToVector4());

            context.GraphicsDevice.SetRenderTarget(context.Destination);
            context.SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _effect);
            context.SpriteBatch.Draw(context.Source, context.Bounds, Color.White);
            context.SpriteBatch.End();
        }

        /// <summary>释放着色器。</summary>
        /// <param name="disposing">是否释放托管资源。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing) _effect?.Dispose();
        }
    }
}
