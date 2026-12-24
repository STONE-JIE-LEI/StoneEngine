using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>约束 mix 通道（P3a-2b；2026-12-20 扩展）：IK/Physics 用 Mix；Path 用 RotateMix/TranslateMix；
    /// Transform 旧 4 mix（RotateMix/TranslateMix/ScaleMix/ShearMix）+ Spine 4.x 独立 MixX/MixY/MixScaleX/MixScaleY。</summary>
    public enum ConstraintMixChannel
    {
        Mix = 0,
        RotateMix = 1,
        TranslateMix = 2,
        ScaleMix = 3,
        ShearMix = 4,
        MixX = 5,
        MixY = 6,
        MixScaleX = 7,
        MixScaleY = 8,
    }

    /// <summary>
    /// 约束 mix 时间轴（P3a-2b；animations.&lt;a&gt;.constraints.&lt;name&gt;.&lt;channel&gt;）：标量 [0,1]，linear/stepped/Bezier。
    /// 写 ConstraintInstance 的 per-frame override（SetToSetupPose 清覆盖回默认 1；状态机 Apply 后生效）。
    /// 单条目 ApplyBlended 与多轨链 ApplyTrackChain 都按 alpha/blend 合成。
    /// </summary>
    public sealed class ConstraintMixTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly float[] _values;
        private readonly CurveKind[] _curves;
        private readonly float[] _cx1, _cy1, _cx2, _cy2;

        public string ConstraintName { get; }
        /// <summary>约束在 constraints[] 的文件序（DataIndex；用于链式混合数组索引）。</summary>
        public int ConstraintIndex { get; }
        public ConstraintMixChannel Channel { get; }
        public override int KeyframeCount => _times.Length;

        /// <summary>约束数据声明的默认 mix（时间轴未覆盖时）；所有未支持的组合回退 1。</summary>
        public static float DataMix(ConstraintData data, ConstraintMixChannel channel)
        {
            if (channel == ConstraintMixChannel.Mix)
            {
                if (data is IkConstraintData ikm) return ikm.Mix;
                if (data is PhysicsConstraintData phm) return phm.Mix;
                return 1f;
            }
            switch (data)
            {
                case TransformConstraintData t:
                    return channel switch
                    {
                        ConstraintMixChannel.RotateMix => t.RotateMix,
                        ConstraintMixChannel.TranslateMix => t.TranslateMix,
                        ConstraintMixChannel.ScaleMix => t.ScaleMix,
                        ConstraintMixChannel.ShearMix => t.ShearMix,
                        ConstraintMixChannel.MixX => t.MixX,
                        ConstraintMixChannel.MixY => t.MixY,
                        ConstraintMixChannel.MixScaleX => t.MixScaleX,
                        ConstraintMixChannel.MixScaleY => t.MixScaleY,
                        _ => 1f,
                    };
                case PathConstraintData p:
                    return channel switch
                    {
                        ConstraintMixChannel.RotateMix => p.RotateMix,
                        ConstraintMixChannel.TranslateMix => p.TranslateMix,
                        _ => 1f,
                    };
                default: return 1f;
            }
        }

        public IReadOnlyList<double> Times => _times;
        public IReadOnlyList<float> Values => _values;

        internal ConstraintMixTimeline(string constraintName, int constraintIndex, ConstraintMixChannel channel,
            double[] times, float[] values, CurveKind[] curves, float[] cx1, float[] cy1, float[] cx2, float[] cy2)
        {
            ConstraintName = constraintName; ConstraintIndex = constraintIndex; Channel = channel;
            _times = times; _values = values; _curves = curves; _cx1 = cx1; _cy1 = cy1; _cx2 = cx2; _cy2 = cy2;
        }

        public float Evaluate(double time)
        {
            int n = _times.Length;
            if (n == 0) return 1f;
            if (time <= _times[0]) return _values[0];
            if (time >= _times[n - 1]) return _values[n - 1];
            int lo = 0, hi = n - 2;
            while (lo < hi) { int mid = (lo + hi + 1) >> 1; if (_times[mid] <= time) lo = mid; else hi = mid - 1; }
            float u = (float)((time - _times[lo]) / (_times[lo + 1] - _times[lo]));
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
            float progress = _curves[lo] switch
            {
                CurveKind.Stepped => 0f,
                CurveKind.Bezier => CurveEvaluator.BezierProgress(u, _cx1[lo], _cy1[lo], _cx2[lo], _cy2[lo]),
                _ => u,
            };
            return _values[lo] + (_values[lo + 1] - _values[lo]) * progress;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            if (skeleton.TryGetConstraint(ConstraintName, out ConstraintInstance inst))
                inst.SetMixOverride(Channel, Evaluate(time));
        }

        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            if (!skeleton.TryGetConstraint(ConstraintName, out ConstraintInstance inst)) return;
            float a = alpha; if (float.IsNaN(a) || a < 0f) a = 0f; else if (a > 1f) a = 1f;
            float current = inst.GetEffectiveMix(Channel);
            float target = Evaluate(time);
            float setup = DataMix(inst.Data, Channel);
            float r = blend switch
            {
                MixBlend.First => target,
                MixBlend.Setup => target + (1f - a) * (setup - target),
                MixBlend.Add => current + a * (target - setup),
                _ => target + (1f - a) * (current - target),
            };
            if (float.IsNaN(r)) r = 0f; else if (r < 0f) r = 0f; else if (r > 1f) r = 1f;
            inst.SetMixOverride(Channel, r);
        }
    }
}
