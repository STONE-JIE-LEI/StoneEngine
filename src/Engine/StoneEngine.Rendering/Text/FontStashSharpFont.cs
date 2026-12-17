using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Text;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 适配 FontStashSharp 的 <see cref="FontSystem"/>，运行时从 .ttf/.otf 字节流加载字体。
    /// 适用于：不希望使用 MGCB 编译 .spritefont，希望直接加载 TTF/OTF 的场景。
    /// </summary>
    /// <remarks>
    /// 内部持有一个 <see cref="FontSystem"/> + 指定字号下解析出的 <see cref="SpriteFontBase"/>。
    /// 字号在构造时固定；如需同字体多字号，建议复用同一个 FontSystem 创建多个本适配器。
    ///
    /// 超采样（<see cref="FontSystemSettings.FontResolutionFactor"/>）：
    /// FontStashSharp 默认按请求字号 1:1 光栅化字形到动态图集，放大时双线性插值会导致模糊。
    /// 设置 FontResolutionFactor &gt; 1（默认 2）后，字形以 N 倍分辨率光栅化，渲染时自动缩小——
    /// 缩小比放大锐利得多，显著改善放大/相机缩放场景下的文本清晰度。
    /// 代价：图集内存按 factor² 增长（factor=2 → 4 倍），首次字形光栅化稍慢。
    /// 因子支持运行时修改（<see cref="FontResolutionFactor"/>）。
    /// </remarks>
    public sealed class FontStashSharpFont : IFont
    {
        /// <summary>默认超采样因子（2x 分辨率光栅化，平衡质量与内存）。</summary>
        public const float DefaultFontResolutionFactor = 2f;

        private FontSystem _fontSystem;
        private float _size;
        private SpriteFontBase _resolvedFont;
        private readonly byte[] _ttfBytes;
        private readonly bool _ownsFontSystem;
        private float _factor;
        private int _metricsVersion;

        /// <summary>被包装的 FontSystem（不为 null）。</summary>
        public FontSystem InnerFontSystem => _fontSystem;

        /// <summary>渲染字号（像素）。</summary>
        public float Size => _size;

        /// <summary>
        /// 字体重载工厂（构造时自动设置）。给定 <see cref="FontRequest"/> 返回复用本字体
        /// <see cref="_fontSystem"/> 的新 <see cref="FontStashSharpFont"/>，仅字号不同——底层 TTF 与图集是同一份资源，
        /// 不会产生新的 GPU 图集泄漏。控件可用它克隆出独立的字体实例，使各自改字号互不干扰。
        /// </summary>
        public Func<FontRequest, IFont> FontFactory { get; set; }

        /// <summary>
        /// 当前渲染字号（像素）。写操作会就地按新字号从 <see cref="_fontSystem"/> 重新解析
        /// <see cref="_resolvedFont"/>（复用同一图集，无 GPU 资源泄漏），递增 <see cref="FontMetricsVersion"/>，
        /// 并触发 <see cref="FontChanged"/>，使持有该字体的控件立即按新字体重排。
        /// <para>字体仍是“原来的资源”，只是内部按新参数重新解析，符合“重载属性而非替换资源”的语义。</para>
        /// </summary>
        public float FontSize
        {
            get => _size;
            set
            {
                if (Math.Abs(value - _size) < 1e-4f) return;
                if (_fontSystem == null) { _size = value; return; }
                _size = value;
                _resolvedFont = _fontSystem.GetFont(value);
                _metricsVersion++;
                FontChanged?.Invoke();
            }
        }

        /// <summary>字体就地按新字号重载后触发，供持有该字体的控件重建布局。</summary>
        public event Action FontChanged;

        /// <summary>已解析的 SpriteFontBase（按当前 Size 缓存）。</summary>
        public SpriteFontBase ResolvedFont => _resolvedFont;

        /// <summary>
        /// 超采样因子（&gt;=1）。运行时修改后立即重建内部 FontSystem——
        /// 旧图集（含 GPU 纹理）被释放，字形从下一帧起按新分辨率重新光栅化。
        /// </summary>
        /// <remarks>
        /// 建议在<b>帧间</b>设置（不要在 SpriteBatch 活动批次期间修改，
        /// 否则旧图集纹理可能仍被批处理引用）。修改后首个用到该字体的帧会有
        /// 一次性的字形重新光栅化开销；图集内存随 factor² 变化。
        /// <see cref="IFont.FontMetricsVersion"/> 会随之递增，Text 组件会自动重算布局缓存。
        /// 由共享 FontSystem 构造的实例（<see cref="FontStashSharpFont(FontSystem, float)"/>）不支持修改。
        /// </remarks>
        /// <summary>该实例图集的光栅化倍率（构造时的 <c>FontResolutionFactor</c>）。</summary>
        public float RasterScale => _factor;
        public float FontResolutionFactor
        {
            get => _factor;
            set
            {
                if (value < 1f)
                    throw new ArgumentException("fontResolutionFactor must be >= 1.", nameof(value));
                if (Math.Abs(value - _factor) < 1e-4f) return;
                if (!_ownsFontSystem)
                    throw new NotSupportedException(
                        "FontResolutionFactor cannot be changed at runtime for fonts created from a shared FontSystem.");

                var settings = new FontSystemSettings { FontResolutionFactor = value };
                var fontSystem = new FontSystem(settings);
                fontSystem.AddFont(_ttfBytes);
                var resolvedFont = fontSystem.GetFont(_size);

                _fontSystem.Dispose();   // 释放旧图集纹理，避免 GPU 资源泄漏
                _fontSystem = fontSystem;
                _resolvedFont = resolvedFont;
                _factor = value;
                _metricsVersion++;
            }
        }

        /// <summary>字体度量版本号：超采样因子等影响度量的配置变化时递增，供 Text 布局缓存失效使用。</summary>
        public int FontMetricsVersion => _metricsVersion;

        /// <summary>标准行高：FontStashSharp SpriteFontBase.LineHeight。</summary>
        public float LineSpacing => _resolvedFont.LineHeight;

        /// <summary>
        /// 从 TTF/OTF 字节数组直接构造。内部会创建一个独立的 FontSystem。
        /// </summary>
        /// <param name="ttfBytes">.ttf 或 .otf 文件的字节内容。</param>
        /// <param name="size">渲染字号（像素），必须 &gt; 0。</param>
        /// <param name="fontResolutionFactor">超采样因子（&gt;=1，默认 <see cref="DefaultFontResolutionFactor"/>）。
        ///   1 = 按请求字号 1:1 光栅化（放大模糊）；2 = 2 倍分辨率光栅化（推荐）；更大值更锐利但内存按平方增长。</param>
        public FontStashSharpFont(byte[] ttfBytes, float size, float fontResolutionFactor = DefaultFontResolutionFactor)
        {
            if (ttfBytes == null || ttfBytes.Length == 0)
                throw new ArgumentException("ttfBytes is null or empty.", nameof(ttfBytes));
            if (size <= 0)
                throw new ArgumentException("size must be greater than 0.", nameof(size));
            if (fontResolutionFactor < 1f)
                throw new ArgumentException("fontResolutionFactor must be >= 1.", nameof(fontResolutionFactor));

            _ttfBytes = ttfBytes;
            _ownsFontSystem = true;
            _factor = fontResolutionFactor;

            var settings = new FontSystemSettings
            {
                FontResolutionFactor = fontResolutionFactor,
            };
            _fontSystem = new FontSystem(settings);
            _fontSystem.AddFont(ttfBytes);
            _size = size;
            _resolvedFont = _fontSystem.GetFont(size);
            // 构造时自动赋予默认工厂：复用本字体 FontSystem，按新字号克隆出独立实例。
            FontFactory = req => new FontStashSharpFont(_fontSystem, req.Size);
        }

        /// <summary>
        /// 从已有的 FontSystem 构造（可复用同一 FontSystem 加载多个字号）。
        /// 注意：本路径创建的实例 <see cref="FontResolutionFactor"/> 为只读——
        /// FontSystem 内部持有 settings 的克隆且不公开修改入口，运行时改因子不受支持
        /// （setter 会抛 <see cref="NotSupportedException"/>）。
        /// </summary>
        /// <param name="fontSystem">已配置好的 FontSystem（已 AddFont，已设置 FontResolutionFactor）。</param>
        /// <param name="size">渲染字号（像素）。</param>
        public FontStashSharpFont(FontSystem fontSystem, float size)
        {
            _fontSystem = fontSystem ?? throw new ArgumentNullException(nameof(fontSystem));
            if (size <= 0)
                throw new ArgumentException("size must be greater than 0.", nameof(size));
            _size = size;
            _ownsFontSystem = false;
            _factor = fontSystem.FontResolutionFactor;
            _resolvedFont = _fontSystem.GetFont(size);
            // 构造时自动赋予默认工厂：复用共享 FontSystem，按新字号克隆出独立实例。
            // ★ 共享实例也必须带工厂：控件克隆出来的字体（Label/Button 用）若没有工厂，
            //   动态超采样（TextSupersample）就拿不到"字号×N"的派生字体，只能默默退回旧行为。
            FontFactory = req => new FontStashSharpFont(_fontSystem, req.Size);
        }

        /// <summary>
        /// 墨迹顶部相对绘制原点的垂直偏移（FontStashSharp 的 <c>TextBounds</c> 给出的是字形四边盒，
        /// 与它自己的绘制位置同源，因此可直接当作墨迹顶使用）。
        /// </summary>
        public float? MeasureInkTop(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            FontStashSharp.Bounds b = _resolvedFont.TextBounds(text, Vector2.Zero);
            return b.Y;
        }
        public Vector2 MeasureString(string text) => _resolvedFont.MeasureString(text);

        public Vector2 MeasureString(StringBuilder text) => _resolvedFont.MeasureString(text);

        public void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            // FontStashSharp 扩展方法签名（与 MonoGame 不同！）：
            //   DrawString(this SpriteBatch batch, SpriteFontBase font, string text, Vector2 position,
            //              Color color, float rotation = 0, Vector2 origin = default, Vector2? scale = null,
            //              float layerDepth = 0, float characterSpacing = 0, float lineSpacing = 0,
            //              TextStyle textStyle = None, FontSystemEffect effect = None, int effectAmount = 0)
            // 关键差异：FontStashSharp 没有 SpriteEffects 参数；monoGame 在 scale 后是 effects，
            // FontStashSharp 在 scale 后直接是 layerDepth。
            // 这里通过命名参数绕开顺序差异，并用 scale 符号模拟 Flip 效果。
            Vector2 finalScale = ApplySpriteEffectsToScale(scale, effects);
            // origin 补偿：FSS 1.5.6 在 FontResolutionFactor > 1 时，DrawString 的 origin 会被
            // 字形缩放（1/factor）二次缩放——实测 factor=2 时有效 origin = origin/2（factor=3 时 = origin/3），
            // 导致所有 origin ≠ 0 的文本（UI 居中文字等）定位偏移。这里预先乘回 factor 抵消。
            Vector2 compensatedOrigin = new Vector2(origin.X * _factor, origin.Y * _factor);
            spriteBatch.DrawString(_resolvedFont, text, position, color,
                rotation: rotation, origin: compensatedOrigin, scale: finalScale, layerDepth: layerDepth);
        }

        public void DrawString(SpriteBatch spriteBatch, StringBuilder text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            Vector2 finalScale = ApplySpriteEffectsToScale(scale, effects);
            Vector2 compensatedOrigin = new Vector2(origin.X * _factor, origin.Y * _factor);
            spriteBatch.DrawString(_resolvedFont, text, position, color,
                rotation: rotation, origin: compensatedOrigin, scale: finalScale, layerDepth: layerDepth);
        }

        /// <summary>
        /// FontStashSharp 不直接支持 SpriteEffects，用 scale 符号模拟翻转。
        /// （MonoGame SpriteFont 路径由 spriteBatch.DrawString 内部处理，不需要此模拟。）
        /// </summary>
        private static Vector2 ApplySpriteEffectsToScale(Vector2 scale, SpriteEffects effects)
        {
            if (effects == SpriteEffects.None) return scale;
            float sx = scale.X;
            float sy = scale.Y;
            if ((effects & SpriteEffects.FlipHorizontally) != 0) sx = -sx;
            if ((effects & SpriteEffects.FlipVertically) != 0) sy = -sy;
            return new Vector2(sx, sy);
        }
    }
}
