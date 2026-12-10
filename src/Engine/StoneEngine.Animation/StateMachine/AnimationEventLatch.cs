using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>动画事件锁存表</b>：记录"某段剪辑的某个动画事件已经发生、且尚未被消费"。
    /// <para>
    /// 为什么需要它：过渡条件的输入是<b>黑板（参数值）</b>，而"剪辑播完了"这类信息是<b>边沿/一次性</b>的
    /// —— 用轮询（<c>NormalizedTime</c>）表达会每帧为真，且循环剪辑（Loop/PingPong）永远不会"播完"。
    /// 本类把 <see cref="AnimationPlayer"/> 的 <c>Started / Completed / LoopCompleted / EventTriggered</c>
    /// 收敛成"按剪辑名分桶的锁存位"，供 <see cref="AnimationConditionKind.AnimationEvent"/> 条件查询。
    /// </para>
    /// <para>
    /// <b>语义（用户拍板）</b>：事件发生后条件保持为真，直到 ① <b>被消费</b>（某条过渡因此命中）或
    /// ② <b>离开该状态</b>（进入新状态时整体清空）。这样"播完自动接下一段"和"至少要开始过（门控）"
    /// 两类用法都直观，且不会因为 AND 里别的条件当帧不满足而丢掉事件。
    /// </para>
    /// <para>
    /// ★ 为什么按<b>剪辑名</b>分桶而不是只存一个"最近事件"：用户定义的两种作用对象
    /// （<see cref="AnimationEventScope.SourceState"/> = 过渡源状态剪辑 / <see cref="AnimationEventScope.Current"/>
    /// = 实际正在播放的剪辑）可能指向<b>不同</b>的剪辑（脚本改过剪辑、淡入淡出交叠时），
    /// 按剪辑名分桶才能各自查询、互不串味。
    /// </para>
    /// </summary>
    public sealed class AnimationEventLatch
    {
        [Flags]
        private enum ClipBits : byte
        {
            None = 0,
            /// <summary>剪辑开始（进入状态应用该剪辑 / 重播 / 淡入）。</summary>
            Started = 1 << 0,
            /// <summary>剪辑播完（Once / ClampForever 到末尾）。</summary>
            Finished = 1 << 1,
            /// <summary>循环一轮结束（Loop 每轮 / PingPong 回到起点）。</summary>
            Looped = 1 << 2,
        }

        private sealed class ClipState
        {
            public ClipBits Bits;
            public HashSet<string>? Named;
        }

        private readonly Dictionary<string, ClipState> _byClip = new(StringComparer.Ordinal);

        /// <summary>当前被锁存的剪辑数（诊断/断言用）。</summary>
        public int TrackedClipCount => _byClip.Count;

        private ClipState Get(string clip)
        {
            if (!_byClip.TryGetValue(clip, out var st))
            {
                st = new ClipState();
                _byClip[clip] = st;
            }
            return st;
        }

        /// <summary>
        /// 记录"剪辑开始"。★ 会<b>作废该剪辑上一轮的</b>"播完 / 循环 / 命名事件"标记
        /// （重播/重新进入该剪辑后，旧一轮的事件不该再触发过渡）。
        /// </summary>
        /// <param name="clip">剪辑名（空 = 忽略）。</param>
        public void NotifyClipStarted(string? clip)
        {
            if (string.IsNullOrEmpty(clip)) return;
            var st = Get(clip!);
            st.Bits = ClipBits.Started;
            st.Named?.Clear();
        }

        /// <summary>记录"剪辑播完"（非循环剪辑到末尾）。</summary>
        /// <param name="clip">剪辑名（空 = 忽略）。</param>
        public void NotifyClipFinished(string? clip)
        {
            if (string.IsNullOrEmpty(clip)) return;
            Get(clip!).Bits |= ClipBits.Finished;
        }

        /// <summary>记录"循环一轮结束"。</summary>
        /// <param name="clip">剪辑名（空 = 忽略）。</param>
        public void NotifyClipLooped(string? clip)
        {
            if (string.IsNullOrEmpty(clip)) return;
            Get(clip!).Bits |= ClipBits.Looped;
        }

        /// <summary>记录"命名剪辑事件发生"（<c>.anim</c> 里定义的事件，如 AttackEnd）。</summary>
        /// <param name="clip">剪辑名（空 = 忽略）。</param>
        /// <param name="eventName">事件名（空 = 忽略）。</param>
        public void NotifyNamedEvent(string? clip, string? eventName)
        {
            if (string.IsNullOrEmpty(clip) || string.IsNullOrEmpty(eventName)) return;
            var st = Get(clip!);
            st.Named ??= new HashSet<string>(StringComparer.Ordinal);
            st.Named.Add(eventName!);
        }

        /// <summary>
        /// 查询某条事件条件当前是否成立。
        /// </summary>
        /// <param name="scope">作用对象（前置动画 / 当前动画）。</param>
        /// <param name="builtinEvent">内置事件。</param>
        /// <param name="eventName">命名事件名（仅 <see cref="AnimationBuiltinEvent.NamedClipEvent"/> 使用）。</param>
        /// <param name="sourceClip">"前置动画"对应的剪辑名（过渡源状态的 ClipName）。</param>
        /// <param name="playingClip">"当前动画"对应的剪辑名（实际正在播放的剪辑）。</param>
        /// <returns>成立返回 true。</returns>
        public bool IsSet(AnimationEventScope scope, AnimationBuiltinEvent builtinEvent, string? eventName,
            string? sourceClip, string? playingClip)
        {
            string? clip = scope == AnimationEventScope.Current ? playingClip : sourceClip;
            if (string.IsNullOrEmpty(clip) || !_byClip.TryGetValue(clip!, out var st)) return false;

            switch (builtinEvent)
            {
                case AnimationBuiltinEvent.ClipStarted:
                    return (st.Bits & ClipBits.Started) != 0;
                case AnimationBuiltinEvent.ClipFinished:
                    return (st.Bits & ClipBits.Finished) != 0;
                case AnimationBuiltinEvent.ClipLooped:
                    return (st.Bits & ClipBits.Looped) != 0;
                case AnimationBuiltinEvent.NamedClipEvent:
                    return !string.IsNullOrEmpty(eventName) && (st.Named?.Contains(eventName!) ?? false);
                default:
                    return false;
            }
        }

        /// <summary>清空全部锁存（过渡命中后消费 / 进入新状态 / 重置状态机时调用）。</summary>
        public void Clear() => _byClip.Clear();

        /// <summary>查询某条 <see cref="AnimationCondition"/>（事件条件）是否成立。</summary>
        /// <param name="condition">事件条件（非事件条件恒返回 false）。</param>
        /// <param name="sourceClip">前置动画剪辑名。</param>
        /// <param name="playingClip">当前动画剪辑名。</param>
        public bool IsSet(in AnimationCondition condition, string? sourceClip, string? playingClip)
            => condition.IsEvent
               && IsSet(condition.EventScope, condition.Event, condition.EventName, sourceClip, playingClip);
    }

    /// <summary>
    /// <b>过渡条件求值时的"事件上下文"</b>：把锁存表与两个剪辑名（前置 / 当前）打包，
    /// 让 <see cref="AnimationTransition.EvaluateConditions(AnimationBlackboard, in AnimationEventContext)"/>
    /// 不必关心"哪个剪辑叫什么"。
    /// <para>默认值（<see cref="Latch"/> = null）表示"没有事件源"⇒ 一切事件条件恒为 false
    /// （旧调用方/纯参数状态机行为完全不变）。</para>
    /// </summary>
    public readonly struct AnimationEventContext
    {
        /// <summary>事件锁存表；null = 没有事件源（事件条件恒 false）。</summary>
        public AnimationEventLatch? Latch { get; }

        /// <summary>前置动画剪辑名 = 过渡源状态的 <c>ClipName</c>。</summary>
        public string? SourceClip { get; }

        /// <summary>当前动画剪辑名 = 实际正在播放的剪辑（<c>Animator.CurrentClipName</c>）。</summary>
        public string? PlayingClip { get; }

        /// <summary>构造事件上下文。</summary>
        /// <param name="latch">事件锁存表（可为 null）。</param>
        /// <param name="sourceClip">前置动画剪辑名。</param>
        /// <param name="playingClip">当前动画剪辑名。</param>
        public AnimationEventContext(AnimationEventLatch? latch, string? sourceClip, string? playingClip)
        {
            Latch = latch;
            SourceClip = sourceClip;
            PlayingClip = playingClip;
        }

        /// <summary>该事件条件此刻是否成立（无事件源或无锁存 ⇒ false）。</summary>
        /// <param name="condition">事件条件。</param>
        public bool IsSet(in AnimationCondition condition)
            => Latch != null && Latch.IsSet(condition, SourceClip, PlayingClip);
    }
}
