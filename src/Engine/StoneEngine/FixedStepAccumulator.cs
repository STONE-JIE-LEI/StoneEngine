using System;

namespace StoneEngine
{
    /// <summary>
    /// 固定步长累积器（只含时间推进逻辑，不依赖图形设备，可在 ConsoleVerify 中直接断言）。
    /// <para>
    /// 解决两个问题：
    /// <list type="number">
    /// <item><b>死亡螺旋</b>：断点、窗口拖动、磁盘卡顿造成的超长帧间隔先被钳制到
    ///       <see cref="MaxFrameDelta"/>，且单帧最多执行 <see cref="MaxStepsPerFrame"/> 个固定步；
    ///       超出的积压步数<b>丢弃</b>（计入 <see cref="DroppedSteps"/>），不会滚雪球式拖垮后续帧。</item>
    /// <item><b>滞回余量</b>：未能凑满一步的余量保留到下一帧，低帧率下不会因为向下取整丢失时间
    ///       （上限保证余量恒小于一个步长）。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class FixedStepAccumulator
    {
        /// <summary>默认单帧最大计入的帧间隔（秒）。超过即按此值截断。</summary>
        public const float DefaultMaxFrameDelta = 0.25f;

        /// <summary>默认单帧最多执行的固定步数（60Hz 下 8 步 ≈ 133ms）。</summary>
        public const int DefaultMaxStepsPerFrame = 8;

        private const float MaxAllowedFrameDelta = 2f;
        private const int MaxAllowedStepsPerFrame = 240;

        private float _accumulated;
        private float _maxFrameDelta = DefaultMaxFrameDelta;
        private int _maxStepsPerFrame = DefaultMaxStepsPerFrame;

        /// <summary>构造固定步长累积器。</summary>
        /// <param name="stepSeconds">固定步长（秒）；非正/NaN 时回退 <see cref="EngineGame.FixedTimeStep"/>。</param>
        public FixedStepAccumulator(float stepSeconds = EngineGame.FixedTimeStep)
        {
            StepSeconds = (float.IsNaN(stepSeconds) || float.IsInfinity(stepSeconds) || stepSeconds <= 0f)
                ? EngineGame.FixedTimeStep
                : stepSeconds;
        }

        /// <summary>固定步长（秒）。</summary>
        public float StepSeconds { get; }

        /// <summary>
        /// 单帧允许计入的最大帧间隔（秒）。非法值（≤0 / NaN / 无穷）回退 <see cref="DefaultMaxFrameDelta"/>，
        /// 上限 2 秒（避免误设成极大值等于关闭保护）。
        /// </summary>
        public float MaxFrameDelta
        {
            get => _maxFrameDelta;
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                    value = DefaultMaxFrameDelta;
                _maxFrameDelta = Math.Min(value, MaxAllowedFrameDelta);
            }
        }

        /// <summary>
        /// 单帧最多执行的固定步数。≤0 回退 <see cref="DefaultMaxStepsPerFrame"/>，上限 240。
        /// </summary>
        public int MaxStepsPerFrame
        {
            get => _maxStepsPerFrame;
            set
            {
                if (value <= 0) value = DefaultMaxStepsPerFrame;
                _maxStepsPerFrame = Math.Min(value, MaxAllowedStepsPerFrame);
            }
        }

        /// <summary>最近一次 <see cref="Advance"/> 实际输出的固定步数。</summary>
        public int LastSteps { get; private set; }

        /// <summary>自构造/上次 <see cref="Reset"/> 以来丢弃的积压固定步数（超限时累加）。</summary>
        public long DroppedSteps { get; private set; }

        /// <summary>未满一个固定步长的余量（秒），恒满足 0 ≤ Remainder &lt; StepSeconds。</summary>
        public float Remainder => _accumulated;

        /// <summary>
        /// 推进一帧：返回本帧应执行的固定步数（0..<see cref="MaxStepsPerFrame"/>）。
        /// 调用方按返回值循环执行 <c>FixedTick</c> 即可。
        /// </summary>
        /// <param name="rawDeltaSeconds">本帧原始间隔（秒）；NaN / 负数按 0 处理。</param>
        /// <returns>本帧固定步数。</returns>
        public int Advance(float rawDeltaSeconds)
        {
            float dt = rawDeltaSeconds;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;
            if (dt > _maxFrameDelta) dt = _maxFrameDelta;

            _accumulated += dt;

            int steps = 0;
            while (_accumulated >= StepSeconds && steps < _maxStepsPerFrame)
            {
                _accumulated -= StepSeconds;
                steps++;
            }

            // 达到单帧上限仍有积压 ⇒ 丢弃整步积压（保留不足一步的余量），避免后续帧连续追帧。
            if (_accumulated >= StepSeconds)
            {
                int dropped = (int)(_accumulated / StepSeconds);
                if (dropped > 0)
                {
                    _accumulated -= dropped * StepSeconds;
                    DroppedSteps += dropped;
                }
            }

            // 浮点误差兜底：允许极小的负余量归零（不影响下一次累加）。
            if (_accumulated < 0f && _accumulated > -1e-5f) _accumulated = 0f;

            LastSteps = steps;
            return steps;
        }

        /// <summary>清空余量、最近步数与丢弃计数（不改变步长/上限配置）。</summary>
        public void Reset()
        {
            _accumulated = 0f;
            LastSteps = 0;
            DroppedSteps = 0;
        }
    }
}
