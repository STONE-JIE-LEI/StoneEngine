using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>约束的非 mix 属性通道（2026-12-21 第二批）：IK softness/bendPositive/compress/stretch/uniform；Path position/spacing。</summary>
    public enum ConstraintPropertyChannel
    {
        Softness = 0,
        BendPositive = 1,
        Compress = 2,
        Stretch = 3,
        Uniform = 4,
        Position = 5,
        Spacing = 6,
        // 2026-12-21：4.3 Physics 属性时间轴（mix 仍由 ConstraintMixTimeline 的 Mix 通道处理；reset 暂不转换）
        PhysicsInertia = 7,
        PhysicsStrength = 8,
        PhysicsDamping = 9,
        PhysicsMass = 10,
        PhysicsWind = 11,
        PhysicsGravity = 12,
        // 2026-12-21：4.3 Slider 姿态时间轴（time/mix；无骨骼驱动时 time 直接作为 scrub 时间）
        SliderTime = 13,
        SliderMix = 14,
    }

    /// <summary>
    /// 约束属性时间轴（Stone schema：animations.&lt;a&gt;.constraints.&lt;name&gt;.&lt;channel&gt;）。
    /// 数值通道（softness/position/spacing）linear/stepped/Bezier 插值；bool 通道（bendPositive/compress/stretch/uniform）按 key 阶梯生效。
    /// 写 ConstraintInstance 的 per-frame override；SetToSetupPose 清空。
    /// </summary>
    public sealed class ConstraintPropertyTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly float[] _values;
        private readonly CurveKind[] _curves;
        private readonly float[] _cx1, _cy1, _cx2, _cy2;

        public string ConstraintName { get; }
        public int ConstraintIndex { get; }
        public ConstraintPropertyChannel Channel { get; }
        public override int KeyframeCount => _times.Length;
        public IReadOnlyList<double> Times => _times;
        public IReadOnlyList<float> Values => _values;
        public static bool IsDiscrete(ConstraintPropertyChannel channel) => channel is ConstraintPropertyChannel.BendPositive or ConstraintPropertyChannel.Compress or ConstraintPropertyChannel.Stretch or ConstraintPropertyChannel.Uniform;

        /// <summary>Data 声明的默认属性值（bool 用 1/0）。</summary>
        public static float DataValue(ConstraintData data, ConstraintPropertyChannel channel)
        {
            if (data is IkConstraintData ik)
            {
                return channel switch
                {
                    ConstraintPropertyChannel.Softness => ik.Softness,
                    ConstraintPropertyChannel.BendPositive => ik.BendPositive ? 1f : 0f,
                    ConstraintPropertyChannel.Compress => ik.Compress ? 1f : 0f,
                    ConstraintPropertyChannel.Stretch => ik.Stretch ? 1f : 0f,
                    ConstraintPropertyChannel.Uniform => ik.Uniform ? 1f : 0f,
                    _ => 0f,
                };
            }
            if (data is PathConstraintData path)
            {
                return channel switch
                {
                    ConstraintPropertyChannel.Position => path.Position,
                    ConstraintPropertyChannel.Spacing => path.Spacing,
                    _ => 0f,
                };
            }
            if (data is PhysicsConstraintData ph)
            {
                return channel switch
                {
                    ConstraintPropertyChannel.PhysicsInertia => ph.Inertia,
                    ConstraintPropertyChannel.PhysicsStrength => ph.Strength,
                    ConstraintPropertyChannel.PhysicsDamping => ph.Damping,
                    ConstraintPropertyChannel.PhysicsMass => ph.Mass,
                    ConstraintPropertyChannel.PhysicsWind => ph.WindX,
                    ConstraintPropertyChannel.PhysicsGravity => ph.GravityX,
                    _ => 0f,
                };
            }
            if (data is SliderConstraintData sl)
            {
                return channel switch
                {
                    ConstraintPropertyChannel.SliderTime => sl.Time,
                    ConstraintPropertyChannel.SliderMix => sl.Mix,
                    _ => 0f,
                };
            }
            return 0f;
        }

        internal ConstraintPropertyTimeline(string constraintName, int constraintIndex, ConstraintPropertyChannel channel,
            double[] times, float[] values, CurveKind[] curves, float[] cx1, float[] cy1, float[] cx2, float[] cy2)
        {
            ConstraintName = constraintName; ConstraintIndex = constraintIndex; Channel = channel;
            _times = times; _values = values; _curves = curves; _cx1 = cx1; _cy1 = cy1; _cx2 = cx2; _cy2 = cy2;
        }

        public float Evaluate(double time)
        {
            int n = _times.Length;
            if (n == 0) return 0f;
            if (time <= _times[0]) return _values[0];
            if (time >= _times[n - 1]) return _values[n - 1];
            if (IsDiscrete(Channel))
            {
                int lo = 0, hi = n - 2;
                while (lo < hi) { int mid = (lo + hi + 1) >> 1; if (_times[mid] <= time) lo = mid; else hi = mid - 1; }
                return _values[lo];
            }
            int a = 0, b = n - 2;
            while (a < b) { int mid = (a + b + 1) >> 1; if (_times[mid] <= time) a = mid; else b = mid - 1; }
            float u = (float)((time - _times[a]) / (_times[a + 1] - _times[a]));
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
            float progress = _curves[a] switch
            {
                CurveKind.Stepped => 0f,
                CurveKind.Bezier => CurveEvaluator.BezierProgress(u, _cx1[a], _cy1[a], _cx2[a], _cy2[a]),
                _ => u,
            };
            return _values[a] + (_values[a + 1] - _values[a]) * progress;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            if (skeleton.TryGetConstraint(ConstraintName, out ConstraintInstance inst))
                inst.SetPropertyOverride(Channel, Evaluate(time));
        }

        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            if (!skeleton.TryGetConstraint(ConstraintName, out ConstraintInstance inst)) return;
            float target = Evaluate(time);
            if (IsDiscrete(Channel)) { inst.SetPropertyOverride(Channel, target); return; }
            float a = alpha; if (float.IsNaN(a) || a < 0f) a = 0f; else if (a > 1f) a = 1f;
            float current = inst.GetEffectiveProperty(Channel);
            float setup = DataValue(inst.Data, Channel);
            float r = blend switch
            {
                MixBlend.First => target,
                MixBlend.Setup => target + (1f - a) * (setup - target),
                MixBlend.Add => current + a * (target - setup),
                _ => target + (1f - a) * (current - target),
            };
            if (float.IsNaN(r)) r = setup;
            if (Channel == ConstraintPropertyChannel.Softness && r < 0f) r = 0f;
            inst.SetPropertyOverride(Channel, r);
        }
    }
}
