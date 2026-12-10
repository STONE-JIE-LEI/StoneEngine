using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>帧变化事件参数。</summary>
    public sealed class FrameChangedEventArgs : EventArgs
    {
        /// <summary>当前帧索引。</summary>
        public int FrameIndex { get; }

        /// <summary>当前帧数据。</summary>
        public AnimationFrame Frame { get; }

        /// <summary>当前剪辑。</summary>
        public AnimationClip Clip { get; }

        public FrameChangedEventArgs(int frameIndex, AnimationFrame frame, AnimationClip clip)
        {
            FrameIndex = frameIndex;
            Frame = frame;
            Clip = clip;
        }
    }

    /// <summary>动画事件触发参数。</summary>
    public sealed class AnimationEventTriggeredEventArgs : EventArgs
    {
        public AnimationEvent Event { get; }

        public AnimationClip Clip { get; }

        public AnimationEventTriggeredEventArgs(AnimationEvent evt, AnimationClip clip)
        {
            Event = evt;
            Clip = clip;
        }
    }

    /// <summary>
    /// 动画播放器：纯时间/进度逻辑（不依赖 Node/Component/GameTime），便于单元测试与跨场景复用。
    /// 通过 <see cref="Update(float)"/> 推进时间，自动处理循环模式、帧索引推进与事件触发。
    /// </summary>
    /// <remarks>
    /// 设计原则：
    /// 1) 该类与引擎解耦：调用方传入 deltaTime（秒），由其内部计算帧索引；
    /// 2) 事件触发采用"跨越即触发"策略，避免在大时间步长下漏掉事件；
    /// 3) Loop/PingPong 模式下，事件每次循环都会触发；Once 模式下仅触发一次。
    /// </remarks>
    public class AnimationPlayer
    {
        private AnimationClip? _clip;
        private float _time;          // 当前播放时间（秒），范围 [0, Clip.Duration]
        private int _frameIndex = -1; // 当前帧索引；-1 表示尚未开始
        private int _direction = 1;   // 播放方向：1=正向，-1=反向（仅 PingPong 使用）
        private bool _isPlaying;
        private bool _isPaused;
        private bool _isFinished;
        private int _loopCount;       // 已完成的完整循环次数

        // 事件扫描游标：记录上次 Update 结束时已扫描到的事件索引
        // 用于"跨越即触发"策略。Reset 在 Play/SetTime 时执行。
        private int _lastEventCursor;

        /// <summary>当前播放的剪辑；未播放时为 null。</summary>
        public AnimationClip? Clip => _clip;

        /// <summary>当前播放时间（秒，范围 [0, Clip.Duration]）。无剪辑时为 0。</summary>
        public float Time => _time;

        /// <summary>当前帧索引；尚未开始或无剪辑时为 -1。</summary>
        public int FrameIndex => _frameIndex;

        /// <summary>当前帧数据；无剪辑时为 <see cref="AnimationFrame"/> 默认值。</summary>
        public AnimationFrame CurrentFrame
            => _clip != null && _frameIndex >= 0 && _frameIndex < _clip.FrameCount
                ? _clip.GetFrame(_frameIndex)
                : default;

        /// <summary>当前帧的有效显示时长（秒）。无剪辑时为 0。</summary>
        public float CurrentFrameDuration
            => _clip != null && _frameIndex >= 0 && _frameIndex < _clip.FrameCount
                ? _clip.GetFrameDuration(_frameIndex)
                : 0f;

        /// <summary>当前循环内的归一化进度 [0, 1]。无剪辑或时长为 0 时为 0。</summary>
        public float NormalizedTime
            => (_clip == null || _clip.Duration <= 0f) ? 0f : _time / _clip.Duration;

        /// <summary>是否正在播放（未暂停且未完成）。</summary>
        public bool IsPlaying => _isPlaying && !_isPaused && !_isFinished;

        /// <summary>是否暂停。</summary>
        public bool IsPaused => _isPaused;

        /// <summary>是否已结束（仅 <see cref="AnimationLoopMode.Once"/> / <see cref="AnimationLoopMode.ClampForever"/> 模式下出现）。</summary>
        public bool IsFinished => _isFinished;

        /// <summary>已完成的完整循环次数（每次循环结束 +1；PingPong 模式下每两次换向记为一次完整循环）。</summary>
        public int LoopCount => _loopCount;

        /// <summary>播放速率倍率（&gt;0 正常倍速，0 视为暂停，&lt;0 反向播放）。默认 1。</summary>
        public float PlaybackSpeed { get; set; } = 1f;

        /// <summary>开始播放。</summary>
        public event EventHandler? Started;

        /// <summary>暂停。</summary>
        public event EventHandler? Paused;

        /// <summary>从暂停中恢复。</summary>
        public event EventHandler? Resumed;

        /// <summary>停止播放（重置时间与帧索引）。</summary>
        public event EventHandler? Stopped;

        /// <summary>剪辑自然播放结束（仅 Once/ClampForever 模式触发一次）。</summary>
        public event EventHandler? Completed;

        /// <summary>一次完整循环结束（Loop 每轮触发；PingPong 每两次换向触发一次）。</summary>
        public event EventHandler? LoopCompleted;

        /// <summary>帧索引变化时触发。同一帧内多次 Update 不会重复触发。</summary>
        public event EventHandler<FrameChangedEventArgs>? FrameChanged;

        /// <summary>动画事件被跨越时触发。</summary>
        public event EventHandler<AnimationEventTriggeredEventArgs>? EventTriggered;

        /// <summary>加载剪辑并开始播放（从头开始）。</summary>
        public void Play(AnimationClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            Play(clip, 0f);
        }

        /// <summary>加载剪辑并从指定时间开始播放。</summary>
        public void Play(AnimationClip clip, float startTime)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            if (startTime < 0f) startTime = 0f;

            _clip = clip;
            _isPlaying = true;
            _isPaused = false;
            _isFinished = false;
            _direction = 1;
            _loopCount = 0;
            _frameIndex = -1;
            SetTime(startTime);
            Started?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>停止播放并重置时间。</summary>
        public void Stop()
        {
            _isPlaying = false;
            _isPaused = false;
            _isFinished = false;
            _time = 0f;
            _frameIndex = -1;
            _direction = 1;
            _loopCount = 0;
            _lastEventCursor = 0;
            Stopped?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 当前播放时间（秒，范围 [0, Clip.Duration]；编辑器时间轴播放头读取）。
        /// </summary>
        public float CurrentTime => _time;

        /// <summary>
        /// 定位到指定时间（秒；Clamp 到 [0, Duration]）并重算帧索引。
        /// <b>不改变播放/暂停状态</b>（供编辑器时间轴选帧/拖动进度使用）。
        /// </summary>
        public void Seek(float time)
        {
            if (_clip == null || _clip.FrameCount == 0) return;
            _time = Math.Clamp(time, 0f, _clip.Duration);
            _isFinished = false;
            _frameIndex = ComputeFrameIndex(_time);
            _lastEventCursor = ComputeEventCursor(_time);   // 同步事件游标（避免定位后误触发历史事件）
        }

        /// <summary>暂停播放（保留时间与帧索引）。</summary>
        public void Pause()
        {
            if (!_isPlaying || _isPaused) return;
            _isPaused = true;
            Paused?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>从暂停恢复。</summary>
        public void Resume()
        {
            if (!_isPaused) return;
            _isPaused = false;
            Resumed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 跳转到指定时间点，并立即更新当前帧索引与事件游标。
        /// 不会触发 <see cref="FrameChanged"/> 或 <see cref="EventTriggered"/>。
        /// </summary>
        public void SetTime(float time)
        {
            if (_clip == null) return;
            if (_clip.Duration <= 0f)
            {
                _time = 0f;
                _frameIndex = 0;
                _lastEventCursor = ComputeEventCursor(_time);
                return;
            }
            if (time < 0f) time = 0f;
            if (time > _clip.Duration) time = _clip.Duration;

            _time = time;
            _frameIndex = ComputeFrameIndex(_time);
            _lastEventCursor = ComputeEventCursor(_time);
        }

        /// <summary>推进时间（秒）。由调用方每帧调用，传入 delta time。</summary>
        public void Update(float deltaTime)
        {
            if (!_isPlaying || _isPaused || _isFinished || _clip == null) return;
            // ★ 无帧序列但有时长（Unity 式"纯属性轨道剪辑"）：仍需推进时间供轨道/事件驱动，
            //   帧索引保持 -1（ApplyCurrentFrame 见 FrameIndex<0 会早退，不会清空 Sprite 帧）。
            //   仅当既无帧又无时长时才真正早退。
            if (_clip.FrameCount == 0 && _clip.Duration <= 0f) return;
            if (_clip.Duration <= 0f)
            {
                // 单帧或零时长剪辑：直接停在第一帧并触发 Completed
                _frameIndex = 0;
                _isFinished = true;
                Completed?.Invoke(this, EventArgs.Empty);
                return;
            }

            float prevTime = _time;
            float scaledDelta = deltaTime * PlaybackSpeed;
            float newTime = prevTime + scaledDelta * _direction;

            // 事件游标使用"未归一化的累积时间"在循环间连续扫描
            // 简化处理：在本次 update 的 [prevTime, newTime] 区间内扫描事件
            // （Loop 模式下若 newTime 超过 Duration，将逐段扫描）
            int newFrameIndex;

            switch (_clip.LoopMode)
            {
                case AnimationLoopMode.Once:
                case AnimationLoopMode.ClampForever:
                    {
                        if (newTime >= _clip.Duration)
                        {
                            _time = _clip.Duration;
                            newFrameIndex = _clip.FrameCount > 0 ? _clip.FrameCount - 1 : -1;
                            FireEventsBetween(prevTime, _time);
                            ApplyFrame(newFrameIndex);
                            _isFinished = true;
                            _isPlaying = false;
                            Completed?.Invoke(this, EventArgs.Empty);
                            return;
                        }
                        if (newTime <= 0f)
                        {
                            _time = 0f;
                            newFrameIndex = 0;
                        }
                        else
                        {
                            _time = newTime;
                            newFrameIndex = ComputeFrameIndex(_time);
                        }
                        FireEventsBetween(prevTime, _time);
                        ApplyFrame(newFrameIndex);
                        break;
                    }

                case AnimationLoopMode.Loop:
                    {
                        if (newTime >= _clip.Duration)
                        {
                            // 可能跨越多次循环
                            float remaining = newTime - _clip.Duration;
                            FireEventsBetween(prevTime, _clip.Duration);
                            while (remaining >= _clip.Duration)
                            {
                                _loopCount++;
                                LoopCompleted?.Invoke(this, EventArgs.Empty);
                                FireEventsBetween(0f, _clip.Duration);
                                remaining -= _clip.Duration;
                            }
                            _loopCount++;
                            LoopCompleted?.Invoke(this, EventArgs.Empty);
                            FireEventsBetween(0f, remaining);
                            _time = remaining;
                            newFrameIndex = ComputeFrameIndex(_time);
                        }
                        else if (newTime < 0f)
                        {
                            // 反向播放回绕处理
                            float remaining = -newTime;
                            FireEventsBetween(0f, prevTime, reverse: true);
                            while (remaining >= _clip.Duration)
                            {
                                _loopCount++;
                                LoopCompleted?.Invoke(this, EventArgs.Empty);
                                FireEventsBetween(0f, _clip.Duration, reverse: true);
                                remaining -= _clip.Duration;
                            }
                            _loopCount++;
                            LoopCompleted?.Invoke(this, EventArgs.Empty);
                            _time = _clip.Duration - remaining;
                            FireEventsBetween(_time, _clip.Duration, reverse: true);
                            newFrameIndex = ComputeFrameIndex(_time);
                        }
                        else
                        {
                            _time = newTime;
                            newFrameIndex = ComputeFrameIndex(_time);
                            FireEventsBetween(prevTime, _time);
                        }
                        ApplyFrame(newFrameIndex);
                        break;
                    }

                case AnimationLoopMode.PingPong:
                    {
                        if (newTime >= _clip.Duration)
                        {
                            // 正向撞尾 → 反向
                            FireEventsBetween(prevTime, _clip.Duration);
                            float overshoot = newTime - _clip.Duration;
                            _time = _clip.Duration - overshoot;
                            if (_time < 0f) _time = 0f;
                            _direction = -1;
                            // 反向段触发事件
                            FireEventsBetween(_time, _clip.Duration, reverse: true);
                            newFrameIndex = ComputeFrameIndex(_time);
                        }
                        else if (newTime < 0f)
                        {
                            // 反向撞头 → 正向
                            FireEventsBetween(0f, prevTime, reverse: true);
                            float overshoot = -newTime;
                            _time = overshoot;
                            if (_time > _clip.Duration) _time = _clip.Duration;
                            _direction = 1;
                            _loopCount++;
                            LoopCompleted?.Invoke(this, EventArgs.Empty);
                            FireEventsBetween(0f, _time);
                            newFrameIndex = ComputeFrameIndex(_time);
                        }
                        else
                        {
                            _time = newTime;
                            newFrameIndex = ComputeFrameIndex(_time);
                            if (_direction == 1)
                                FireEventsBetween(prevTime, _time);
                            else
                                FireEventsBetween(_time, prevTime, reverse: true);
                        }
                        ApplyFrame(newFrameIndex);
                        break;
                    }
            }
        }

        /// <summary>应用帧索引变化（触发 FrameChanged 事件）。</summary>
        private void ApplyFrame(int newFrameIndex)
        {
            if (newFrameIndex == _frameIndex) return;
            _frameIndex = newFrameIndex;
            if (_clip != null)
            {
                FrameChanged?.Invoke(this, new FrameChangedEventArgs(_frameIndex, CurrentFrame, _clip));
            }
        }

        /// <summary>根据时间计算当前帧索引（线性扫描；帧数较多时可优化为二分/前缀和）。</summary>
        private int ComputeFrameIndex(float time)
        {
            if (_clip == null || _clip.FrameCount == 0) return -1;
            if (_clip.Duration <= 0f) return 0;
            if (time <= 0f) return 0;
            if (time >= _clip.Duration) return _clip.FrameCount - 1;

            float acc = 0f;
            for (int i = 0; i < _clip.FrameCount; i++)
            {
                float fd = _clip.GetFrameDuration(i);
                if (time < acc + fd)
                    return i;
                acc += fd;
            }
            return _clip.FrameCount - 1;
        }

        /// <summary>计算给定时间点的事件游标（即该时间点之前的事件数量）。</summary>
        private int ComputeEventCursor(float time)
        {
            if (_clip == null || _clip.Events.Count == 0) return 0;
            var events = _clip.Events;
            // 事件按 Time 升序排列，使用线性扫描（事件数量通常较少）
            int cursor = 0;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Time < time) cursor++;
                else break;
            }
            return cursor;
        }

        /// <summary>
        /// 触发 [fromTime, toTime) 区间内的事件。
        /// 当 reverse=true 时，触发区间为 [toTime, fromTime)，并按时间倒序触发。
        /// </summary>
        private void FireEventsBetween(float fromTime, float toTime, bool reverse = false)
        {
            if (_clip == null || _clip.Events.Count == 0) return;

            if (!reverse)
            {
                if (toTime <= fromTime) return;
                for (int i = 0; i < _clip.Events.Count; i++)
                {
                    var e = _clip.Events[i];
                    if (e.Time >= fromTime && e.Time < toTime)
                    {
                        EventTriggered?.Invoke(this, new AnimationEventTriggeredEventArgs(e, _clip));
                    }
                }
            }
            else
            {
                if (fromTime <= toTime) return;
                // 反向播放时按时间倒序触发
                for (int i = _clip.Events.Count - 1; i >= 0; i--)
                {
                    var e = _clip.Events[i];
                    if (e.Time > toTime && e.Time <= fromTime)
                    {
                        EventTriggered?.Invoke(this, new AnimationEventTriggeredEventArgs(e, _clip));
                    }
                }
            }
        }
    }
}
