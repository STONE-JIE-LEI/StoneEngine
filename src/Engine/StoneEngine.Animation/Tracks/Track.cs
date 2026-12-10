using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 泛型属性轨道关键帧：存储某时刻的值与该段起始使用的缓动类型。
    /// 纯数据载体，公开可写属性，天然兼容 System.Text.Json 反序列化（数据驱动）。
    /// </summary>
    /// <typeparam name="T">值类型（数值/向量/颜色/布尔/自定义结构体均可）。</typeparam>
    public sealed class Keyframe<T>
    {
        /// <summary>关键帧时间（秒，相对轨道起点）。</summary>
        public float Time { get; set; }

        /// <summary>该时刻的值。</summary>
        public T Value { get; set; } = default!;

        /// <summary>本关键帧到下一关键帧区间的缓动类型（默认线性）。</summary>
        public EaseType Ease { get; set; } = EaseType.Linear;

        /// <summary>反序列化用无参构造。</summary>
        public Keyframe() { }

        /// <summary>构造关键帧。</summary>
        /// <param name="time">时间（秒）。</param>
        /// <param name="value">该时刻的值。</param>
        /// <param name="ease">本段缓动类型。</param>
        public Keyframe(float time, T value, EaseType ease = EaseType.Linear)
        {
            Time = time;
            Value = value;
            Ease = ease;
        }
    }

    /// <summary>轨道循环（回绕）模式。</summary>
    public enum TrackWrapMode
    {
        /// <summary>定格：超出时长后停在端点值。</summary>
        Clamp,
        /// <summary>循环：时间回绕到起点重复播放。</summary>
        Loop,
        /// <summary>往复：0→末尾→0 来回播放。</summary>
        PingPong
    }

    /// <summary>
    /// 泛型属性轨道：管理按时间排序的关键帧列表，根据当前时间计算插值结果。
    /// 轨道只负责计算（Evaluate），不关心值如何被应用（Transform/Material/Audio 等由外部绑定负责）。
    /// 类型无关：插值由 <see cref="ILerp{T}"/>/自定义二元插值委托提供（内置类型走 <see cref="Lerpers.Get{T}"/>）；
    /// 缓动复用 <see cref="Easing.Evaluate(EaseType, float)"/>（逐段缓动，缓动类型存于关键帧）。
    /// 时间归一：WrapMode 支持 Clamp（定格）/Loop（循环）/PingPong（往复）。
    /// Evaluate 全程无堆分配（关键帧列表预排序 + 二分查找 + 结构体插值），可安全用于每帧与 Shader 参数输出。
    /// </summary>
    /// <typeparam name="T">值类型。</typeparam>
    public class Track<T>
    {
        private readonly List<Keyframe<T>> _keyframes = new List<Keyframe<T>>();
        private readonly Func<T, T, float, T> _interpolator;

        /// <summary>循环（回绕）模式，默认 Clamp 定格。</summary>
        public TrackWrapMode WrapMode { get; set; } = TrackWrapMode.Clamp;

        /// <summary>关键帧只读视图（按时间升序；修改请走 <see cref="AddKeyframe(float, T, EaseType)"/> 等方法）。</summary>
        public IReadOnlyList<Keyframe<T>> Keyframes { get { return _keyframes; } }

        /// <summary>关键帧数量。</summary>
        public int Count { get { return _keyframes.Count; } }

        /// <summary>轨道时长（最后一个关键帧的时间；无关键帧为 0）。</summary>
        public float Duration { get { return _keyframes.Count > 0 ? _keyframes[_keyframes.Count - 1].Time : 0f; } }

        /// <summary>
        /// 构造轨道。未提供插值器时按类型取 <see cref="Lerpers"/> 内置插值器
        /// （float/double/int/Vector2/Vector3/Vector4/Color/Quaternion）；
        /// 自定义类型请显式传入二元插值委托。
        /// </summary>
        /// <param name="interpolator">二元插值函数 (a, b, t) → 值；null 时按类型解析内置插值器。</param>
        public Track(Func<T, T, float, T>? interpolator = null)
        {
            if (interpolator != null)
            {
                _interpolator = interpolator;
                return;
            }
            var builtin = Lerpers.Get<T>();
            if (builtin != null)
            {
                _interpolator = builtin.Lerp;
                return;
            }
            throw new NotSupportedException($"类型 {typeof(T).Name} 无内置插值器，请显式提供 Func<T, T, float, T> 或 ILerp<T>。");
        }

        /// <summary>构造轨道（<see cref="ILerp{T}"/> 版）。</summary>
        /// <param name="lerp">插值策略。</param>
        public Track(ILerp<T> lerp) : this(lerp.Lerp) { }

        /// <summary>
        /// 添加关键帧（按时间升序插入；同时间点（容差 1e-5 秒）视为覆盖更新，不产生重复帧）。
        /// </summary>
        /// <param name="time">时间（秒）。</param>
        /// <param name="value">该时刻的值。</param>
        /// <param name="ease">本关键帧到下一帧区间的缓动类型。</param>
        /// <returns>关键帧（便于链式微调）。</returns>
        public Keyframe<T> AddKeyframe(float time, T value, EaseType ease = EaseType.Linear)
        {
            // 同时间点覆盖：保持"每时刻唯一帧"语义，便于运行时改值
            for (int i = 0; i < _keyframes.Count; i++)
            {
                if (Math.Abs(_keyframes[i].Time - time) < 1e-5f)
                {
                    _keyframes[i].Value = value;
                    _keyframes[i].Ease = ease;
                    return _keyframes[i];
                }
                if (_keyframes[i].Time > time)
                {
                    var kf = new Keyframe<T>(time, value, ease);
                    _keyframes.Insert(i, kf);
                    return kf;
                }
            }
            var tail = new Keyframe<T>(time, value, ease);
            _keyframes.Add(tail);
            return tail;
        }

        /// <summary>批量设置关键帧（替换现有全部；按传入顺序视为升序，内部再稳排一次）。</summary>
        /// <param name="keyframes">关键帧序列。</param>
        public void SetKeyframes(IEnumerable<Keyframe<T>> keyframes)
        {
            _keyframes.Clear();
            _keyframes.AddRange(keyframes);
            _keyframes.Sort(static (a, b) => a.Time.CompareTo(b.Time));
        }

        /// <summary>移除关键帧。</summary>
        /// <param name="keyframe">要移除的关键帧。</param>
        /// <returns>是否移除成功。</returns>
        public bool RemoveKeyframe(Keyframe<T> keyframe)
        {
            return _keyframes.Remove(keyframe);
        }

        /// <summary>移除指定索引的关键帧。</summary>
        /// <param name="index">索引。</param>
        public void RemoveAt(int index)
        {
            _keyframes.RemoveAt(index);
        }

        /// <summary>清空全部关键帧。</summary>
        public void Clear()
        {
            _keyframes.Clear();
        }

        /// <summary>
        /// 按当前时间求值：
        /// 时间先经 WrapMode 归一到 [0, Duration] → 二分查找定位关键帧区间 →
        /// 区间内归一化进度经本段缓动 → 交插值器混合。
        /// 无关键帧返回 default(T)；单关键帧恒返回该值；首帧之前返回首帧值、末帧之后返回末帧值（Clamp 语义）。
        /// </summary>
        /// <param name="time">当前时间（秒，可为任意实数，由 WrapMode 归一）。</param>
        /// <returns>插值结果。</returns>
        public T Evaluate(float time)
        {
            int count = _keyframes.Count;
            if (count == 0) return default!;
            if (count == 1) return _keyframes[0].Value;

            float duration = Duration;
            if (duration <= 0f) return _keyframes[count - 1].Value;
            float t = WrapTime(time, duration);

            // t 落在首帧之前：返回首帧值
            if (t <= _keyframes[0].Time) return _keyframes[0].Value;

            // 二分查找右侧关键帧：找到最后一个 Time <= t 的帧 i
            int lo = 0, hi = count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_keyframes[mid].Time <= t) lo = mid;
                else hi = mid - 1;
            }
            int i = lo;
            if (i >= count - 1) return _keyframes[count - 1].Value;

            var k0 = _keyframes[i];
            var k1 = _keyframes[i + 1];
            float span = k1.Time - k0.Time;
            float u = span <= 1e-6f ? 1f : (t - k0.Time) / span;
            u = Easing.Evaluate(k0.Ease, u);
            return _interpolator(k0.Value, k1.Value, u);
        }

        /// <summary>按 WrapMode 把任意时间归一到 [0, duration]。</summary>
        private float WrapTime(float time, float duration)
        {
            if (duration <= 0f) return 0f;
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
                default: // Clamp
                    return Math.Clamp(time, 0f, duration);
            }
        }
    }
}
