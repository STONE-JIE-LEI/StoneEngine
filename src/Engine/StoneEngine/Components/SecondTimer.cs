using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Components
{
    /// <summary>
    /// 秒计时器：每 <see cref="Timer.Interval"/> 毫秒触发一次 <see cref="Timer.Tick"/>。
    /// <para>基于 <see cref="GameTime.ElapsedGameTime"/> 逐帧累加，自动尊重引擎暂停 / 慢动作 / 快进。</para>
    /// <para>时间缩放：TimeScale=0.5 时计时器以半速累积，2.0 时以双速累积。</para>
    /// </summary>
    public sealed class SecondTimer : Timer
    {
        private float _elapsedMs;
        private int _tickCount;

        /// <summary>构造秒计时器。</summary>
        public SecondTimer() : base() { }

        /// <summary>已累积的毫秒数（0 ~ Interval，已含缩放）。</summary>
        public float ElapsedMilliseconds => _elapsedMs;

        /// <inheritdoc/>
        public override float Progress => Interval > 0 ? _elapsedMs / Interval : 0f;

        [SceneProperty(Category = "Timer", Label = "间隔（毫秒）", Min = 1)]
        public override int Interval { get => base.Interval; set => base.Interval = value; }

        /// <summary>
        /// 每帧按真实毫秒 × 有效时间缩放累加，达到 <see cref="Timer.Interval"/> 毫秒时触发 <see cref="Timer.Tick"/>。
        /// <see cref="Timer.AutoReset"/> 为 true 时保留溢出量继续下一轮。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        protected override void UpdateCore(GameTime gameTime)
        {
            if (!_running) return;

            float scale = ResolveEffectiveScale();
            float frameMs = (float)gameTime.ElapsedGameTime.TotalMilliseconds * scale;
            _elapsedMs += frameMs;

            if (_elapsedMs >= Interval)
            {
                float overshoot = _elapsedMs - Interval;
                _tickCount++;
                OnTick(new TickEventArgs(_tickCount, overshoot, Interval));

                if (AutoReset)
                {
                    // 保留溢出量，避免计时器丢失亚帧进度
                    _elapsedMs = overshoot;
                }
                else
                {
                    _running = false;
                    _elapsedMs = 0;
                }
            }
        }

        /// <summary>清零毫秒计数与触发次数并停止计时。</summary>
        public override void Reset()
        {
            _elapsedMs = 0;
            _tickCount = 0;
            base.Reset();
        }
    }
}
