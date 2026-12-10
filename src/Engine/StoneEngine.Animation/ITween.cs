using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// Tween（属性补间动画）的统一驱动契约。
    /// <para>与引擎解耦：调用方每帧传入 deltaTime（秒）推进；既可由 <see cref="TweenComponent"/> 自动驱动，
    /// 也可在自定义逻辑里手动 <see cref="Update(float)"/>（例如挂在 UI、相机控制器上）。</para>
    /// </summary>
    public interface ITween
    {
        /// <summary>是否正在播放（未暂停、未结束）。</summary>
        bool IsPlaying { get; }

        /// <summary>是否处于暂停状态。</summary>
        bool IsPaused { get; }

        /// <summary>是否已结束（仅 LoopMode=None 或达到 RepeatCount 上限时出现）。</summary>
        bool IsFinished { get; }

        /// <summary>开始播放。若尚未捕获起点值，会在此时读取 getter 的当前值作为起点。</summary>
        void Play();

        /// <summary>暂停（保留已用时间与进度）。</summary>
        void Pause();

        /// <summary>从暂停恢复。</summary>
        void Resume();

        /// <summary>停止并重置进度（可再次 Play 重新从起点开始）。</summary>
        void Stop();

        /// <summary>等价于 Stop() + Play()：清零进度并立即从起点重新开始。</summary>
        void Restart();

        /// <summary>推进时间（秒）。由调用方每帧调用。</summary>
        void Update(float deltaTime);

        /// <summary>整段补间自然结束时触发（Loop/Yoyo 达到 RepeatCount 上限、或 None 模式播完一次）。</summary>
        event EventHandler? Completed;
    }
}
