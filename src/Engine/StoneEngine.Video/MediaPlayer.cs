using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;

namespace StoneEngine.Video
{
    /// <summary>
    /// 媒体播放组件：把 <see cref="VideoPlayer"/> 的视频放映能力与 <see cref="AudioSource"/> 的音频语义
    /// 结合到同一个组件中，挂载于单个节点即可播放带声音的视频文件。
    /// <para>
    /// 装载视频时自动拆分两条轨：视频轨沿用 <see cref="VideoPlayer"/> 的 FFmpeg 解码与实时
    /// <see cref="Texture2D"/> 呈现；音频轨由 <c>FFmpegAudioDecoder</c> 单独解码为 48 kHz 立体声 PCM，
    /// 再通过 <see cref="AudioSystem.PlayDynamic"/> 接入 AudioSystem 声道池——因此音量/静音分类、
    /// 主音量、<c>PauseAll/ResumeAll</c>、音高、声像与 2D 空间衰减都和现有音频系统统一生效。
    /// </para>
    /// <para>
    /// 检查器按「Video」与「Audio」两个分组分别编辑视频设置（ClipName/PlayOnStart/Loop/PlaybackSpeed）
    /// 与音频设置（Category/Volume/Pitch/Pan/Spatialized3D/MinDistance/MaxDistance/PanRange）。
    /// 标注 <see cref="UniqueComponentAttribute"/>，同一节点不能重复添加第二个 <see cref="MediaPlayer"/>。
    /// </para>
    /// </summary>
    [UniqueComponent]
    public sealed class MediaPlayer : VideoPlayer
    {
        private DynamicSoundEffectInstance? _mediaAudioInstance;
        private SoundChannel? _mediaAudioChannel;
        private PcmResamplingReader? _mediaAudioReader;
        private bool _mediaAudioBufferStartLogged;
        private bool _mediaAudioIntegrationUnavailable;
        private bool _mediaAudioStartLogged;

        private float _pitch;
        private float _pan;
        private AudioCategoryName _category = AudioCategoryName.SFX;
        private bool _spatialized3D;
        private float _minDistance = 100f;
        private float _maxDistance = 1000f;
        private float _panRange = 960f;

        /// <summary>构造媒体播放器：视频设置沿用 VideoPlayer 默认值，音频设置与 AudioSource 对齐。</summary>
        public MediaPlayer()
        {
            Category = AudioCategoryName.SFX;
            Pitch = 0f;
            Pan = 0f;
            Spatialized3D = false;
            MinDistance = 100f;
            MaxDistance = 1000f;
            PanRange = 960f;
        }

        /// <summary>音频分类（通过 AudioSystem 的分类音量/静音统一混合，与 AudioSource 相同）。</summary>
        [SceneProperty(Category = "Audio", Label = "类别", Order = 20)]
        public AudioCategoryName Category
        {
            get => _category;
            set
            {
                if (!Enum.IsDefined(typeof(AudioCategoryName), value)) return;
                _category = value;
                if (ActiveMediaAudioChannel is { } channel) channel.Category = value;
            }
        }

        /// <summary>
        /// 音频附加音高 [-1, 1]（与 AudioSource.Pitch 同口径，透传至 AudioSystem 声道的 Pitch）；
        /// 播放倍速与场景/节点时间缩放由 PCM 重采样处理，不占用该 Pitch 范围。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "音高", Order = 21, Min = -1, Max = 1, Step = 0.05)]
        public float Pitch
        {
            get => _pitch;
            set
            {
                _pitch = float.IsNaN(value) ? 0f : Math.Clamp(value, -1f, 1f);
                UpdateMediaAudioPitch();
            }
        }

        /// <summary>声像 [-1, 1]；启用 <see cref="Spatialized3D"/> 后由节点世界位置与监听器计算覆盖。</summary>
        [SceneProperty(Category = "Audio", Label = "声像", Order = 22, Min = -1, Max = 1, Step = 0.05)]
        public float Pan
        {
            get => _pan;
            set
            {
                _pan = float.IsNaN(value) ? 0f : Math.Clamp(value, -1f, 1f);
                if (ActiveMediaAudioChannel is { } channel) channel.Pan = _pan;
            }
        }

