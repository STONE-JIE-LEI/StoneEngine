using System;

namespace StoneEngine.Skeletal
{
    /// <summary>2026-12-21：4.3 physics reset 时间点（事件式）。状态机 Apply 时按 (lastTime,time] 跨越触发重置；Apply/ApplyBlended 本身为空。ConstraintIndex=DataIndex；-1 表示全部。</summary>
    public sealed class PhysicsResetTimeline : SkeletonTimeline
    {
        public double[] Times { get; }
        public int ConstraintIndex { get; }
        public string? ConstraintName { get; }
        public override int KeyframeCount => Times.Length;
        internal PhysicsResetTimeline(double[] times, int constraintIndex, string? constraintName) { Times = times; ConstraintIndex = constraintIndex; ConstraintName = constraintName; }
        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events) { }
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend) { }
    }
}
