using StoneEngine.Core;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频系统静态门面（仿 Input 静态类）。
    /// 提供全局便捷访问入口，由 AudioSystemInitializer 在初始化时调用 SetAudio 绑定。
    /// </summary>
    public static class Audio
    {
        private static IAudioSystem _system;

        /// <summary>
        /// 绑定音频系统实例（由 AudioSystemInitializer 调用）。
        /// </summary>
        public static void SetAudio(IAudioSystem system) => _system = system;

        /// <summary>
        /// 获取强类型 AudioSystem 实例（模块内使用）。
        /// </summary>
        public static AudioSystem System => _system as AudioSystem;

        /// <summary>
        /// 音频系统是否已初始化。
        /// </summary>
        public static bool IsInitialized => _system != null;

        // === 分类音量 ===

        /// <summary>获取指定分类的音量 [0, 1]。</summary>
        public static float GetVolume(AudioCategoryName category) => _system?.GetVolume(category) ?? 0f;

        /// <summary>设置指定分类的音量 [0, 1]。</summary>
        public static void SetVolume(AudioCategoryName category, float volume) => _system?.SetVolume(category, volume);

        /// <summary>静音指定分类。</summary>
        public static void Mute(AudioCategoryName category) => _system?.SetMute(category, true);

        /// <summary>取消静音指定分类。</summary>
        public static void Unmute(AudioCategoryName category) => _system?.SetMute(category, false);

        /// <summary>切换指定分类的静音状态。</summary>
        public static void ToggleMute(AudioCategoryName category)
        {
            if (_system == null) return;
            _system.SetMute(category, !_system.GetMute(category));
        }

        /// <summary>判断指定分类是否静音。</summary>
        public static bool IsMuted(AudioCategoryName category) => _system?.GetMute(category) ?? false;

        // === SFX 播放 ===

        /// <summary>播放音效（一次性）。</summary>
        public static void Play(string clipName, float volume = 1f, float pitch = 0f, float pan = 0f)
            => _system?.Play(clipName, volume, pitch, pan, false);

        /// <summary>循环播放音效。</summary>
        public static void PlayLoop(string clipName, float volume = 1f, float pitch = 0f, float pan = 0f)
            => _system?.Play(clipName, volume, pitch, pan, true);

        /// <summary>在指定世界坐标播放 3D 音效。</summary>
        public static void PlayAt(string clipName, float x, float y, float minDistance = 100f, float maxDistance = 1000f,
                                   float volume = 1f, float pitch = 0f, bool loop = false)
            => _system?.PlayAt(clipName, x, y, minDistance, maxDistance, volume, pitch, loop);

        // === 音乐 ===

        /// <summary>播放音乐（带淡入）。</summary>
        public static void PlayMusic(string musicName, float fadeInSeconds = 0f, bool loop = true)
            => _system?.PlayMusic(musicName, fadeInSeconds, loop);

        /// <summary>停止音乐（带淡出）。</summary>
        public static void StopMusic(float fadeOutSeconds = 0f)
            => _system?.StopMusic(fadeOutSeconds);

        /// <summary>暂停音乐。</summary>
        public static void PauseMusic() => _system?.PauseMusic();

        /// <summary>恢复音乐。</summary>
        public static void ResumeMusic() => _system?.ResumeMusic();

        /// <summary>暂停所有正在播放的音频（音乐 + 所有活动声道）。</summary>
        public static void PauseAll() => _system?.PauseAll();

        /// <summary>恢复由 PauseAll 暂停的音频。</summary>
        public static void ResumeAll() => _system?.ResumeAll();

        // === 资产注册 ===

        /// <summary>注册音效剪辑（uri: 文件路径 | Content 相对路径）。</summary>
        public static void RegisterClip(string name, string uri) => _system?.RegisterClip(name, uri);

        /// <summary>注册音乐（uri: 文件路径 | Content 相对路径）。</summary>
        public static void RegisterMusic(string name, string uri) => _system?.RegisterMusic(name, uri);

        // === 3D 监听 ===

        /// <summary>设置音频监听器位置和朝向（2D）。</summary>
        public static void SetListener(float x, float y, float forwardX, float forwardY)
            => _system?.SetListener(x, y, forwardX, forwardY);
    }
}