        /// <summary>是否启用 2D 空间音频（距离衰减 + 声像），与 AudioSource 语义一致。</summary>
        [SceneProperty(Category = "Audio", Label = "空间音频", Order = 23)]
        public bool Spatialized3D
        {
            get => _spatialized3D;
            set
            {
                _spatialized3D = value;
                if (ActiveMediaAudioChannel is { } channel) channel.Is3D = value;
            }
        }

        /// <summary>3D 最小距离（此距离内音量不衰减）。</summary>
        [SceneProperty(Category = "Audio", Label = "3D最小距离", Order = 24, Min = 0)]
        public float MinDistance
        {
            get => _minDistance;
            set
            {
                _minDistance = float.IsNaN(value) ? 0f : Math.Max(0f, value);
                if (_maxDistance < _minDistance) _maxDistance = _minDistance;
                if (ActiveMediaAudioChannel is { } channel)
                {
                    channel.MinDistance = _minDistance;
                    channel.MaxDistance = _maxDistance;
                }
            }
        }

        /// <summary>3D 最大距离（此距离外音量为 0）。</summary>
        [SceneProperty(Category = "Audio", Label = "3D最大距离", Order = 25, Min = 0)]
        public float MaxDistance
        {
            get => _maxDistance;
            set
            {
                float clamped = float.IsNaN(value) ? _minDistance : Math.Max(_minDistance, value);
                _maxDistance = Math.Max(_minDistance, clamped);
                if (ActiveMediaAudioChannel is { } channel) channel.MaxDistance = _maxDistance;
            }
        }

        /// <summary>3D 声像计算范围（世界单位），约屏幕半宽。</summary>
        [SceneProperty(Category = "Audio", Label = "3D声像计算范围", Order = 26, Min = 1)]
        public float PanRange
        {
            get => _panRange;
            set
            {
                _panRange = float.IsNaN(value) ? 960f : Math.Max(1f, value);
                if (ActiveMediaAudioChannel is { } channel) channel.PanRange = _panRange;
            }
        }

        /// <summary>音频输出当前是否正在播放（由 AudioSystem 声道或回退直连声道驱动）。</summary>
        public bool IsAudioPlaying => ActiveMediaAudioChannel?.IsPlaying == true || IsDirectAudioPlaying;

        /// <inheritdoc/>
        public override void Advance(TimeSpan elapsed)
        {
            _ = ActiveMediaAudioChannel; // 自然播完后切断与已被 AudioSystem 回收声道的引用
            UpdateSpatialAudio();
            base.Advance(elapsed);
        }

        /// <inheritdoc/>
        protected override void OnVolumeChanged(float volume)
        {
            base.OnVolumeChanged(volume);
            if (ActiveMediaAudioChannel is { } channel) channel.Volume = volume;
        }

