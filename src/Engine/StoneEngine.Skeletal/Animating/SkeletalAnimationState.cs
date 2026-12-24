using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 多轨骨骼动画状态机（P2-C2）：track 0 为 base，track 1..15 为叠加/覆盖轨；支持 Alpha/MixBlend、
    /// 交叉淡化（SetAnimation mixDuration）、队列（AddAnimation）、空动画退场、四阈值与事件筛选。
    /// 语义冻结见 docs/CodeWiki/27-skeletal-multitrack-state.md（与 Spine 4.x 的差异见该文 §10）。
    /// 旧 P1 单轨 API（SetAnimation(name,loop)、AddAnimation(name,delay,loop)、AddEmptyAnimation(delay)、
    /// ClearTrack()、Seek(double)、Current/Next/CurrentAnimationName）保持源码与默认行为兼容（track 0）。
    /// </summary>
    public sealed class SkeletalAnimationState
    {
        /// <summary>合法轨道索引上界：0..MaxTracks-1（固定 16 槽；稀疏合法）。</summary>
        public const int MaxTracks = 16;
        private const int MaxChainDepth = 32;

        private sealed class Track
        {
            public SkeletonTrackEntry? Current;
            public readonly Queue<SkeletonTrackEntry> Pending = new Queue<SkeletonTrackEntry>();
        }

        private readonly struct EventInterval
        {
            public readonly SkeletonTrackEntry Entry;
            public readonly double Last;
            public readonly double New;
            public readonly bool Loop;
            public EventInterval(SkeletonTrackEntry entry, double last, double @new, bool loop) { Entry = entry; Last = last; New = @new; Loop = loop; }
        }

        private readonly SkeletonData _data;
        private readonly Track?[] _tracks = new Track?[MaxTracks];
        private readonly List<SkeletonTrackEntry> _chain = new List<SkeletonTrackEntry>(8);
        private readonly List<EventInterval> _intervals = new List<EventInterval>(8);
        // 本帧由 queue 出队接替且后继 MixDuration<=0 时，被丢弃的上一 current 的本帧事件区间仍按 P1 入队（仅本帧有效）。
        private readonly List<SkeletonTrackEntry> _keepIntervals = new List<SkeletonTrackEntry>(4);

        public SkeletalAnimationState(SkeletonData data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            Events = new SkeletonEventQueue();
        }

        /// <summary>轨道 0 的当前条目（P1 兼容；= GetCurrent(0)）。</summary>
        public SkeletonTrackEntry? Current => GetCurrent(0);
        /// <summary>轨道 0 的队首待播条目（P1 兼容；= GetNext(0)）。</summary>
        public SkeletonTrackEntry? Next => GetNext(0);
        /// <summary>轨道 0 当前动画名（P1 兼容）。</summary>
        public string? CurrentAnimationName => GetCurrent(0)?.AnimationName;
        /// <summary>状态级播放速率（默认 1；对全部轨生效；≤0/NaN/∞ 冻结）。</summary>
        public float TimeScale { get; set; } = 1f;
        /// <summary>已触发事件队列；由组件在 Update 末尾 drain 后 Clear。</summary>
        public SkeletonEventQueue Events { get; }

        // ==================== 轨道查询 ====================

        /// <summary>取指定轨当前条目；trackIndex 非法（&lt;0 或 ≥MaxTracks）返回 null。</summary>
        public SkeletonTrackEntry? GetCurrent(int trackIndex)
            => (uint)trackIndex < (uint)MaxTracks && _tracks[trackIndex] != null ? _tracks[trackIndex]!.Current : null;

        /// <summary>取指定轨队首待播条目；无队列或 trackIndex 非法返回 null。</summary>
        public SkeletonTrackEntry? GetNext(int trackIndex)
        {
            if ((uint)trackIndex >= (uint)MaxTracks) return null;
            Track? t = _tracks[trackIndex];
            return t != null && t.Pending.Count > 0 ? t.Pending.Peek() : null;
        }

        private static void ValidateTrack(int trackIndex, string paramName = "trackIndex")
        {
            if ((uint)trackIndex >= (uint)MaxTracks)
                throw new ArgumentOutOfRangeException(paramName, trackIndex, "轨道索引必须为 0.." + (MaxTracks - 1) + "（MaxTracks=" + MaxTracks + "）。");
        }

        private Track EnsureTrack(int trackIndex)
        {
            Track? t = _tracks[trackIndex];
            if (t == null) { t = new Track(); _tracks[trackIndex] = t; }
            return t;
        }

        private static float NormalizePositive(float value)
            => float.IsNaN(value) || float.IsInfinity(value) || value <= 0f ? 0f : value;

        // ==================== 设置当前动画 ====================

        /// <summary>轨道 0：立即切换当前动画（清空该轨队列与全局 Events）。mixDuration&gt;0 且已有 current 时交叉淡化入场。</summary>
        public SkeletonTrackEntry SetAnimation(string name, bool loop = true, float mixDuration = 0f)
            => SetAnimation(0, name, loop, mixDuration);

        /// <summary>SetAnimation 的别名（P1）。</summary>
        public SkeletonTrackEntry Play(string name, bool loop = true, float mixDuration = 0f)
            => SetAnimation(0, name, loop, mixDuration);

        /// <summary>Play 的别名（多轨）。</summary>
        public SkeletonTrackEntry Play(int trackIndex, string name, bool loop = true, float mixDuration = 0f)
            => SetAnimation(trackIndex, name, loop, mixDuration);

        /// <summary>立即切换指定轨的当前动画（清空该轨队列与全局 Events）；返回新 current 条目。未知动画抛 KeyNotFoundException。</summary>
        public SkeletonTrackEntry SetAnimation(int trackIndex, string name, bool loop = true, float mixDuration = 0f)
        {
            ValidateTrack(trackIndex);
            AnimationData anim = RequireAnimation(name);
            return BeginEntry(trackIndex, anim, loop, mixDuration);
        }

        /// <summary>立即把该轨置为空条目（清空该轨队列与全局 Events）。mixDuration&gt;0 时从旧 current 交叉淡出到 P0（track0 → setup）。</summary>
        public SkeletonTrackEntry SetEmptyAnimation(int trackIndex, float mixDuration = 0f)
        {
            ValidateTrack(trackIndex);
            return BeginEntry(trackIndex, null, false, mixDuration);
        }

        private SkeletonTrackEntry BeginEntry(int trackIndex, AnimationData? anim, bool loop, float mixDuration)
        {
            Track track = EnsureTrack(trackIndex);
            float mix = NormalizePositive(mixDuration);
            SkeletonTrackEntry? old = track.Current;
            track.Pending.Clear();
            Events.Clear();
            var entry = new SkeletonTrackEntry(anim, loop, 0f, trackIndex)
            {
                DelayRemaining = 0d,
                MixDuration = mix,
                MixTime = 0f,
                MixingFrom = old != null && mix > 0f ? old : null,
            };
            track.Current = entry;
            return entry;
        }

        // ==================== 队列 ====================

        /// <summary>轨道 0：在队尾追加动画（delay 秒后开始；mixDuration&gt;0 时在开始处交叉淡化）；当前无 current/已结束时立即成为 current。</summary>
        public SkeletonTrackEntry AddAnimation(string name, float delay = 0f, bool loop = true, float mixDuration = 0f)
            => AddAnimation(0, name, delay, loop, mixDuration);

        /// <summary>在指定轨队尾追加动画。未知动画抛 KeyNotFoundException；delay/mixDuration 负数/NaN/∞ 归零。</summary>
        public SkeletonTrackEntry AddAnimation(int trackIndex, string name, float delay = 0f, bool loop = true, float mixDuration = 0f)
        {
            ValidateTrack(trackIndex);
            AnimationData anim = RequireAnimation(name);
            return AddEntry(trackIndex, anim, loop, delay, mixDuration);
        }

        /// <summary>轨道 0：追加空条目（P1 兼容；mixDuration=0）。</summary>
        public SkeletonTrackEntry AddEmptyAnimation(float delay = 0f) => AddEmptyAnimation(0, delay, 0f);

        /// <summary>在指定轨队尾追加空条目（delay 后开始；mixDuration&gt;0 → 作为退场目标淡出到 P0；之后可接下一队列条目）。</summary>
        public SkeletonTrackEntry AddEmptyAnimation(int trackIndex, float delay = 0f, float mixDuration = 0f)
        {
            ValidateTrack(trackIndex);
            return AddEntry(trackIndex, null, false, delay, mixDuration);
        }

        private SkeletonTrackEntry AddEntry(int trackIndex, AnimationData? anim, bool loop, float delay, float mixDuration)
        {
            Track track = EnsureTrack(trackIndex);
            float d = NormalizePositive(delay);
            float mix = NormalizePositive(mixDuration);
            var entry = new SkeletonTrackEntry(anim, loop, d, trackIndex)
            {
                DelayRemaining = d,
                MixDuration = mix,
                MixTime = 0f,
            };
            SkeletonTrackEntry? cur = track.Current;
            if (cur == null || (cur.IsComplete && track.Pending.Count == 0 && cur.Animation != null))
            {
                entry.MixingFrom = cur != null && mix > 0f ? cur : null;
                track.Current = entry;
                return entry;
            }
            track.Pending.Enqueue(entry);
            return entry;
        }

        // ==================== 清空 / Seek ====================

        /// <summary>清空轨道 0（当前 + 队列 + 全局 Events）。</summary>
        public void ClearTrack() => ClearTrack(0);

        /// <summary>清空指定轨的 Current/Next 与 MixingFrom 链，并清空全局 Events（不触碰其他轨）。非法 trackIndex 抛 ArgumentOutOfRangeException。</summary>
        public void ClearTrack(int trackIndex)
        {
            ValidateTrack(trackIndex);
            Track? t = _tracks[trackIndex];
            if (t != null)
            {
                // 主动断开 MixingFrom 链（旧条目不再被引用）。
                SkeletonTrackEntry? e = t.Current;
                int guard = 0;
                while (e != null && guard++ < MaxChainDepth + 2) { SkeletonTrackEntry? next = e.MixingFrom; e.MixingFrom = null; e = next; }
                t.Current = null;
                t.Pending.Clear();
            }
            Events.Clear();
        }

        /// <summary>清空全部轨道（Current/Next/MixingFrom 链）与全局 Events。</summary>
        public void ClearTracks()
        {
            for (int i = 0; i < MaxTracks; i++)
            {
                Track? t = _tracks[i];
                if (t == null) continue;
                SkeletonTrackEntry? e = t.Current;
                int guard = 0;
                while (e != null && guard++ < MaxChainDepth + 2) { SkeletonTrackEntry? next = e.MixingFrom; e.MixingFrom = null; e = next; }
                t.Current = null;
                t.Pending.Clear();
            }
            Events.Clear();
        }

        /// <summary>不触发事件地定位轨道 0 的当前条目时间（秒）。</summary>
        public void Seek(double time) => Seek(0, time);

        /// <summary>
        /// 不触发事件地定位指定轨的 current 时间（秒）。once 夹到 [0,duration]；loop 允许任意 ≥0（取模采样）。
        /// 强制结束 current 的入场混合（MixTime=MixDuration; MixingFrom=null）；清空 Events；不动 Next 队列。
        /// 非法 trackIndex 抛 ArgumentOutOfRangeException；current 为空或 time 为 NaN/∞ → no-op。
        /// </summary>
        public void Seek(int trackIndex, double time)
        {
            ValidateTrack(trackIndex);
            SkeletonTrackEntry? cur = _tracks[trackIndex]?.Current;
            if (cur == null || double.IsNaN(time) || double.IsInfinity(time)) return;
            if (time < 0d) time = 0d;
            if (cur.Animation == null)
            {
                cur.TrackTime = 0d;
                cur.LastEventTime = 0d;
                cur.DelayRemaining = 0d;
                return;
            }
            double dur = cur.Duration;
            if (!cur.Loop && time > dur) time = dur;
            cur.TrackTime = time;
            cur.LastEventTime = time;
            cur.LastResetTime = time;
            cur.DelayRemaining = 0d;
            cur.IsComplete = !cur.Loop && time >= dur;
            cur.MixTime = cur.MixDuration;
            cur.MixingFrom = null;
            Events.Clear();
        }

        // ==================== 权重 / 链 ====================

        private static float Clamp01(float v)
            => float.IsNaN(v) ? 0f : (v < 0f ? 0f : (v > 1f ? 1f : v));

        /// <summary>构建 current 的 MixingFrom 链（最旧→最新）并刷新各条目 EffectiveAlpha（§3）。</summary>
        private void BuildChain(SkeletonTrackEntry current)
        {
            _chain.Clear();
            SkeletonTrackEntry? e = current;
            int guard = 0;
            while (e != null && guard++ < MaxChainDepth) { _chain.Add(e); e = e.MixingFrom; }
            _chain.Reverse();
            int n = _chain.Count;
            float prod = 1f;
            for (int i = n - 1; i >= 0; i--)
            {
                SkeletonTrackEntry ent = _chain[i];
                float m = (ent.MixingFrom == null || ent.MixDuration <= 0f) ? 1f : Clamp01(ent.MixTime / ent.MixDuration);
                float w = m * prod;
                ent.EffectiveAlpha = Clamp01(ent.Alpha) * w;
                prod *= (1f - m);
            }
        }

        private static float ShortestDelta(float from, float to)
        {
            double d = (double)to - from;
            const double TwoPi = Math.PI * 2.0;
            d %= TwoPi;
            if (d > Math.PI) d -= TwoPi; else if (d <= -Math.PI) d += TwoPi;
            return (float)d;
        }

        /// <summary>多轨颜色链的单分量解算（light/dark 共用；P3a）。</summary>
        private static float ResolveColorComp(int key, float[] p0, float[] sv, float[] anchor, float[] sumA, float[] acc, MixBlend blend)
        {
            float result;
            if (blend == MixBlend.First) result = anchor[key];
            else if (blend == MixBlend.Add) result = p0[key] + acc[key];
            else
            {
                float aRef = 1f - sumA[key]; if (aRef < 0f) aRef = 0f;
                float refValue = blend == MixBlend.Setup ? sv[key] : p0[key];
                result = anchor[key] + acc[key] + aRef * (refValue - anchor[key]);
            }
            return Clamp01(result);
        }

        // ==================== Update ====================

        /// <summary>
        /// 推进全部轨的时间（按 track 升序独立推进；state.TimeScale 统一乘 dt；entry.TimeScale 再乘）并收集事件到 Events。
        /// dt≤0/NaN/∞ 或 state.TimeScale≤0/NaN/∞ → no-op。事件阈值用本帧推进后的 EffectiveAlpha 比较（§4.1）。
        /// </summary>
        public void Update(double dt)
        {
            if (dt <= 0d || double.IsNaN(dt) || double.IsInfinity(dt)) return;
            double stateDt = dt * TimeScale;
            if (!(stateDt > 0d) || double.IsInfinity(stateDt)) return;

            for (int ti = 0; ti < MaxTracks; ti++)
            {
                Track? track = _tracks[ti];
                if (track == null || track.Current == null) continue;
                _intervals.Clear();
                _keepIntervals.Clear();
                AdvanceTrack(track, stateDt);
                SkeletonTrackEntry? cur = track.Current;
                if (cur == null) continue;
                BuildChain(cur);
                CollectIntervals();
            }
        }

        private void CollectIntervals()
        {
            for (int i = 0; i < _intervals.Count; i++)
            {
                EventInterval iv = _intervals[i];
                // 本帧结束后已不在当前链上的旧条目（混合完成/被替换）不再入队；
                // 例外：queue 出队且后继 MixDuration<=0 时，上一 current 的完成区间按 P1 必须在当帧入队（_keepIntervals）。
                if (!_chain.Contains(iv.Entry) && !_keepIntervals.Contains(iv.Entry)) continue;
                if (!(iv.Entry.EffectiveAlpha >= iv.Entry.EventThreshold)) continue;
                iv.Entry.Animation?.CollectEvents(iv.Last, iv.New, iv.Loop, Events);
            }
        }

        private void AdvanceTrack(Track track, double stateDt)
        {
            SkeletonTrackEntry cur = track.Current!;
            // 1) mixingFrom 祖先继续按自己的时间推进（先等 current 的 delay；旧条目按最旧→最新记录区间）。
            if (cur.DelayRemaining <= 0d && cur.MixingFrom != null)
            {
                _chain.Clear();
                SkeletonTrackEntry? anc = cur.MixingFrom;
                int g = 0;
                while (anc != null && g++ < MaxChainDepth) { _chain.Add(anc); anc = anc.MixingFrom; }
                for (int i = _chain.Count - 1; i >= 0; i--) AdvanceChainEntry(_chain[i], stateDt);
                _chain.Clear();
            }

            // 2) current 按 P1 语义推进（delay → 空 → loop/once → 队列），额外推进 MixTime 与空条目混合。
            double remaining = stateDt;
            int guard = 0;
            while (remaining > 1e-9 && track.Current != null && guard++ < 1024)
            {
                SkeletonTrackEntry e = track.Current;
                if (e.DelayRemaining > 0d)
                {
                    double wait = Math.Min(e.DelayRemaining, remaining);
                    e.DelayRemaining -= wait;
                    remaining -= wait;
                    if (e.DelayRemaining > 1e-6d) break;
                    e.DelayRemaining = 0d;
                }

                if (e.Animation == null)
                {
                    // 空条目：若正在入场（MixingFrom + MixDuration>0）按 once 推进 MixTime 到 MixDuration；否则 P1 立即完成。
                    if (e.MixingFrom != null && e.MixDuration > 0f && e.MixTime < e.MixDuration)
                    {
                        float ets = e.TimeScale;
                        if (float.IsNaN(ets) || float.IsInfinity(ets) || ets <= 0f) { remaining = 0d; break; }
                        double needState = (e.MixDuration - e.MixTime) / ets;
                        // 容差：float MixTime/MixDuration 的残差（如 .4f−.2f≈.200000003）不得让“恰好到点”的帧判未完成。
                        if (remaining + 1e-7 < needState)
                        {
                            e.MixTime = (float)Math.Min((double)e.MixDuration, e.MixTime + remaining * ets);
                            remaining = 0d;
                            break;
                        }
                        e.MixTime = e.MixDuration;
                        remaining = Math.Max(0d, remaining - needState);
                        e.IsComplete = true;
                        e.MixingFrom = null;
                        if (track.Pending.Count > 0) { BeginNext(track, e); continue; }
                        break;
                    }
                    e.IsComplete = true;
                    e.MixingFrom = null;
                    if (track.Pending.Count > 0) { BeginNext(track, e); continue; }
                    break;
                }

                if (e.IsComplete) break;

                float ts = e.TimeScale;
                if (float.IsNaN(ts) || float.IsInfinity(ts) || ts <= 0f) break;
                double entryDt = remaining * ts;
                if (!(entryDt > 0d)) break;

                // 入场混合时间与条目时间同步推进（封顶 MixDuration）。
                if (e.MixingFrom != null && e.MixDuration > 0f)
                    e.MixTime = (float)Math.Min((double)e.MixDuration, e.MixTime + entryDt);

                double dur = e.Duration;
                if (e.Loop)
                {
                    if (dur > 0d)
                    {
                        double newT = e.TrackTime + entryDt;
                        _intervals.Add(new EventInterval(e, e.LastEventTime, newT, true));
                        e.TrackTime = newT;
                        e.LastEventTime = newT;
                    }
                    else
                    {
                        if (e.LastEventTime < 0d)
                        {
                            _intervals.Add(new EventInterval(e, -1d, 0d, false));
                            e.LastEventTime = 0d;
                        }
                        e.TrackTime = 0d;
                    }
                    remaining = 0d;
                    break;
                }

                // Once
                double avail = dur - e.TrackTime;
                if (avail < 0d) avail = 0d;
                double stateTimeToEnd = ts > 0f ? avail / ts : double.PositiveInfinity;
                if (remaining < stateTimeToEnd)
                {
                    double newT = e.TrackTime + entryDt;
                    _intervals.Add(new EventInterval(e, e.LastEventTime, newT, false));
                    e.TrackTime = newT;
                    e.LastEventTime = newT;
                    remaining = 0d;
                    break;
                }

                // 到达/越过结尾：先强制结束自己的入场混合（完成帧姿态为纯新目标末帧），再尝试出队。
                _intervals.Add(new EventInterval(e, e.LastEventTime, dur, false));
                e.TrackTime = dur;
                e.LastEventTime = dur;
                e.IsComplete = true;
                e.MixTime = e.MixDuration;
                e.MixingFrom = null;
                remaining -= stateTimeToEnd;
                if (!BeginNext(track, e)) break;
            }

            PruneFinishedMix(track);
        }

        /// <summary>推进 mixingFrom 链上的旧条目（不消耗 current 的 remaining；按自己的 TimeScale 整帧推进）。</summary>
        private void AdvanceChainEntry(SkeletonTrackEntry e, double stateDt)
        {
            if (e.Animation == null || e.IsComplete) return;
            float ts = e.TimeScale;
            if (float.IsNaN(ts) || float.IsInfinity(ts) || ts <= 0f) return;
            double entryDt = stateDt * ts;
            if (!(entryDt > 0d)) return;

            // 旧条目自己若也在入场混合中（被中途打断），继续推进自己的 MixTime。
            if (e.MixingFrom != null && e.MixDuration > 0f)
                e.MixTime = (float)Math.Min((double)e.MixDuration, e.MixTime + entryDt);

            if (e.Loop)
            {
                double d = e.Duration;
                if (d > 0d)
                {
                    double newT = e.TrackTime + entryDt;
                    _intervals.Add(new EventInterval(e, e.LastEventTime, newT, true));
                    e.TrackTime = newT;
                    e.LastEventTime = newT;
                }
                else
                {
                    if (e.LastEventTime < 0d)
                    {
                        _intervals.Add(new EventInterval(e, -1d, 0d, false));
                        e.LastEventTime = 0d;
                    }
                    e.TrackTime = 0d;
                }
                return;
            }

            double dur = e.Duration;
            double avail = dur - e.TrackTime;
            if (avail < 0d) avail = 0d;
            if (avail <= 0d)
            {
                e.IsComplete = true;
                e.MixTime = e.MixDuration;
                e.MixingFrom = null;
                return;
            }
            double newT2 = e.TrackTime + entryDt;
            if (newT2 >= dur)
            {
                _intervals.Add(new EventInterval(e, e.LastEventTime, dur, false));
                e.TrackTime = dur;
                e.LastEventTime = dur;
                e.IsComplete = true;
                e.MixTime = e.MixDuration;
                e.MixingFrom = null;
            }
            else
            {
                _intervals.Add(new EventInterval(e, e.LastEventTime, newT2, false));
                e.TrackTime = newT2;
                e.LastEventTime = newT2;
            }
        }

        /// <summary>m 达到 1 的条目（含 current）清空自己的 MixingFrom（旧链自本帧起不再推进/收事件）。</summary>
        private static void PruneFinishedMix(Track track)
        {
            SkeletonTrackEntry? e = track.Current;
            int guard = 0;
            while (e != null && guard++ < MaxChainDepth + 2)
            {
                SkeletonTrackEntry? f = e.MixingFrom;
                if (f != null && e.MixDuration > 0f && e.MixTime >= e.MixDuration) e.MixingFrom = null;
                e = e.MixingFrom;
            }
        }

        private bool BeginNext(Track track, SkeletonTrackEntry previous)
        {
            if (track.Pending.Count == 0) return false;
            SkeletonTrackEntry next = track.Pending.Dequeue();
            next.TrackTime = 0d;
            next.LastEventTime = -1d;
            next.IsComplete = false;
            next.DelayRemaining = next.Delay;
            next.MixTime = 0f;
            if (next.MixDuration > 0f)
            {
                next.MixingFrom = previous;
            }
            else
            {
                next.MixingFrom = null;
                // P1 兼容：队列无混合接替时，上一 current 已完成但其完成区间（含 t=duration 事件）必须仍然入队。
                if (previous != null && previous.Animation != null)
                {
                    // 旧链已丢弃：其有效 alpha 按“无混合权重”= clamp(Alpha) 参与阈值判定（P1 默认 1）。
                    previous.EffectiveAlpha = Clamp01(previous.Alpha);
                    _keepIntervals.Add(previous);
                }
            }
            track.Current = next;
            return true;
        }

        // ==================== Apply ====================

        /// <summary>
        /// 把全部轨的姿态写入 skeleton：先 SetToSetupPose 一次（track0 的 P0=setup），再按 trackIndex 升序逐轨应用。
        /// 每轨按 current.Blend 组合；链上混合权重用 EffectiveAlpha。不发事件、不推进时间；开头刷新 EffectiveAlpha。
        /// </summary>
        public void Apply(Skeleton skeleton)
        {
            if (skeleton == null) throw new ArgumentNullException(nameof(skeleton));
            skeleton.SetToSetupPose();
            for (int ti = 0; ti < MaxTracks; ti++)
            {
                SkeletonTrackEntry? cur = _tracks[ti]?.Current;
                if (cur == null) continue;
                BuildChain(cur);
                if (_chain.Count == 1) ApplySingleEntry(skeleton, cur);
                else ApplyTrackChain(skeleton, cur.Blend);
            }
        }

        private void ApplySingleEntry(Skeleton skeleton, SkeletonTrackEntry e)
        {
            if (e.Animation == null) return;
            float alpha = e.EffectiveAlpha;
            MixBlend blend = e.Blend;
            if (blend != MixBlend.Setup && blend != MixBlend.First && blend != MixBlend.Add) blend = MixBlend.Replace;
            double t = e.LocalTime; double dur = e.Duration;
            if (t < 0d) t = 0d; if (t > dur) t = dur;
            IReadOnlyList<SkeletonTimeline> timelines = e.Animation.Timelines;
            for (int i = 0; i < timelines.Count; i++)
            {
                SkeletonTimeline tl = timelines[i];
                if (tl is AttachmentTimeline att)
                {
                    if (alpha > MathF.Max(e.AttachmentThreshold, e.AlphaAttachmentThreshold)) att.ApplyBlended(skeleton, t, alpha, blend);
                    continue;
                }
                if (tl is InheritTimeline inh)
                {
                    if (alpha > 0f) inh.ApplyBlended(skeleton, t, alpha, blend);
                    continue;
                }
                if (tl is DrawOrderTimeline dorder)
                {
                    if (alpha > e.DrawOrderThreshold) dorder.ApplyBlended(skeleton, t, alpha, blend);
                    continue;
                }
                if (tl is DrawOrderFolderTimeline dfolder)
                {
                    if (alpha > e.DrawOrderThreshold) dfolder.ApplyBlended(skeleton, t, alpha, blend);
                    continue;
                }
                if (tl is EventTimeline) continue;
                if (tl is PhysicsResetTimeline prt) { ApplyPhysicsReset(skeleton, prt, e, t); continue; }
                tl.ApplyBlended(skeleton, t, alpha, blend);
            }
        }

        /// <summary>2026-12-21：physics reset 时间点跨越触发（(prev, t]；loop 回绕时 (prev,dur] ∪ [0,t]）；单轨 Apply 路径。</summary>
        private static void ApplyPhysicsReset(Skeleton skeleton, PhysicsResetTimeline prt, SkeletonTrackEntry e, double t)
        {
            double prev = e.LastResetTime;
            bool trigger = false;
            if (t < prev)
            {
                for (int i = 0; i < prt.Times.Length && !trigger; i++) if (prt.Times[i] > prev || prt.Times[i] <= t) trigger = true;
            }
            else
            {
                for (int i = 0; i < prt.Times.Length && !trigger; i++) if (prt.Times[i] > prev && prt.Times[i] <= t) trigger = true;
            }
            if (trigger) skeleton.ResetPhysicsForAnimation(prt.ConstraintIndex);
            e.LastResetTime = t;
        }

        private sealed class DeformGroup
        {
            public int SlotIndex;
            public string Key = string.Empty;
            public int Len;
            public readonly List<int> EntryIdx = new List<int>(4);
            public readonly List<float> Alphas = new List<float>(4);
            public readonly List<float[]> Targets = new List<float[]>(4);
        }

        /// <summary>混合链（≥2 条目）的加权应用：以 current 的 Blend 组合整轨（§5.2）。</summary>
        private void ApplyTrackChain(Skeleton skeleton, MixBlend requestedBlend)
        {
            List<SkeletonTrackEntry> chain = _chain;
            MixBlend blend = requestedBlend;
            if (blend != MixBlend.Setup && blend != MixBlend.First && blend != MixBlend.Add) blend = MixBlend.Replace;

            // ---------- 骨骼数值通道（7 通道 × 骨） ----------
            int boneCount = skeleton.Bones.Count;
            int chanCount = boneCount * 7;
            if (chanCount > 0)
            {
                var lastEntry = new int[chanCount];
                for (int i = 0; i < chanCount; i++) lastEntry[i] = -1;
                var anchor = new float[chanCount];
                var sumA = new float[chanCount];
                var acc = new float[chanCount];
                for (int ci = 0; ci < chain.Count; ci++)
                {
                    SkeletonTrackEntry ent = chain[ci];
                    AnimationData? anim = ent.Animation;
                    if (anim == null) continue;
                    float a = ent.EffectiveAlpha; double t = ent.LocalTime;
                    IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                    for (int k = 0; k < tls.Count; k++)
                    {
                        if (tls[k] is not BoneTimeline bt) continue;
                        int key = bt.BoneIndex * 7 + (int)bt.Channel;
                        BoneData bd = skeleton.Bones[bt.BoneIndex].Data;
                        float target = BoneTarget(bd, bt.Channel, bt.EvaluateRaw(t));
                        if (lastEntry[key] != ci) { sumA[key] += a; lastEntry[key] = ci; }
                        anchor[key] = target;
                    }
                }
                if (blend != MixBlend.First)
                {
                    for (int ci = 0; ci < chain.Count; ci++)
                    {
                        SkeletonTrackEntry ent = chain[ci];
                        AnimationData? anim = ent.Animation;
                        if (anim == null) continue;
                        float a = ent.EffectiveAlpha; double t = ent.LocalTime;
                        IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                        for (int k = 0; k < tls.Count; k++)
                        {
                            if (tls[k] is not BoneTimeline bt) continue;
                            int key = bt.BoneIndex * 7 + (int)bt.Channel;
                            if (lastEntry[key] < 0 || lastEntry[key] == ci) continue;
                            BoneData bd = skeleton.Bones[bt.BoneIndex].Data;
                            float raw = bt.EvaluateRaw(t);
                            if (blend == MixBlend.Add)
                            {
                                acc[key] += a * BoneAddDelta(bd, bt.Channel, raw);
                            }
                            else
                            {
                                float target = BoneTarget(bd, bt.Channel, raw);
                                acc[key] += a * (bt.Channel == BoneChannel.Rotate ? ShortestDelta(anchor[key], target) : target - anchor[key]);
                            }
                        }
                    }
                }
                for (int bi = 0; bi < boneCount; bi++)
                {
                    Bone bone = skeleton.Bones[bi];
                    BoneData bd = bone.Data;
                    for (int ch = 0; ch < 7; ch++)
                    {
                        int key = bi * 7 + ch;
                        if (lastEntry[key] < 0) continue;
                        BoneChannel bc = (BoneChannel)ch;
                        float result;
                        if (blend == MixBlend.First) result = anchor[key];
                        else if (blend == MixBlend.Add) result = GetBoneValue(bone, bc) + acc[key];
                        else
                        {
                            float aRef = 1f - sumA[key]; if (aRef < 0f) aRef = 0f;
                            float refValue = blend == MixBlend.Setup ? BoneSetup(bd, bc) : GetBoneValue(bone, bc);
                            float delta = bc == BoneChannel.Rotate ? ShortestDelta(anchor[key], refValue) : refValue - anchor[key];
                            result = anchor[key] + acc[key] + aRef * delta;
                        }
                        SetBoneValue(bone, bc, result);
                    }
                }
            }

            // 缓存 P0 颜色/偏移等须在写颜色前读取；这里先处理颜色（读当前 Slot.Color，随后写）。
            // ---------- Slot 颜色（逐分量覆盖；light 0..3 + dark 4..7 per slot，P3a 双色） ----------
            int slotCount = skeleton.Slots.Count;
            if (slotCount > 0)
            {
                const int PerSlot = 8;
                int comps = slotCount * PerSlot;
                var lastEntry = new int[comps];
                for (int i = 0; i < comps; i++) lastEntry[i] = -1;
                var anchor = new float[comps];
                var sumA = new float[comps];
                var acc = new float[comps];
                for (int ci = 0; ci < chain.Count; ci++)
                {
                    SkeletonTrackEntry ent = chain[ci];
                    AnimationData? anim = ent.Animation;
                    if (anim == null) continue;
                    float a = ent.EffectiveAlpha; double t = ent.LocalTime;
                    IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                    for (int k = 0; k < tls.Count; k++)
                    {
                        if (tls[k] is not SlotColorTimeline sct) continue;
                        float[] v = sct.Evaluate(t);
                        bool dark = sct.Kind == SlotColorKind.Rgb2 || sct.Kind == SlotColorKind.Rgba2;
                        int baseIdx = sct.SlotIndex * PerSlot + (dark ? 4 : 0);
                        if (sct.Kind == SlotColorKind.Rgba || sct.Kind == SlotColorKind.Rgba2)
                        {
                            for (int c = 0; c < 4; c++) { int key = baseIdx + c; if (lastEntry[key] != ci) { sumA[key] += a; lastEntry[key] = ci; } anchor[key] = v[c]; }
                        }
                        else if (sct.Kind == SlotColorKind.Rgb || sct.Kind == SlotColorKind.Rgb2)
                        {
                            for (int c = 0; c < 3; c++) { int key = baseIdx + c; if (lastEntry[key] != ci) { sumA[key] += a; lastEntry[key] = ci; } anchor[key] = v[c]; }
                        }
                        else
                        {
                            int key = sct.SlotIndex * PerSlot + 3; if (lastEntry[key] != ci) { sumA[key] += a; lastEntry[key] = ci; } anchor[key] = v[0];
                        }
                    }
                }
                // 读取 P0 与 setup（此刻颜色尚未被本轨写入）。
                var p0 = new float[comps];
                var sv = new float[comps];
                for (int si = 0; si < slotCount; si++)
                {
                    Microsoft.Xna.Framework.Color c0 = skeleton.Slots[si].Color;
                    Microsoft.Xna.Framework.Color sc = skeleton.Slots[si].Data.Color;
                    Microsoft.Xna.Framework.Color d0 = skeleton.Slots[si].DarkColor;
                    Microsoft.Xna.Framework.Color sd = skeleton.Slots[si].Data.DarkColor;
                    int b = si * PerSlot;
                    p0[b] = c0.R / 255f; p0[b + 1] = c0.G / 255f; p0[b + 2] = c0.B / 255f; p0[b + 3] = c0.A / 255f;
                    sv[b] = sc.R / 255f; sv[b + 1] = sc.G / 255f; sv[b + 2] = sc.B / 255f; sv[b + 3] = sc.A / 255f;
                    p0[b + 4] = d0.R / 255f; p0[b + 5] = d0.G / 255f; p0[b + 6] = d0.B / 255f; p0[b + 7] = d0.A / 255f;
                    sv[b + 4] = sd.R / 255f; sv[b + 5] = sd.G / 255f; sv[b + 6] = sd.B / 255f; sv[b + 7] = sd.A / 255f;
                }
                if (blend != MixBlend.First)
                {
                    for (int ci = 0; ci < chain.Count; ci++)
                    {
                        SkeletonTrackEntry ent = chain[ci];
                        AnimationData? anim = ent.Animation;
                        if (anim == null) continue;
                        float a = ent.EffectiveAlpha; double t = ent.LocalTime;
                        IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                        for (int k = 0; k < tls.Count; k++)
                        {
                            if (tls[k] is not SlotColorTimeline sct) continue;
                            float[] v = sct.Evaluate(t);
                            bool dark = sct.Kind == SlotColorKind.Rgb2 || sct.Kind == SlotColorKind.Rgba2;
                            int baseIdx = sct.SlotIndex * PerSlot + (dark ? 4 : 0);
                            int n = sct.Kind == SlotColorKind.Rgba || sct.Kind == SlotColorKind.Rgba2 ? 4 : sct.Kind == SlotColorKind.Rgb || sct.Kind == SlotColorKind.Rgb2 ? 3 : 1;
                            for (int c = 0; c < n; c++)
                            {
                                int key = sct.Kind == SlotColorKind.Alpha ? sct.SlotIndex * PerSlot + 3 : baseIdx + c;
                                if (lastEntry[key] < 0 || lastEntry[key] == ci) continue;
                                float tv = sct.Kind == SlotColorKind.Alpha ? v[0] : v[c];
                                if (blend == MixBlend.Add) acc[key] += a * (tv - sv[key]);
                                else acc[key] += a * (tv - anchor[key]);
                            }
                        }
                    }
                }
                for (int si = 0; si < slotCount; si++)
                {
                    int b = si * PerSlot;
                    Microsoft.Xna.Framework.Color c0 = skeleton.Slots[si].Color;
                    Microsoft.Xna.Framework.Color d0 = skeleton.Slots[si].DarkColor;
                    float r = c0.R / 255f, g = c0.G / 255f, bch = c0.B / 255f, al = c0.A / 255f;
                    float dr = d0.R / 255f, dg = d0.G / 255f, db = d0.B / 255f, da = d0.A / 255f;
                    for (int c = 0; c < 4; c++)
                    {
                        int key = b + c;
                        if (lastEntry[key] >= 0) { float res = ResolveColorComp(key, p0, sv, anchor, sumA, acc, blend); if (c == 0) r = res; else if (c == 1) g = res; else if (c == 2) bch = res; else al = res; }
                        int dkey = b + 4 + c;
                        if (lastEntry[dkey] >= 0) { float res = ResolveColorComp(dkey, p0, sv, anchor, sumA, acc, blend); if (c == 0) dr = res; else if (c == 1) dg = res; else if (c == 2) db = res; else da = res; }
                    }
                    skeleton.Slots[si].Color = new Microsoft.Xna.Framework.Color(ToByte01(r), ToByte01(g), ToByte01(bch), ToByte01(al));
                    skeleton.Slots[si].DarkColor = new Microsoft.Xna.Framework.Color(ToByte01(dr), ToByte01(dg), ToByte01(db), ToByte01(da));
                }
            }

            // ---------- 约束 mix（P3a-2b；按 DataIndex×5+channel 逐通道，anchor 式） ----------
            int constraintCount = skeleton.Data.Constraints.Count;
            int conComps = constraintCount * 5;
            if (conComps > 0)
            {
                var conLast = new int[conComps];
                for (int i = 0; i < conComps; i++) conLast[i] = -1;
                var conAnchor = new float[conComps];
                var conSumA = new float[conComps];
                var conAcc = new float[conComps];
                for (int ci = 0; ci < chain.Count; ci++)
                {
                    SkeletonTrackEntry ent = chain[ci];
                    AnimationData? anim = ent.Animation;
                    if (anim == null) continue;
                    float a = ent.EffectiveAlpha; double t = ent.LocalTime;
                    IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                    for (int k = 0; k < tls.Count; k++)
                    {
                        if (tls[k] is not ConstraintMixTimeline cm) continue;
                        int key = cm.ConstraintIndex * 5 + (int)cm.Channel;
                        if ((uint)key >= (uint)conComps) continue;
                        if (conLast[key] != ci) { conSumA[key] += a; conLast[key] = ci; }
                        conAnchor[key] = cm.Evaluate(t);
                    }
                }
                var conP0 = new float[conComps];
                var conSv = new float[conComps];
                for (int i = 0; i < conComps; i++)
                {
                    var ch = (ConstraintMixChannel)(i % 5);
                    ConstraintInstance? inst = skeleton.GetConstraintByDataIndex(i / 5);
                    conSv[i] = ConstraintMixTimeline.DataMix(skeleton.Data.Constraints[i / 5], ch);
                    conP0[i] = inst != null ? inst.GetEffectiveMix(ch) : conSv[i];
                }
                if (blend != MixBlend.First)
                {
                    for (int ci = 0; ci < chain.Count; ci++)
                    {
                        SkeletonTrackEntry ent = chain[ci];
                        AnimationData? anim = ent.Animation;
                        if (anim == null) continue;
                        float a = ent.EffectiveAlpha; double t = ent.LocalTime;
                        IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                        for (int k = 0; k < tls.Count; k++)
                        {
                            if (tls[k] is not ConstraintMixTimeline cm) continue;
                            int key = cm.ConstraintIndex * 5 + (int)cm.Channel;
                            if ((uint)key >= (uint)conComps) continue;
                            if (conLast[key] < 0 || conLast[key] == ci) continue;
                            float tv = cm.Evaluate(t);
                            if (blend == MixBlend.Add) conAcc[key] += a * (tv - conSv[key]);
                            else conAcc[key] += a * (tv - conAnchor[key]);
                        }
                    }
                }
                for (int key = 0; key < conComps; key++)
                {
                    if (conLast[key] < 0) continue;
                    ConstraintInstance? inst = skeleton.GetConstraintByDataIndex(key / 5);
                    if (inst == null) continue;
                    float res = ResolveColorComp(key, conP0, conSv, conAnchor, conSumA, conAcc, blend);
                    inst.SetMixOverride((ConstraintMixChannel)(key % 5), res);
                }
            }

            // ---------- 约束非 mix 属性（2026-12-21：IK softness/bendPositive/compress/stretch/uniform；Path position/spacing） ----------
            for (int ci = 0; ci < chain.Count; ci++)
            {
                SkeletonTrackEntry ent = chain[ci];
                AnimationData? anim = ent.Animation;
                if (anim == null) continue;
                float a = ent.EffectiveAlpha; double t = ent.LocalTime;
                IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                for (int k = 0; k < tls.Count; k++)
                {
                    if (tls[k] is not ConstraintPropertyTimeline ptl) continue;
                    ptl.ApplyBlended(skeleton, t, a, blend);
                }
            }

            // ---------- Deform（(slot, attachmentKey) 整个数组） ----------
            List<DeformGroup>? groups = null;
            for (int ci = 0; ci < chain.Count; ci++)
            {
                SkeletonTrackEntry ent = chain[ci];
                AnimationData? anim = ent.Animation;
                if (anim == null) continue;
                double t = ent.LocalTime;
                IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                for (int k = 0; k < tls.Count; k++)
                {
                    if (tls[k] is not DeformTimeline dtl) continue;
                    groups ??= new List<DeformGroup>(4);
                    DeformGroup? grp = null;
                    for (int gi = 0; gi < groups.Count; gi++) if (groups[gi].SlotIndex == dtl.SlotIndex && string.Equals(groups[gi].Key, dtl.AttachmentKey, StringComparison.Ordinal)) { grp = groups[gi]; break; }
                    if (grp == null) { grp = new DeformGroup { SlotIndex = dtl.SlotIndex, Key = dtl.AttachmentKey, Len = dtl.DeformLength }; groups.Add(grp); }
                    float[] offs = dtl.EvaluateOffsets(t);
                    // 同一条目重复 timeline 只保留最后一个（按整体覆盖）。
                    if (grp.EntryIdx.Count > 0 && grp.EntryIdx[grp.EntryIdx.Count - 1] == ci)
                    {
                        grp.Alphas[grp.Alphas.Count - 1] = ent.EffectiveAlpha;
                        grp.Targets[grp.Targets.Count - 1] = offs;
                    }
                    else
                    {
                        grp.EntryIdx.Add(ci); grp.Alphas.Add(ent.EffectiveAlpha); grp.Targets.Add(offs);
                    }
                }
            }
            if (groups != null)
            {
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    DeformGroup grp = groups[gi];
                    int len = grp.Len;
                    if (len <= 0) continue;
                    float[] result = new float[len];
                    float[]? p0 = skeleton.GetDeformOffsets(grp.SlotIndex, grp.Key);
                    int count = grp.Targets.Count;
                    float[] anchorTarget = grp.Targets[count - 1];
                    float sumA = 0f;
                    for (int i = 0; i < count; i++) sumA += grp.Alphas[i];
                    for (int kk = 0; kk < len; kk++)
                    {
                        float cur = p0 != null && kk < p0.Length ? p0[kk] : 0f;
                        float anchor = kk < anchorTarget.Length ? anchorTarget[kk] : 0f;
                        float resultK;
                        if (blend == MixBlend.First)
                        {
                            resultK = anchor;
                        }
                        else if (blend == MixBlend.Add)
                        {
                            float add = 0f;
                            for (int i = 0; i < count; i++) add += grp.Alphas[i] * (kk < grp.Targets[i].Length ? grp.Targets[i][kk] : 0f);
                            resultK = cur + add;
                        }
                        else
                        {
                            float acc2 = 0f;
                            for (int i = 0; i < count - 1; i++)
                            {
                                float tv = kk < grp.Targets[i].Length ? grp.Targets[i][kk] : 0f;
                                acc2 += grp.Alphas[i] * (tv - anchor);
                            }
                            float aRef = 1f - sumA; if (aRef < 0f) aRef = 0f;
                            float refValue = blend == MixBlend.Setup ? 0f : cur;
                            resultK = anchor + acc2 + aRef * (refValue - anchor);
                        }
                        result[kk] = resultK;
                    }
                    bool nonzero = false;
                    for (int kk = 0; kk < len; kk++) if (result[kk] != 0f) { nonzero = true; break; }
                    if (nonzero) skeleton.SetDeformOffsets(grp.SlotIndex, grp.Key, result);
                    else skeleton.RemoveDeformOffsets(grp.SlotIndex, grp.Key);
                }
            }

            // ---------- 离散：Attachment（旧→新，最后通过者胜） ----------
            for (int si = 0; si < slotCount; si++)
            {
                Slot slot = skeleton.Slots[si];
                for (int ci = 0; ci < chain.Count; ci++)
                {
                    SkeletonTrackEntry ent = chain[ci];
                    AnimationData? anim = ent.Animation;
                    if (anim == null) continue;
                    float eff = ent.EffectiveAlpha;
                    IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                    for (int k = 0; k < tls.Count; k++)
                    {
                        if (tls[k] is not AttachmentTimeline atl || atl.SlotIndex != si) continue;
                        if (eff > MathF.Max(ent.AttachmentThreshold, ent.AlphaAttachmentThreshold))
                            slot.SetAttachment(atl.EvaluateName(ent.LocalTime, slot.Data.AttachmentName));
                    }
                }
            }

            // ---------- 离散：Inherit（旧→新；不消费四阈值，eff>0 即可） ----------
            for (int bi = 0; bi < boneCount; bi++)
            {
                Bone bone = skeleton.Bones[bi];
                for (int ci = 0; ci < chain.Count; ci++)
                {
                    SkeletonTrackEntry ent = chain[ci];
                    AnimationData? anim = ent.Animation;
                    if (anim == null) continue;
                    if (!(ent.EffectiveAlpha > 0f)) continue;
                    IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                    for (int k = 0; k < tls.Count; k++)
                    {
                        if (tls[k] is not InheritTimeline itl || itl.BoneIndex != bi) continue;
                        bone.Inherit = itl.Evaluate(ent.LocalTime, bone.Data.Inherit);
                    }
                }
            }

            // ---------- 离散：DrawOrder（旧→新；通过者按 setup 基应用 offsets，最后通过者胜） ----------
            for (int ci = 0; ci < chain.Count; ci++)
            {
                SkeletonTrackEntry ent = chain[ci];
                AnimationData? anim = ent.Animation;
                if (anim == null) continue;
                if (!(ent.EffectiveAlpha > ent.DrawOrderThreshold)) continue;
                IReadOnlyList<SkeletonTimeline> tls = anim.Timelines;
                for (int k = 0; k < tls.Count; k++)
                {
                    if (tls[k] is DrawOrderTimeline dot) skeleton.ApplyDrawOrderOffsets(dot.EvaluateOffsets(ent.LocalTime));
                    else if (tls[k] is DrawOrderFolderTimeline dfo) skeleton.ApplyDrawOrderFolder(dfo.FolderSlots, dfo.EvaluateOrder(ent.LocalTime));
                }
            }
        }

        // ==================== 工具 ====================

        private static float BoneSetup(BoneData d, BoneChannel c)
        {
            switch (c)
            {
                case BoneChannel.Rotate: return d.Rotation;
                case BoneChannel.TranslateX: return d.X;
                case BoneChannel.TranslateY: return d.Y;
                case BoneChannel.ScaleX: return d.ScaleX;
                case BoneChannel.ScaleY: return d.ScaleY;
                case BoneChannel.ShearX: return d.ShearX;
                case BoneChannel.ShearY: return d.ShearY;
                default: return 0f;
            }
        }

        private static float GetBoneValue(Bone b, BoneChannel c)
        {
            switch (c)
            {
                case BoneChannel.Rotate: return b.Rotation;
                case BoneChannel.TranslateX: return b.X;
                case BoneChannel.TranslateY: return b.Y;
                case BoneChannel.ScaleX: return b.ScaleX;
                case BoneChannel.ScaleY: return b.ScaleY;
                case BoneChannel.ShearX: return b.ShearX;
                case BoneChannel.ShearY: return b.ShearY;
                default: return 0f;
            }
        }

        private static void SetBoneValue(Bone b, BoneChannel c, float v)
        {
            switch (c)
            {
                case BoneChannel.Rotate: b.Rotation = v; break;
                case BoneChannel.TranslateX: b.X = v; break;
                case BoneChannel.TranslateY: b.Y = v; break;
                case BoneChannel.ScaleX: b.ScaleX = v; break;
                case BoneChannel.ScaleY: b.ScaleY = v; break;
                case BoneChannel.ShearX: b.ShearX = v; break;
                case BoneChannel.ShearY: b.ShearY = v; break;
            }
        }

        private static float BoneTarget(BoneData d, BoneChannel c, float raw)
        {
            switch (c)
            {
                case BoneChannel.Rotate: return d.Rotation + raw;
                case BoneChannel.TranslateX: return d.X + raw;
                case BoneChannel.TranslateY: return d.Y + raw;
                case BoneChannel.ScaleX: return d.ScaleX * raw;
                case BoneChannel.ScaleY: return d.ScaleY * raw;
                case BoneChannel.ShearX: return d.ShearX + raw;
                case BoneChannel.ShearY: return d.ShearY + raw;
                default: return raw;
            }
        }

        private static float BoneAddDelta(BoneData d, BoneChannel c, float raw)
        {
            switch (c)
            {
                case BoneChannel.ScaleX: return d.ScaleX * (raw - 1f);
                case BoneChannel.ScaleY: return d.ScaleY * (raw - 1f);
                default: return raw;
            }
        }

        private static byte ToByte01(float v)
        {
            if (float.IsNaN(v) || v < 0f) v = 0f; else if (v > 1f) v = 1f;
            int b = (int)MathF.Floor(v * 255f + 0.5f);
            if (b < 0) b = 0; else if (b > 255) b = 255;
            return (byte)b;
        }

        private AnimationData RequireAnimation(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (!_data.TryGetAnimation(name, out AnimationData anim))
                throw new KeyNotFoundException("骨骼动画不存在：" + name + "（资产：" + _data.Name + "）。");
            return anim;
        }
    }
}
