using System;
using System.Collections.Generic;
using StoneEngine.Core;

namespace StoneEngine.Skeletal
{
    /// <summary>时间轴基类（P1 单轨；Apply 以 alpha=1 直接写入 setup 相对姿态）。</summary>
    public abstract class SkeletonTimeline
    {
        /// <summary>本时间轴的关键帧数量。</summary>
        public abstract int KeyframeCount { get; }

        /// <summary>把本时间轴在 time 处的值写入 Skeleton 局部姿态（调用前状态机已把姿态重置到 setup）。</summary>
        public abstract void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events);

        /// <summary>事件时间轴在 (lastAbsolute, newAbsolute] 内追加事件（其余时间轴为空实现）。</summary>
        public virtual void CollectEvents(double lastAbsolute, double newAbsolute, double duration, bool loop, SkeletonEventQueue events) { }

        /// <summary>
        /// 按 alpha/blend 把本时间轴在 time 处的目标写入 Skeleton（P2-C2 单条目路径）。
        /// 公式见 docs/CodeWiki/27-skeletal-multitrack-state.md §5.1：Replace=lerp(current,target,a)；Setup=lerp(setup,target,a)；
        /// Add=current+a·setup相对增量；First=直接写目标（忽略 alpha）。离散时间轴由状态机先做阈值门控再调用（无条件写目标）。
        /// </summary>
        public virtual void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend) => Apply(skeleton, 0d, time, null);
    }

    /// <summary>
    /// 单通道骨骼时间轴。值域（25A 冻结）：rotate / translate / shear = setup 相对增量；scale = setup 倍率。
    /// 段内 progress：linear / stepped（保持左值）/ Bezier；value = v0 + (v1−v0)·progress。
    /// 角度在读取期已转弧度；此处 raw 即数据域值（增量 or 倍率）。
    /// </summary>
    public sealed class BoneTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly float[] _values;
        private readonly CurveKind[] _curves;
        private readonly float[] _cx1, _cy1, _cx2, _cy2;

        public int BoneIndex { get; }
        public BoneChannel Channel { get; }
        public override int KeyframeCount => _times.Length;

        /// <summary>关键帧时间（秒）。</summary>
        public IReadOnlyList<double> Times => _times;
        /// <summary>关键帧值（rotate/shear 为弧度增量；translate 为 px 增量；scale 为倍率）。</summary>
        public IReadOnlyList<float> Values => _values;

        internal BoneTimeline(int boneIndex, BoneChannel channel, double[] times, float[] values,
            CurveKind[] curves, float[] cx1, float[] cy1, float[] cx2, float[] cy2)
        {
            BoneIndex = boneIndex; Channel = channel; _times = times; _values = values;
            _curves = curves; _cx1 = cx1; _cy1 = cy1; _cx2 = cx2; _cy2 = cy2;
        }

        /// <summary>求 time 处原始值（不做 setup 叠加）。t≤首帧取首值；t≥末帧取末值。</summary>
        public float EvaluateRaw(double time)
        {
            int n = _times.Length;
            if (n == 0) return 0f;
            if (time <= _times[0]) return _values[0];
            if (time >= _times[n - 1]) return _values[n - 1];

            int i = FindSegment(time);
            double t0 = _times[i], t1 = _times[i + 1];
            float u = t1 > t0 ? (float)((time - t0) / (t1 - t0)) : 1f;
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;

            float progress;
            switch (_curves[i])
            {
                case CurveKind.Stepped: progress = 0f; break;
                case CurveKind.Bezier: progress = CurveEvaluator.BezierProgress(u, _cx1[i], _cy1[i], _cx2[i], _cy2[i]); break;
                default: progress = u; break;
            }

            return _values[i] + (_values[i + 1] - _values[i]) * progress;
        }

        private int FindSegment(double time)
        {
            // 二分：返回满足 _times[i] <= time < _times[i+1] 的 i（0..n-2）。
            int lo = 0, hi = _times.Length - 2;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_times[mid] <= time) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            Bone bone = skeleton.Bones[BoneIndex];
            BoneData data = bone.Data;
            float raw = EvaluateRaw(time);
            switch (Channel)
            {
                case BoneChannel.Rotate: bone.Rotation = data.Rotation + raw; break;
                case BoneChannel.TranslateX: bone.X = data.X + raw; break;
                case BoneChannel.TranslateY: bone.Y = data.Y + raw; break;
                case BoneChannel.ScaleX: bone.ScaleX = data.ScaleX * raw; break;
                case BoneChannel.ScaleY: bone.ScaleY = data.ScaleY * raw; break;
                case BoneChannel.ShearX: bone.ShearX = data.ShearX + raw; break;
                case BoneChannel.ShearY: bone.ShearY = data.ShearY + raw; break;
            }
        }

        /// <summary>
        /// P2-C2 单条目 alpha/blend 写入：Replace=lerp(current,target,a)；Setup=lerp(setup,target,a)；
        /// Add=current+a·Δsetup（rotate/shear/translate 加 raw；scale 加 setup*(raw−1)）；First=直接写 target。
        /// 旋转走最短弧（a=1 时精确等于 target）。
        /// </summary>
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            Bone bone = skeleton.Bones[BoneIndex];
            BoneData data = bone.Data;
            float raw = EvaluateRaw(time);
            float a = alpha;
            if (float.IsNaN(a) || a < 0f) a = 0f; else if (a > 1f) a = 1f;
            switch (Channel)
            {
                case BoneChannel.Rotate:
                    bone.Rotation = BlendAngle(bone.Rotation, data.Rotation, data.Rotation + raw, raw, a, blend); break;
                case BoneChannel.TranslateX:
                    bone.X = BlendScalar(bone.X, data.X, data.X + raw, raw, a, blend); break;
                case BoneChannel.TranslateY:
                    bone.Y = BlendScalar(bone.Y, data.Y, data.Y + raw, raw, a, blend); break;
                case BoneChannel.ScaleX:
                    bone.ScaleX = BlendScalar(bone.ScaleX, data.ScaleX, data.ScaleX * raw, data.ScaleX * (raw - 1f), a, blend); break;
                case BoneChannel.ScaleY:
                    bone.ScaleY = BlendScalar(bone.ScaleY, data.ScaleY, data.ScaleY * raw, data.ScaleY * (raw - 1f), a, blend); break;
                case BoneChannel.ShearX:
                    bone.ShearX = BlendScalar(bone.ShearX, data.ShearX, data.ShearX + raw, raw, a, blend); break;
                case BoneChannel.ShearY:
                    bone.ShearY = BlendScalar(bone.ShearY, data.ShearY, data.ShearY + raw, raw, a, blend); break;
            }
        }

        private static float BlendScalar(float p0, float setup, float target, float addDelta, float alpha, MixBlend blend)
        {
            switch (blend)
            {
                case MixBlend.First: return target;
                case MixBlend.Setup: return target + (1f - alpha) * (setup - target);
                case MixBlend.Add: return p0 + alpha * addDelta;
                default: return target + (1f - alpha) * (p0 - target);
            }
        }

        /// <summary>最短角差：把 to−from 归一化到 (−π, π]。</summary>
        private static float ShortestDelta(float from, float to)
        {
            double d = (double)to - from;
            const double TwoPi = Math.PI * 2.0;
            d %= TwoPi;
            if (d > Math.PI) d -= TwoPi;
            else if (d <= -Math.PI) d += TwoPi;
            return (float)d;
        }

        private static float BlendAngle(float p0, float setup, float target, float addRaw, float alpha, MixBlend blend)
        {
            switch (blend)
            {
                case MixBlend.First: return target;
                case MixBlend.Setup: return target + (1f - alpha) * ShortestDelta(target, setup);
                case MixBlend.Add: return p0 + alpha * addRaw;
                default: return target + (1f - alpha) * ShortestDelta(target, p0);
            }
        }
    }

    /// <summary>
    /// 插槽附件时间轴（离散）：t&lt;首帧 → setup 附件；否则取最后一个 time≤t 的 name（null=清空）。
    /// </summary>
    public sealed class AttachmentTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly string?[] _names;

        public int SlotIndex { get; }
        public override int KeyframeCount => _times.Length;
        public IReadOnlyList<double> Times => _times;
        /// <summary>关键帧附件名（null = 清空附件）。</summary>
        public IReadOnlyList<string?> Names => _names;

        internal AttachmentTimeline(int slotIndex, double[] times, string?[] names)
        {
            SlotIndex = slotIndex; _times = times; _names = names;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            Slot slot = skeleton.Slots[SlotIndex];
            if (time < _times[0])
            {
                slot.SetAttachment(slot.Data.AttachmentName);
                return;
            }
            int lo = 0, hi = _times.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_times[mid] <= time) lo = mid; else hi = mid - 1;
            }
            slot.SetAttachment(_names[lo]);
        }

        /// <summary>time 处应生效的附件名：t&lt;首帧 → setupName；否则最后一个 time≤t 的 name（null=清空）。</summary>
        public string? EvaluateName(double time, string? setupName)
        {
            if (_times.Length == 0) return setupName;
            if (time < _times[0]) return setupName;
            int lo = 0, hi = _times.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_times[mid] <= time) lo = mid; else hi = mid - 1;
            }
            return _names[lo];
        }

        /// <summary>P2-C2 离散写入：无条件写 time 处目标（阈值门由 SkeletalAnimationState 判定）。</summary>
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            Slot slot = skeleton.Slots[SlotIndex];
            slot.SetAttachment(EvaluateName(time, slot.Data.AttachmentName));
        }
    }

    /// <summary>
    /// 事件时间轴。事件不在 Apply 中触发：由 SkeletalAnimationState.Update 用绝对时间区间
    /// (lastAbsolute, newAbsolute] 调 <see cref="CollectEvents"/> 入队（首帧 last=-1，t=0 也触发；t=end 触发；跨循环逐圈补发）。
    /// </summary>
    public sealed class EventTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly string[] _names;
        private readonly EventData[] _eventData;

        public override int KeyframeCount => _times.Length;
        public IReadOnlyList<double> Times => _times;
        public IReadOnlyList<string> Names => _names;

        internal EventTimeline(double[] times, string[] names, EventData[] eventData)
        {
            _times = times; _names = names; _eventData = eventData;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            // 事件时间轴不修改姿态；触发见 CollectEvents。
        }

        /// <summary>事件时间轴不写姿态（alpha/blend 无作用）。</summary>
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend) { }

        public override void CollectEvents(double lastAbsolute, double newAbsolute, double duration, bool loop, SkeletonEventQueue events)
        {
            if (_times.Length == 0 || newAbsolute <= lastAbsolute) return;

            if (!loop || duration <= 0d)
            {
                for (int i = 0; i < _times.Length; i++)
                {
                    double occ = _times[i];
                    if (occ > lastAbsolute && occ <= newAbsolute)
                        events.Enqueue(new SkeletonEvent(_eventData[i], occ));
                }
                return;
            }

            long kStart = (long)Math.Floor(Math.Max(0d, lastAbsolute) / duration);
            long kEnd = (long)Math.Floor(Math.Max(0d, newAbsolute) / duration);
            // 防御：单帧跨 4096 圈以上（异常 dt）时只补最后 4096 圈并告警一次。
            if (kEnd - kStart > 4096)
            {
                DebugLog.Warn("[Skeletal] 单帧跨循环次数过多（>" + (kEnd - kStart) + "），仅补发最后 4096 圈事件。");
                kStart = kEnd - 4096;
            }

            for (long k = kStart; k <= kEnd; k++)
            {
                double baseTime = k * duration;
                for (int i = 0; i < _times.Length; i++)
                {
                    double occ = baseTime + _times[i];
                    if (occ > lastAbsolute && occ <= newAbsolute)
                        events.Enqueue(new SkeletonEvent(_eventData[i], _times[i]));
                }
            }
        }
    }

    /// <summary>一个动画（不可变）：时长 + 全部时间轴 + 事件时间轴 + 关键帧计数。</summary>
    public sealed class AnimationData
    {
        public string Name { get; }
        /// <summary>时长（秒）= 该动画全部关键帧（骨骼/插槽/事件）time 的最大值；无关键帧为 0。</summary>
        public double Duration { get; }
        public IReadOnlyList<SkeletonTimeline> Timelines { get; }
        public EventTimeline? EventTimeline { get; }
        /// <summary>关键帧总数（translate 的 X/Y 两个分量按 1 个关键帧计；与 25A README 的 keyframe 计数一致）。</summary>
        public int KeyframeCount { get; }
        public int BoneTimelineCount { get; }
        public int AttachmentTimelineCount { get; }
        /// <summary>P2-C1：槽颜色时间轴条数（rgba/rgb/alpha 各算 1 条）。</summary>
        public int SlotColorTimelineCount { get; }
        /// <summary>P2-C1：bone inherit 时间轴条数。</summary>
        public int InheritTimelineCount { get; }
        /// <summary>P2-C1：deform 时间轴条数（每个 (slot,attachment) 一条）。</summary>
        public int DeformTimelineCount { get; }
        /// <summary>P2-C1：drawOrder 时间轴条数（0/1）。</summary>
        public int DrawOrderTimelineCount { get; }
        /// <summary>P3a-2b：约束 mix 时间轴条数（每约束每通道 1 条）。</summary>
        public int ConstraintTimelineCount { get; }

        internal AnimationData(string name, double duration, List<SkeletonTimeline> timelines,
            EventTimeline? eventTimeline, int keyframeCount)
        {
            Name = name; Duration = duration; Timelines = timelines; EventTimeline = eventTimeline; KeyframeCount = keyframeCount;
            int bones = 0, atts = 0, colors = 0, inherits = 0, deforms = 0, orders = 0, cons = 0;
            for (int i = 0; i < timelines.Count; i++)
            {
                SkeletonTimeline t = timelines[i];
                if (t is BoneTimeline) bones++;
                else if (t is AttachmentTimeline) atts++;
                else if (t is SlotColorTimeline) colors++;
                else if (t is InheritTimeline) inherits++;
                else if (t is DeformTimeline) deforms++;
                else if (t is DrawOrderTimeline) orders++;
                else if (t is ConstraintMixTimeline || t is ConstraintPropertyTimeline) cons++;
            }
            BoneTimelineCount = bones;
            AttachmentTimelineCount = atts;
            SlotColorTimelineCount = colors;
            InheritTimelineCount = inherits;
            DeformTimelineCount = deforms;
            DrawOrderTimelineCount = orders;
            ConstraintTimelineCount = cons;
        }

        /// <summary>把 (lastAbsolute, newAbsolute] 内的事件按时间顺序追加到队列。</summary>
        public void CollectEvents(double lastAbsolute, double newAbsolute, bool loop, SkeletonEventQueue events)
            => EventTimeline?.CollectEvents(lastAbsolute, newAbsolute, Duration, loop, events);

        public override string ToString() => Name;
    }
}
