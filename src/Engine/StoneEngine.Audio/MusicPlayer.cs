using Microsoft.Xna.Framework.Media;
using StoneEngine.Core;
using StoneEngine.Events;
using System;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音乐播放器。封装 MediaPlayer 和 DynamicSoundEffectInstance，
    /// 实现淡入/淡出/顺序交叉过渡/循环/暂停。
    /// </summary>
    public sealed class MusicPlayer
    {
        private enum MusicState
        {
            Stopped,
            FadingOut,
            FadingIn,
            Playing,
            Paused
        }

        private MusicState _state = MusicState.Stopped;
        private MusicClip _current;
        private MusicClip _next;
        private float _fadeTimer;
        private float _fadeDuration;
        private float _fadeFromVolume;
        private float _fadeToVolume;
        private bool _nextLoop;
        private float _categoryVolume = 1f;

        /// <summary>
        /// 是否正在播放。
        /// </summary>
        public bool IsPlaying => _state == MusicState.Playing || _state == MusicState.FadingIn || _state == MusicState.FadingOut;

        /// <summary>
        /// 当前播放的音乐名称。
        /// </summary>
        public string CurrentMusicName => _current?.Name;

        /// <summary>
        /// 当前播放状态。
        /// </summary>
        public MusicPlaybackState PlaybackState => _state switch
        {
            MusicState.Stopped => MusicPlaybackState.Stopped,
            MusicState.Playing => MusicPlaybackState.Playing,
            MusicState.Paused => MusicPlaybackState.Paused,
            MusicState.FadingIn => MusicPlaybackState.FadingIn,
            MusicState.FadingOut => MusicPlaybackState.FadingOut,
            _ => MusicPlaybackState.Stopped
        };

        /// <summary>
        /// 设置分类音量（Music 分类 × Master 分类），即时反映到播放音量。
        /// </summary>
        public void SetCategoryVolume(float volume)
        {
            _categoryVolume = Math.Clamp(volume, 0f, 1f);
            ApplyVolume();
        }

        /// <summary>
        /// 播放音乐。若当前正在播放，先淡出再切换。
        /// </summary>
        /// <param name="clip">音乐剪辑</param>
        /// <param name="fadeInSeconds">淡入时长（秒），0 为立即播放</param>
        /// <param name="loop">是否循环播放</param>
        public void Play(MusicClip clip, float fadeInSeconds, bool loop)
        {
            if (clip == null) return;

            if (_state != MusicState.Stopped && _current != null)
            {
                // 正在播放 → 排队等待淡出后切换
                _next = clip;
                _nextLoop = loop;
                BeginFadeOut(fadeInSeconds > 0 ? fadeInSeconds : 0.5f);
                return;
            }

            // 直接播放
            StartPlay(clip, fadeInSeconds, loop);
        }

        /// <summary>
        /// 停止音乐。
        /// </summary>
        /// <param name="fadeOutSeconds">淡出时长（秒），0 为立即停止</param>
        public void Stop(float fadeOutSeconds)
        {
            if (_state == MusicState.Stopped) return;

            if (fadeOutSeconds <= 0f)
            {
                StopImmediately();
            }
            else
            {
                BeginFadeOut(fadeOutSeconds);
                _next = null; // 不切换，直接停止
            }
        }

        /// <summary>
        /// 暂停音乐。
        /// </summary>
        public void Pause()
        {
            if (_state == MusicState.Playing || _state == MusicState.FadingIn || _state == MusicState.FadingOut)
            {
                if (_current?.IsStreaming == true)
                    _current.Stream?.Pause();
                else
                    MediaPlayer.Pause();
                _state = MusicState.Paused;
                FireStateEvent(MusicPlaybackState.Paused);
            }
        }

        /// <summary>
        /// 恢复音乐。
        /// </summary>
        public void Resume()
        {
            if (_state == MusicState.Paused)
            {
                if (_current?.IsStreaming == true)
                    _current.Stream?.Resume();
                else
                    MediaPlayer.Resume();
                _state = MusicState.Playing;
                FireStateEvent(MusicPlaybackState.Playing);
            }
        }

        /// <summary>
        /// 每帧更新（由 AudioSystem.Update 调用）。
        /// </summary>
        internal void Update(float dt)
        {
            if (_state == MusicState.Stopped || _state == MusicState.Paused || _state == MusicState.Playing)
                return;

            // 推进淡变
            _fadeTimer += dt;

            float t = _fadeDuration > 0f ? Math.Clamp(_fadeTimer / _fadeDuration, 0f, 1f) : 1f;
            // 使用 SmoothStep 插值
            float smoothT = t * t * (3f - 2f * t);
            float currentFadeVol = _fadeFromVolume + (_fadeToVolume - _fadeFromVolume) * smoothT;

            ApplyVolume(currentFadeVol);

            if (t >= 1f)
            {
                // 淡变完成
                if (_state == MusicState.FadingOut)
                {
                    // 停止当前
                    StopCurrentPlayback();

                    if (_next != null)
                    {
                        // 切换到下一首
                        var next = _next;
                        var nextLoop = _nextLoop;
                        _next = null;
                        StartPlay(next, _fadeDuration > 0 ? _fadeDuration : 0.5f, nextLoop);
                    }
                    else
                    {
                        _state = MusicState.Stopped;
                        FireStateEvent(MusicPlaybackState.Stopped);
                    }
                }
                else if (_state == MusicState.FadingIn)
                {
                    _state = MusicState.Playing;
                    FireStateEvent(MusicPlaybackState.Playing);
                }
            }
        }

        private void StartPlay(MusicClip clip, float fadeInSeconds, bool loop)
        {
            _current = clip;

            if (clip.IsStreaming)
            {
                // OGG 流式播放
                clip.Stream.IsLooped = loop;
                clip.Stream.Play();
            }
            else
            {
                // Song/MediaPlayer 播放
                MediaPlayer.IsRepeating = loop;
                MediaPlayer.Play(clip.Song);
            }

            if (fadeInSeconds > 0f)
            {
                _state = MusicState.FadingIn;
                _fadeTimer = 0f;
                _fadeDuration = fadeInSeconds;
                _fadeFromVolume = 0f;
                _fadeToVolume = 1f;
                ApplyVolume(0f);
                FireStateEvent(MusicPlaybackState.FadingIn);
            }
            else
            {
                _state = MusicState.Playing;
                ApplyVolume(1f);
                FireStateEvent(MusicPlaybackState.Playing);
            }
        }

        private void BeginFadeOut(float duration)
        {
            _state = MusicState.FadingOut;
            _fadeTimer = 0f;
            _fadeDuration = duration;
            _fadeFromVolume = 1f;
            _fadeToVolume = 0f;
            FireStateEvent(MusicPlaybackState.FadingOut);
        }

        private void StopCurrentPlayback()
        {
            if (_current?.IsStreaming == true)
                _current.Stream?.Stop(true);
            else
                MediaPlayer.Stop();
        }

        private void StopImmediately()
        {
            StopCurrentPlayback();
            _state = MusicState.Stopped;
            _current = null;
            _next = null;
            FireStateEvent(MusicPlaybackState.Stopped);
        }

        private void ApplyVolume(float fadeValue = 1f)
        {
            float vol = Math.Clamp(fadeValue * _categoryVolume, 0f, 1f);
            if (_current?.IsStreaming == true)
            {
                if (_current.Stream != null)
                    _current.Stream.Volume = vol;
            }
            else
            {
                MediaPlayer.Volume = vol;
            }
        }

        private void FireStateEvent(MusicPlaybackState state)
        {
            EventBus.Fire(new MusicStateChangedEvent
            {
                MusicName = _current?.Name ?? string.Empty,
                State = state
            });
        }
    }
}
