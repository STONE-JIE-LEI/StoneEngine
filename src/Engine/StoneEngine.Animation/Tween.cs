using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// Tween 循环模式。
    /// </summary>
    public enum TweenLoopMode
    {
        /// <summary>只播放一次，到达终点后停止并保持终点值（默认）。</summary>
        None,

        /// <summary>循环播放：到达终点后从头（起点值）再次开始。</summary>
        Loop,

        /// <summary>来回往复（Yo-yo）：正向到终点后反向回到起点，再正向，如此反复。</summary>
        Yoyo,
    }

    /// <summary>
    /// 泛型属性补间：在 <paramref name="duration"/> 秒内，按 <see cref="Ease"/> 缓动曲线，
    /// 把 getter 读到的起点值平滑过渡到 setter 写入的终点值。
    /// <para>设计要点：</para>
    /// <list type="bullet">
    /// <item>与引擎解耦——仅依赖 <see cref="Func{T}"/>/<see cref="Action{T}"/> 与 <see cref="ILerp{T}"/>，可在任何上下文手动 <see cref="Update(float)"/>；</item>
    /// <item>挂载到 <see cref="TweenComponent"/> 后由节点树按 TimeScale 自动驱动；</item>
    /// <item>起点值（from）在首次 <see cref="Play"/> 时从 getter 读取，因此天然支持"从当前值补间到目标值"；</item>
    /// <item>支持 <see cref="Delay"/> 延时启动、<see cref="TweenLoopMode"/> 循环、<see cref="RepeatCount"/> 重复次数。</item>
    /// </list>
    /// </summary>
    /// <typeparam name="T">被补间的值类型，需有对应的 <see cref="ILerp{T}"/>（见 <see cref="Lerpers"/>）。</typeparam>
    public sealed class Tween<T> : ITween
    {
        private readonly Func<T> _getter;
        private readonly Action<T> _setter;
        private readonly ILerp<T> _lerp;

        private T _startValue = default!;   // Play 时捕获的起点（循环/Yoyo 的基准端点）
        private T _endValue;     // 构造时给定的终点
        private T _from = default!;         // 当前这一轮的起点（Yoyo 会在端点间交换）
        private T _to;           // 当前这一轮的终点
        private float _elapsed;
        private float _delayRemaining;
        private int _cycles;
        private bool _playing;
        private bool _paused;
        private bool _finished;

        /// <summary>缓动类型，默认 <see cref="EaseType.Linear"/>。</summary>
        public EaseType Ease { get; set; } = EaseType.Linear;

        /// <summary>总时长（秒）。构造后即为只读；设为 0 会立即跳到终点并结束。</summary>
        public float Duration { get; }

        /// <summary>
        /// 启动前的延时（秒）。默认 0。Play/Restart 时重置。
        /// 延时期间不会写入任何值（保持起点），延时结束后才开始插值。
        /// </summary>
        public float Delay { get; set; }

        /// <summary>循环模式，默认 <see cref="TweenLoopMode.None"/>。</summary>
        public TweenLoopMode LoopMode { get; set; } = TweenLoopMode.None;

        /// <summary>
        /// 循环重复次数（仅对 Loop/Yoyo 有效）。含义为"首播之后的重复次数"：
        /// <list type="bullet">
        /// <item>-1（默认）：无限循环；</item>
        /// <item>0：首播一次即停止（等同于 None）；</item>
        /// <item>N&gt;0：共播放 N+1 次后停止并触发 <see cref="Completed"/>。</item>
        /// </list>
        /// </summary>
        public int RepeatCount { get; set; } = -1;

        /// <inheritdoc/>
        public bool IsPlaying => _playing && !_paused && !_finished;

        /// <inheritdoc/>
        public bool IsPaused => _paused;

        /// <inheritdoc/>
        public bool IsFinished => _finished;

        /// <summary>当前轮归一化进度 [0,1]（不含延时阶段）。</summary>
        public float Progress => Duration <= 0f ? 1f : MathHelper.Clamp(_elapsed / Duration, 0f, 1f);

        /// <summary>已用时间（秒，不含延时）。</summary>
        public float Elapsed => _elapsed;

        /// <summary>整段补间自然结束时触发（None 模式一次 / Loop·Yoyo 达到 RepeatCount 上限）。</summary>
        public event EventHandler? Completed;

        /// <summary>每个被推进的帧（已写入 setter 后）触发，便于在补间过程中联动其它逻辑。</summary>
        public event EventHandler? Updated;

        /// <summary>每完成一轮（Loop/Yoyo 的每一次循环边界）触发；None 模式不触发。</summary>
        public event EventHandler? CycleCompleted;

        /// <summary>创建一个 Tween。</summary>
        /// <param name="getter">读取当前值的函数（用于捕获起点，以及部分场景每帧重读）。</param>
        /// <param name="setter">写入插值结果的函数。</param>
        /// <param name="to">终点值。</param>
        /// <param name="duration">时长（秒，须 ≥ 0）。</param>
        /// <param name="ease">缓动类型。</param>
        /// <param name="lerp">插值策略；若省略则会尝试用 <see cref="Lerpers.Get{T}"/> 取内置实现，取不到则抛异常。</param>
        public Tween(Func<T> getter, Action<T> setter, T to, float duration, EaseType ease, ILerp<T>? lerp = null)
        {
            _getter = getter ?? throw new ArgumentNullException(nameof(getter));
            _setter = setter ?? throw new ArgumentNullException(nameof(setter));
            _endValue = to;
            _to = to;
            Duration = duration < 0f ? 0f : duration;
            Ease = ease;
            _lerp = lerp ?? Lerpers.Get<T>()
                ?? throw new InvalidOperationException(
                    $"未找到内置 ILerp<{typeof(T).Name}>。请为 Tween<{typeof(T).Name}> 显式传入一个 ILerp<T>（例如 Lerpers.Vector3），或为自定义类型实现 ILerp<T>。");
        }

        /// <inheritdoc/>
        public void Play()
        {
            // 每次 Play 都重新捕获当前值：Stop/Restart/复用同一 Tween 时起点必须是"现在的值"，
            // 不能沿用第一次 Play 的旧起点（否则从当前值过渡到终点的语义失效）。
            _startValue = _getter();
            _from = _startValue;
            _to = _endValue;
            _elapsed = 0f;
            _delayRemaining = Math.Max(0f, Delay);
            _cycles = 0;
            _playing = true;
            _paused = false;
            _finished = false;
        }

        /// <inheritdoc/>
        public void Pause()
        {
            if (_playing && !_finished) _paused = true;
        }

        /// <inheritdoc/>
        public void Resume()
        {
            if (_paused) _paused = false;
        }

        /// <inheritdoc/>
        public void Stop()
        {
            _playing = false;
            _paused = false;
            _finished = false;
            _elapsed = 0f;
            _cycles = 0;
        }

        /// <inheritdoc/>
        public void Restart()
        {
            Stop();
            Play();
        }

        /// <inheritdoc/>
        public void Update(float deltaTime)
        {
            if (!_playing || _paused || _finished) return;

            // 延时阶段：倒计时，未结束则不写入任何值
            if (_delayRemaining > 0f)
            {
                _delayRemaining -= deltaTime;
                if (_delayRemaining > 0f) return;
                // 把延时溢出部分带入首帧，避免长帧下丢失时间
                deltaTime = -_delayRemaining;
            }

            _elapsed += deltaTime;
            float raw = Duration <= 0f ? 1f : MathHelper.Clamp(_elapsed / Duration, 0f, 1f);
            float eased = Easing.Evaluate(Ease, raw);
            T value = _lerp.Lerp(_from, _to, eased);
            _setter(value);
            Updated?.Invoke(this, EventArgs.Empty);

            if (_elapsed < Duration) return;

            // —— 到达本轮终点 ——
            if (LoopMode == TweenLoopMode.None)
            {
                _finished = true;
                _playing = false;
                Completed?.Invoke(this, EventArgs.Empty);
                return;
            }

            _cycles++;
            CycleCompleted?.Invoke(this, EventArgs.Empty);

            // 达到重复上限：停止并触发整段完成
            if (RepeatCount >= 0 && _cycles > RepeatCount)
            {
                _finished = true;
                _playing = false;
                Completed?.Invoke(this, EventArgs.Empty);
                return;
            }

            // 进入下一轮
            _elapsed = 0f;
            if (LoopMode == TweenLoopMode.Yoyo)
            {
                // 交换端点，使下一轮反向
                T tmp = _from;
                _from = _to;
                _to = tmp;
            }
            else // Loop：回到基准端点
            {
                _from = _startValue;
                _to = _endValue;
            }
        }
    }

    /// <summary>
    /// Tween 便捷工厂。最常用的入口是 <see cref="To{T}"/>：给定 getter/setter/终点/时长即可创建补间。
    /// </summary>
    public static class Tween
    {
        /// <summary>
        /// 创建一个属性补间。起点在 <see cref="ITween.Play"/> 时从 <paramref name="getter"/> 读取（即"从当前值过渡到 to"）。
        /// </summary>
        /// <typeparam name="T">值类型。</typeparam>
        /// <param name="getter">读取当前值。</param>
        /// <param name="setter">写入插值结果。</param>
        /// <param name="to">终点值。</param>
        /// <param name="duration">时长（秒）。</param>
        /// <param name="ease">缓动类型，默认 Linear。</param>
        /// <param name="lerp">插值策略，省略则使用内置 <see cref="Lerpers.Get{T}"/>。</param>
        /// <returns>可用于 <see cref="TweenComponent.Add"/> 或直接手动驱动的 <see cref="Tween{T}"/>。</returns>
        public static Tween<T> To<T>(Func<T> getter, Action<T> setter, T to, float duration,
            EaseType ease = EaseType.Linear, ILerp<T>? lerp = null)
            => new Tween<T>(getter, setter, to, duration, ease, lerp);

        /// <summary>
        /// 创建一个纯延时回调补间：经过 <paramref name="seconds"/> 秒后执行 <paramref name="onComplete"/>。
        /// 内部用 Tween&lt;float&gt; 实现，不写入任何属性；返回对象可接入 <see cref="TweenComponent"/> 或手动 <see cref="ITween.Update"/>。
        /// </summary>
        /// <param name="seconds">延时（秒）。</param>
        /// <param name="onComplete">到点执行的回调。</param>
        public static Tween<float> DelayedCall(float seconds, Action onComplete)
        {
            if (onComplete == null) throw new ArgumentNullException(nameof(onComplete));
            var t = new Tween<float>(() => 0f, _ => { }, 1f, Math.Max(0f, seconds), EaseType.Linear, Lerpers.Float);
            t.Completed += (_, _) => onComplete();
            return t;
        }
    }
}
