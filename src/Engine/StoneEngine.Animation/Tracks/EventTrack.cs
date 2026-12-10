using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>轨道事件：在某时刻触发回调（播放音效、生成敌人、切换状态等）。</summary>
    public sealed class TrackEvent
    {
        /// <summary>触发时间（秒，相对轨道起点）。</summary>
        public float Time { get; set; }

        /// <summary>事件名（便于序列化后按名路由，可空）。</summary>
        public string? Name { get; set; }

        /// <summary>触发回调（可空——纯数据事件可只靠 <see cref="EventTrack.Triggered"/> 统一分发）。</summary>
        public Action? Callback { get; set; }

        /// <summary>自定义负载数据（可空）。</summary>
        public object? Tag { get; set; }

        /// <summary>本周期是否已触发（内部防重复；回绕/Seek 时由轨道重置）。</summary>
        public bool Fired { get; internal set; }
    }

    /// <summary>
    /// 事件轨道：在特定时间点触发回调（对应设计中的 EventTrack 扩展）。
    /// 由 <see cref="TrackPlayer"/> 驱动：每次时间推进调用 <see cref="Advance(float, float)"/>，
    /// 内部处理区间跨越、Loop 回绕重置、PingPong 方向反转重置与倒放。
    /// </summary>
    public sealed class EventTrack
    {
        private readonly List<TrackEvent> _events = new List<TrackEvent>();
        private bool _lastForward = true;

        /// <summary>回绕模式：Loop 跨回绕点重置标记重触发；PingPong 方向反转重置重触发；Clamp 单次触发。</summary>
        public TrackWrapMode WrapMode { get; set; } = TrackWrapMode.Clamp;

        /// <summary>事件触发回调（无论是否设置了 <see cref="TrackEvent.Callback"/> 都会触发，便于集中分发）。</summary>
        public event Action<TrackEvent>? Triggered;

        /// <summary>事件列表（按时间升序）。</summary>
        public IReadOnlyList<TrackEvent> Events { get { return _events; } }

        /// <summary>事件数量。</summary>
        public int Count { get { return _events.Count; } }

        /// <summary>事件轨道时长（最后一个事件的时间）。</summary>
        public float Duration
        {
            get { return _events.Count > 0 ? _events[_events.Count - 1].Time : 0f; }
        }

        /// <summary>添加事件（按时间升序插入；同时间点（容差 1e-5 秒）覆盖更新）。</summary>
        /// <param name="time">触发时间（秒）。</param>
        /// <param name="callback">触发回调（可空）。</param>
        /// <param name="name">事件名（可空）。</param>
        /// <param name="tag">自定义负载（可空）。</param>
        /// <returns>事件对象。</returns>
        public TrackEvent AddEvent(float time, Action? callback = null, string? name = null, object? tag = null)
        {
            for (int i = 0; i < _events.Count; i++)
            {
                if (Math.Abs(_events[i].Time - time) < 1e-5f)
                {
                    _events[i].Callback = callback;
                    _events[i].Name = name;
                    _events[i].Tag = tag;
                    return _events[i];
                }
                if (_events[i].Time > time)
                {
                    var ev = new TrackEvent { Time = time, Callback = callback, Name = name, Tag = tag };
                    _events.Insert(i, ev);
                    return ev;
                }
            }
            var tail = new TrackEvent { Time = time, Callback = callback, Name = name, Tag = tag };
            _events.Add(tail);
            return tail;
        }

        /// <summary>移除事件。</summary>
        /// <param name="trackEvent">要移除的事件。</param>
        /// <returns>是否移除成功。</returns>
        public bool Remove(TrackEvent trackEvent)
        {
            return _events.Remove(trackEvent);
        }

        /// <summary>清空全部事件。</summary>
        public void Clear()
        {
            _events.Clear();
        }

        /// <summary>重置全部触发标记（供回绕/重新播放时调用）。</summary>
        public void Reset()
        {
            for (int i = 0; i < _events.Count; i++)
                _events[i].Fired = false;
        }

        /// <summary>
        /// 时间推进驱动（由 <see cref="TrackPlayer"/> 每帧调用）：
        /// from/to 先按 WrapMode 归一到 [0, Duration]，再触发区间内未触发的事件
        /// （正向触发 (from, to]，倒放触发 [to, from)）；Loop 跨回绕点 / PingPong 方向反转时自动重置标记以重触发。
        /// </summary>
        /// <param name="from">上一帧时间（秒，原始未归一）。</param>
        /// <param name="to">当前帧时间（秒，原始未归一）。</param>
        public void Advance(float from, float to)
        {
            if (_events.Count == 0) return;
            float duration = Duration;
            if (duration <= 0f) return;

            float a = WrapTime(from, duration);
            float b = WrapTime(to, duration);

            switch (WrapMode)
            {
                case TrackWrapMode.Loop:
                {
                    if (to >= from)
                    {
                        if (b < a) { Reset(); FireRange(0f, b, forward: true); }   // 正向跨回绕点
                        else FireRange(a, b, forward: true);
                    }
                    else
                    {
                        if (b > a) Reset();                                        // 倒放跨回绕点（下方区间此前已逐帧触发）
                        else FireRange(a, b, forward: false);
                    }
                    break;
                }
                case TrackWrapMode.PingPong:
                {
                    if (b > a) { if (!_lastForward) Reset(); _lastForward = true; FireRange(a, b, forward: true); }
                    else if (b < a) { if (_lastForward) Reset(); _lastForward = false; FireRange(a, b, forward: false); }
                    break;
                }
                default: // Clamp
                {
                    if (to >= from) FireRange(a, b, forward: true);
                    else FireRange(a, b, forward: false);
                    break;
                }
            }
        }

        /// <summary>Seek 同步：重置标记后，把 [0, t] 内的事件标记为已触发（不触发回调）。</summary>
        /// <param name="time">目标时间（秒）。</param>
        public void Seek(float time)
        {
            Reset();
            if (_events.Count == 0) return;
            float duration = Duration;
            if (duration <= 0f) return;
            float t = WrapTime(time, duration);
            for (int i = 0; i < _events.Count; i++)
            {
                if (_events[i].Time <= t) _events[i].Fired = true;
                else break;
            }
        }

        /// <summary>按区间触发未触发事件（区间端点已归一到 [0, duration]）。</summary>
        private void FireRange(float lo, float hi, bool forward)
        {
            if (forward)
            {
                for (int i = 0; i < _events.Count; i++)
                {
                    var e = _events[i];
                    if (e.Time <= lo) continue;
                    if (e.Time > hi) break;
                    Fire(e);
                }
            }
            else
            {
                for (int i = _events.Count - 1; i >= 0; i--)
                {
                    var e = _events[i];
                    if (e.Time >= lo) continue;
                    if (e.Time < hi) break;
                    Fire(e);
                }
            }
        }

        private void Fire(TrackEvent e)
        {
            e.Fired = true;
            e.Callback?.Invoke();
            Triggered?.Invoke(e);
        }

        /// <summary>按 WrapMode 归一时间到 [0, duration]（Loop 回绕 / PingPong 往复 / Clamp 定格）。</summary>
        private float WrapTime(float time, float duration)
        {
            switch (WrapMode)
            {
                case TrackWrapMode.Loop:
                {
                    float m = time % duration;
                    return m < 0f ? m + duration : m;
                }
                case TrackWrapMode.PingPong:
                {
                    float period = duration * 2f;
                    float m = (time % period + period) % period;
                    return m <= duration ? m : period - m;
                }
                default:
                    return Math.Clamp(time, 0f, duration);
            }
        }
    }
}