        /// <inheritdoc/>
        protected override void StartAudioAt(double positionSeconds)
        {
            if (!HasPlayableAudio)
            {
                StopMediaAudio();
                base.StartAudioAt(positionSeconds);
                return;
            }

            if (EffectivePlaybackRate <= 0f)
            {
                StopMediaAudio();
                base.StopAudio();
                return;
            }

            var system = ResolveAudioSystem();
            GraphicsDevice? device = MountNode?.OwnerScene?.Game?.GraphicsDevice ?? EngineGame.Graphics?.GraphicsDevice;
            if (system == null || _mediaAudioIntegrationUnavailable || device == null || device.IsDisposed)
            {
                // 没有 AudioSystem（或 AudioSystem 接入失败）时退回到 VideoPlayer 的直连音频输出。
                StopMediaAudio();
                base.StartAudioAt(positionSeconds);
                return;
            }

            StopMediaAudio();
            base.StopAudio();

            try
            {
                var instance = new DynamicSoundEffectInstance(
                    FFmpegAudioDecoder.OutputSampleRate, AudioChannels.Stereo);
                instance.BufferNeeded += OnMediaAudioBufferNeeded;
                _mediaAudioInstance = instance;
                // 音频设备按真实时间消费；按 EffectivePlaybackRate（PlaybackSpeed × 有效时间缩放）重采样，
                // 使降低/提高时间缩放时音频与视频时钟同速（含 0.5× 以下与 2× 以上的任意正倍率）。
                _mediaAudioReader = new PcmResamplingReader(
                    DecodedAudioPcm!, Math.Max(0.0, positionSeconds), EffectivePlaybackRate);
                _mediaAudioBufferStartLogged = false;

                var channel = system.PlayDynamic(
                    instance, _category, Volume, _pitch, _pan, autoPlay: false);
                if (channel == null)
                {
                    instance.BufferNeeded -= OnMediaAudioBufferNeeded;
                    instance.Dispose();
                    _mediaAudioInstance = null;
                    _mediaAudioReader = null;
                    base.StartAudioAt(positionSeconds);
                    return;
                }

                _mediaAudioChannel = channel;
                ApplySpatialAudioOptions(channel);
                FillMediaAudioBuffers(instance);
                channel.Play();

                if (!_mediaAudioStartLogged)
                {
                    _mediaAudioStartLogged = true;
                    DebugLog.Info($"[MediaPlayer] 音频经由 AudioSystem 播放：分类={_category}，48000 Hz 立体声 / 16-bit，时长 {AudioDuration.TotalSeconds:F2}s，有效速率={EffectivePlaybackRate:0.00}x（时间缩放={EffectiveTimeScale:0.00}x，播放速度={PlaybackSpeed:0.00}x）");
                }
            }
            catch (Exception ex)
            {
                DisableMediaAudio("接入 AudioSystem 失败", ex);
                base.StartAudioAt(positionSeconds);
            }
        }

        /// <inheritdoc/>
        protected override void PauseAudio()
        {
            var channel = ActiveMediaAudioChannel;
            if (channel == null)
            {
                base.PauseAudio();
                return;
            }
            try
            {
                if (channel.IsPlaying) channel.Pause();
            }
            catch (Exception ex)
            {
                DisableMediaAudio("暂停失败", ex);
            }
        }

        /// <inheritdoc/>
        protected override void StopAudio()
        {
            StopMediaAudio();
            base.StopAudio();
        }

        /// <inheritdoc/>
        protected override void ApplyAudioPlaybackRate()
        {
            var channel = ActiveMediaAudioChannel;
            if (channel == null)
            {
                base.ApplyAudioPlaybackRate();
                return;
            }

            try
            {
                if (EffectivePlaybackRate <= 0f)
                {
                    if (channel.IsPlaying) channel.Pause();
                    return;
                }

                // 队列里的缓冲按旧速率生成，时间缩放/倍速变化后从当前视频位置按新速率重建声道。
                StartAudioAt(PositionSeconds);
            }
            catch (Exception ex)
            {
                DisableMediaAudio("调整倍速失败", ex);
                base.ApplyAudioPlaybackRate();
            }
        }

        /// <inheritdoc/>
        protected override void ReleasePlaybackResources()
        {
            StopMediaAudio();
            _mediaAudioIntegrationUnavailable = false;
            _mediaAudioStartLogged = false;
            base.ReleasePlaybackResources();
        }

        /// <summary>内建音频输出与外部 AudioSystem 声道并行管理时的统一收尾：停止声道并解除事件。</summary>
        private void StopMediaAudio()
        {
            var instance = _mediaAudioInstance;
            var channel = _mediaAudioChannel;
            _mediaAudioInstance = null;
            _mediaAudioChannel = null;
            _mediaAudioReader = null;
            _mediaAudioBufferStartLogged = false;

            if (instance != null)
            {
                try { instance.BufferNeeded -= OnMediaAudioBufferNeeded; } catch { }
            }
            if (channel != null)
            {
                // 声道归 AudioSystem 所有：Stop 后由 AudioSystem.Update 统一 Dispose 并回收。
                // 若声道已被 AudioSystem 回收并复用，则只解除我方引用，不能停止别的音频。
                try
                {
                    if (instance != null && channel.IsBoundTo(instance)) channel.Stop();
                }
                catch { }
            }
            else if (instance != null)
            {
                try { instance.Dispose(); } catch { }
            }
        }

