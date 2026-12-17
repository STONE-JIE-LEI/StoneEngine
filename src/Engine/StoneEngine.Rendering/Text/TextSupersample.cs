using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本**动态采样补偿**：不管画面被放大多少，都让字形的栅格密度维持在"屏幕像素的约 2 倍"，
    /// 位置与度量完全不变。
    /// <para>
    /// 推导（S=请求字号、s=绘制缩放、R=字体自身光栅倍率、D=设计字号、k=屏幕/设计缩放）：
    /// <list type="bullet">
    /// <item>布局一致性要求 <c>S·s = D</c>（屏幕上的字形高度必须仍是 D·k）；</item>
    /// <item>采样目标 <c>S·R = α·D·k</c>（α = 相对屏幕的过采样倍率，取 2 兼顾锐度与抗锯齿）；</item>
    /// <item>解得 <c>k' = S/D = α·k/R</c>、<c>s = 1/k'</c>、<c>origin' = origin·k'</c>。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 于是：<c>(glyph·k' − origin·k')·(s·scale) = (glyph − origin)·scale</c> 逐项相等 ⇒ 位置逐像素不变；
    /// 而栅格密度恒为 2×屏幕 ⇒ 1.0× 与 4× 观感一致地清晰。
    /// 旧行为（无补偿）相当于 α = R/k：放大到 k&gt;R 时 α&lt;1（升采样，糊）。
    /// </para>
    /// </summary>
    public static class TextSupersample
    {
        /// <summary>相对屏幕像素的目标过采样倍率（2 = 每屏幕像素 2×2 栅格，抗锯齿余量充足）。</summary>
        public const float TargetOversample = 2f;

        /// <summary>补偿倍率上限（防止极端缩放下图集爆掉）。</summary>
        private const float MaxCompensation = 8f;

        /// <summary>单实例请求字号上限（像素）。</summary>
        private const float MaxRequestSize = 220f;

        private const int CacheCapacity = 256;
        /// <summary>
        /// 仅在显式诊断时输出 TSS 命中日志（<c>STONE_TSS_TRACE=1</c>）；默认关闭，避免每帧刷控制台。
        /// </summary>
        private static readonly bool TraceEnabled =
            string.Equals(Environment.GetEnvironmentVariable("STONE_TSS_TRACE"), "1", StringComparison.Ordinal);
        private static readonly Dictionary<(IFont Font, int Key), IFont?> Cache = new();
        private static readonly List<(IFont Font, int Key)> Order = new();

        /// <summary>
        /// 取证/调试覆盖：0 = 自动；&lt;0 = 关闭补偿（复现旧行为）；&gt;0 = 强制该 α（过采样倍率）。
        /// </summary>
        public static float ForcedOversample { get; set; }

        /// <summary>
        /// 求文本补偿：返回派生字体（字号 × k'），<paramref name="drawScale"/> = 1/k'（乘到绘制 scale 上），
        /// <paramref name="originScale"/> = k'（乘到 origin 上）。无需补偿时返回 null。
        /// </summary>
        public static IFont? TryGetCompensated(IFont? font, float designToScreenScale,
            out float drawScale, out float originScale)
        {
            drawScale = 1f;
            originScale = 1f;
            if (font == null) return null;

            float scale = MathF.Max(0.01f, designToScreenScale);
            float alpha = ForcedOversample < 0f ? 0f : (ForcedOversample > 0f ? ForcedOversample : TargetOversample);
            if (alpha <= 0f) return null;                                  // 关闭补偿

            float raster = MathF.Max(1f, font.RasterScale);
            float k = Math.Clamp(alpha * scale / raster, 1f / MaxCompensation, MaxCompensation);

            // 与"不补偿"差异很小就不折腾（1.0× 时 k=1，零开销）。
            if (MathF.Abs(k - 1f) < 0.08f) return null;

            float requestSize = font.FontSize * k;
            if (requestSize <= 0f || requestSize > MaxRequestSize) return null;

            if (TraceEnabled)
            {
                Console.WriteLine("[TSS] scale=" + scale.ToString("0.##") + " alpha=" + alpha.ToString("0.##")
                    + " raster=" + raster.ToString("0.##") + " k=" + k.ToString("0.##")
                    + " req=" + requestSize.ToString("0.#") + " factory=" + (font.FontFactory != null));
            }

            int key = (int)MathF.Round(k * 100f);                          // 量化到 0.01，缓存有界
            var cacheKey = (font, key);
            if (Cache.TryGetValue(cacheKey, out IFont? cached))
            {
                if (cached == null) return null;
                drawScale = 1f / k;
                originScale = k;
                return cached;
            }

            IFont? derived = null;
            try
            {
                Func<FontRequest, IFont>? factory = font.FontFactory;
                if (factory != null) derived = factory(new FontRequest(requestSize));
            }
            catch (Exception)
            {
                derived = null;
            }

            if (Order.Count >= CacheCapacity) Clear();
            Cache[cacheKey] = derived;
            Order.Add(cacheKey);
            if (derived == null) return null;

            drawScale = 1f / k;
            originScale = k;
            return derived;
        }

        /// <summary>清空派生字体缓存（主题/字体资源重载时调用）。</summary>
        public static void Clear()
        {
            Cache.Clear();
            Order.Clear();
        }

        /// <summary>当前缓存条目数（诊断用）。</summary>
        public static int CachedCount => Cache.Count;
    }
}
