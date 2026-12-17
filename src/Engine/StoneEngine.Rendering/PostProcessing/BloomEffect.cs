using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Targets;
using System;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 泛光效果（Bloom，LDR 近似：不升级主 RT 格式）。
    /// 流水线（全部在半分辨率上跑，最后一步合成回全分辨率）：
    /// <list type="number">
    /// <item>BrightPass：软膝阈值提取亮部 → 1/2 分辨率；</item>
    /// <item>逐级降采样（1/2、1/4、1/8，级数由 <see cref="Quality"/> 决定）；</item>
    /// <item>每级可分离高斯模糊（H/V）若干次；</item>
    /// <item>由粗到细上采样累加；</item>
    /// <item>Composite：把泛光按 <see cref="Intensity"/> 叠加回原图并写入目标。</item>
    /// </list>
    /// 本效果<b>自持</b>配置、着色器与全部中间 RT，渲染器对它没有任何特判。
    /// </summary>
    public sealed class BloomEffect : PostProcessingEffect
    {
        /// <summary>默认渲染顺序：先叠加泛光，再由 Color Grading 统一调色。</summary>
        public const int DefaultOrder = 100;

        private Effect _effect;
        private RenderTarget2D[] _mip;
        private RenderTarget2D[] _tmp;
        private int _mipLevels;
        private int _mipWidth;
        private int _mipHeight;

        /// <summary>质量档：决定 mip 级数与模糊迭代次数（Low=1 / Medium=2 / High=3）。</summary>
        public PostProcessingQuality Quality { get; set; } = PostProcessingQuality.Medium;

        /// <summary>亮度阈值：像素亮度(luma)超过该值才参与泛光（0~1）。</summary>
        public float Threshold { get; set; } = 0.7f;

        /// <summary>泛光叠加强度（0 = 无效果）。</summary>
        public float Intensity { get; set; } = 0.6f;

        /// <summary>模糊扩散系数（影响高斯 texel 步长，越大越柔）。</summary>
        public float Radius { get; set; } = 1.0f;

        /// <summary>构造一个 Bloom 效果（默认启用、顺序 100）。</summary>
        public BloomEffect() : base("Bloom", DefaultOrder) { }

        /// <summary>点击全部参数回到出厂值。</summary>
        public void Reset()
        {
            Quality = PostProcessingQuality.Medium;
            Threshold = 0.7f;
            Intensity = 0.6f;
            Radius = 1.0f;
        }

        /// <summary>加载 bloom.mgfxo（BrightPass / Blur / Composite 三个技术）。</summary>
        /// <param name="context">后处理上下文。</param>
        protected override void OnLoadCore(PostProcessingContext context)
        {
            _effect = context.Game.LoadEffectFromFile(
                "res://StoneEngine.Rendering/StoneEngine.Rendering.shaders_sources.bloom.mgfxo",
                context.GraphicsDevice);
        }

        /// <summary>执行 Bloom：Source →（叠加泛光）→ Destination。</summary>
        /// <param name="context">后处理上下文。</param>
        public override void Render(PostProcessingContext context)
        {
            var gd = context.GraphicsDevice;
            var sb = context.SpriteBatch;
            var src = context.Source;

            int levels = Quality switch
            {
                PostProcessingQuality.Low => 1,
                PostProcessingQuality.Medium => 2,
                PostProcessingQuality.High => 3,
                _ => 1,
            };
            EnsureMipTargets(gd, src.Width, src.Height, levels);

            int iters = levels;                                  // 模糊迭代次数随质量档

            // 阈值语义统一按"美术在 sRGB 感知里填的值"定义：
            //   线性工作流下必须解码到线性，否则同一个 0.7 在线性空间等于 sRGB 0.86 —— 几乎不发光。
            //   这样同一份工程参数在 Legacy / Linear 两种模式下观感一致。
            float threshold = Threshold;
            if (StoneEngine.Core.RenderingSettings.Current.IsLinear)
            {
                threshold = SrgbToLinear(threshold);
            }
            float knee = Math.Max(0.01f, threshold * 0.5f);      // 软膝宽度

            // 1) BrightPass：src → mip[0]（1/2 分辨率）
            _effect.CurrentTechnique = _effect.Techniques["BrightPass"];
            _effect.Parameters["SceneTex"]?.SetValue(src);
            _effect.Parameters["BloomParams"]?.SetValue(new Vector4(threshold, knee, 0f, 0f));
            gd.SetRenderTarget(_mip[0]);
            sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _effect);
            sb.Draw(src, new Rectangle(0, 0, _mip[0].Width, _mip[0].Height), Color.White);
            sb.End();

            // 2) 逐级降采样（线性缩小 = 双线性降采样）
            for (int i = 0; i < levels - 1; i++)
            {
                gd.SetRenderTarget(_mip[i + 1]);
                sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                    SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, null);
                sb.Draw(_mip[i], new Rectangle(0, 0, _mip[i + 1].Width, _mip[i + 1].Height), Color.White);
                sb.End();
            }

            // 3) 每级可分离高斯模糊（H: mip→tmp，V: tmp→mip）× iters
            _effect.CurrentTechnique = _effect.Techniques["Blur"];
            for (int i = 0; i < levels; i++)
            {
                var rt = _mip[i];
                var texel = new Vector4(1f / rt.Width, 1f / rt.Height, 0f, 0f);
                for (int it = 0; it < iters; it++)
                {
                    // 水平：mip[i] → tmp[i]
                    _effect.Parameters["SceneTex"]?.SetValue(rt);
                    _effect.Parameters["BlurDir"]?.SetValue(new Vector4(1f, 0f, Radius, 0f));
                    _effect.Parameters["Texel"]?.SetValue(texel);
                    gd.SetRenderTarget(_tmp[i]);
                    sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                        SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _effect);
                    sb.Draw(rt, new Rectangle(0, 0, rt.Width, rt.Height), Color.White);
                    sb.End();

                    // 垂直：tmp[i] → mip[i]
                    _effect.Parameters["SceneTex"]?.SetValue(_tmp[i]);
                    _effect.Parameters["BlurDir"]?.SetValue(new Vector4(0f, 1f, Radius, 0f));
                    gd.SetRenderTarget(rt);
                    sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                        SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _effect);
                    sb.Draw(_tmp[i], new Rectangle(0, 0, rt.Width, rt.Height), Color.White);
                    sb.End();
                }
            }

            // 4) 由粗到细上采样累加：mip[i]（放大）ADD 进 mip[i-1]
            for (int i = levels - 1; i >= 1; i--)
            {
                gd.SetRenderTarget(_mip[i - 1]);
                sb.Begin(SpriteSortMode.Immediate, BlendState.Additive,
                    SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, null);
                sb.Draw(_mip[i], new Rectangle(0, 0, _mip[i - 1].Width, _mip[i - 1].Height), Color.White);
                sb.End();
            }

            // 5) Composite：原图 + 泛光×强度 → 目标（泛光 RT 为半分辨率，靠线性采样放大）
            _effect.CurrentTechnique = _effect.Techniques["Composite"];
            _effect.Parameters["SceneTex"]?.SetValue(src);
            _effect.Parameters["BloomTex"]?.SetValue(_mip[0]);
            _effect.Parameters["CompositeParams"]?.SetValue(new Vector4(Intensity, 0f, 0f, 0f));
            gd.SetRenderTarget(context.Destination);
            sb.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _effect);
            sb.Draw(src, context.Bounds, Color.White);
            sb.End();
        }

        /// <summary>
        /// 懒重建半分辨率 mip 链：仅当尺寸或级数变化才 Dispose 重建（防泄漏）。
        /// mip[i] 尺寸 = (w&gt;&gt;(i+1), h&gt;&gt;(i+1))，即 1/2、1/4、1/8 …
        /// </summary>
        /// <summary>sRGB 编码值 → 线性值（IEC 61966-2-1 分段曲线）。</summary>
        private static float SrgbToLinear(float c)
        {
            if (c <= 0f) return 0f;
            if (c >= 1f) return 1f;
            return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        private void EnsureMipTargets(GraphicsDevice gd, int w, int h, int levels)
        {
            int halfW = Math.Max(1, w >> 1);
            int halfH = Math.Max(1, h >> 1);
            if (_mip != null && _mipLevels == levels && _mipWidth == halfW && _mipHeight == halfH)
                return;

            DisposeMipTargets();
            _mip = new RenderTarget2D[levels];
            _tmp = new RenderTarget2D[levels];
            int lw = halfW, lh = halfH;
            for (int i = 0; i < levels; i++)
            {
                _mip[i] = RenderTargetFactory.Create(gd, lw, lh, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                _tmp[i] = RenderTargetFactory.Create(gd, lw, lh, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                lw = Math.Max(1, lw >> 1);
                lh = Math.Max(1, lh >> 1);
            }
            _mipLevels = levels;
            _mipWidth = halfW;
            _mipHeight = halfH;
        }

        private void DisposeMipTargets()
        {
            if (_mip != null)
                for (int i = 0; i < _mip.Length; i++)
                    _mip[i]?.Dispose();
            if (_tmp != null)
                for (int i = 0; i < _tmp.Length; i++)
                    _tmp[i]?.Dispose();
            _mip = null;
            _tmp = null;
        }

        /// <summary>释放着色器与 mip 链。</summary>
        /// <param name="disposing">是否释放托管资源。</param>
        protected override void Dispose(bool disposing)
        {
            if (!disposing) return;
            _effect?.Dispose();
            DisposeMipTargets();
        }
    }
}