        /// <summary>
        /// 取当前仍由本播放器持有的 AudioSystem 声道；若音频已播完被 AudioSystem 回收（声道解绑/停止），
        /// 则清除旧引用，避免后续音量/空间更新误操作被池复用的声道。
        /// </summary>
        private SoundChannel? ActiveMediaAudioChannel
        {
            get
            {
                var channel = _mediaAudioChannel;
                var instance = _mediaAudioInstance;
                if (channel == null) return null;
                if (instance == null || !channel.IsBoundTo(instance) || channel.IsStopped)
                {
                    if (instance != null)
                    {
                        try { instance.BufferNeeded -= OnMediaAudioBufferNeeded; } catch { }
                    }
                    _mediaAudioChannel = null;
                    _mediaAudioInstance = null;
                    _mediaAudioReader = null;
                    _mediaAudioBufferStartLogged = false;
                    return null;
                }
                return channel;
            }
        }

        private AudioSystem? ResolveAudioSystem()
        {
            var game = MountNode?.OwnerScene?.Game;
            if (game?.GetService<IAudioSystem>() is AudioSystem service) return service;
            return global::StoneEngine.Audio.Audio.System;
        }

        private void UpdateMediaAudioPitch()
        {
            var channel = ActiveMediaAudioChannel;
            if (channel == null) return;
            try { channel.Pitch = _pitch; }
            catch (Exception ex) { DisableMediaAudio("更新音高失败", ex); }
        }

        private void UpdateSpatialAudio()
        {
            var channel = ActiveMediaAudioChannel;
            if (channel == null) return;
            ApplySpatialAudioOptions();
            if (!_spatialized3D) return;

            var transform = MountNode?.GetComponent<Transform>();
            if (transform != null)
            {
                var pos = transform.WorldPosition;
                channel.WorldPos = new Vector2(pos.X, pos.Y);
                channel.PanRange = _panRange;
            }
        }

        private void ApplySpatialAudioOptions(SoundChannel? explicitChannel = null)
        {
            var channel = explicitChannel ?? ActiveMediaAudioChannel;
            if (channel == null) return;
            channel.Is3D = _spatialized3D;
            channel.MinDistance = _minDistance;
            channel.MaxDistance = _maxDistance;
            channel.PanRange = _panRange;
        }

        private void OnMediaAudioBufferNeeded(object? sender, EventArgs e)
        {
            FillMediaAudioBuffers(_mediaAudioInstance);
        }

        private void FillMediaAudioBuffers(DynamicSoundEffectInstance? instance)
        {
            if (instance == null || !ReferenceEquals(instance, _mediaAudioInstance)) return;
            var reader = _mediaAudioReader;
            if (reader == null || !reader.HasMore) return;

            try
            {
                while (instance.PendingBufferCount < 3 && _mediaAudioReader != null && _mediaAudioReader.HasMore)
                {
                    byte[]? chunk = _mediaAudioReader.ReadChunk(AudioChunkFrames);
                    if (chunk == null || chunk.Length == 0) break;
                    instance.SubmitBuffer(chunk);
                    if (!_mediaAudioBufferStartLogged)
                    {
                        _mediaAudioBufferStartLogged = true;
                        DebugLog.Info($"[MediaPlayer] 音频缓冲已开始提交（{chunk.Length} 字节/块，PCM 位置={_mediaAudioReader.SourceSeconds:F3}s，有效速率={_mediaAudioReader.PlaybackRate:0.00}x）。");
                    }
                }
            }
            catch (Exception ex)
            {
                DisableMediaAudio("提交音频缓冲失败", ex);
            }
        }

        private void DisableMediaAudio(string action, Exception ex)
        {
            _mediaAudioIntegrationUnavailable = true;
            StopMediaAudio();
            DebugLog.Warn($"[MediaPlayer] 音频{action}（{ex.GetType().Name}: {ex.Message}），将退回内建音频输出。");
        }
    }
}
