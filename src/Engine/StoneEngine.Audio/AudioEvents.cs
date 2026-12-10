using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using StoneEngine.Core;
using StoneEngine.Events;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频播放事件：在 <c>AudioSystem.Play</c> 成功时通过 <see cref="EventBus"/> 广播。
    /// </summary>
    public readonly struct SoundPlayedEvent : IEvent
    {
        /// <summary>播放的音频名。</summary>
        public string ClipName { get; init; }

        /// <summary>所属音量分类。</summary>
        public AudioCategoryName Category { get; init; }
    }

    /// <summary>音乐播放状态。</summary>
    public enum MusicPlaybackState
    {
        /// <summary>停止。</summary>
        Stopped,
        /// <summary>播放中。</summary>
        Playing,
        /// <summary>已暂停。</summary>
        Paused,
        /// <summary>淡入中。</summary>
        FadingIn,
        /// <summary>淡出中。</summary>
        FadingOut
    }

    /// <summary>
    /// 音乐状态变化事件：在 <c>MusicPlayer</c> 状态变化时通过 <see cref="EventBus"/> 广播。
    /// </summary>
    public readonly struct MusicStateChangedEvent : IEvent
    {
        /// <summary>音乐名。</summary>
        public string MusicName { get; init; }

        /// <summary>新状态。</summary>
        public MusicPlaybackState State { get; init; }
    }
}
