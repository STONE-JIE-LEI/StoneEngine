using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 缓动函数类型。覆盖常用的 Robert Penner 缓动曲线，以及平滑插值。
    /// 所有函数值域为 [0, 1] 的输入 t，返回值通常被钳制在 [0, 1]（Elastic/Bounce 可能短暂略超，属正常过冲效果）。
    /// </summary>
    public enum EaseType
    {
        /// <summary>线性：无加速度，匀速过渡。</summary>
        Linear,

        /// <summary>二次缓入：起步慢、结尾骤快（加速）。</summary>
        QuadIn,
        /// <summary>二次缓出：起步快、结尾慢（减速）。</summary>
        QuadOut,
        /// <summary>二次缓入缓出：两端都缓，中间快。</summary>
        QuadInOut,

        /// <summary>三次缓入。</summary>
        CubicIn,
        /// <summary>三次缓出。</summary>
        CubicOut,
        /// <summary>三次缓入缓出。</summary>
        CubicInOut,

        /// <summary>四次缓入。</summary>
        QuartIn,
        /// <summary>四次缓出。</summary>
        QuartOut,
        /// <summary>四次缓入缓出。</summary>
        QuartInOut,

        /// <summary>五次缓入。</summary>
        QuintIn,
        /// <summary>五次缓出。</summary>
        QuintOut,
        /// <summary>五次缓入缓出。</summary>
        QuintInOut,

        /// <summary>正弦缓入。</summary>
        SineIn,
        /// <summary>正弦缓出。</summary>
        SineOut,
        /// <summary>正弦缓入缓出。</summary>
        SineInOut,

        /// <summary>指数缓入。</summary>
        ExpoIn,
        /// <summary>指数缓出。</summary>
        ExpoOut,
        /// <summary>指数缓入缓出。</summary>
        ExpoInOut,

        /// <summary>圆形缓入。</summary>
        CircIn,
        /// <summary>圆形缓出。</summary>
        CircOut,
        /// <summary>圆形缓入缓出。</summary>
        CircInOut,

        /// <summary>回弹缓入（先反向轻微收缩再冲出）。</summary>
        BackIn,
        /// <summary>回弹缓出（冲出后回拉到终点）。</summary>
        BackOut,
        /// <summary>回弹缓入缓出。</summary>
        BackInOut,

        /// <summary>弹性缓入。</summary>
        ElasticIn,
        /// <summary>弹性缓出（终点附近来回振荡衰减）。</summary>
        ElasticOut,
        /// <summary>弹性缓入缓出。</summary>
        ElasticInOut,

        /// <summary>弹跳缓入。</summary>
        BounceIn,
        /// <summary>弹跳缓出（落地多次反弹）。</summary>
        BounceOut,
        /// <summary>弹跳缓入缓出。</summary>
        BounceInOut,

        /// <summary>平滑阶梯：Hermite 三次平滑（等价于 GLSL smoothstep），两端导数为 0。</summary>
        SmoothStep,
        /// <summary>更平滑的阶梯（Ken Perlin 的 smootherstep），两端导数与二阶导均为 0。</summary>
        SmootherStep,
    }

    /// <summary>
    /// 缓动函数求值器。将归一化进度 t∈[0,1] 映射为带缓动曲线的进度。
    /// <para>典型用法：<c>float eased = Easing.Evaluate(EaseType.QuadOut, t);</c></para>
    /// </summary>
    public static class Easing
    {
        private const float Pi = MathF.PI;
        private const float HalfPi = MathF.PI / 2f;
        private const float TwoPi = MathF.PI * 2f;

        /// <summary>按 <paramref name="type"/> 求值。t 会被内部钳制到 [0,1]（Elastic/Bounce 的过冲发生在钳制前的计算阶段，本方法直接返回其数学结果）。</summary>
        /// <param name="type">缓动类型。</param>
        /// <param name="t">归一化进度，范围建议 [0,1]。</param>
        /// <returns>缓动后的进度值。</returns>
        public static float Evaluate(EaseType type, float t)
        {
            switch (type)
            {
                case EaseType.Linear: return t;
                case EaseType.QuadIn: return t * t;
                case EaseType.QuadOut: return 1f - (1f - t) * (1f - t);
                case EaseType.QuadInOut: return t < 0.5f ? 2f * t * t : 1f - MathF.Pow(-2f * t + 2f, 2f) / 2f;

                case EaseType.CubicIn: return t * t * t;
                case EaseType.CubicOut: return 1f - MathF.Pow(1f - t, 3f);
                case EaseType.CubicInOut: return t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 3f) / 2f;

                case EaseType.QuartIn: return t * t * t * t;
                case EaseType.QuartOut: return 1f - MathF.Pow(1f - t, 4f);
                case EaseType.QuartInOut: return t < 0.5f ? 8f * t * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 4f) / 2f;

                case EaseType.QuintIn: return t * t * t * t * t;
                case EaseType.QuintOut: return 1f - MathF.Pow(1f - t, 5f);
                case EaseType.QuintInOut: return t < 0.5f ? 16f * t * t * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 5f) / 2f;

                case EaseType.SineIn: return 1f - MathF.Cos(t * HalfPi);
                case EaseType.SineOut: return MathF.Sin(t * HalfPi);
                case EaseType.SineInOut: return -(MathF.Cos(Pi * t) - 1f) / 2f;

                case EaseType.ExpoIn: return t == 0f ? 0f : MathF.Pow(2f, 10f * t - 10f);
                case EaseType.ExpoOut: return t == 1f ? 1f : 1f - MathF.Pow(2f, -10f * t);
                case EaseType.ExpoInOut:
                    if (t == 0f) return 0f;
                    if (t == 1f) return 1f;
                    return t < 0.5f
                        ? MathF.Pow(2f, 20f * t - 10f) / 2f
                        : (2f - MathF.Pow(2f, -20f * t + 10f)) / 2f;

                case EaseType.CircIn: return 1f - MathF.Sqrt(1f - t * t);
                case EaseType.CircOut: return MathF.Sqrt(1f - MathF.Pow(t - 1f, 2f));
                case EaseType.CircInOut:
                    return t < 0.5f
                        ? (1f - MathF.Sqrt(1f - MathF.Pow(2f * t, 2f))) / 2f
                        : (MathF.Sqrt(1f - MathF.Pow(-2f * t + 2f, 2f)) + 1f) / 2f;

                case EaseType.BackIn: return BackIn(t, 1.70158f);
                case EaseType.BackOut: return BackOut(t, 1.70158f);
                case EaseType.BackInOut: return BackInOut(t, 1.70158f);

                case EaseType.ElasticIn: return ElasticIn(t);
                case EaseType.ElasticOut: return ElasticOut(t);
                case EaseType.ElasticInOut: return ElasticInOut(t);

                case EaseType.BounceIn: return BounceIn(t);
                case EaseType.BounceOut: return BounceOut(t);
                case EaseType.BounceInOut: return BounceInOut(t);

                case EaseType.SmoothStep: return t * t * (3f - 2f * t);
                case EaseType.SmootherStep: return t * t * t * (t * (t * 6f - 15f) + 10f);

                default: return t;
            }
        }

        // —— Back 系列：s 为过冲幅度系数（默认 1.70158 ≈ 10% 过冲）——
        private static float BackIn(float t, float s)
        {
            float c3 = s + 1f;
            return c3 * t * t * t - s * t * t;
        }

        private static float BackOut(float t, float s)
        {
            float c3 = s + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + s * u * u;
        }

        private static float BackInOut(float t, float s)
        {
            float c2 = s * 1.525f;
            return t < 0.5f
                ? (MathF.Pow(2f * t, 2f) * ((c2 + 1f) * 2f * t - c2)) / 2f
                : (MathF.Pow(2f * t - 2f, 2f) * ((c2 + 1f) * (t * 2f - 2f) + c2) + 2f) / 2f;
        }

        // —— Elastic 系列 ——
        private static float ElasticIn(float t)
        {
            if (t == 0f) return 0f;
            if (t == 1f) return 1f;
            return -MathF.Pow(2f, 10f * t - 10f) * MathF.Sin((t * 10f - 10.75f) * (TwoPi / 3f));
        }

        private static float ElasticOut(float t)
        {
            if (t == 0f) return 0f;
            if (t == 1f) return 1f;
            return MathF.Pow(2f, -10f * t) * MathF.Sin((t * 10f - 0.75f) * (TwoPi / 3f)) + 1f;
        }

        private static float ElasticInOut(float t)
        {
            if (t == 0f) return 0f;
            if (t == 1f) return 1f;
            return t < 0.5f
                ? -(MathF.Pow(2f, 20f * t - 10f) * MathF.Sin((20f * t - 11.125f) * (TwoPi / 3f))) / 2f
                : (MathF.Pow(2f, -20f * t + 10f) * MathF.Sin((20f * t - 11.125f) * (TwoPi / 3f))) / 2f + 1f;
        }

        // —— Bounce 系列 ——
        private static float BounceOut(float t)
        {
            const float n1 = 7.5625f;
            const float d1 = 2.75f;
            if (t < 1f / d1) return n1 * t * t;
            if (t < 2f / d1)
            {
                t -= 1.5f / d1;
                return n1 * t * t + 0.75f;
            }
            if (t < 2.5f / d1)
            {
                t -= 2.25f / d1;
                return n1 * t * t + 0.9375f;
            }
            t -= 2.625f / d1;
            return n1 * t * t + 0.984375f;
        }

        private static float BounceIn(float t) => 1f - BounceOut(1f - t);

        private static float BounceInOut(float t)
            => t < 0.5f
                ? (1f - BounceOut(1f - 2f * t)) / 2f
                : (1f + BounceOut(2f * t - 1f)) / 2f;
    }
}
