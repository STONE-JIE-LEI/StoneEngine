using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 渲染分辨率纯计算规则（task-20）：把「实际窗口/表面尺寸 + 用户配置」换算成世界层离屏 RT 的内部分辨率。
    /// <para>
    /// 语义（与 <see cref="RenderingSettings.RenderResolutionMode"/> 一致）：
    /// <list type="bullet">
    /// <item><c>Native</c>：渲染分辨率 = 表面尺寸（100%，默认）；</item>
    /// <item><c>Scale</c>：渲染分辨率 = 表面尺寸 × <c>scale</c>（0.25–4.0；比例随窗口 resize 跟随）；</item>
    /// <item><c>FixedHeight</c>：固定高度（≥180，上限 <see cref="MaxFixedHeight"/>），宽度按表面宽高比推导
    ///       （不随窗口 resize 改变 RT 尺寸；宽高比始终与表面一致 ⇒ 不产生信箱/拉伸）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 非法输入一律安全回退：未知 mode → Native；scale 非正/NaN/Inf → 1（低于下限夹到 0.25、超过上限夹到 4）；
    /// FixedHeight 高度 &lt;180 或非正 → 回退 Native。输出尺寸 clamp 到 [1, <see cref="MaxDimension"/>]，
    /// 避免误设导致 RT 分配失败。UI 始终按窗口原生像素绘制，不受本计算影响。
    /// </para>
    /// </summary>
    public static class RenderResolutionMath
    {
        public const string ModeNative = "Native";
        public const string ModeScale = "Scale";
        public const string ModeFixedHeight = "FixedHeight";

        public const float MinScale = 0.25f;
        public const float MaxScale = 4.0f;
        public const int MinFixedHeight = 180;
        public const int MaxFixedHeight = 8192;

        /// <summary>输出渲染目标单边像素上限（防误设导致 RT 分配失败）。</summary>
        public const int MaxDimension = 8192;

        /// <summary>归一化模式字符串：未知/空 → <see cref="ModeNative"/>；合法值返回规范大小写。</summary>
        public static string NormalizeMode(string? mode)
        {
            if (string.Equals(mode, ModeScale, StringComparison.OrdinalIgnoreCase)) return ModeScale;
            if (string.Equals(mode, ModeFixedHeight, StringComparison.OrdinalIgnoreCase)) return ModeFixedHeight;
            return ModeNative;
        }

        /// <summary>
        /// 归一化比例：NaN/Inf/≤0 → 1；其余 clamp 到 [<see cref="MinScale"/>, <see cref="MaxScale"/>]。
        /// </summary>
        public static float NormalizeScale(float scale)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f) return 1f;
            if (scale < MinScale) return MinScale;
            if (scale > MaxScale) return MaxScale;
            return scale;
        }

        /// <summary>
        /// 归一化固定高度：&lt;180 或非正 → 0（表示非法/未配置，调用方回退 Native）；
        /// 超过 <see cref="MaxFixedHeight"/> → 夹到上限。
        /// </summary>
        public static int NormalizeFixedHeight(int height)
        {
            if (height < MinFixedHeight) return 0;
            return Math.Min(height, MaxFixedHeight);
        }

        /// <summary>
        /// 按配置计算世界层渲染分辨率。
        /// </summary>
        /// <param name="surface">实际窗口/呈现表面尺寸（Player=BackBuffer；Editor 自由视口=PresentTarget；F6=设计分辨率）。</param>
        /// <param name="mode">Native / Scale / FixedHeight（大小写不敏感，非法回退 Native）。</param>
        /// <param name="scale">Scale 模式比例（0.25–4.0）。</param>
        /// <param name="fixedHeight">FixedHeight 模式高度（≥180）。</param>
        /// <returns>世界层离屏 RT 像素尺寸；宽高比与 surface 保持一致（FixedHeight 宽度按表面宽高比推导）。</returns>
        public static Size2 Compute(Size2 surface, string? mode, float scale, int fixedHeight)
        {
            int sw = surface.Width > 0 ? surface.Width : 1;
            int sh = surface.Height > 0 ? surface.Height : 1;

            string normalizedMode = NormalizeMode(mode);
            switch (normalizedMode)
            {
                case ModeScale:
                {
                    float s = NormalizeScale(scale);
                    int w = ClampDimension((int)Math.Round(sw * (double)s));
                    int h = ClampDimension((int)Math.Round(sh * (double)s));
                    return new Size2(w, h);
                }
                case ModeFixedHeight:
                {
                    int fh = NormalizeFixedHeight(fixedHeight);
                    if (fh <= 0) return new Size2(ClampDimension(sw), ClampDimension(sh));   // 非法高度 → Native 回退
                    int w = ClampDimension((int)Math.Round(fh * (double)sw / sh));
                    return new Size2(w, fh);
                }
                default:
                    return new Size2(ClampDimension(sw), ClampDimension(sh));
            }
        }

        private static int ClampDimension(int value)
        {
            if (value < 1) return 1;
            if (value > MaxDimension) return MaxDimension;
            return value;
        }
    }
}
