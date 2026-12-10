using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Components
{
    /// <summary>
    /// 帧计时器：每 <see cref="Timer.Interval"/> 帧触发一次 <see cref="Timer.Tick"/>。
    /// <para>时间缩放影响"有效帧"的累加速率：TimeScale=0.5 时每 2 帧才累加 1 个有效帧。</para>
    /// </summary>
    public sealed class FrameTimer : Timer
    {
        private float _frameCounter;
        private int _tickCount;

        /// <summary>构造帧计时器。</summary>
        public FrameTimer() : base() { }

        /// <summary>已累积的有效帧数（0 ~ Interval）。</summary>
        public float ElapsedFrames => _frameCounter;

        /// <inheritdoc/>
        public override float Progress => Interval > 0 ? _frameCounter / Interval : 0f;

        [SceneProperty(Category = "Timer", Label = "间隔（帧数）", Min = 1)]
        public override int Interval { get => base.Interval; set => base.Interval = value; }

        /// <summary>
        /// 每帧累加有效帧数（受时间缩放影响），达到 <see cref="Timer.Interval"/> 时触发 <see cref="Timer.Tick"/>。
        /// <see cref="Timer.AutoReset"/> 为 true 时保留溢出量继续下一轮。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        protected override void UpdateCore(GameTime gameTime)
        {
            if (!_running) return;

            float scale = ResolveEffectiveScale();
            _frameCounter += scale;

            if (_frameCounter >= Interval)
            {
                float overshoot = _frameCounter - Interval;
                _tickCount++;
                OnTick(new TickEventArgs(_tickCount, overshoot, Interval));

                if (AutoReset)
                {
                    // 保留溢出量，避免高频计时器丢失进度
                    _frameCounter = overshoot;
                }
                else
                {
                    _running = false;
                    _frameCounter = 0;
                }
            }
        }

        /// <summary>清零帧计数与触发次数并停止计时。</summary>
        public override void Reset()
        {
            _frameCounter = 0;
            _tickCount = 0;
            base.Reset();
        }
    }
}
