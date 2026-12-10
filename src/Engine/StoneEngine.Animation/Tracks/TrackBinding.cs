using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 轨道绑定契约：把"时间 → 值 → 应用到目标属性"封装成统一接口，供 <see cref="TrackPlayer"/> 聚合驱动。
    /// 计算与关注点分离——<see cref="Track{T}"/> 负责 Evaluate，绑定负责 Apply。
    /// </summary>
    public interface ITrackBinding
    {
        /// <summary>绑定轨道的时长（秒）。</summary>
        float Duration { get; }

        /// <summary>按给定时间求值并应用到目标属性。</summary>
        /// <param name="time">当前时间（秒，原始值，由轨道自行按 WrapMode 归一）。</param>
        void Apply(float time);
    }

    /// <summary>
    /// 泛型轨道绑定：<see cref="Track{T}"/> 的输出经 <c>apply</c> 委托写入任意目标属性
    /// （Transform 位置/缩放/旋转、Sprite 颜色、AudioSource 音量/音调、Shader 参数、任意自定义组件）。
    /// </summary>
    /// <typeparam name="T">值类型。</typeparam>
    public sealed class TrackBinding<T> : ITrackBinding
    {
        private readonly Action<T> _apply;

        /// <summary>被绑定的轨道。</summary>
        public Track<T> Track { get; }

        /// <summary>绑定轨道时长。</summary>
        public float Duration { get { return Track.Duration; } }

        /// <summary>构造绑定。</summary>
        /// <param name="track">轨道（非空）。</param>
        /// <param name="apply">应用委托（非空），每帧接收轨道求值结果。</param>
        public TrackBinding(Track<T> track, Action<T> apply)
        {
            Track = track ?? throw new ArgumentNullException(nameof(track));
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        }

        /// <summary>按时间求值并应用。</summary>
        public void Apply(float time)
        {
            _apply(Track.Evaluate(time));
        }
    }
}
