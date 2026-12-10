using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 音频分类枚举，用于分类音量控制。定义在 Core 中以保持 Core 零外部依赖。
    /// </summary>
    public enum AudioCategoryName
    {
        Master,
        SFX,
        Music,
        Voice,
        UI
    }

    /// <summary>
    /// 音频系统核心接口。参数全部使用基元类型和 string，确保 Core 零依赖。
    /// 强类型方法（返回 SoundChannel 等）通过 AudioSystem 具体类和 Audio 静态门面提供。
    /// </summary>
    public interface IAudioSystem
    {
        // === 分类音量 ===

        float GetVolume(AudioCategoryName category);
        void SetVolume(AudioCategoryName category, float volume);
        bool GetMute(AudioCategoryName category);
        void SetMute(AudioCategoryName category, bool mute);

        // === SFX 播放 ===

        void Play(string clipName, float volume, float pitch, float pan, bool loop);

        void PlayAt(string clipName, float worldX, float worldY,
                    float minDistance, float maxDistance,
                    float volume, float pitch, bool loop);

        // === 音乐 ===

        void PlayMusic(string musicName, float fadeInSeconds, bool loop);
        void StopMusic(float fadeOutSeconds);
        void PauseMusic();
        void ResumeMusic();

        /// <summary>
        /// 暂停所有正在播放的音频（音乐 + 所有活动声道）。
        /// 用于场景冻结（暂停菜单）等需要整体静默但保留播放进度的场景。
        /// </summary>
        void PauseAll();

        /// <summary>
        /// 恢复由 PauseAll 暂停的音频。
        /// </summary>
        void ResumeAll();

        // === 3D 监听 ===

        void SetListener(float x, float y, float forwardX, float forwardY);

        // === 资产注册 ===

        void RegisterClip(string name, string uri);
        void RegisterMusic(string name, string uri);

        // === 帧驱动（由 GameComponent.Update 自动调用）===

        void Update(GameTime gameTime);
    }

    /// <summary>
    /// 音频系统桥接初始化器接口。与 IRenderManagerInitializer 同层，
    /// 放在 Core 中避免 Core → Audio 模块的循环引用。
    /// 实现放在 StoneEngine.Audio 项目中，由用户游戏注册到 Services。
    /// </summary>
    public interface IAudioSystemInitializer
    {
        void Initialize(object game);
    }
}
