using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using StoneEngine.Core;
using StoneEngine.Events;
using System;
using System.Collections.Generic;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频核心系统。管理所有音频播放、分类音量、声道池化和 2D 空间音频。
    /// 继承 GameComponent，由 MonoGame base.Update() 自动驱动每帧更新。
    /// 实现 IGameService（Singleton），通过 AudioSystemInitializer 显式注册到 Services。
    /// </summary>
    public sealed class AudioSystem : GameComponent, IAudioSystem, IGameService, IInitializable, IDisposable
    {
        private readonly Dictionary<AudioCategoryName, AudioCategoryState> _categories = new();
        private readonly List<SoundChannel> _activeChannels = new();
        private readonly Queue<SoundChannel> _channelPool = new();
        private readonly Dictionary<string, AudioClip> _clips = new();
        private readonly Dictionary<string, MusicClip> _musics = new();
        private readonly MusicPlayer _musicPlayer;

        private Vector2 _listenerPos = Vector2.Zero;
        private Vector2 _listenerForward = Vector2.UnitX;
        private bool _initialized = false;
        private bool _disposed = false;

        private const int MaxPoolSize = 64;

        /// <summary>
        /// 音乐播放器实例。
        /// </summary>
        public MusicPlayer Music => _musicPlayer;

        /// <summary>
        /// 服务生命周期：全局单例。
        /// </summary>
        public GameServiceLifetime Lifetime => GameServiceLifetime.Singleton;

        /// <summary>
        /// 暴露的服务接口类型。
        /// </summary>
        public Type[] InterfaceTypes => new[] { typeof(IAudioSystem) };

        /// <summary>
        /// 获取指定分类的状态。
        /// </summary>
        public AudioCategoryState this[AudioCategoryName category] => _categories[category];

        /// <summary>
        /// 当前活动声道数量。
        /// </summary>
        public int ActiveChannelCount => _activeChannels.Count;

        /// <summary>主音量（0–1，转发 Master 分类）。</summary>
        [SceneProperty(Category = "Audio", Label = "主音量", Order = 0, Min = 0, Max = 1, Step = 0.01)]
        public float MasterVolume
        {
            get => GetVolume(AudioCategoryName.Master);
            set => SetVolume(AudioCategoryName.Master, Math.Clamp(value, 0f, 1f));
        }

        /// <summary>音效音量（0–1，转发 SFX 分类）。</summary>
        [SceneProperty(Category = "Audio", Label = "音效音量", Order = 1, Min = 0, Max = 1, Step = 0.01)]
        public float SfxVolume
        {
            get => GetVolume(AudioCategoryName.SFX);
            set => SetVolume(AudioCategoryName.SFX, Math.Clamp(value, 0f, 1f));
        }

        /// <summary>音乐音量（0–1，转发 Music 分类）。</summary>
        [SceneProperty(Category = "Audio", Label = "音乐音量", Order = 2, Min = 0, Max = 1, Step = 0.01)]
        public float MusicVolume
        {
            get => GetVolume(AudioCategoryName.Music);
            set => SetVolume(AudioCategoryName.Music, Math.Clamp(value, 0f, 1f));
        }

        /// <summary>语音音量（0–1，转发 Voice 分类）。</summary>
        [SceneProperty(Category = "Audio", Label = "语音音量", Order = 3, Min = 0, Max = 1, Step = 0.01)]
        public float VoiceVolume
        {
            get => GetVolume(AudioCategoryName.Voice);
            set => SetVolume(AudioCategoryName.Voice, Math.Clamp(value, 0f, 1f));
        }

        /// <summary>UI 音量（0–1，转发 UI 分类）。</summary>
        [SceneProperty(Category = "Audio", Label = "UI 音量", Order = 4, Min = 0, Max = 1, Step = 0.01)]
        public float UiVolume
        {
            get => GetVolume(AudioCategoryName.UI);
            set => SetVolume(AudioCategoryName.UI, Math.Clamp(value, 0f, 1f));
        }

        /// <summary>主静音。</summary>
        [SceneProperty(Category = "Audio", Label = "主静音", Order = 10)]
        public bool MasterMuted
        {
            get => GetMute(AudioCategoryName.Master);
            set => SetMute(AudioCategoryName.Master, value);
        }

        /// <summary>音效静音。</summary>
        [SceneProperty(Category = "Audio", Label = "音效静音", Order = 11)]
        public bool SfxMuted
        {
            get => GetMute(AudioCategoryName.SFX);
            set => SetMute(AudioCategoryName.SFX, value);
        }

        /// <summary>音乐静音。</summary>
        [SceneProperty(Category = "Audio", Label = "音乐静音", Order = 12)]
        public bool MusicMuted
        {
            get => GetMute(AudioCategoryName.Music);
            set => SetMute(AudioCategoryName.Music, value);
        }

        /// <summary>语音静音。</summary>
        [SceneProperty(Category = "Audio", Label = "语音静音", Order = 13)]
        public bool VoiceMuted
        {
            get => GetMute(AudioCategoryName.Voice);
            set => SetMute(AudioCategoryName.Voice, value);
        }

        /// <summary>UI 静音。</summary>
        [SceneProperty(Category = "Audio", Label = "UI 静音", Order = 14)]
        public bool UiMuted
        {
            get => GetMute(AudioCategoryName.UI);
            set => SetMute(AudioCategoryName.UI, value);
        }

        public AudioSystem(EngineGame game) : base(game)
        {
            _musicPlayer = new MusicPlayer();
        }

        /// <summary>
        /// 初始化：创建 5 个分类默认状态。
        /// </summary>
        public void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            _categories[AudioCategoryName.Master] = new AudioCategoryState(AudioCategoryName.Master, 1f);
            _categories[AudioCategoryName.SFX] = new AudioCategoryState(AudioCategoryName.SFX, 1f);
            _categories[AudioCategoryName.Music] = new AudioCategoryState(AudioCategoryName.Music, 1f);
            _categories[AudioCategoryName.Voice] = new AudioCategoryState(AudioCategoryName.Voice, 1f);
            _categories[AudioCategoryName.UI] = new AudioCategoryState(AudioCategoryName.UI, 1f);

            // 音乐播放器分类音量同步
            _musicPlayer.SetCategoryVolume(_categories[AudioCategoryName.Music].EffectiveVolume *
                                           _categories[AudioCategoryName.Master].EffectiveVolume);

            base.Initialize();
        }

        // === IAudioSystem: 分类音量 ===

        public float GetVolume(AudioCategoryName category)
        {
            return _categories.TryGetValue(category, out var state) ? state.Volume : 0f;
        }

        public void SetVolume(AudioCategoryName category, float volume)
        {
            if (_categories.TryGetValue(category, out var state))
            {
                state.Volume = volume;

                // 音乐分类音量变化时即时更新 MediaPlayer
                if (category == AudioCategoryName.Music || category == AudioCategoryName.Master)
                {
                    float musicVol = _categories[AudioCategoryName.Music].EffectiveVolume;
                    float masterVol = _categories[AudioCategoryName.Master].EffectiveVolume;
                    _musicPlayer.SetCategoryVolume(musicVol * masterVol);
                }
            }
        }

        public bool GetMute(AudioCategoryName category)
        {
            return _categories.TryGetValue(category, out var state) ? state.Muted : false;
        }

        public void SetMute(AudioCategoryName category, bool mute)
        {
            if (_categories.TryGetValue(category, out var state))
            {
                state.Muted = mute;

                if (category == AudioCategoryName.Music || category == AudioCategoryName.Master)
                {
                    float musicVol = _categories[AudioCategoryName.Music].EffectiveVolume;
                    float masterVol = _categories[AudioCategoryName.Master].EffectiveVolume;
                    _musicPlayer.SetCategoryVolume(musicVol * masterVol);
                }
            }
        }

        // === IAudioSystem: SFX 播放 ===

        public void Play(string clipName, float volume, float pitch, float pan, bool loop)
        {
            var clip = ResolveClip(clipName);
            if (clip == null) return;
            PlayInternal(clip, AudioCategoryName.SFX, volume, pitch, pan, loop, false, Vector2.Zero, 0f, 0f);
        }

        public void PlayAt(string clipName, float worldX, float worldY,
                           float minDistance, float maxDistance,
                           float volume, float pitch, bool loop)
        {
            var clip = ResolveClip(clipName);
            if (clip == null) return;
            PlayInternal(clip, AudioCategoryName.SFX, volume, pitch, 0f, loop,
                         true, new Vector2(worldX, worldY), minDistance, maxDistance);
        }

        /// <summary>
        /// 强类型播放方法（模块内使用，返回 SoundChannel 句柄）。
        /// </summary>
        public SoundChannel Play(AudioClip clip, AudioCategoryName category = AudioCategoryName.SFX,
            float volume = 1f, float pitch = 0f, float pan = 0f, bool loop = false)
        {
            return PlayInternal(clip, category, volume, pitch, pan, loop, false, Vector2.Zero, 0f, 0f);
        }

        /// <summary>
        /// 按名称播放已注册的剪辑，返回 SoundChannel 句柄。
        /// </summary>
        public SoundChannel PlayByName(string clipName, AudioCategoryName category = AudioCategoryName.SFX,
            float volume = 1f, float pitch = 0f, float pan = 0f, bool loop = false)
        {
            var clip = ResolveClip(clipName);
            if (clip == null) return null;
            return PlayInternal(clip, category, volume, pitch, pan, loop, false, Vector2.Zero, 0f, 0f);
        }

        /// <summary>
        /// 按名称播放已注册的 3D 剪辑，返回 SoundChannel 句柄。
        /// </summary>
        public SoundChannel PlayAtByName(string clipName, Vector2 worldPos,
            float minDist, float maxDist, AudioCategoryName category = AudioCategoryName.SFX,
            float volume = 1f, float pitch = 0f, bool loop = false)
        {
            var clip = ResolveClip(clipName);
            if (clip == null) return null;
            return PlayInternal(clip, category, volume, pitch, 0f, loop, true, worldPos, minDist, maxDist);
        }

        /// <summary>
        /// 获取已注册的剪辑（不存在返回 null）。
        /// </summary>
        public AudioClip GetClip(string name) => ResolveClip(name);

        /// <summary>
        /// 按名解析剪辑：未注册时用宿主（Player）注入的 <see cref="AudioSource.ClipUriResolver"/>
        /// 从 Content 懒加载并注册（构建后没有编辑器 AssetCatalog，必须靠这条路径）。
        /// </summary>
        private AudioClip? ResolveClip(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            if (_clips.TryGetValue(name, out var clip)) return clip;
            string? uri = AudioSource.ClipUriResolver?.Invoke(name);
            if (string.IsNullOrEmpty(uri)) return null;
            try
            {
                RegisterClip(name, uri);
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn(
                    $"[Audio] 自动注册剪辑《{name}》失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
            return _clips.TryGetValue(name, out clip) ? clip : null;
        }

        /// <summary>
        /// 强类型 3D 播放方法。
        /// </summary>
        public SoundChannel PlayAt(AudioClip clip, Vector2 worldPos,
            float minDist, float maxDist, AudioCategoryName category = AudioCategoryName.SFX,
            float volume = 1f, float pitch = 0f, bool loop = false)
        {
            return PlayInternal(clip, category, volume, pitch, 0f, loop, true, worldPos, minDist, maxDist);
        }

        /// <summary>
        /// 接入一个由外部（如 <c>MediaPlayer</c>）创建并持续提交 PCM 的 <see cref="DynamicSoundEffectInstance"/>。
        /// 返回的 <see cref="SoundChannel"/> 与普通音效一样参与分类/主音量、静音、暂停/恢复与淡变管理；
        /// 音频源播完（实例 State=Stopped）后由 <see cref="Update"/> 自动回收并 Dispose 该实例。
        /// <para><paramref name="autoPlay"/>=false 允许调用方先预填缓冲再通过返回声道 Play，避免起播欠载。</para>
        /// </summary>
        public SoundChannel? PlayDynamic(DynamicSoundEffectInstance instance,
            AudioCategoryName category = AudioCategoryName.SFX,
            float volume = 1f, float pitch = 0f, float pan = 0f, bool autoPlay = true)
        {
            if (instance == null || instance.IsDisposed) return null;

            SoundChannel channel = _channelPool.Count > 0 ? _channelPool.Dequeue() : new SoundChannel();
            channel.Bind(instance, category);
            channel.Volume = volume;
            channel.Pitch = pitch;
            channel.Pan = pan;
            _activeChannels.Add(channel);

            float catVol = _categories[category].EffectiveVolume;
            float masterVol = _categories[AudioCategoryName.Master].EffectiveVolume;
            channel.ApplyCategoryVolume(catVol, masterVol);
            if (autoPlay) channel.Play();
            return channel;
        }

        private SoundChannel PlayInternal(AudioClip clip, AudioCategoryName category,
            float volume, float pitch, float pan, bool loop,
            bool is3D, Vector2 worldPos, float minDist, float maxDist)
        {
            if (clip == null || clip.IsDisposed) return null;

            // 获取或创建声道
            SoundChannel channel = _channelPool.Count > 0 ? _channelPool.Dequeue() : new SoundChannel();
            var instance = clip.CreateInstance();
            instance.IsLooped = loop;
            channel.Bind(instance, category);
            channel.Volume = volume;
            channel.Pitch = pitch;
            channel.Pan = pan;

            if (is3D)
            {
                channel.Is3D = true;
                channel.WorldPos = worldPos;
                channel.MinDistance = minDist;
                channel.MaxDistance = maxDist;
            }

            _activeChannels.Add(channel);
            channel.Play();

            // 即时应用分类音量
            float catVol = _categories[category].EffectiveVolume;
            float masterVol = _categories[AudioCategoryName.Master].EffectiveVolume;
            channel.ApplyCategoryVolume(catVol, masterVol);

            // 触发事件
            EventBus.Fire(new SoundPlayedEvent { ClipName = clip.Name, Category = category });

            return channel;
        }

        // === IAudioSystem: 音乐 ===

        public void PlayMusic(string musicName, float fadeInSeconds, bool loop)
        {
            if (!_musics.TryGetValue(musicName, out var music)) return;
            float catVol = _categories[AudioCategoryName.Music].EffectiveVolume;
            float masterVol = _categories[AudioCategoryName.Master].EffectiveVolume;
            _musicPlayer.SetCategoryVolume(catVol * masterVol);
            _musicPlayer.Play(music, fadeInSeconds, loop);
        }

        public void StopMusic(float fadeOutSeconds)
        {
            _musicPlayer.Stop(fadeOutSeconds);
        }

        public void PauseMusic()
        {
            _musicPlayer.Pause();
        }

        public void ResumeMusic()
        {
            _musicPlayer.Resume();
        }

        /// <summary>
        /// 暂停所有正在播放的音频：音乐播放器 + 当前处于播放状态的活动声道。
        /// 仅暂停真正在播放的声道，已停止/已暂停的声道不受影响；
        /// 与之配对的是 <see cref="ResumeAll"/>，按暂停状态精确恢复。
        /// 调用时机：场景冻结 / 暂停菜单打开时，由游戏侧控制器调用。
        /// </summary>
        public void PauseAll()
        {
            _musicPlayer.Pause();
            for (int i = 0; i < _activeChannels.Count; i++)
            {
                var channel = _activeChannels[i];
                if (channel.IsPlaying) channel.Pause();
            }
        }

        /// <summary>
        /// 恢复由 <see cref="PauseAll"/> 暂停的音频：音乐播放器 + 当前处于暂停状态的活动声道。
        /// 仅恢复被暂停的声道，自然结束/停止的声道不会被误恢复。
        /// </summary>
        public void ResumeAll()
        {
            _musicPlayer.Resume();
            for (int i = 0; i < _activeChannels.Count; i++)
            {
                var channel = _activeChannels[i];
                if (channel.IsPaused) channel.Resume();
            }
        }

        // === IAudioSystem: 3D 监听 ===

        public void SetListener(float x, float y, float forwardX, float forwardY)
        {
            _listenerPos = new Vector2(x, y);
            _listenerForward = new Vector2(forwardX, forwardY);
        }

        // === IAudioSystem: 资产注册 ===

        public void RegisterClip(string name, string uri)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(uri)) return;

            // 如果已存在同名剪辑，先释放旧的
            if (_clips.TryGetValue(name, out var existing))
            {
                existing.Dispose();
            }

            var clip = LoadClip(name, uri);
            _clips[name] = clip;
        }

        public void RegisterMusic(string name, string uri)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(uri)) return;

            var music = MusicClip.Load(name, uri);
            _musics[name] = music;
        }

        /// <summary>
        /// 手动注册已加载的剪辑。
        /// </summary>
        public void RegisterClip(AudioClip clip)
        {
            if (clip == null) return;
            _clips[clip.Name] = clip;
        }

        /// <summary>
        /// 通过 URI 加载剪辑（文件路径 | res:// | Content 相对路径）。
        /// </summary>
        public AudioClip LoadClip(string name, string uri)
        {
            // Content Pipeline 路径（不含扩展名的相对路径）
            string ext = System.IO.Path.GetExtension(uri);
            if (string.IsNullOrEmpty(ext))
            {
                // 无扩展名 → 尝试 Content Pipeline
                return AudioClip.FromContent(name, uri);
            }

            // 文件路径
            return AudioClip.FromFile(name, uri);
        }

        /// <summary>
        /// 注销并释放指定剪辑。
        /// </summary>
        public void UnregisterClip(string name)
        {
            if (_clips.TryGetValue(name, out var clip))
            {
                clip.Dispose();
                _clips.Remove(name);
            }
        }

        // === 帧更新 ===

        public override void Update(GameTime gameTime)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

            // 1. 音乐播放器更新
            _musicPlayer.Update(dt);

            // 2. 活动声道更新
            float masterVol = _categories[AudioCategoryName.Master].EffectiveVolume;

            for (int i = _activeChannels.Count - 1; i >= 0; i--)
            {
                var channel = _activeChannels[i];

                // 推进淡变
                channel.UpdateFade(dt);

                // 3D 空间音频计算
                channel.Apply2D(_listenerPos, _listenerForward);

                // 应用分类音量
                float catVol = _categories[channel.Category].EffectiveVolume;
                channel.ApplyCategoryVolume(catVol, masterVol);

                // 回收已停止的声道
                if (channel.IsStopped)
                {
                    var instance = channel.Unbind();
                    instance?.Dispose();
                    _activeChannels.RemoveAt(i);

                    if (_channelPool.Count < MaxPoolSize)
                    {
                        _channelPool.Enqueue(channel);
                    }
                }
            }
        }

        // === 清理 ===

        protected override void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;

            if (disposing)
            {
                // 停止并释放所有活动声道
                foreach (var channel in _activeChannels)
                {
                    channel.Stop();
                    var instance = channel.Unbind();
                    instance?.Dispose();
                }
                _activeChannels.Clear();

                // 释放池中的声道（声道对象本身无需 Dispose，其 instance 已在上面处理）

                // 释放所有剪辑
                foreach (var clip in _clips.Values)
                {
                    clip.Dispose();
                }
                _clips.Clear();

                // 释放所有音乐
                foreach (var music in _musics.Values)
                {
                    music.Dispose();
                }
                _musics.Clear();

                // 停止音乐播放器
                _musicPlayer.Stop(0f);
            }

            base.Dispose(disposing);
        }
    }
}
