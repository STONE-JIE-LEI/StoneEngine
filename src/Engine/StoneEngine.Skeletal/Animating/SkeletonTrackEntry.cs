using System;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 混合模式（P2-C2）：Setup=从 setup 混入；First=直接写目标（忽略 alpha）；Replace=lerp(current,target,alpha)；
    /// Add=current + setup 相对增量 × alpha。<c>Multiply</c> 留 P3（未定义；非法/未知值按 Replace 处理）。
    /// </summary>
    public enum MixBlend
    {
        Setup = 0,
        First = 1,
        Replace = 2,
        Add = 3,
    }

    /// <summary>
    /// 单条轨道条目（P1 单轨；P2-C2 启用混合字段：Alpha/MixDuration/MixTime/Blend/MixingFrom/四阈值/EffectiveAlpha）。
    /// TrackTime 为自条目开始起的绝对秒数（double），Apply 时按 loop/once 折算到 [0,duration]。
    /// 语义冻结见 docs/CodeWiki/27-skeletal-multitrack-state.md。
    /// </summary>
    public sealed class SkeletonTrackEntry
    {
        internal SkeletonTrackEntry(AnimationData? animation, bool loop, float delay, int trackIndex)
        {
            Animation = animation;
            AnimationName = animation?.Name ?? string.Empty;
            Loop = loop;
            Delay = delay;
            TrackIndex = trackIndex;
            Alpha = 1f;
            TimeScale = 1f;
            LastEventTime = -1d;
            Blend = MixBlend.Replace;
            EffectiveAlpha = 1f;
        }

        /// <summary>动画数据；AddEmptyAnimation / SetEmptyAnimation 产生的空条目为 null。</summary>
        public AnimationData? Animation { get; }
        public string AnimationName { get; }
        public int TrackIndex { get; }
        public bool Loop { get; set; }

        /// <summary>本条目成为 current 后、开始推进前要等待的秒数（AddAnimation 的 delay）。</summary>
        public float Delay { get; set; }
        /// <summary>剩余等待秒数（内部推进）。</summary>
        internal double DelayRemaining { get; set; }

        /// <summary>自条目开始起的绝对时间（秒，double 累计；循环时不回绕；Apply 时取模）。</summary>
        public double TrackTime { get; internal set; }
        /// <summary>单条目播放速率倍率（默认 1；≤0/NaN/∞ 冻结本条目的时间与 MixTime）。</summary>
        public float TimeScale { get; set; }

        /// <summary>目标 alpha（默认 1）。使用时 clamp 到 [0,1]（非有限值按 0）；实际贡献 = <see cref="EffectiveAlpha"/>。</summary>
        public float Alpha { get; set; }

        /// <summary>入场/退场混合时长（秒，默认 0；≤0/NaN/∞ 归一化为 0）。</summary>
        public float MixDuration { get; set; }
        /// <summary>自本次混合开始已推进的时长（秒）；Update 推进并封顶 MixDuration。公开可写（测试可设）。</summary>
        public float MixTime { get; set; }
        /// <summary>混合模式（默认 Replace）；整轨以 current 条目的 Blend 为准（mixingFrom 的 Blend 不参与）。</summary>
        public MixBlend Blend { get; set; }
        /// <summary>混合来源（旧 current）；仅 state 维护。链：current → MixingFrom → … → null（深度上限 32）。</summary>
        public SkeletonTrackEntry? MixingFrom { get; internal set; }

        /// <summary>事件阈值（默认 0）：本条目事件仅当 EffectiveAlpha &gt;= EventThreshold 时入队（相等发）。</summary>
        public float EventThreshold { get; set; }
        /// <summary>附件阈值（默认 0）：AttachmentTimeline 仅当 EffectiveAlpha &gt; max(AttachmentThreshold, AlphaAttachmentThreshold) 时应用。</summary>
        public float AttachmentThreshold { get; set; }
        /// <summary>DrawOrder 阈值（默认 0）：DrawOrderTimeline 仅当 EffectiveAlpha &gt; DrawOrderThreshold 时应用。</summary>
        public float DrawOrderThreshold { get; set; }
        /// <summary>Alpha 附件阈值（默认 0）：v1 无独立 alpha 附件类型，与 AttachmentThreshold 联合取大，共同门控 AttachmentTimeline。</summary>
        public float AlphaAttachmentThreshold { get; set; }

        /// <summary>最近一次 Update/Apply 计算出的有效 alpha = clamp(Alpha) × 混合权重 w（无 MixingFrom 时 w=1）。</summary>
        public float EffectiveAlpha { get; internal set; }

        /// <summary>Once 播完（或空条目等待结束）后为 true。</summary>
        public bool IsComplete { get; internal set; }
        /// <summary>AddEmptyAnimation / SetEmptyAnimation 占位条目（Animation == null）。</summary>
        public bool IsEmpty => Animation == null;
        /// <summary>当前是否处于入场混合中（有 MixedingFrom 且 MixTime &lt; MixDuration）。</summary>
        public bool IsMixing => MixingFrom != null && MixDuration > 0f && MixTime < MixDuration;
        /// <summary>已用于事件区间的上界绝对时间（首帧 -1 哨兵，使 t=0 事件也触发）；Seek 后重置为 seek 时间。</summary>
        public double LastEventTime { get; internal set; }
        /// <summary>2026-12-21：physics reset 时间点消费游标（本地时间）；Seek 置为 seek 时间。</summary>
        internal double LastResetTime { get; set; }
        /// <summary>动画时长（秒）；空条目为 0。</summary>
        public double Duration => Animation?.Duration ?? 0d;

        /// <summary>当前采样时间（秒，[0,duration]）：loop 取模，once 夹到 duration。</summary>
        public double LocalTime
        {
            get
            {
                double d = Duration;
                if (d <= 0d) return 0d;
                if (Loop) { double t = TrackTime % d; return t < 0d ? t + d : t; }
                return TrackTime < d ? TrackTime : d;
            }
        }

        public override string ToString()
            => (IsEmpty ? "<empty>" : AnimationName) + (Loop ? " (loop)" : " (once)") + " t=" + TrackTime.ToString("0.###");
    }
}
